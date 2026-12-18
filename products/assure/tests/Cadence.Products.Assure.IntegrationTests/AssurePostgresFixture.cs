using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Assure.Persistence;
using Cadence.Security.Authentication;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

namespace Cadence.Products.Assure.IntegrationTests;

/// <summary>
/// Isolated PostgreSQL fixture for Cadence Assure integration tests.
/// Provisions a throwaway database, migrates the <c>assure</c> and supporting <c>core</c> schemas,
/// creates a <c>NOSUPERUSER NOBYPASSRLS</c> application role, and records <c>assure.database.txt</c> GxP evidence.
/// </summary>
public sealed class AssurePostgresFixture : ProductSchemaPostgresFixture<AssureDbContext>
{
    /// <summary>Non-live connection string used for fail-closed auth tests that never touch PostgreSQL.</summary>
    public const string NonLiveConnection = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test";

    /// <summary>Canonical snake_case JSON serializer options matching <c>Cadence.Platform.Host</c>.</summary>
    public static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <inheritdoc />
    protected override string ProductName => "assure";

    /// <inheritdoc />
    protected override string SchemaName => AssureDbContext.AssureSchemaName;

    /// <inheritdoc />
    protected override string TenantSettingName => StandaloneTenantIsolationSql.TenantSetting;

    /// <inheritdoc />
    protected override bool UseModuleSchemaOnMigrationConnection => true;

    /// <inheritdoc />
    protected override AssureDbContext CreateMigrationDbContext(DbContextOptions<AssureDbContext> options) =>
        new(options);

    /// <inheritdoc />
    protected override void ConfigureMigrationOptions(
        DbContextOptionsBuilder<AssureDbContext> optionsBuilder,
        string adminConnectionString)
    {
        base.ConfigureMigrationOptions(optionsBuilder, adminConnectionString);
        optionsBuilder.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
    }

