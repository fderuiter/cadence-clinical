using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.IntegrationTests.Database;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Lens;

[Trait("Category", "Integration")]
public sealed class LensWorkflowPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task AuthorizedLabWorkflowStoresTheRangeAndItsDerivedFlagWithMerkleAuditProvenance()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminConnection = database.AdminDatabaseConnectionString!;
        string runtimeConnection = database.ConnectionString!;
        string role = new NpgsqlConnectionStringBuilder(runtimeConnection).Username!;
        DbContextOptions<LensDbContext> options = new DbContextOptionsBuilder<LensDbContext>()
            .UseNpgsql(adminConnection, pg => pg.MigrationsHistoryTable("__EFMigrationsHistory", "lens"))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var db = new LensDbContext(options))
        {
            await db.Database.MigrateAsync(ct);
        }

        DbContextOptions<CoreAuditDbContext> coreAuditOptions = new DbContextOptionsBuilder<CoreAuditDbContext>()
            .UseNpgsql(adminConnection, pg => pg.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var coreAuditDb = new CoreAuditDbContext(coreAuditOptions))
        {
            await coreAuditDb.Database.MigrateAsync(ct);
        }

        DbContextOptions<CoreAuthorityDbContext> coreAuthorityOptions = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(adminConnection, pg => pg.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
            .Options;
        await using (var coreAuthorityDb = new CoreAuthorityDbContext(coreAuthorityOptions))
        {
            await coreAuthorityDb.Database.MigrateAsync(ct);
        }

        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync(ct);
        ClinicalTenantId tenant = ClinicalTenantId.New();
        await using (var grant = new NpgsqlCommand($"""
            GRANT USAGE ON SCHEMA lens, core, kernel TO "{role}";
            GRANT EXECUTE ON FUNCTION kernel.current_tenant_id() TO "{role}";
            GRANT SELECT ON kernel.tenants TO "{role}";
            GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA lens TO "{role}";
            GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA core TO "{role}";
            INSERT INTO kernel.tenants (id, code, name, is_active) VALUES (@tenantId, @tenantCode, 'Lens workflow test tenant', true);
            """, admin))
        {
            grant.Parameters.AddWithValue("tenantId", tenant.Value);
            grant.Parameters.AddWithValue("tenantCode", tenant.ToString());
            await grant.ExecuteNonQueryAsync(ct);
        }

        const string actor = "lens-laboratory-supervisor";
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId site = ClinicalSiteId.New();
        await using var factory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development").UseTestPlatformHostSettings(runtimeConnection);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = runtimeConnection,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureServices(services => services.AddSingleton<IGxPClinicalWriteLock, WritableScope>());
        });
        var identity = TestSecurityContext.Identity(actor, "sysadmin") with
        {
            TenantId = tenant.ToString(),
            StudyIds = [study.ToString()],
            SiteIds = [site.ToString()],
            ChangeReason = "Approve laboratory reference range",
        };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenant, identity.UserId, "lens.reference_ranges.write");
        authorityStore.Grant(tenant, identity.UserId, "lens.central_labs.write");
        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));
        var range = new LensReferenceRangeRequest(study, site, "GLU", "mg/dL", 80m, 120m, 70m, 150m, "Approve bounds");
        using HttpResponseMessage created = await client.PostAsJsonAsync("/api/v1/lens/reference-ranges", range, Json, ct);
        created.StatusCode.Should().Be(HttpStatusCode.OK);
        LensRecordReceipt? receipt = await created.Content.ReadFromJsonAsync<LensRecordReceipt>(Json, ct);
        receipt.Should().NotBeNull();

        var observation = new LensLabFlagRequest(study, site, ClinicalParticipantId.New(), Guid.NewGuid(), receipt!.Id,
            "GLU", "mg/dL", 155m, "Flag central laboratory result");
        using HttpResponseMessage flagged = await client.PostAsJsonAsync("/api/v1/lens/central-labs/flags", observation, Json, ct);
        flagged.StatusCode.Should().Be(HttpStatusCode.OK);
        LensLabFlag? flag = await flagged.Content.ReadFromJsonAsync<LensLabFlag>(Json, ct);
        flag.Should().Be(new LensLabFlag(observation.ObservationRevisionId, receipt.Id, LensLabClassification.CriticalHigh, 1));

        await using var audit = new NpgsqlCommand("""
            SELECT count(*)
            FROM lens.audit_log_entries
            WHERE "UserId" = @actor AND length("BlockHash") = 64 AND "VersionIndex" = 1
            """, admin);
        audit.Parameters.AddWithValue("actor", actor);
        long auditCount = (long)(await audit.ExecuteScalarAsync(ct))!;
        auditCount.Should().Be(2);
    }

    private sealed class WritableScope : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(true);
        }
    }
}
