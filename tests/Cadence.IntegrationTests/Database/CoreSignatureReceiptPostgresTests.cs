using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Security;
using Cadence.Kernel.Time;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Database;

/// <summary>
/// Live PostgreSQL integration tests verifying tenant-scoped <see cref="PostgresGxPSignatureReceiptStore.ListAsync"/>
/// under forced PostgreSQL Tenant RLS and 1-byte tamper detection (<c>WORK-NFR-710</c>).
/// Needs <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c>.
/// </summary>
public sealed class CoreSignatureReceiptPostgresTests(ThrowawayPostgresDatabase database) : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string HmacKey = "gxp-esign-postgres-list-key-v1-0123456789abcdef0123456789"; // pragma: allowlist secret

    private static readonly FakeClock Clock = new(new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero));
    private static readonly FakeGxPClock GxPClock = new(new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero));

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task PostgresListAsync_EnforcesTenantRlsFiltering_AndDetectsOneByteTamper()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connection = database.ConnectionString!;
        await EnsureCoreSchemaMigratedAsync(connection, ct);

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        Guid receiptAId;

        await using ServiceProvider provider = BuildProvider(connection);
        using (provider.GetRequiredService<ITenantScope>().Bind(tenantA.Value))
        {
            using IServiceScope scope = provider.CreateScope();
            IGxPESignatureService signer = scope.ServiceProvider.GetRequiredService<IGxPESignatureService>();
            GxPSignatureReceipt receipt = signer.Sign(new GxPSignatureRequest(
                tenantA,
                "pi.postgres",
                "Dr. Postgres Verifier",
                "APPROVE",
                "InspectionBinder",
                "ASSU-BND-PG01",
                3,
                "sha256:pg-binder-digest",
                "PostgreSQL RLS signature receipt query qualification"));
            receiptAId = receipt.SignatureId;
        }

        using (provider.GetRequiredService<ITenantScope>().Bind(tenantB.Value))
        {
            using IServiceScope scope = provider.CreateScope();
            IGxPESignatureService signer = scope.ServiceProvider.GetRequiredService<IGxPESignatureService>();
            _ = signer.Sign(new GxPSignatureRequest(
                tenantB,
                "pi.other",
                "Dr. Other Tenant",
                "APPROVE",
                "InspectionBinder",
                "ASSU-BND-PG01",
                3,
                "sha256:other-tenant-digest",
                "Other tenant binder"));
        }

        // Tenant A sees only its own receipt and passes HMAC verification.
        using (provider.GetRequiredService<ITenantScope>().Bind(tenantA.Value))
        {
            IGxPSignatureReceiptStore store = provider.GetRequiredService<IGxPSignatureReceiptStore>();
            IGxPESignatureService verifier = provider.GetRequiredService<IGxPESignatureService>();

            IReadOnlyList<GxPSignatureReceipt> list = await store.ListAsync(
                tenantA,
                new GxPSignatureReceiptQuery(
                    TargetEntity: "InspectionBinder",
                    TargetEntityKey: "ASSU-BND-PG01",
                    SignerId: "pi.postgres",
                    Limit: 20),
                ct);

            list.Should().ContainSingle(r => r.SignatureId == receiptAId);
            verifier.Verify(list[0], list[0].RecordDigest, list[0].TargetRevision).Should().BeTrue();
        }

        // Tenant B cannot see Tenant A's receipt under forced PostgreSQL RLS.
        using (provider.GetRequiredService<ITenantScope>().Bind(tenantB.Value))
        {
            IGxPSignatureReceiptStore store = provider.GetRequiredService<IGxPSignatureReceiptStore>();
            IReadOnlyList<GxPSignatureReceipt> list = await store.ListAsync(
                tenantB,
                new GxPSignatureReceiptQuery(SignerId: "pi.postgres", Limit: 20),
                ct);
            list.Should().BeEmpty();
        }

        // Simulate 1-byte modification directly in PostgreSQL and verify detection.
        await using (var conn = new NpgsqlConnection(connection))
        {
            await conn.OpenAsync(ct);
            await using var setTenant = new NpgsqlCommand("SELECT pg_catalog.set_config('cadence.tenant_id', @tid, false);", conn);
            setTenant.Parameters.AddWithValue("@tid", tenantA.Value.ToString("D"));
            await setTenant.ExecuteNonQueryAsync(ct);

            await using var tamperCmd = new NpgsqlCommand(
                "UPDATE core.electronic_signature_receipts SET \"ReasonForChange\" = \"ReasonForChange\" || 'X' WHERE \"SignatureId\" = @id;",
                conn);
            tamperCmd.Parameters.AddWithValue("@id", receiptAId);
            (await tamperCmd.ExecuteNonQueryAsync(ct)).Should().Be(1);
        }

        using (provider.GetRequiredService<ITenantScope>().Bind(tenantA.Value))
        {
            IGxPSignatureReceiptStore store = provider.GetRequiredService<IGxPSignatureReceiptStore>();
            IGxPESignatureService verifier = provider.GetRequiredService<IGxPESignatureService>();
            GxPSignatureReceipt? reloaded = await store.GetAsync(receiptAId, ct);
            reloaded.Should().NotBeNull();
            verifier.Verify(reloaded!, reloaded!.RecordDigest, reloaded.TargetRevision)
                .Should().BeFalse("1-byte modification in PostgreSQL must invalidate HMAC signature receipt");
        }
    }

    private static async Task EnsureCoreSchemaMigratedAsync(string connection, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
            .UseNpgsql(connection)
            .Options;

        await using var migrating = new CoreSignatureTokenDbContext(options);
#pragma warning disable EF1002 // Schema name is a compile-time constant; DDL cannot take parameters.
        await migrating.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS \"{CoreSignatureTokenDbContext.CoreSchemaName}\"", ct);
#pragma warning restore EF1002
        await migrating.Database.MigrateAsync(ct);
    }

    private static ServiceProvider BuildProvider(string connection)
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = connection,
                ["GXP_ESIGN_HMAC_KEY_ID"] = "pg-v1",
                ["GXP_ESIGN_HMAC_KEY"] = HmacKey,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IClock>(Clock);
        services.AddSingleton<IGxPClock>(GxPClock);
        services.AddCadenceCoreGxP();
        services.AddCoreGxPDurableSignatureTokens(config);
        return services.BuildServiceProvider();
    }
}
