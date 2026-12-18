using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Activity;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

public sealed partial class ExecutionFormQueryHostPostgresTests
{
    private static async Task ExpectDeniedAsync(HttpClient client, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var denied = await client.SendAsync(Request(method, path, "Attempted step", body), ct);
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        (await ProblemCodeAsync(denied, ct)).Should().Be(KernelErrors.AuthorizationDenied.Code, path);
    }

    /// <summary>
    /// A tenant whose study has the vital signs form in force, one screened participant with a form whose systolic value is
    /// entered at revision 1, the coordinator granted to enter values and answer queries at the participant's study site,
    /// and the monitor granted to raise and manage them there.
    /// </summary>
    private async Task<(string Code, TenantId Tenant, EnrollmentId Enrollment, Guid Form, Guid Observation)> SeedAsync(CancellationToken ct)
    {
        var code = $"T-QRY-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, code, "Execution query host tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        var version = await _scenario.EffectiveVersionAsync(tenant, study, ct);
        var studySite = await _scenario.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.ScreenAsync(tenant, studySite, ct);
        foreach (var (person, capabilities) in new[]
        {
            (Crc, new[] { "collection.record", "execution.query.answer" }),
            (Monitor, new[] { "collection.record_unasked", "execution.query.raise", "execution.query.manage" }),
        })
        {
            foreach (var capability in capabilities)
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), Actor.Person(person), capability, null, AuthorityScope.StudySite(studySite), _scenario.Tick(), null, false,
                        FolioEcrfScenario.Key(), "Appointed to role"),
                    ct);
            }
        }

        var subject = new FolioEcrfScenario.Subject(tenant, study, studySite, enrollment);
        var opened = await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
        var value = (await _scenario.OkAsync(Save(new Form(subject, version, opened.CollectionInstanceId), Value(Systolic, Mmhg(120))), ct)).Values.Single();
        return (code, tenant, enrollment, opened.CollectionInstanceId.Value, value.ObservationId.Value);
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureLogging(logging => logging.AddProvider(_sql))

            // Every error a query endpoint returns must be one its command declares (ADR-2600 §4.5).
            .ConfigureTestServices(services =>
            {
                services.AddDeclaredKernelErrorsCheck();
                services.RemoveAll<KernelBackgroundOptions>();
                services.AddSingleton(new KernelBackgroundOptions
                {
                    RelayInterval = TimeSpan.FromHours(1),
                    ActivityInterval = TimeSpan.FromHours(1),
                });
            }));
        _host.Server.PreserveExecutionContext = true;
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }

    private HttpClient ClientWithSharedClock(string tenantCode, string userId)
    {
        _sharedClockHost ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(fixture.Clock);
                services.AddDeclaredKernelErrorsCheck();
                services.RemoveAll<KernelBackgroundOptions>();
                services.AddSingleton(new KernelBackgroundOptions
                {
                    RelayInterval = TimeSpan.FromHours(1),
                    ActivityInterval = TimeSpan.FromHours(1),
                });
            }));
        return _sharedClockHost.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }

    private async Task<(string Code, TenantId Tenant, EnrollmentId Enrollment, Guid Form, Guid Observation)> SeedWithClockAndServiceGrantsAsync(CancellationToken ct)
    {
        var seeded = await SeedAsync(ct);
        var study = (await fixture.ObservationRecords.FindAsync(seeded.Tenant, ObservationId.FromGuid(seeded.Observation), ct))!.StudyId;
        foreach (var monitorStudyCapability in new[] { "execution.query.manage", "enrollment.export" })
        {
            await _scenario.OkAsync(
                new IssueGrant(
                    seeded.Tenant,
                    GrantId.New(),
                    Actor.Person(Monitor),
                    monitorStudyCapability,
                    null,
                    AuthorityScope.Study(study),
                    _scenario.Tick(),
                    null,
                    false,
                    FolioEcrfScenario.Key(),
                    "Study monitor lead grant for SLA escalation pass and casebook verification"),
                ct);
        }
        foreach (var (serviceAccount, capabilities) in new[]
        {
            ("execution-forms", new[] { "execution.form.open" }),
            ("execution-queries", new[] { "observation.query", "observation.query.answer", "assertion.retract" }),
            (EvaluateEditChecksOnCollectionChanged.Name, new[] { "validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage" }),
            (AlertMonitorOnVerifiedObservationCorrected.Name, new[] { "execution.query.manage" }),
            (FormQueryEscalationHostedService.ServiceAccountName, new[] { "execution.query.manage" }),
        })
        {
            foreach (var capability in capabilities)
            {
                await _scenario.OkAsync(
                    new IssueGrant(
                        seeded.Tenant,
                        GrantId.New(),
                        Actor.ServiceAccount(serviceAccount),
                        capability,
                        null,
                        AuthorityScope.Tenant(),
                        _scenario.Tick(),
                        null,
                        false,
                        FolioEcrfScenario.Key(),
                        "Service account grant for end-to-end test"),
                    ct);
            }
        }

        return seeded;
    }

    private async Task RelayOutboxAsync(TenantId tenant, CancellationToken ct)
    {
        for (var pass = 0; pass < 40; pass++)
        {
            await fixture.OutboxRelay.RelayBatchAsync(10_000, ct);
            await using var db = fixture.CreateAdminContext();
            var errors = await db.OutboxMessages
                .Where(m => m.TenantId == tenant && m.LastError != null)
                .Select(m => m.LastError!)
                .ToListAsync(ct);
            errors.Should().BeEmpty(string.Join(" | ", errors));

            var remaining = await db.OutboxMessages
                .AnyAsync(m => m.TenantId == tenant && m.DispatchedAt == null, ct);
            if (!remaining)
            {
                break;
            }

            await Task.Delay(25, ct);
        }

        await using (var verifyDb = fixture.CreateAdminContext())
        {
            var undispatched = await verifyDb.OutboxMessages
                .CountAsync(m => m.TenantId == tenant && m.DispatchedAt == null, ct);
            undispatched.Should().Be(0);
        }

        await new KernelActivityProjector(
            fixture.TenantContexts,
            new KernelNavigator(new KernelScopeGraph(fixture.TenantContexts)),
            new KernelBackgroundOptions())
            .ProjectAsync(tenant, ct);
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(method, path, reason, body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? reason, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri($"{FormEndpoints.RoutePrefix}{path}", UriKind.Relative));
        request.Headers.Add(FormEndpoints.IdempotencyKeyHeader, FolioEcrfScenario.Key());
        if (reason is not null)
        {
            request.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode(reason));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private sealed record BlindedMultiSiteWorld(
        string Code,
        TenantId Tenant,
        StudyId Study,
        StudySiteId SiteA,
        StudySiteId SiteB,
        Guid FormA,
        Guid SystolicObservationA,
        Guid BlindedArmObservationA,
        string BlindedItemId);

    private async Task<BlindedMultiSiteWorld> SeedBlindedMultiSiteWorldAsync(CancellationToken ct)
    {
        const string blindedItem = "RAND_ARM";
        const string unblindedPharm = "pharm.unblinded@execution-queries.test";
        const string siteAInvestigator = "pi.sitea@execution-queries.test";

        var code = $"T-BSLA-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, code, "Blinded SLA and assignee query tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);

        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        var systolicConcept = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic BP.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var diastolicConcept = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Diastolic BP", "Diastolic BP.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var treatmentConcept = await _scenario.OkAsync(
            new DefineConcept(
                tenant,
                ConceptId.New(),
                ConceptOrigin.Sponsor,
                null,
                ConceptKind.BiomedicalConcept,
                "Randomized arm (randomization_treatment_assignment)",
                "Randomized treatment allocation.",
                FolioEcrfScenario.Key(),
                "Define concept"),
            ct);

        var design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs = [new Epoch("ep.treatment", "Treatment", 1)],
            PlannedActivities =
            [
                new PlannedActivity(
                    VisitId,
                    "Baseline visit",
                    "ep.treatment",
                    [ActivityLocation.Site],
                    [SpecId],
                    new ActivityTiming(1, 0, 2)),
            ],
            CollectionSpecs =
            [
                new CollectionSpec(
                    SpecId,
                    "Vital signs",
                    [
                        new CollectionItem(Systolic, systolicConcept, "mm[Hg]", Required: true),
                        new CollectionItem(Diastolic, diastolicConcept, "mm[Hg]", Required: false),
                        new CollectionItem(blindedItem, treatmentConcept, ValueKind: ObservationValueKind.Text, Required: false),
                    ]),
            ],
        };

        var versionId = ProtocolVersionId.New();
        var draft = await _scenario.CreateDraftAsync(tenant, study, versionId, ct, ProtocolDesignDocument.Write(design));
        draft.IsSuccess.Should().BeTrue(draft.Error?.Message);
        var inReview = await _scenario.OkAsync(new SubmitProtocolVersionForReview(tenant, versionId, FolioEcrfScenario.Key(), "Ready for review"), ct);
        var signature = await _scenario.OkAsync(_scenario.AttestCommand(tenant, AttestationMeaning.Approved, FolioEcrfScenario.Target(inReview)), ct);
        await _scenario.OkAsync(new ApproveProtocolVersion(tenant, versionId, signature, FolioEcrfScenario.Key(), "Approved protocol"), ct);

        var effectivity = EffectivityId.New();
        await _scenario.OkAsync(
            new DeclareEffectivity(tenant, effectivity, versionId, EffectivityScope.Study(), _scenario.Tick(), FolioEcrfScenario.Key(), "Study-wide"), ct);
        var ethicsBytes = Encoding.UTF8.GetBytes($"ethics-{Guid.NewGuid():N}");
        var ethicsVersion = ArtifactVersionId.New();
        var ethicsContent = new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://evidence/ethics.pdf");
        await _scenario.OkAsync(
            new RegisterArtifact(tenant, ArtifactId.New(), ethicsVersion, ArtifactKind.EthicsApproval, study, "Ethics approval", ethicsContent, FolioEcrfScenario.Key(), "Artifact filed"), ct);
        await _scenario.OkAsync(
            new ChangeEffectivityStatus(tenant, effectivity, EffectivityStatus.Effective, _scenario.Tick(), [ethicsVersion], FolioEcrfScenario.Key(), "Made effective"), ct);

        StudySiteId siteA;
        StudySiteId siteB;
        await using (var db = fixture.CreateContext(tenant))
        {
            var studyRow = await db.Studies.AsNoTracking().SingleAsync(s => s.Id == study, ct);
            var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var rawSiteA = new Site(SiteId.New(), tenant, studyRow.SponsorId, $"SITE-A-{suffix}", "Site Alpha", "US", FolioEcrfPostgresFixture.ActorId, "Seeded Site A");
            var rawSiteB = new Site(SiteId.New(), tenant, studyRow.SponsorId, $"SITE-B-{suffix}", "Site Beta", "US", FolioEcrfPostgresFixture.ActorId, "Seeded Site B");
            var linkA = new StudySite(StudySiteId.New(), tenant, study, rawSiteA.Id, "Active", FolioEcrfPostgresFixture.ActorId, "Seeded Site A");
            var linkB = new StudySite(StudySiteId.New(), tenant, study, rawSiteB.Id, "Active", FolioEcrfPostgresFixture.ActorId, "Seeded Site B");
            await fixture.SeedAsync(rawSiteA, rawSiteB, linkA, linkB);
            siteA = linkA.Id;
            siteB = linkB.Id;
        }

        var participantA = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), FolioEcrfScenario.Key(), "Consented A"), ct);
        SubjectCode.TryFrom("SUBJ-A1", out var subjA);
        var screenedA = await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participantA, siteA, subjA, _scenario.Tick(), FolioEcrfScenario.Key(), "Screened A"), ct);

        var participantB = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), FolioEcrfScenario.Key(), "Consented B"), ct);
        SubjectCode.TryFrom("SUBJ-B1", out var subjB);
        await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participantB, siteB, subjB, _scenario.Tick(), FolioEcrfScenario.Key(), "Screened B"), ct);

        var subjectA = new FolioEcrfScenario.Subject(tenant, study, siteA, screenedA.EnrollmentId);
        var openedA = await _scenario.OkAsync(Open(subjectA, CollectionInstanceId.New(), _scenario.Tick()), ct);
        await RelayOutboxAsync(tenant, ct);

        var savedA = await _scenario.OkAsync(
            Save(
                new Form(subjectA, versionId, openedA.CollectionInstanceId),
                Value(Systolic, Mmhg(128)),
                Value(blindedItem, new TextValue("ACTIVE_DRUG_200MG"))),
            ct);
        var sbpObs = savedA.Values.Single(v => v.ItemId == Systolic).ObservationId.Value;
        var armObs = savedA.Values.Single(v => v.ItemId == blindedItem).ObservationId.Value;

        foreach (var (actor, capabilities, scope) in new (Actor, string[], AuthorityScope)[]
        {
            (Actor.Person(Crc), ["collection.record", "execution.query.answer"], AuthorityScope.StudySite(siteA)),
            (Actor.Person(siteAInvestigator), ["collection.record", "collection.sign", "execution.query.answer"], AuthorityScope.StudySite(siteA)),
            (Actor.Person(Monitor), ["collection.record_unasked", "execution.query.raise", "execution.query.manage"], AuthorityScope.Study(study)),
            (Actor.Person(unblindedPharm), ["collection.record_unasked", "execution.query.raise", "execution.query.manage", "enrollment.unblind"], AuthorityScope.Study(study)),
            (Actor.ServiceAccount("execution-forms"), ["execution.form.open"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount("execution-queries"), ["observation.query", "observation.query.answer", "assertion.retract"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(EvaluateEditChecksOnCollectionChanged.Name), ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(FormQueryEscalationHostedService.ServiceAccountName), ["execution.query.manage"], AuthorityScope.Tenant()),
        })
        {
            foreach (var cap in capabilities)
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, cap, null, scope, _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Test grant"),
                    ct);
            }
        }

        return new BlindedMultiSiteWorld(code, tenant, study, siteA, siteB, openedA.CollectionInstanceId.Value, sbpObs, armObs, blindedItem);
    }
}
