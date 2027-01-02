using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Execution;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Authoritative Core Kernel site-activation gating on PostgreSQL 18 under Row-Level Security:
/// <list type="bullet">
/// <item><description><see cref="ScreenParticipant"/>, <see cref="ChangeEnrollmentStatus"/> (to <see cref="EnrollmentStatus.Enrolled"/>),
/// <see cref="OpenCollectionInstance"/>, <see cref="RecordCollectedValues"/> (new values), and <see cref="RecordObservation"/>
/// are refused with 409 <c>K.Execution.StudySiteNotActive</c> and a <c>site.active</c> explanation when <c>StudySite.Status != "Active"</c>.</description></item>
/// <item><description>Deactivating a site blocks new capture while keeping corrections of pre-existing observations and form items allowed.</description></item>
/// <item><description><see cref="ActivateStudySiteHandler"/> enforces <see cref="ISiteGreenlightVerifier"/> and returns 409
/// <c>K.Effectivity.GreenlightNotSatisfied</c> (<c>site.greenlight</c>) until Atlas eTMF + 6-facet greenlight readiness is satisfied.</description></item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelSiteActivationGatePostgresTests(KernelPostgresFixture fixture) : IClassFixture<KernelPostgresFixture>
{
    private const string CaptureProducer = "kernel.capture";

    private readonly KernelCollectionScenario _forms = new(fixture);

    [Fact(DisplayName = "InactiveSite_RefusesScreeningEnrollmentAndCapture_WithAuditedRefusal")]
    [GxPRequirement("PRD-SSU-003")]
    [KernelRule("K-TRUTH-1")]
    public async Task InactiveSiteRefusesScreeningEnrollmentAndCaptureWithAuditedRefusal()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        TenantId tenant = form.Subject.Tenant;
        StudyId study = form.Subject.Study;

        // Seed a brand-new "Selected" (non-active) site and register a participant on the same study whose protocol is already effective study-wide.
        StudySiteId inactiveSite = await SeedStudySiteAsync(tenant, study, status: "Selected", ct);
        ParticipantId participantId = await _forms.Protocol.OkAsync(
            new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), "Participant consented"),
            ct);

        // 1. ScreenParticipant on a "Selected" (non-active) site is refused with 409 K.Execution.StudySiteNotActive.
        var screenRefused = await fixture.Sender.SendAsync(
            new ScreenParticipant(
                tenant,
                EnrollmentId.New(),
                participantId,
                inactiveSite,
                SubjectCode.From("SITE-GATE-001"),
                fixture.Clock.UtcNow,
                KernelProtocolScenario.Key(),
                "Attempt screening before site activation"),
            cancellationToken: ct);

        AssertSiteNotActiveRefusal(screenRefused.Error, inactiveSite);

        // 2. Activate the site via ActivateStudySite -> ScreenParticipant succeeds.
        var activated = await _forms.Protocol.OkAsync(
            new ActivateStudySite(tenant, inactiveSite, KernelProtocolScenario.Key(), "Site greenlit and activated"),
            ct);
        activated.Status.Should().Be(ActivateStudySiteHandler.ActiveStatus);

        var screened = await _forms.Protocol.OkAsync(
            new ScreenParticipant(
                tenant,
                EnrollmentId.New(),
                participantId,
                inactiveSite,
                SubjectCode.From("SITE-GATE-001"),
                fixture.Clock.UtcNow,
                KernelProtocolScenario.Key(),
                "Screen participant at active site"),
            ct);

        // 3. Suspend the site -> Enrollment transition to Enrolled, OpenCollectionInstance, and RecordObservation are refused.
        await SetStudySiteStatusAsync(tenant, inactiveSite, "Suspended", ct);
        fixture.Clock.Advance(TimeSpan.FromMinutes(5));

        var enrollRefused = await fixture.Sender.SendAsync(
            new ChangeEnrollmentStatus(
                tenant,
                screened.EnrollmentId,
                EnrollmentStatus.Enrolled,
                fixture.Clock.UtcNow,
                KernelProtocolScenario.Key(),
                "Attempt enrollment after site suspension"),
            cancellationToken: ct);
        AssertSiteNotActiveRefusal(enrollRefused.Error, inactiveSite);

        var openRefused = await fixture.Sender.SendAsync(
            new OpenCollectionInstance(
                tenant,
                CollectionInstanceId.New(),
                screened.EnrollmentId,
                SpecId,
                VisitId,
                fixture.Clock.UtcNow,
                KernelProtocolScenario.Key(),
                "Attempt form open after site suspension"),
            cancellationToken: ct);
        AssertSiteNotActiveRefusal(openRefused.Error, inactiveSite);

        var recordRefused = await fixture.Sender.SendAsync(
            _forms.Observations.Record(tenant, screened.EnrollmentId, Mmhg(120)),
            cancellationToken: ct);
        AssertSiteNotActiveRefusal(recordRefused.Error, inactiveSite);

        await using var db = fixture.CreateContext(tenant);
        int refusalCount = await db.AuditEntries.AsNoTracking()
            .CountAsync(a => a.Action == "Refused", ct);
        refusalCount.Should().Be(4);
    }

    [Fact(DisplayName = "DeactivatedSite_RefusesNewFormValues_WhileAllowingCorrectionsOfPreExistingData")]
    [GxPRequirement("PRD-SYS-001")]
    [KernelRule("K-TRUTH-1")]
    public async Task DeactivatedSiteRefusesNewFormValuesWhileAllowingCorrectionsOfPreExistingData()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        var subject = form.Subject;

        // Capture pre-deactivation observation and form value.
        var recorded = await _forms.Observations.RecordAsync(subject.Tenant, subject.Enrollment, Mmhg(141), ct);
        var saved = await _forms.Protocol.OkAsync(Save(form, Value(Systolic, Mmhg(182))), ct);

        // Suspend the study site.
        await SetStudySiteStatusAsync(subject.Tenant, subject.StudySite, "Suspended", ct);

        // New form value is refused with 409 K.Execution.StudySiteNotActive.
        var newValueRefused = await fixture.Sender.SendAsync(
            Save(form, Value(Diastolic, Mmhg(91))),
            cancellationToken: ct);
        AssertSiteNotActiveRefusal(newValueRefused.Error, subject.StudySite);

        // Mixed save (correction + new value) is also refused.
        var mixedRefused = await fixture.Sender.SendAsync(
            Save(form, Value(Systolic, Mmhg(128), saved.Values.Single().Revision), Value(Diastolic, Mmhg(91))),
            cancellationToken: ct);
        AssertSiteNotActiveRefusal(mixedRefused.Error, subject.StudySite);

        // Correction-only form save on pre-existing Systolic item is ALLOWED.
        var correctedForm = await _forms.Protocol.OkAsync(
            Save(form, Value(Systolic, Mmhg(128), saved.Values.Single().Revision)),
            ct);
        correctedForm.Values.Single().Value.Should().Be(Mmhg(128));

        // Direct observation correction on pre-existing observation is ALLOWED.
        var correctedObs = await _forms.Protocol.OkAsync(
            new CorrectObservation(
                subject.Tenant,
                recorded.ObservationId,
                subject.Enrollment,
                Mmhg(135),
                recorded.Revision,
                KernelProtocolScenario.Key(),
                "Correct transcription typo after site suspension"),
            ct);
        correctedObs.Value.Should().Be(Mmhg(135));
    }

    [Fact(DisplayName = "ActivateStudySite_WithGreenlightVerifier_RefusesUntilAtlasGreenlightIsCertified")]
    [GxPRequirement("PRD-SSU-003")]
    [KernelRule("K-XS-2")]
    public async Task ActivateStudySiteWithGreenlightVerifierRefusesUntilAtlasGreenlightIsCertified()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        TenantId tenant = form.Subject.Tenant;
        StudyId study = form.Subject.Study;
        StudySiteId studySite = await SeedStudySiteAsync(tenant, study, status: "Selected", ct);

        var verifier = new ToggleableGreenlightVerifier
        {
            NextResult = SiteGreenlightVerificationResult.Denied(
                etmfComplete: false,
                greenlightCertified: false,
                unfulfilledFacets: ["etmf_essential_documents", "greenlight_6_facet_certification"],
                reason: "Atlas eTMF completeness and 6-facet greenlight certification are required."),
        };

        var handler = new ActivateStudySiteHandler(verifier);
        var blockedCmd = new ActivateStudySite(tenant, studySite, KernelProtocolScenario.Key(), "Attempt activation without Atlas greenlight");
        await using (var tx = fixture.UnitOfWork.Begin(new CommandExecution(
            blockedCmd, nameof(ActivateStudySite), Actor.Person(KernelPostgresFixture.ActorId), fixture.Clock.UtcNow, Guid.NewGuid(), new CommandMetadata(Guid.NewGuid()), "hash-1")))
        {
            var ctx = new StubCommandContext(tenant, Actor.Person(KernelPostgresFixture.ActorId), fixture.Clock.UtcNow, tx.Work);
            var refused = await handler.HandleAsync(blockedCmd, ctx, ct);

            refused.IsSuccess.Should().BeFalse();
            refused.Error!.Code.Should().Be(EffectivityErrors.GreenlightNotSatisfied.Code);
            refused.Error.HttpStatus.Should().Be(409);
            refused.Error.Explanation.Should().NotBeNull();
            refused.Error.Explanation!.Producer.Should().Be("kernel.effectivity");
            refused.Error.Explanation.Conditions.Should().ContainSingle(c => c.Code == "site.greenlight" && !c.Met);
        }

        // Once Atlas greenlight is certified, ActivateStudySiteHandler succeeds.
        verifier.NextResult = SiteGreenlightVerificationResult.Eligible();
        var allowedCmd = new ActivateStudySite(tenant, studySite, KernelProtocolScenario.Key(), "Activate after Atlas greenlight");
        await using (var tx = fixture.UnitOfWork.Begin(new CommandExecution(
            allowedCmd, nameof(ActivateStudySite), Actor.Person(KernelPostgresFixture.ActorId), fixture.Clock.UtcNow, Guid.NewGuid(), new CommandMetadata(Guid.NewGuid()), "hash-2")))
        {
            var ctx = new StubCommandContext(tenant, Actor.Person(KernelPostgresFixture.ActorId), fixture.Clock.UtcNow, tx.Work);
            var allowed = await handler.HandleAsync(allowedCmd, ctx, ct);
            allowed.IsSuccess.Should().BeTrue();
            allowed.Value!.Status.Should().Be(ActivateStudySiteHandler.ActiveStatus);
            await tx.CommitAsync("{}", ct);
        }

        await using var db = fixture.CreateContext(tenant);
        (await db.StudySites.AsNoTracking().SingleAsync(s => s.Id == studySite, ct)).Status
            .Should().Be(ActivateStudySiteHandler.ActiveStatus);
    }

    private static void AssertSiteNotActiveRefusal(KernelError? error, StudySiteId studySite)
    {
        error.Should().NotBeNull();
        error!.Code.Should().Be(ExecutionErrors.StudySiteNotActive.Code);
        error.HttpStatus.Should().Be(409);
        error.Explanation.Should().NotBeNull();
        error.Explanation!.Producer.Should().Be(CaptureProducer);
        var condition = error.Explanation.Conditions.Should().ContainSingle().Which;
        condition.Met.Should().BeFalse();
        condition.Code.Should().Be("site.active");
        condition.Evidence.Should().ContainSingle().Which.Unversioned().Should().Be(NodeRef.For(studySite));
    }

    private async Task<StudySiteId> SeedStudySiteAsync(TenantId tenant, StudyId study, string status, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        OrganizationId sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
        string suffix = Guid.NewGuid().ToString("N")[..10];
        var site = new Site(SiteId.New(), tenant, sponsor, $"GATE-{suffix}", "Gate Hospital", "US", KernelPostgresFixture.ActorId, "Seeded for test");
        var studySite = new StudySite(StudySiteId.New(), tenant, study, site.Id, status, KernelPostgresFixture.ActorId, "Seeded for test");
        await fixture.SeedAsync(site, studySite);
        return studySite.Id;
    }

    private async Task SetStudySiteStatusAsync(TenantId tenant, StudySiteId studySite, string status, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE kernel.study_sites SET status = {status} WHERE id = {studySite.Value}",
            ct);
    }

    private sealed class ToggleableGreenlightVerifier : ISiteGreenlightVerifier
    {
        public SiteGreenlightVerificationResult NextResult { get; set; } = SiteGreenlightVerificationResult.Eligible();

        public Task<SiteGreenlightVerificationResult> VerifyAsync(
            SiteGreenlightVerificationRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(NextResult);
    }

    private sealed class StubCommandContext(
        TenantId tenantId,
        Actor actor,
        DateTimeOffset now,
        Cadence.Kernel.Modules.IKernelUnitOfWork work) : Cadence.Kernel.Modules.ICommandContext
    {
        public TenantId TenantId => tenantId;
        public Actor Actor => actor;
        public DateTimeOffset RecordedAt => now;
        public Cadence.Kernel.Modules.IKernelUnitOfWork Work => work;
    }
}
