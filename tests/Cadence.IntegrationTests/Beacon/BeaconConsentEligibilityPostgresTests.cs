using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.IntegrationTests.Database;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Epro;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

/// <summary>
/// Live PostgreSQL durability, forced tenant RLS, and concurrent TOCTOU verification for
/// Beacon consent, participant eligibility, and transactional ePRO gating under a per-test
/// <c>NOSUPERUSER NOBYPASSRLS</c> role.
/// </summary>
public sealed class BeaconConsentEligibilityPostgresTests(ThrowawayPostgresDatabase db) : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string SampleDigestV1 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // # pragma: allowlist secret

    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["q1"] = "yes" };

    private static readonly IOptions<BeaconComprehensionOptions> TestComprehensionOptions =
        Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 });

    [Fact]
    public async Task BeaconEligibilityAndTemplates_EnforceForcedTenantRls_UnderNoBypassRlsRole()
    {
        db.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminConn = db.AdminDatabaseConnectionString!;
        string roleConn = await PrepareDatabaseAndNoBypassRoleAsync(adminConn, ct);

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();

        DbContextOptions<BeaconDbContext> adminOptions = CreateNpgsqlOptions(adminConn);
        await using (var seedCtx = new BeaconDbContext(adminOptions))
        {
            foreach (ClinicalTenantId tid in new[] { tenantA, tenantB })
            {
                seedCtx.ParticipantEligibilities.Add(new BeaconParticipantEligibility
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tid,
                    StudyKey = studyId,
                    ParticipantKey = participantId,
                    IsWithdrawn = true,
                    WithdrawnAtUtc = FixedNow,
                    WithdrawalReason = "RLS seed",
                    IsEligible = true,
                    CreatedAt = FixedNow.UtcDateTime,
                    CreatedBy = "rls-seed",
                    ReasonForChange = "RLS seed",
                    VersionIndex = 1,
                });
                seedCtx.ConsentTemplates.Add(new BeaconConsentTemplate
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tid,
                    StudyKey = studyId,
                    TemplateCode = "ICF-MAIN",
                    ConsentRevision = "v1.0",
                    Locale = "en-US",
                    ProtocolVersion = "P-1.0",
                    DocumentDigestSha256 = SampleDigestV1,
                    MinimumComprehensionScore = 80,
                    RequiresReconsent = false,
                    PublishedAtUtc = FixedNow,
                    ClausesJson = "[]",
                    ComprehensionQuestionsJson = "[]",
                    CreatedAt = FixedNow.UtcDateTime,
                    CreatedBy = "rls-seed",
                    ReasonForChange = "RLS seed",
                    VersionIndex = 1,
                });
            }

            await seedCtx.SaveChangesAsync(ct);
        }

        await using var rlsConn = new NpgsqlConnection(roleConn);
        await rlsConn.OpenAsync(ct);
        await using (var setTenant = new NpgsqlCommand("SELECT set_config('cadence.current_tenant_id', @tid, false);", rlsConn))
        {
            setTenant.Parameters.AddWithValue("tid", tenantA.Value.ToString("D"));
            await setTenant.ExecuteNonQueryAsync(ct);
        }

        foreach (string table in new[] { "beacon_participant_eligibilities", "beacon_consent_templates" })
        {
            await using var countCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM \"beacon\".\"{table}\";", rlsConn);
            long visible = Convert.ToInt64(await countCmd.ExecuteScalarAsync(ct));
            visible.Should().Be(1, $"tenant A should see exactly 1 row in beacon.{table} under forced RLS");
        }
    }

    [Fact]
    public async Task ZeroPriorConsentWithdrawal_SurvivesFreshDbContext_AndBlocksEproAndOfflineReplay_UnderForcedTenantRls()
    {
        db.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminConn = db.AdminDatabaseConnectionString!;
        string roleConn = await PrepareDatabaseAndNoBypassRoleAsync(adminConn, ct);

        using ServiceProvider sp = CreateGxPServiceProvider(out FakeGxPClock clock);
        var replayCache = new ReplayCache(new FakeClock(FixedNow));
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();
        GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

        // 1. Withdraw with zero prior consent rows under NOSUPERUSER NOBYPASSRLS role.
        await using (var ctx1 = new BeaconDbContext(CreateNpgsqlOptions(roleConn, tenantId)))
        {
            BeaconConsentService consent1 = CreateConsentService(ctx1, sp, clock, replayCache);
            ParticipantEligibilityStatus withdrawn = await consent1.WithdrawConsentAsync(
                participant, tenantId, studyId, participantId, "Withdrew before signing", ct);
            withdrawn.IsWithdrawn.Should().BeTrue();
            withdrawn.PriorSignedEvidenceCount.Should().Be(0);
        }

        // 2. Fresh DbContext must see durable withdrawal and deny both ePRO and offline replay.
        await using var ctx2 = new BeaconDbContext(CreateNpgsqlOptions(roleConn, tenantId));
        var epro2 = new BeaconEproIngestionService(ctx2, clock, audit);
        var offline2 = new BeaconOfflineReplayService(ctx2, clock, audit);

        BeaconEproIngestionResult eproResult = await epro2.IngestSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new BeaconEproSubmissionRequest(
                participantId, "DIARY-01", "idem-pg-1", "v1.0", FixedNow, "{\"pain_score\":4}"),
            ct);
        eproResult.Accepted.Should().BeFalse();
        eproResult.StatusCode.Should().Be(403);
        eproResult.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");

        OfflineSubmissionResult offlineResult = await offline2.ProcessOfflineSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new OfflineSubmissionEnvelope("op-pg-1", "v1.0", participantId, FixedNow, SampleDigestV1, "en-US"),
            ct);
        offlineResult.Accepted.Should().BeFalse();
        offlineResult.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");
    }

    [Fact]
    public async Task ConcurrentWithdrawalAndEproIngestion_UnderForcedTenantRls_SerializesWithoutToctouBypass()
    {
        db.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminConn = db.AdminDatabaseConnectionString!;
        string roleConn = await PrepareDatabaseAndNoBypassRoleAsync(adminConn, ct);

        using ServiceProvider sp = CreateGxPServiceProvider(out FakeGxPClock clock);
        var replayCache = new ReplayCache(new FakeClock(FixedNow));
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();
        GxPCallerContext staff = StaffCaller(tenantId);
        GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

        // Seed active consent for participant under forced RLS role.
        await using (var setupCtx = new BeaconDbContext(CreateNpgsqlOptions(roleConn, tenantId)))
        {
            BeaconConsentService consent = CreateConsentService(setupCtx, sp, clock, replayCache);
            await consent.PinTemplateAsync(
                staff, tenantId, studyId,
                new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, FixedNow, DefaultAnswerKey),
                ct);

            ParticipantComprehensionAttemptOutcome attempt = await consent.SubmitComprehensionAttemptAsync(
                participant,
                new ParticipantComprehensionAttemptRequest(tenantId, studyId, participantId, "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, DefaultAnswerKey),
                ct);
            attempt.Passed.Should().BeTrue();

            string livenessToken = BiometricLivenessTokenService.IssueToken(
                subjectPseudonym: participantId.ToString(),
                antiSpoofScore: 0.97m,
                isLive: true,
                mode: BiometricLivenessTokenService.CameraMode,
                secret: TestSecurityContext.BiometricLivenessKeyBytes,
                now: FixedNow,
                tenantId: tenantId.ToString(),
                issuerId: participantId.ToString(),
                studyId: studyId.ToString(),
                siteId: siteId.ToString());

            ParticipantConsentCaptureOutcome captured = await consent.SubmitConsentAsync(
                participant,
                new ParticipantConsentSubmissionRequest(
                    tenantId, studyId, siteId, participantId,
                    "ICF-MAIN", "v1.0", "en-US", attempt.AttestationToken!, livenessToken, "I consent", SampleDigestV1),
                ct);
            captured.Succeeded.Should().BeTrue();
        }

        // Race WithdrawConsentAsync vs IngestSubmissionAsync on independent DbContexts + connections.
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<ParticipantEligibilityStatus> withdrawTask = Task.Run(async () =>
        {
            await using var ctx = new BeaconDbContext(CreateNpgsqlOptions(roleConn, tenantId));
            BeaconConsentService consent = CreateConsentService(ctx, sp, clock, replayCache);
            await startGate.Task;
            return await consent.WithdrawConsentAsync(
                participant, tenantId, studyId, participantId, "Concurrent withdrawal", ct);
        }, ct);

        Task<BeaconEproIngestionResult> eproTask = Task.Run(async () =>
        {
            await using var ctx = new BeaconDbContext(CreateNpgsqlOptions(roleConn, tenantId));
            var epro = new BeaconEproIngestionService(ctx, clock, audit);
            await startGate.Task;
            return await epro.IngestSubmissionAsync(
                participant,
                tenantId,
                studyId,
                new BeaconEproSubmissionRequest(
                    participantId, "DIARY-RACE", "idem-race-1", "v1.0", FixedNow, "{\"pain_score\":5}"),
                ct);
        }, ct);

        startGate.SetResult();
        await Task.WhenAll(withdrawTask, eproTask);

        ParticipantEligibilityStatus withdrawOutcome = await withdrawTask;
        BeaconEproIngestionResult eproOutcome = await eproTask;

        withdrawOutcome.IsWithdrawn.Should().BeTrue();
        if (!eproOutcome.Accepted)
        {
            eproOutcome.StatusCode.Should().Be(403);
            eproOutcome.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");
        }

        // Any subsequent submission after withdrawal MUST be denied with 403 BEACON.CONSENT_WITHDRAWN.
        await using var verifyCtx = new BeaconDbContext(CreateNpgsqlOptions(roleConn, tenantId));
        var eproAfter = new BeaconEproIngestionService(verifyCtx, clock, audit);
        BeaconEproIngestionResult postWithdrawal = await eproAfter.IngestSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new BeaconEproSubmissionRequest(
                participantId, "DIARY-RACE", "idem-post-race", "v1.0", FixedNow, "{\"pain_score\":6}"),
            ct);
        postWithdrawal.Accepted.Should().BeFalse();
        postWithdrawal.StatusCode.Should().Be(403);
        postWithdrawal.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");
    }

    private static async Task<string> PrepareDatabaseAndNoBypassRoleAsync(string adminConn, CancellationToken ct)
    {
        await using (var setupConn = new NpgsqlConnection(adminConn))
        {
            await setupConn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                """
                CREATE SCHEMA IF NOT EXISTS "kernel";
                CREATE OR REPLACE FUNCTION "kernel".current_tenant_id() RETURNS uuid
                    LANGUAGE sql STABLE
                    AS $$ SELECT NULLIF(current_setting('cadence.current_tenant_id', true), '')::uuid $$;
                """,
                setupConn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await using (var migrateCtx = new BeaconDbContext(CreateNpgsqlOptions(adminConn)))
        {
            await migrateCtx.Database.MigrateAsync(ct);
        }

        string roleName = $"beacon_elig_rls_{Guid.NewGuid():N}"[..30];
        string rolePassword = System.Security.Cryptography.RandomNumberGenerator.GetHexString(32, lowercase: true);
        await using (var grantConn = new NpgsqlConnection(adminConn))
        {
            await grantConn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                $"""
                CREATE ROLE "{roleName}" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{rolePassword}';
                GRANT USAGE ON SCHEMA "kernel" TO "{roleName}";
                GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{roleName}";
                GRANT USAGE ON SCHEMA "beacon" TO "{roleName}";
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "beacon" TO "{roleName}";
                """,
                grantConn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        return new NpgsqlConnectionStringBuilder(adminConn)
        {
            Username = roleName,
            Password = rolePassword,
        }.ConnectionString;
    }

    private static DbContextOptions<BeaconDbContext> CreateNpgsqlOptions(string connectionString, ClinicalTenantId? rlsTenantId = null)
    {
        DbContextOptionsBuilder<BeaconDbContext> builder = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
            .AddInterceptors(new GxPAuditInterceptor(() => "beacon-pg-test", new FakeClock(FixedNow)));

        if (rlsTenantId is { } tid)
        {
            builder.UseCadenceStandaloneTenancy(new FixedTenantAccessor(tid), isRelational: true);
            builder.AddInterceptors(new TenantRlsConnectionInterceptor(tid));
        }

        return builder.Options;
    }

    private sealed class FixedTenantAccessor(ClinicalTenantId tenantId) : ICurrentTenantAccessor
    {
        public Guid? GetCurrentTenantId() => tenantId.Value;

        public ValueTask<Guid?> GetCurrentTenantIdAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Guid?>(tenantId.Value);

        public bool IsSystemSuppressed => false;

        public bool HasHttpRequestWithoutTenant => false;

        public bool IsCurrentTenantReadOnly => false;

        public bool IsHttpWriteExemptFromExpiry => true;

        public bool IsHttpProductFamilyExempt => true;

        public IReadOnlyList<string>? CurrentTenantProductFamilies => null;

        public TenantScopingCaps? CurrentTenantScoping => null;
    }

    private sealed class TenantRlsConnectionInterceptor(ClinicalTenantId tenantId) : DbConnectionInterceptor
    {
        public override void ConnectionOpened(System.Data.Common.DbConnection connection, ConnectionEndEventData eventData)
        {
            using System.Data.Common.DbCommand cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT set_config('cadence.current_tenant_id', '{tenantId.Value:D}', false);";
            cmd.ExecuteNonQuery();
        }

        public override async Task ConnectionOpenedAsync(
            System.Data.Common.DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            await using System.Data.Common.DbCommand cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT set_config('cadence.current_tenant_id', '{tenantId.Value:D}', false);";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static ServiceProvider CreateGxPServiceProvider(out FakeGxPClock clock)
    {
        clock = new FakeGxPClock(FixedNow);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        return services.BuildServiceProvider();
    }

    private static BeaconConsentService CreateConsentService(
        BeaconDbContext db,
        IServiceProvider sp,
        IGxPClock clock,
        ISigTokenUseStore replayCache) =>
        new(
            db,
            clock,
            sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(),
            sp.GetRequiredService<IGxPESignatureService>(),
            new SigTokenUseStoreGxPAdapter(replayCache),
            new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
            TestComprehensionOptions);

    private static GxPCallerContext StaffCaller(ClinicalTenantId tenantId) =>
        new(
            "crc-pg-test",
            tenantId,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "CRC PG Test");

    private static GxPCallerContext ParticipantCaller(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalParticipantId participantId) =>
        new(
            participantId.ToString(),
            tenantId,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantId.ToString(),
            DisplayName: "PG Test Participant");
}
