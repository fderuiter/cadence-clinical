using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Epro;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// One tenant's Beacon services on PostgreSQL under the <c>NOSUPERUSER NOBYPASSRLS</c> role, with the durable
/// <see cref="PostgresGxPMerkleAuditService{TContext}"/> and the durable Core stores. Every call runs on its own context, as separate requests do.
/// </summary>
internal sealed class BeaconConsentPostgresHarness : IDisposable
{
    internal const string FormCode = "ICF-MAIN";
    internal const string Digest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // # pragma: allowlist secret
    private static readonly DateTimeOffset Start = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyDictionary<string, string> AnswerKey =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["q1"] = "yes" };

    private readonly ServiceProvider _services;
    private readonly AesGcmDemographicsEncryptionService _encryption = new(new HkdfDemographicsKeyProvider(
        Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) })));

    internal BeaconConsentPostgresHarness(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(Clock);
        services.AddCadenceCoreGxP();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:cadence"] = connectionString })
            .Build();
        services.AddSingleton(configuration);
        services.AddCoreGxPDurableSignatureTokens(configuration);
        services.AddCoreGxPDurableAudit(configuration);
        services.AddCoreGxPDurableAuthority(configuration);
        services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, UnlockedClinicalWriteLock>());
        services.AddDbContext<BeaconDbContext>(options =>
        {
            options.UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName);
                npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromMilliseconds(50), errorCodesToAdd: null);
            });
            options.AddInterceptors(
                new GxPAuditInterceptor(() => "beacon-consent-pg-test", new FakeClock(Start)),
                new BeaconIntegrationHostSupport.TenantRlsConnectionInterceptor(Tenant));
            options.UseCadenceStandaloneTenancy(new BeaconIntegrationHostSupport.FixedTenantAccessor(Tenant), isRelational: true);
        });
        services.AddSingleton<IGxPMerkleAuditService<BeaconDbContext>, PostgresGxPMerkleAuditService<BeaconDbContext>>();
        _services = services.BuildServiceProvider();
    }

    internal FakeGxPClock Clock { get; } = new(Start);

    internal ClinicalTenantId Tenant { get; } = ClinicalTenantId.New();

    internal ClinicalStudyId Study { get; } = ClinicalStudyId.New();

    internal ClinicalSiteId Site { get; } = ClinicalSiteId.New();

    internal IServiceProvider Services => _services;

    internal IGxPMerkleAuditService<BeaconDbContext> Audit => _services.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

    internal GxPCallerContext Staff => new(
        "crc-consent-test", Tenant, Set("crc"), Set("*"), Set("*"), IsParticipant: false, ParticipantSubject: null, DisplayName: "CRC");

    public void Dispose() => _services.Dispose();

    internal async Task<T> UseDbAsync<T>(Func<BeaconDbContext, Task<T>> work)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        using IDisposable tenant = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(Tenant.Value);
        return await work(scope.ServiceProvider.GetRequiredService<BeaconDbContext>());
    }

    internal Task<T> ConsentAsync<T>(Func<BeaconConsentService, Task<T>> work) =>
        UseDbAsync(db => work(new BeaconConsentService(
            db,
            Clock,
            Audit,
            _services.GetRequiredService<IGxPESignatureService>(),
            new SigTokenUseStoreGxPAdapter(_services.GetRequiredService<ISigTokenUseStore>()),
            new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
            Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 }),
            AlwaysWritableClinicalLock.Instance)));

    internal Task<T> SubjectsAsync<T>(Func<BeaconSubjectService, Task<T>> work) =>
        UseDbAsync(db => work(new BeaconSubjectService(
            db, Clock, Audit, _encryption, AlwaysWritableClinicalLock.Instance, _services.GetRequiredService<IGxPEnrollmentService>())));

    /// <summary>Creates a subject whose kernel enrollment identifier differs from its own identifier.</summary>
    internal async Task<SubjectResponse> CreateSubjectAsync(string code, CancellationToken ct)
    {
        Result<SubjectResponse> created = await SubjectsAsync(s => s.CreateAsync(
            Staff, new SubjectCreateRequest(code, Study.ToString(), Site.ToString()), "Screening", ct));
        created.IsSuccess.Should().BeTrue(created.Error?.ToString());
        created.Value!.KernelEnrollmentId.Should().NotBeNull().And.NotBe(created.Value.Id);
        return created.Value;
    }

    /// <summary>Pins a form revision one minute after the previous one, so publication order is unambiguous.</summary>
    internal async Task PinAsync(
        string revision, bool requiresReconsent, CancellationToken ct, string form = FormCode, string? protocolVersion = null, ClinicalStudyId? study = null)
    {
        Clock.Advance(TimeSpan.FromMinutes(1));
        await ConsentAsync(c => c.PinTemplateAsync(
            Staff,
            Tenant,
            study ?? Study,
            new ConsentTemplateSummary(
                form, revision, "en-US", protocolVersion ?? $"protocol-{revision}", Digest, 80, requiresReconsent, Clock.UtcNow, AnswerKey),
            ct));
        Clock.Advance(TimeSpan.FromMinutes(1));
    }

    /// <summary>Passes both checks and returns the submission, which reuses the same two attestations each time it is called.</summary>
    internal async Task<Func<Task<ParticipantConsentCaptureOutcome>>> PrepareSignatureAsync(
        ClinicalParticipantId participant, string revision, CancellationToken ct, string form = FormCode, ClinicalStudyId? study = null)
    {
        ConsentAttestations attestations = await PassChecksAsync(participant, revision, ct, form, study);
        return () => SubmitConsentAsync(participant, revision, attestations, ct, form, study);
    }

    /// <summary>Passes the comprehension and liveness checks for one consent form.</summary>
    internal async Task<ConsentAttestations> PassChecksAsync(
        ClinicalParticipantId participant, string revision, CancellationToken ct, string form = FormCode, ClinicalStudyId? study = null)
    {
        ClinicalStudyId studyKey = study ?? Study;
        ParticipantComprehensionAttemptOutcome attempt = await ConsentAsync(c => c.SubmitComprehensionAttemptAsync(
            Participant(participant, studyKey),
            new ParticipantComprehensionAttemptRequest(Tenant, studyKey, participant, form, revision, "en-US", Digest, AnswerKey),
            ct));
        attempt.Passed.Should().BeTrue(attempt.ToString());
        string liveness = BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: participant.ToString(),
            antiSpoofScore: 0.97m,
            isLive: true,
            mode: BiometricLivenessTokenService.CameraMode,
            secret: TestSecurityContext.BiometricLivenessKeyBytes,
            now: Clock.UtcNow,
            tenantId: Tenant.ToString(),
            issuerId: participant.ToString(),
            studyId: studyKey.ToString(),
            siteId: Site.ToString());
        return new ConsentAttestations(attempt.AttestationToken!, liveness);
    }

    internal Task<ParticipantConsentCaptureOutcome> SubmitConsentAsync(
        ClinicalParticipantId participant,
        string revision,
        ConsentAttestations attestations,
        CancellationToken ct,
        string form = FormCode,
        ClinicalStudyId? study = null)
    {
        ClinicalStudyId studyKey = study ?? Study;
        return ConsentAsync(c => c.SubmitConsentAsync(
            Participant(participant, studyKey),
            new ParticipantConsentSubmissionRequest(
                Tenant,
                studyKey,
                Site,
                participant,
                form,
                revision,
                "en-US",
                attestations.Comprehension,
                attestations.Liveness,
                "I consent",
                Digest),
            ct));
    }

    internal async Task SignAsync(
        ClinicalParticipantId participant, string revision, CancellationToken ct, string form = FormCode, ClinicalStudyId? study = null)
    {
        Clock.Advance(TimeSpan.FromMinutes(1));
        ParticipantConsentCaptureOutcome outcome = await (await PrepareSignatureAsync(participant, revision, ct, form, study))();
        outcome.Succeeded.Should().BeTrue(outcome.ToString());
    }

    internal Task<BeaconEproIngestionResult> SubmitEproAsync(
        ClinicalParticipantId participant, string revision, string idempotencyKey, CancellationToken ct, ClinicalStudyId? study = null) =>
        UseDbAsync(db => new BeaconEproIngestionService(db, Clock, Audit, AlwaysWritableClinicalLock.Instance).IngestSubmissionAsync(
            Participant(participant, study ?? Study),
            Tenant,
            study ?? Study,
            new BeaconEproSubmissionRequest(participant, "DIARY-01", idempotencyKey, revision, Start, "{\"pain_score\":3}"),
            ct));

    internal Task<OfflineSubmissionResult> ReplayOfflineAsync(
        ClinicalParticipantId participant, string revision, string idempotencyKey, CancellationToken ct, ClinicalStudyId? study = null) =>
        UseDbAsync(db => new BeaconOfflineReplayService(db, Clock, Audit, AlwaysWritableClinicalLock.Instance).ProcessOfflineSubmissionAsync(
            Participant(participant, study ?? Study),
            Tenant,
            study ?? Study,
            new OfflineSubmissionEnvelope(idempotencyKey, revision, participant, Start, Digest, "en-US"),
            ct));

    internal GxPCallerContext Participant(ClinicalParticipantId participant, ClinicalStudyId study) => new(
        participant.ToString(),
        Tenant,
        Set("participant"),
        Set(),
        Set(study.ToString()),
        IsParticipant: true,
        ParticipantSubject: participant.ToString(),
        DisplayName: "Test Participant");

    private static HashSet<string> Set(params string[] values) => new(values, StringComparer.OrdinalIgnoreCase);

    private sealed class UnlockedClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}

/// <summary>The two single-use attestations a participant earns before signing a consent form.</summary>
internal sealed record ConsentAttestations(string Comprehension, string Liveness);