    /// <inheritdoc />
    protected override async Task OnAfterMigrateAsync(
        string adminConnectionString,
        string rlsRoleName,
        CancellationToken cancellationToken)
    {
        await using (var postgres = new NpgsqlConnection(adminConnectionString))
        {
            await postgres.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS core;", postgres);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await MigrateDbContextAsync(
            new CoreSignatureTokenDbContext(
                new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
                    .UseNpgsql(adminConnectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            cancellationToken).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new CoreAuditDbContext(
                new DbContextOptionsBuilder<CoreAuditDbContext>()
                    .UseNpgsql(adminConnectionString, npgsql => npgsql.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            cancellationToken).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new CoreAuthorityDbContext(
                new DbContextOptionsBuilder<CoreAuthorityDbContext>()
                    .UseNpgsql(adminConnectionString, npgsql => npgsql.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            cancellationToken).ConfigureAwait(false);

        await using var grantConn = new NpgsqlConnection(adminConnectionString);
        await grantConn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var grantCmd = new NpgsqlCommand(
            $"""
            GRANT USAGE ON SCHEMA "core" TO "{rlsRoleName}";
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "core" TO "{rlsRoleName}";
            """,
            grantConn);
        await grantCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts a lightweight <see cref="SingleProductTestHost"/> wired with <see cref="AssureModule"/> and Core durable GxP stores.</summary>
    public static Task<SingleProductTestHost> StartHostAsync(
        string connectionString,
        TestKernelLockState kernelLock,
        bool enableDurableAuthority = true,
        CancellationToken cancellationToken = default) =>
        SingleProductTestHost.StartAsync<AssureModule>(
            builder =>
            {
                builder.Clock = SystemClock.Instance;
                builder.GxPClock = new ClockBackedGxPClock(SystemClock.Instance);
                builder.UseConnectionString(connectionString);
                builder.ConfigureServices((services, configuration) =>
                {
                    services.AddCoreGxPDurableSignatureTokens(configuration);
                    services.AddCoreGxPDurableAudit(configuration);
                    if (enableDurableAuthority)
                    {
                        services.AddCoreGxPDurableAuthority(configuration);
                    }

                    services.Replace(ServiceDescriptor.Singleton<IGxPKernelLockClient>(kernelLock));
                    services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock>(kernelLock));
                });
            },
            cancellationToken);

    /// <summary>Registers a canonical tenant row in <c>kernel.tenants</c> for Assure integration tests.</summary>
    public static async Task RegisterCanonicalTenantAsync(
        string connectionString,
        ClinicalTenantId tenant,
        CancellationToken cancellationToken)
    {
        await using var postgres = new NpgsqlConnection(connectionString);
        await postgres.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO kernel.tenants (id, code, name, is_active)
            VALUES (@id, @code, 'Assure integration test tenant', true)
            ON CONFLICT (id) DO NOTHING
            """,
            postgres);
        insert.Parameters.AddWithValue("id", tenant.Value);
        insert.Parameters.AddWithValue("code", tenant.ToString());
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Grants all Assure study-scoped and export capabilities to <paramref name="userId"/>.</summary>
    public static void GrantAllAssureCapabilities(
        IServiceProvider services,
        ClinicalTenantId tenantKey,
        string userId,
        ClinicalStudyId studyKey)
    {
        IGxPAuthorityStore store = services.GetRequiredService<IGxPAuthorityStore>();
        string scope = studyKey.ToString();
        store.Grant(tenantKey, userId, "assure.ctq.write", scope);
        store.Grant(tenantKey, userId, "assure.ctq.read", scope);
        store.Grant(tenantKey, userId, "assure.capa.write", scope);
        store.Grant(tenantKey, userId, "assure.capa.read", scope);
        store.Grant(tenantKey, userId, "assure.lock.readiness", scope);
        store.Grant(tenantKey, userId, "assure.lock.enforce", scope);
        store.Grant(tenantKey, userId, "assure.inspection.export");
        store.Grant(tenantKey, userId, "assure.inspection.export", scope);
        store.Grant(tenantKey, userId, "assure.kri.write", scope);
        store.Grant(tenantKey, userId, "assure.kri.read", scope);
        store.Grant(tenantKey, userId, "assure.kri.evaluate", scope);
        store.Grant(tenantKey, userId, "assure.kri.review", scope);
        store.Grant(tenantKey, userId, "assure.disposition.write", scope);
        store.Grant(tenantKey, userId, "assure.disposition.read", scope);
    }

    /// <summary>Builds a snake_case JSON HTTP request with optional GxP change reason, idempotency key, and signature token headers.</summary>
    public static HttpRequestMessage CreateJsonRequest<T>(
        HttpMethod method,
        string path,
        T body,
        string? reason = null,
        string? idempotencyKey = null,
        string? sigToken = null)
    {
        var req = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body, options: SnakeCaseJson),
        };
        if (!string.IsNullOrWhiteSpace(reason))
        {
            req.Headers.Add("X-Change-Reason", reason);
        }

        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (!string.IsNullOrWhiteSpace(sigToken))
        {
            req.Headers.Add(GatewayHeaders.SigToken, sigToken);
        }

        return req;
    }

    private static async Task MigrateDbContextAsync(DbContext db, CancellationToken ct)
    {
        await using (db)
        {
            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        }
    }

    private sealed class ClockBackedGxPClock(IClock inner) : IGxPClock
    {
        public DateTimeOffset UtcNow => inner.UtcNow;
    }

    /// <summary>In-memory <see cref="IGxPKernelLockClient"/> and <see cref="IGxPClinicalWriteLock"/> test double for Assure host suites.</summary>
    public sealed class TestKernelLockState : IGxPKernelLockClient, IGxPClinicalWriteLock
    {
        private readonly HashSet<ClinicalStudyId> _lockedStudies = [];

        /// <inheritdoc />
        public Task<GxPKernelLockReadiness> GetLockReadinessAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPKernelLockReadiness(
                IsAvailable: true,
                ReadyForLock: true,
                OpenQueryCount: 0,
                UnsignedFormCount: 0,
                UnverifiedValueCount: 0,
                UnopenedVisitCount: 0,
                MissingRequiredItemCount: 0,
                OpenErrorFindingCount: 0,
                ScreeningEnrollmentCount: 0));

        /// <inheritdoc />
        public Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            string reasonForChange,
            string idempotencyKey,
            string? sigToken,
            CancellationToken cancellationToken = default)
        {
            _lockedStudies.Add(studyKey);
            return Task.FromResult(new GxPKernelApplyLockResult(
                Succeeded: true,
                AlreadyLocked: false,
                LockRef: $"assertion:{Guid.CreateVersion7():D}",
                AttestationRef: $"attestation:{Guid.CreateVersion7():D}",
                CertificateId: $"cert:{Guid.CreateVersion7():D}",
                LockedAtUtc: DateTimeOffset.UnixEpoch,
                ErrorCode: null,
                Message: null));
        }

        /// <inheritdoc />
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken)
        {
            string raw = studyCode.StartsWith("study:", StringComparison.OrdinalIgnoreCase)
                ? studyCode["study:".Length..]
                : studyCode;
            return Task.FromResult(!(Guid.TryParse(raw, out Guid id) && _lockedStudies.Contains(new ClinicalStudyId(id))));
        }
    }
}
