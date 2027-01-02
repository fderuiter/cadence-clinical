using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Application;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.References;
using Cadence.Kernel.Security;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Endpoints;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Real-PostgreSQL, real-Kernel lock proof for <c>CAD-3281</c> across Beacon ePRO ingestion,
/// offline replay, and eConsent capture wired directly to live <see cref="ILockRecords"/>
/// (<c>KernelLockRecords</c>) with zero mock/stub locks.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconKernelLockPostgresTests(BeaconPostgresFixture database)
    : IClassFixture<BeaconPostgresFixture>
{
    private const string TemplateCode = "ICF-KLOCK";
    private const string ConsentRevision = "v1.0";
    private const string Locale = "en-US";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Locks one enrollment, and separately one study site, in the real Clinical Kernel and proves that
    /// ePRO submission, offline replay, and consent capture each return HTTP <c>423 Locked</c> with zero
    /// rows written for the locked subject/site while a subject at another unlocked site still succeeds.
    /// </summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task BeaconWrites_EnforceRealKernelEnrollmentAndSiteLocks_WithZeroRowsWritten_WhileOtherSiteSucceeds()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        await MigrateSchemasAsync(connection, Ct);

        await using SingleProductTestHost host = await SingleProductTestHost.StartAsync<BeaconModule>(
            builder =>
            {
                builder.UseConnectionString(connection);
                builder.Clock = SystemClock.Instance;
                builder.GxPClock = new FakeGxPClock(SystemClock.Instance.UtcNow);
                builder.UseSetting("DemographicsEncryption:KeyBase64", TestSecurityContext.DemographicsKeyBase64);
                builder.UseSetting(BiometricLivenessOptions.ConfigurationKey, TestSecurityContext.BiometricLivenessKeyBase64);
                builder.UseSetting("BEACON_COMPREHENSION_TOKEN_KEY", TestSecurityContext.BeaconComprehensionKeyBase64);
                builder.UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey);
                builder.UseSetting("Security:GatewaySecret", TestSecurityContext.GatewaySecret);
                builder.UseSetting("Security:AuditLogSecretKey", TestSecurityContext.AuditLogSecretKey);

                builder.ConfigureServices((services, configuration) =>
                {
                    services.AddHttpContextAccessor();
                    services.AddCoreGxPDurableSignatureTokens(configuration);
                    services.AddCoreGxPDurableAudit(configuration);
                    services.AddCoreGxPDurableAuthority(configuration);
                    services
                        .AddKernelPersistence(connection)
                        .AddKernelScopeGraph()
                        .AddKernelAuthorization()
                        .AddKernelAuthorityEvaluator()
                        .AddKernelSimulationInputs()
                        .AddKernelSimulation()
                        .AddKernelCommandPipeline()
                        .AddKernelInProcessEvents();
                    services.TryAddScoped<ServiceActorScope>();
                    services.RemoveAll<ICurrentActor>();
                    services.AddScoped<ICurrentActor, HttpOrServiceActorResolver>();
                    services.RemoveAll<IAuthorizer>();
                    services.RemoveAll<IAuthorizationProbe>();
                    services.RemoveAll<INodeVisibility>();
                    services.AddSingleton<IAuthorizer>(new AllowAllAuthorizer());
                    services.AddScoped<IAuthorizationProbe>(sp => new AllowAllAuthorizationProbe(sp.GetRequiredService<ICurrentActor>()));
                    services.AddSingleton<INodeVisibility>(new AllowAllNodeVisibility());
                    services.Replace(ServiceDescriptor.Scoped<IGxPClinicalWriteLock, LiveKernelLockAdapter>());
                });
            },
            Ct);

        TenantId tenantId = TenantId.New();
        OrganizationId sponsorId = OrganizationId.New();
        StudyId studyId = StudyId.New();
        string suffix = Guid.NewGuid().ToString("N")[..8];
        const string actorSubject = "beacon-lock-admin";
        DateTimeOffset now = SystemClock.Instance.UtcNow;

        StudySiteId siteAId;
        StudySiteId siteBId;
        EnrollmentId enrollmentA1;
        EnrollmentId enrollmentA2;
        EnrollmentId enrollmentB1;

        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(actorSubject);
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();

            (await sender.SendAsync(new ProvisionTenant(tenantId, tenantId.Value.ToString("D"), $"Beacon Lock Tenant {suffix}", $"blt-{suffix}", "Beacon lock test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterOrganization(tenantId, sponsorId, $"BORG-{suffix}", $"Beacon Sponsor {suffix}", OrganizationKind.Sponsor, $"borg-{suffix}", "Beacon lock test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterStudy(tenantId, studyId, sponsorId, $"BSTUDY-{suffix}", "Beacon Lock Study", "Phase 3", $"bstudy-{suffix}", "Beacon lock test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();

            SiteId rawSiteAId = SiteId.New();
            SiteId rawSiteBId = SiteId.New();
            siteAId = StudySiteId.New();
            siteBId = StudySiteId.New();
            (await sender.SendAsync(new RegisterSite(tenantId, rawSiteAId, sponsorId, $"SITE-A-{suffix}", "Site A Hospital", "US", Guid.NewGuid().ToString("N"), "Seed site A"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new LinkSiteToStudy(tenantId, siteAId, studyId, rawSiteAId, Guid.NewGuid().ToString("N"), "Link site A"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterSite(tenantId, rawSiteBId, sponsorId, $"SITE-B-{suffix}", "Site B Hospital", "US", Guid.NewGuid().ToString("N"), "Seed site B"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new LinkSiteToStudy(tenantId, siteBId, studyId, rawSiteBId, Guid.NewGuid().ToString("N"), "Link site B"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();

            enrollmentA1 = await ScreenKernelParticipantAsync(sender, tenantId, siteAId, $"SUBJ-A1-{suffix}", now, Ct);
            enrollmentA2 = await ScreenKernelParticipantAsync(sender, tenantId, siteAId, $"SUBJ-A2-{suffix}", now, Ct);
            enrollmentB1 = await ScreenKernelParticipantAsync(sender, tenantId, siteBId, $"SUBJ-B1-{suffix}", now, Ct);
        }

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        var clinicalSiteA = new ClinicalSiteId(siteAId.Value);
        var clinicalSiteB = new ClinicalSiteId(siteBId.Value);

        // Beacon subjects use their own BeaconSubjectId (different from KernelEnrollmentId!) to prove GUID-to-enrollment resolution.
        var subjectA1Id = BeaconSubjectId.New();
        var subjectA2Id = BeaconSubjectId.New();
        var subjectB1Id = BeaconSubjectId.New();
        ClinicalParticipantId participantA1 = subjectA1Id.AsParticipantId();
        ClinicalParticipantId participantA2 = subjectA2Id.AsParticipantId();
        ClinicalParticipantId participantB1 = subjectB1Id.AsParticipantId();

        await SeedBeaconSubjectsAndTemplateAsync(
            host.Services,
            clinicalTenant,
            clinicalStudy,
            clinicalSiteA,
            clinicalSiteB,
            (subjectA1Id, $"SUBJ-A1-{suffix}", clinicalSiteA, enrollmentA1.Value),
            (subjectA2Id, $"SUBJ-A2-{suffix}", clinicalSiteA, enrollmentA2.Value),
            (subjectB1Id, $"SUBJ-B1-{suffix}", clinicalSiteB, enrollmentB1.Value),
            now,
            Ct);

        // Prepare valid comprehension + liveness tokens for all 3 participants while everything is unlocked.
        (string compA1, string liveA1) = await ObtainConsentAttestationsAsync(host, clinicalTenant, clinicalStudy, clinicalSiteA, participantA1, now, Ct);
        (string compA2, string liveA2) = await ObtainConsentAttestationsAsync(host, clinicalTenant, clinicalStudy, clinicalSiteA, participantA2, now, Ct);
        (string compB1, string liveB1) = await ObtainConsentAttestationsAsync(host, clinicalTenant, clinicalStudy, clinicalSiteB, participantB1, now, Ct);

        // Phase 1: Lock ONLY enrollmentA1 in real Kernel.
        await ApplyKernelLockAsync(host.Services, tenantId, studyId, NodeRef.For(enrollmentA1), actorSubject, now, Ct);

        long consentRowsBeforeA1 = await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_consent_records", Ct);
        long eproRowsBeforeA1 = await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_epro_submissions", Ct);
        long offlineRowsBeforeA1 = await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_offline_submission_receipts", Ct);
        long auditRowsBeforeA1 = await CountBeaconRowsAsync(connection, tenantId.Value, "audit_log_entries", Ct);

        using HttpClient edgeClient = host.CreateClient();

        // 1a. Consent capture for enrollment-locked subjectA1 -> 423 Locked, zero rows written.
        using (HttpResponseMessage res = await PostConsentAsync(edgeClient, clinicalTenant, clinicalStudy, clinicalSiteA, participantA1, compA1, liveA1, now, Ct))
        {
            string body = await res.Content.ReadAsStringAsync(Ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // 1b. ePRO submission for enrollment-locked subjectA1 -> 423 Locked, zero rows written.
        using (HttpResponseMessage res = await PostEproAsync(edgeClient, clinicalTenant, clinicalStudy, participantA1, "idem-epro-a1-locked", now, Ct))
        {
            string body = await res.Content.ReadAsStringAsync(Ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // 1c. Offline replay for enrollment-locked subjectA1 -> 423 Locked, zero rows written.
        using (HttpResponseMessage res = await PostOfflineAsync(edgeClient, clinicalTenant, clinicalStudy, participantA1, "idem-off-a1-locked", now, Ct))
        {
            string body = await res.Content.ReadAsStringAsync(Ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        (await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_consent_records", Ct)).Should().Be(consentRowsBeforeA1);
        (await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_epro_submissions", Ct)).Should().Be(eproRowsBeforeA1);
        (await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_offline_submission_receipts", Ct)).Should().Be(offlineRowsBeforeA1);
        (await CountBeaconRowsAsync(connection, tenantId.Value, "audit_log_entries", Ct)).Should().Be(auditRowsBeforeA1);

        // 1d. SubjectB1 at unlocked SiteB STILL SUCCEEDS for consent, ePRO, and offline replay!
        using (HttpResponseMessage res = await PostConsentAsync(edgeClient, clinicalTenant, clinicalStudy, clinicalSiteB, participantB1, compB1, liveB1, now, Ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync(Ct));
        }

        using (HttpResponseMessage res = await PostEproAsync(edgeClient, clinicalTenant, clinicalStudy, participantB1, "idem-epro-b1-ok-1", now, Ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync(Ct));
        }

        using (HttpResponseMessage res = await PostOfflineAsync(edgeClient, clinicalTenant, clinicalStudy, participantB1, "idem-off-b1-ok-1", now, Ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync(Ct));
        }

        // Phase 2: Lock SiteA (StudySiteId) in real Kernel -> subjectA2 (at SiteA, not individually enrollment-locked) is blocked!
        await ApplyKernelLockAsync(host.Services, tenantId, studyId, NodeRef.For(siteAId), actorSubject, now, Ct);

        long consentRowsBeforeA2 = await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_consent_records", Ct);
        long eproRowsBeforeA2 = await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_epro_submissions", Ct);
        long offlineRowsBeforeA2 = await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_offline_submission_receipts", Ct);
        long auditRowsBeforeA2 = await CountBeaconRowsAsync(connection, tenantId.Value, "audit_log_entries", Ct);

        // 2a. Consent capture for site-locked subjectA2 -> 423 Locked, zero rows written.
        using (HttpResponseMessage res = await PostConsentAsync(edgeClient, clinicalTenant, clinicalStudy, clinicalSiteA, participantA2, compA2, liveA2, now, Ct))
        {
            string body = await res.Content.ReadAsStringAsync(Ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // 2b. ePRO submission for site-locked subjectA2 -> 423 Locked, zero rows written.
        using (HttpResponseMessage res = await PostEproAsync(edgeClient, clinicalTenant, clinicalStudy, participantA2, "idem-epro-a2-sitelocked", now, Ct))
        {
            string body = await res.Content.ReadAsStringAsync(Ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // 2c. Offline replay for site-locked subjectA2 -> 423 Locked, zero rows written.
        using (HttpResponseMessage res = await PostOfflineAsync(edgeClient, clinicalTenant, clinicalStudy, participantA2, "idem-off-a2-sitelocked", now, Ct))
        {
            string body = await res.Content.ReadAsStringAsync(Ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        (await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_consent_records", Ct)).Should().Be(consentRowsBeforeA2);
        (await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_epro_submissions", Ct)).Should().Be(eproRowsBeforeA2);
        (await CountBeaconRowsAsync(connection, tenantId.Value, "beacon_offline_submission_receipts", Ct)).Should().Be(offlineRowsBeforeA2);
        (await CountBeaconRowsAsync(connection, tenantId.Value, "audit_log_entries", Ct)).Should().Be(auditRowsBeforeA2);

        // 2d. SubjectB1 at unlocked SiteB STILL SUCCEEDS after SiteA is locked!
        using (HttpResponseMessage res = await PostEproAsync(edgeClient, clinicalTenant, clinicalStudy, participantB1, "idem-epro-b1-ok-2", now.AddSeconds(5), Ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync(Ct));
        }

        using (HttpResponseMessage res = await PostOfflineAsync(edgeClient, clinicalTenant, clinicalStudy, participantB1, "idem-off-b1-ok-2", now.AddSeconds(5), Ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync(Ct));
        }
    }

    private static async Task<EnrollmentId> ScreenKernelParticipantAsync(
        IKernelCommandSender sender,
        TenantId tenantId,
        StudySiteId studySiteId,
        string subjectCodeRaw,
        DateTimeOffset now,
        CancellationToken ct)
    {
        CommandResult<ParticipantId> participant = await sender.SendAsync(
            new RegisterParticipant(tenantId, ParticipantId.New(), Guid.NewGuid().ToString("N"), "Register participant"),
            cancellationToken: ct);
        participant.IsSuccess.Should().BeTrue(participant.Error?.Message);
        SubjectCode code = SubjectCode.From(subjectCodeRaw);
        CommandResult<EnrollmentState> enrollment = await sender.SendAsync(
            new ScreenParticipant(tenantId, EnrollmentId.New(), participant.Value!, studySiteId, code, now.AddDays(-1), Guid.NewGuid().ToString("N"), "Screen participant"),
            cancellationToken: ct);
        enrollment.IsSuccess.Should().BeTrue(enrollment.Error?.Message);
        return enrollment.Value!.EnrollmentId;
    }

    private static async Task ApplyKernelLockAsync(
        IServiceProvider services,
        TenantId tenantId,
        StudyId studyId,
        NodeRef scope,
        string actorSubject,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using IServiceScope lockScope = services.CreateScope();
        lockScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(actorSubject);
        IKernelCommandSender sender = lockScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
        AssertionId lockId = AssertionId.New();
        CommandResult<AttestationId> attest = await sender.SendAsync(
            new Attest(tenantId, AttestationId.New(), AttestationMeaning.Approved, LockStatement.Target(lockId, LockStatement.Apply(lockId, LockKind.Frozen, scope)), now.AddMinutes(-1), "pwd+otp", Guid.NewGuid().ToString("N"), "Approve scope freeze"),
            cancellationToken: ct);
        attest.IsSuccess.Should().BeTrue(attest.Error?.Message);
        CommandResult<LockState> locked = await sender.SendAsync(
            new ApplyLock(tenantId, lockId, studyId, scope, LockKind.Frozen, attest.Value!, Guid.NewGuid().ToString("N"), "Apply scope freeze"),
            cancellationToken: ct);
        locked.IsSuccess.Should().BeTrue(locked.Error?.Message);
    }

    private static async Task SeedBeaconSubjectsAndTemplateAsync(
        IServiceProvider services,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteA,
        ClinicalSiteId siteB,
        (BeaconSubjectId Id, string Code, ClinicalSiteId Site, Guid KernelEnrollmentId) sA1,
        (BeaconSubjectId Id, string Code, ClinicalSiteId Site, Guid KernelEnrollmentId) sA2,
        (BeaconSubjectId Id, string Code, ClinicalSiteId Site, Guid KernelEnrollmentId) sB1,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using IServiceScope scope = services.CreateScope();
        using IDisposable tenantScope = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenantKey.Value);
        using IDisposable actorScope = scope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:beacon-lock-test", "Seed Beacon subjects for lock test");
        BeaconDbContext db = scope.ServiceProvider.GetRequiredService<BeaconDbContext>();

        int idx = 1;
        foreach ((BeaconSubjectId Id, string Code, ClinicalSiteId Site, Guid KernelEnrollmentId) item in new[] { sA1, sA2, sB1 })
        {
            ClinicalSubject subject = ClinicalSubject.Create(
                tenantKey,
                new BeaconSubjectCode(item.Code),
                new BeaconStudyCode(studyKey.ToString()),
                new BeaconSiteCode(item.Site.ToString()),
                idx++,
                encryptedDemographics: null,
                stratFactors: null,
                kernelEnrollmentId: item.KernelEnrollmentId,
                id: item.Id);
            db.ClinicalSubjects.Add(subject);
        }

        await db.SaveChangesAsync(ct);

        IBeaconConsentService consentService = scope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
        var staffCaller = new GxPCallerContext(
            "beacon-lock-crc",
            tenantKey,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteA.ToString(), siteB.ToString()], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyKey.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "Beacon Lock CRC");
        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(TemplateCode, ConsentRevision, Locale, "P-1.0", BeaconIntegrationHostSupport.SampleDigest, 80, false, now, BeaconIntegrationHostSupport.DefaultAnswerKey),
            ct);
    }

    private static async Task<(string ComprehensionToken, string LivenessToken)> ObtainConsentAttestationsAsync(
        SingleProductTestHost host,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using HttpClient client = host.CreateClient();
        using HttpRequestMessage req = CreateSignedInternalRequest(
            HttpMethod.Post,
            $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/consent/comprehension-attempts",
            tenantKey,
            participantKey,
            studyKey.ToString(),
            new ParticipantComprehensionAttemptRequest(
                tenantKey,
                studyKey,
                participantKey,
                TemplateCode,
                ConsentRevision,
                Locale,
                BeaconIntegrationHostSupport.SampleDigest,
                BeaconIntegrationHostSupport.DefaultAnswerKey),
            verifiedSigTokenId: null);
        HttpResponseMessage resp = await client.SendAsync(req, ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync(ct));
        ParticipantComprehensionAttemptOutcome? outcome = await resp.Content
            .ReadFromJsonAsync<ParticipantComprehensionAttemptOutcome>(SingleProductTestHost.PlatformJsonOptions, ct);
        outcome.Should().NotBeNull();
        outcome!.Passed.Should().BeTrue();

        string livenessToken = BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: participantKey.ToString(),
            antiSpoofScore: 0.98m,
            isLive: true,
            mode: BiometricLivenessTokenService.CameraMode,
            secret: TestSecurityContext.BiometricLivenessKeyBytes,
            now: now,
            tenantId: tenantKey.ToString(),
            issuerId: participantKey.ToString(),
            studyId: studyKey.ToString(),
            siteId: siteKey.ToString());
        return (outcome.AttestationToken!, livenessToken);
    }

    private static HttpRequestMessage CreateSignedInternalRequest(
        HttpMethod method,
        string pathAndQuery,
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string studiesHeader,
        object body,
        string? verifiedSigTokenId)
    {
        var req = new HttpRequestMessage(method, pathAndQuery);
        byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body, SingleProductTestHost.PlatformJsonOptions);
        string bodySha256Hex = BeaconInternalEdgeProtocol.ComputeBodySha256Hex(bodyBytes);
        var content = new ByteArrayContent(bodyBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Content = content;

        long nowUnix = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string nonce = BeaconInternalEdgeProtocol.GenerateNonce();
        string encodedDisplayName = BeaconInternalEdgeProtocol.EncodeDisplayName($"Participant {participantKey.Value:N}");
        string signature = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey),
            method.Method,
            pathAndQuery,
            nowUnix,
            nonce,
            tenantKey.ToString(),
            participantKey.ToString(),
            studiesHeader,
            encodedDisplayName,
            verifiedSigTokenId: verifiedSigTokenId,
            bodySha256Hex: bodySha256Hex);

        req.Headers.Add(BeaconInternalEdgeProtocol.TenantIdHeader, tenantKey.ToString());
        req.Headers.Add(BeaconInternalEdgeProtocol.SubjectHeader, participantKey.ToString());
        req.Headers.Add(BeaconInternalEdgeProtocol.StudiesHeader, studiesHeader);
        req.Headers.Add(BeaconInternalEdgeProtocol.DisplayNameHeader, encodedDisplayName);
        req.Headers.Add(BeaconInternalEdgeProtocol.TimestampHeader, nowUnix.ToString(CultureInfo.InvariantCulture));
        req.Headers.Add(BeaconInternalEdgeProtocol.NonceHeader, nonce);
        if (!string.IsNullOrWhiteSpace(verifiedSigTokenId))
        {
            req.Headers.Add(BeaconInternalEdgeProtocol.VerifiedSigTokenIdHeader, verifiedSigTokenId);
        }

        req.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, signature);
        return req;
    }

    private static Task<HttpResponseMessage> PostConsentAsync(
        HttpClient client,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        string comprehensionToken,
        string livenessToken,
        DateTimeOffset now,
        CancellationToken ct)
    {
        _ = now;
        string path = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/consent";
        HttpRequestMessage request = CreateSignedInternalRequest(
            HttpMethod.Post,
            path,
            tenantKey,
            participantKey,
            studyKey.ToString(),
            new ParticipantConsentSubmissionRequest(
                tenantKey,
                studyKey,
                siteKey,
                participantKey,
                TemplateCode,
                ConsentRevision,
                Locale,
                comprehensionToken,
                livenessToken,
                "I voluntarily consent to participate",
                BeaconIntegrationHostSupport.SampleDigest),
            verifiedSigTokenId: Guid.NewGuid().ToString("N"));
        return client.SendAsync(request, ct);
    }

    private static Task<HttpResponseMessage> PostEproAsync(
        HttpClient client,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string idempotencyKey,
        DateTimeOffset now,
        CancellationToken ct)
    {
        string path = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/epro/submissions";
        HttpRequestMessage request = CreateSignedInternalRequest(
            HttpMethod.Post,
            path,
            tenantKey,
            participantKey,
            studyKey.ToString(),
            new BeaconEproSubmissionRequest(
                participantKey,
                "DIARY-PAIN-01",
                idempotencyKey,
                ConsentRevision,
                now,
                "{\"pain_score\":3}"),
            verifiedSigTokenId: Guid.NewGuid().ToString("N"));
        return client.SendAsync(request, ct);
    }

    private static Task<HttpResponseMessage> PostOfflineAsync(
        HttpClient client,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string idempotencyKey,
        DateTimeOffset now,
        CancellationToken ct)
    {
        string path = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/offline-submissions";
        HttpRequestMessage request = CreateSignedInternalRequest(
            HttpMethod.Post,
            path,
            tenantKey,
            participantKey,
            studyKey.ToString(),
            new OfflineSubmissionEnvelope(
                idempotencyKey,
                ConsentRevision,
                participantKey,
                now,
                BeaconIntegrationHostSupport.SampleDigest,
                Locale),
            verifiedSigTokenId: null);
        return client.SendAsync(request, ct);
    }

    private static async Task<long> CountBeaconRowsAsync(string connectionString, Guid tenantId, string tableName, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM beacon.{tableName} WHERE tenant_id = @tenant;", conn);
        cmd.Parameters.AddWithValue("tenant", tenantId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private static async Task MigrateSchemasAsync(string connectionString, CancellationToken ct)
    {
        await using (var bootstrap = new NpgsqlConnection(connectionString))
        {
            await bootstrap.OpenAsync(ct);
            await using var dropStub = new NpgsqlCommand(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1
                        FROM information_schema.tables
                        WHERE table_schema = 'kernel' AND table_name = '__EFMigrationsHistory'
                    ) THEN
                        DROP SCHEMA IF EXISTS kernel CASCADE;
                    END IF;
                END
                $$;
                """,
                bootstrap);
            await dropStub.ExecuteNonQueryAsync(ct);
        }

        await KernelDatabase.MigrateAsync(connectionString, ct);

        await using (var conn = new NpgsqlConnection(connectionString))
        {
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS beacon;", conn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        DbContextOptions<BeaconDbContext> beaconOptions = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
            .Options;
        await using var beaconDb = new BeaconDbContext(beaconOptions);
        await beaconDb.Database.MigrateAsync(ct);
    }

    private sealed class LiveKernelLockAdapter(ILockRecords locks, ICurrentTenantAccessor tenantAccessor) : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            IsWritableAsync(studyCode, siteCode, subjectCode, enrollmentId: null, cancellationToken);

        public async Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, Guid? enrollmentId, CancellationToken cancellationToken)
        {
            Guid? tenantGuid = await tenantAccessor.GetCurrentTenantIdAsync(cancellationToken);
            if (tenantGuid is not { } tenantId || tenantId == Guid.Empty)
            {
                return false;
            }

            ScopeWriteLockCheck check = await locks.CheckScopeWriteLockAsync(
                new TenantId(tenantId),
                studyCode.Trim(),
                string.IsNullOrWhiteSpace(siteCode) ? null : siteCode.Trim(),
                string.IsNullOrWhiteSpace(subjectCode) ? null : subjectCode.Trim(),
                enrollmentId: enrollmentId is { } eid && eid != Guid.Empty ? eid : null,
                cancellationToken);
            return check.StudyExists && !check.Locked;
        }
    }

    private sealed class HttpOrServiceActorResolver(IHttpContextAccessor accessor, ServiceActorScope serviceScope) : ICurrentActor
    {
        public Actor? Actor
        {
            get
            {
                if (serviceScope.Actor is { } scoped)
                {
                    return scoped;
                }

                string? userId = accessor.HttpContext?.User.FindFirst("sub")?.Value
                    ?? accessor.HttpContext?.User.Identity?.Name;
                return string.IsNullOrWhiteSpace(userId) ? null : Cadence.Kernel.Commands.Actor.Person(userId);
            }
        }
    }

    private sealed class AllowAllAuthorizer : IAuthorizer
    {
        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit());
    }

    private sealed class AllowAllNodeVisibility : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class AllowAllAuthorizationProbe(ICurrentActor currentActor) : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(
            TenantId tenant,
            Capability capability,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(currentActor.Actor is null
                ? new AuthorizationDecision(false, "Unauthenticated")
                : new AuthorizationDecision(true));

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(
            TenantId tenant,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }
}
