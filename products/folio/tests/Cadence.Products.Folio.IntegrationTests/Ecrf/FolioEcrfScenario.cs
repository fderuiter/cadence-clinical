using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// Builds protocol, site, enrollment, and eCRF collection scenarios through the live Kernel command pipeline
/// for <see cref="FolioEcrfPostgresFixture"/>.
/// </summary>
internal sealed class FolioEcrfScenario(FolioEcrfPostgresFixture fixture)
{
    public const string SpecId = "cs.vitals";
    public const string VisitId = "act.week12";
    public const string Systolic = "item.sbp";
    public const string Diastolic = "item.dbp";
    public const string Comment = "item.comment";
    public const string Position = "item.position";
    public const string AdverseTerm = "item.ae_llt";
    public const string PositionCodelist = "C71148";
    public const string SaveReason = "Entered from the source document";
    public const string Reason = "Integration test";
    public const string ReleaseApproverId = "sponsor-admin-it@cadence.test";

    public static string Key() => $"key-{Guid.NewGuid():N}"[..14];

    public async Task<ReleaseLock> ReleaseAsync(TenantId tenant, StudyId study, AssertionId lockId, CancellationToken ct)
    {
        var id = AssertionId.New();
        AttestationId attestation = await OkAsync(
            AttestCommand(tenant, AttestationMeaning.Responsibility, LockStatement.Target(id, LockStatement.Release(id, lockId))), ct).ConfigureAwait(false);
        return new ReleaseLock(tenant, id, study, lockId, attestation, Key(), "Query found after lock; unlocking to correct");
    }

    public async Task<LockState> OkReleaseAsync(TenantId tenant, StudyId study, AssertionId lockId, CancellationToken ct)
    {
        Actor? previous = fixture.CurrentActor.Actor;
        fixture.CurrentActor.Actor = Actor.Person(ReleaseApproverId);
        try
        {
            return await OkAsync(await ReleaseAsync(tenant, study, lockId, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        }
        finally
        {
            fixture.CurrentActor.Actor = previous;
        }
    }

    public static AttestationTarget Target(ProtocolVersionState version) =>
        new(AttestationTarget.ProtocolVersionKind, version.ProtocolVersionId.Value, version.ContentHash!);

    public static QuantityValue Mmhg(decimal value) => new(value, "mm[Hg]");

    public static CollectedValue Value(string item, ObservationValue value, int expectedRevision = 0) =>
        new(item, value, expectedRevision);

    public static OpenCollectionInstance Open(
        Subject subject, CollectionInstanceId id, DateTimeOffset collectedAt, string specId = SpecId, string? visit = VisitId) =>
        new(subject.Tenant, id, subject.Enrollment, specId, visit, collectedAt, Key(), "Week 12 visit performed");

    public static RecordCollectedValues Save(Form form, params CollectedValue[] values) =>
        new(form.Subject.Tenant, form.Instance, form.Subject.Enrollment, values, Key(), SaveReason);

    public DateTimeOffset Tick() => fixture.Clock.Advance(TimeSpan.FromSeconds(1));

    public Attest AttestCommand(TenantId tenant, AttestationMeaning meaning, AttestationTarget target) =>
        new(tenant, AttestationId.New(), meaning, target, fixture.Clock.UtcNow.AddMinutes(-1), "pwd+otp", Key(), $"Signing as {meaning}");

    public async Task<TResult> OkAsync<TResult>(ICommand<TResult> command, CancellationToken ct)
    {
        CommandResult<TResult> result = await fixture.Sender.SendAsync(command, cancellationToken: ct).ConfigureAwait(false);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        return result.Value!;
    }

    public Task<(TenantId Tenant, StudyId Study)> NewStudyAsync(CancellationToken ct) => NewStudyAsync(null, ct);

    public async Task<(TenantId Tenant, StudyId Study)> NewStudyAsync(TenantId? existing, CancellationToken ct)
    {
        string suffix = Guid.NewGuid().ToString("N")[..10];
        TenantId tenant = existing ?? TenantId.New();
        OrganizationId sponsor = OrganizationId.New();
        if (existing is null)
        {
            await OkAsync(new ProvisionTenant(tenant, $"T-{suffix}", $"Tenant {suffix}", $"tenant-{suffix}", Reason), ct).ConfigureAwait(false);
        }

        await OkAsync(new RegisterOrganization(tenant, sponsor, $"ORG-{suffix}", $"Sponsor {suffix}", OrganizationKind.Sponsor, $"org-{suffix}", Reason), ct).ConfigureAwait(false);
        StudyId study = await OkAsync(
            new RegisterStudy(tenant, StudyId.New(), sponsor, $"STUDY-{suffix}", "Cardiovascular outcomes", "Phase 3", $"study-{suffix}", Reason), ct).ConfigureAwait(false);
        return (tenant, study);
    }

    public Task<CommandResult<ProtocolVersionState>> CreateDraftAsync(
        TenantId tenant, StudyId study, ProtocolVersionId id, CancellationToken ct, string? content = null) =>
        fixture.Sender.SendAsync(new CreateProtocolDraft(tenant, study, id, content ?? ProtocolDesignSamples.Minimal, Key(), Reason), cancellationToken: ct);

    public async Task<StudySiteId> AddStudySiteAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        await using KernelDbContext db = fixture.CreateContext(tenant);
        OrganizationId sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct).ConfigureAwait(false);
        string suffix = Guid.NewGuid().ToString("N")[..10];
        var site = new Site(SiteId.New(), tenant, sponsor, $"SITE-{suffix}", "Memorial Hospital", "US", FolioEcrfPostgresFixture.ActorId, "Seeded for test");
        var studySite = new StudySite(StudySiteId.New(), tenant, study, site.Id, "Selected", FolioEcrfPostgresFixture.ActorId, "Seeded for test");
        await fixture.SeedAsync(site, studySite).ConfigureAwait(false);
        return studySite.Id;
    }

    public async Task<EnrollmentId> ScreenAsync(TenantId tenant, StudySiteId studySite, CancellationToken ct)
    {
        ParticipantId participant = await OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), Key(), "Participant consented"), ct).ConfigureAwait(false);
        SubjectCode.TryFrom($"S-{Guid.NewGuid():N}"[..12].ToUpperInvariant(), out SubjectCode code);
        EnrollmentState enrollment = await OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participant, studySite, code, Tick().AddDays(-1), Key(), "Screening visit"), ct).ConfigureAwait(false);
        return enrollment.EnrollmentId;
    }

    public async Task<ApplyLock> LockAsync(TenantId tenant, StudyId study, NodeRef scope, CancellationToken ct, LockKind kind = LockKind.Locked)
    {
        AssertionId id = AssertionId.New();
        AttestationId attestation = await OkAsync(
            AttestCommand(tenant, AttestationMeaning.Approved, LockStatement.Target(id, LockStatement.Apply(id, kind, scope))), ct).ConfigureAwait(false);
        return new ApplyLock(tenant, id, study, scope, kind, attestation, Key(), "Data review complete; locking the scope");
    }

    public async Task<Form> NewFormAsync(CancellationToken ct)
    {
        (TenantId tenant, StudyId study) = await NewStudyAsync(ct).ConfigureAwait(false);
        ProtocolVersionId version = await EffectiveVersionAsync(tenant, study, ct).ConfigureAwait(false);
        StudySiteId studySite = await AddStudySiteAsync(tenant, study, ct).ConfigureAwait(false);
        var subject = new Subject(tenant, study, studySite, await ScreenAsync(tenant, studySite, ct).ConfigureAwait(false));
        CollectionInstanceState opened = await OkAsync(Open(subject, CollectionInstanceId.New(), Tick()), ct).ConfigureAwait(false);
        return new Form(subject, version, opened.CollectionInstanceId);
    }

    public async Task<(Form Form, CodeSystemVersionId CodeSystemVersion)> NewCodedFormAsync(CancellationToken ct)
    {
        (TenantId tenant, StudyId study) = await NewStudyAsync(ct).ConfigureAwait(false);
        CodeSystemId codeSystemId = await OkAsync(
            new RegisterCodeSystem(tenant, CodeSystemId.New(), "https://terminology.sponsor.test/vitals", "Sponsor Vitals Terminology", "Sponsor", LicenseClass.Open, Key(), "Register terminology"),
            ct).ConfigureAwait(false);
        CodeSystemVersionId csVersion = await OkAsync(
            new ImportCodeSystemVersion(
                tenant, CodeSystemVersionId.New(), codeSystemId, "2026-03", new DateOnly(2026, 3, 1),
                new TerminologyPackage(new string('a', 64), "vitals-ct.json", "https://terminology.sponsor.test/vitals/2026-03.json", 512, "json"),
                [
                    new CodeSystemEntryData("SUPINE", "Supine", PositionCodelist, "SUPINE"),
                    new CodeSystemEntryData("SITTING", "Sitting", PositionCodelist, "SITTING"),
                    new CodeSystemEntryData("Y", "Yes", "C66742", "Y"),
                    new CodeSystemEntryData("LLT_HEADACHE", "Headache"),
                ],
                Key(), "Import terminology version"),
            ct).ConfigureAwait(false);

        ConceptRef systolic = await DefineAsync(tenant, "Systolic blood pressure", ct).ConfigureAwait(false);
        ConceptRef position = await DefineAsync(tenant, "Body position", ct).ConfigureAwait(false);
        ConceptRef aeTerm = await DefineAsync(tenant, "Adverse event term", ct).ConfigureAwait(false);
        ProtocolDesign design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs = [new Epoch("ep.treatment", "Treatment", 1)],
            PlannedActivities = [new PlannedActivity(VisitId, "Week 12 visit", "ep.treatment", [ActivityLocation.Site], [SpecId], new ActivityTiming(84, 3, 3))],
            CollectionSpecs =
            [
                new CollectionSpec(
                    SpecId, "Vital signs",
                    [
                        new CollectionItem(Systolic, systolic, "mm[Hg]", Required: true),
                        new CollectionItem(Position, position, Terminology: new TerminologyBinding(csVersion, PositionCodelist), ValueKind: ObservationValueKind.Coded, Required: true),
                        new CollectionItem(AdverseTerm, aeTerm, Terminology: new TerminologyBinding(csVersion), ValueKind: ObservationValueKind.Coded),
                    ],
                    Repeating: true),
            ],
        };

        ProtocolVersionId version = await ApproveAndMakeEffectiveAsync(tenant, study, design, ct).ConfigureAwait(false);
        StudySiteId studySite = await AddStudySiteAsync(tenant, study, ct).ConfigureAwait(false);
        var subject = new Subject(tenant, study, studySite, await ScreenAsync(tenant, studySite, ct).ConfigureAwait(false));
        CollectionInstanceState opened = await OkAsync(Open(subject, CollectionInstanceId.New(), Tick()), ct).ConfigureAwait(false);
        return (new Form(subject, version, opened.CollectionInstanceId), csVersion);
    }

    public async Task<ProtocolVersionId> EffectiveVersionAsync(TenantId tenant, StudyId study, CancellationToken ct, bool requireDiastolic = true)
    {
        ConceptRef systolic = await DefineAsync(tenant, "Systolic blood pressure", ct).ConfigureAwait(false);
        ConceptRef diastolic = await DefineAsync(tenant, "Diastolic blood pressure", ct).ConfigureAwait(false);
        ProtocolDesign design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs = [new Epoch("ep.treatment", "Treatment", 1)],
            PlannedActivities = [new PlannedActivity("act.week12", "Week 12 visit", "ep.treatment", [ActivityLocation.Site], [SpecId], new ActivityTiming(84, 3, 3))],
            CollectionSpecs =
            [
                new CollectionSpec(
                    SpecId, "Vital signs",
                    [
                        new CollectionItem(Systolic, systolic, "mm[Hg]", Required: true),
                        new CollectionItem(Diastolic, diastolic, "mm[Hg]", Required: requireDiastolic),
                        new CollectionItem(Comment, systolic, ValueKind: ObservationValueKind.Text),
                    ],
                    Repeating: true),
            ],
        };
        return await ApproveAndMakeEffectiveAsync(tenant, study, design, ct).ConfigureAwait(false);
    }

    public async Task VerifyAndSignAsync(Form form, CancellationToken ct)
    {
        TenantId tenant = form.Subject.Tenant;
        EnrollmentId enrollment = form.Subject.Enrollment;
        List<Observation> memberObservations;
        HashSet<(ObservationId, int)> alreadyVerified;

        await using (KernelDbContext db = fixture.CreateContext(tenant))
        {
            List<ObservationId> memberIds = await db.CollectionInstances.AsNoTracking()
                .Where(c => c.Id == form.Instance)
                .SelectMany(c => c.Members.Select(m => m.ObservationId))
                .ToListAsync(ct).ConfigureAwait(false);
            memberObservations = await db.Observations.AsNoTracking()
                .Where(o => memberIds.Contains(o.Id))
                .ToListAsync(ct).ConfigureAwait(false);
            List<Guid> obsGuids = memberObservations.Select(o => o.Id.Value).ToList();
            List<Assertion> verifiedRows = await db.Assertions.AsNoTracking()
                .Where(a => a.Kind == AssertionKind.Verified && a.RetractsId == null && a.TargetKind == NodeKinds.Observation && obsGuids.Contains(a.TargetId))
                .ToListAsync(ct).ConfigureAwait(false);
            List<AssertionId> verifiedIds = verifiedRows.Select(a => a.Id).ToList();
            List<AssertionId> retractedIds = verifiedIds.Count == 0
                ? []
                : await db.Assertions.AsNoTracking()
                    .Where(a => a.RetractsId != null && verifiedIds.Contains(a.RetractsId.Value))
                    .Select(a => a.RetractsId!.Value)
                    .ToListAsync(ct).ConfigureAwait(false);
            HashSet<AssertionId> retractedSet = retractedIds.ToHashSet();
            alreadyVerified = verifiedRows
                .Where(a => !retractedSet.Contains(a.Id) && a.TargetRevision is not null)
                .Select(a => (ObservationId.FromGuid(a.TargetId), a.TargetRevision!.Value))
                .ToHashSet();
        }

        foreach (Observation obs in memberObservations.Where(o => o.Value is not MissingValue { Reason: NullFlavor.NotAsked }))
        {
            if (!alreadyVerified.Contains((obs.Id, obs.Revision)))
            {
                await OkAsync(new VerifyObservation(tenant, AssertionId.New(), enrollment, obs.Id, obs.Revision, Key(), "Verified against source chart"), ct).ConfigureAwait(false);
            }
        }

        if (memberObservations.Any(o => o.Value is not MissingValue { Reason: NullFlavor.NotAsked }))
        {
            string hash = CollectionInstance.ContentHashOf(
                memberObservations.Select(o => new CollectionContentEntry(o.Id, o.Revision, o.Value)));
            await OkAsync(
                new SignCollectionInstance(tenant, AttestationId.New(), form.Instance, enrollment, AttestationMeaning.Approved, hash, Tick(), "pwd+otp", Key(), "Investigator approved form"),
                ct).ConfigureAwait(false);
        }
    }

    private async Task<ProtocolVersionId> ApproveAndMakeEffectiveAsync(TenantId tenant, StudyId study, ProtocolDesign design, CancellationToken ct)
    {
        ProtocolVersionId id = ProtocolVersionId.New();
        CommandResult<ProtocolVersionState> draft = await CreateDraftAsync(tenant, study, id, ct, ProtocolDesignDocument.Write(design)).ConfigureAwait(false);
        draft.IsSuccess.Should().BeTrue(draft.Error?.Message);
        ProtocolVersionState inReview = await OkAsync(new SubmitProtocolVersionForReview(tenant, id, Key(), "Ready for review"), ct).ConfigureAwait(false);
        AttestationId signature = await OkAsync(AttestCommand(tenant, AttestationMeaning.Approved, Target(inReview)), ct).ConfigureAwait(false);
        await OkAsync(new ApproveProtocolVersion(tenant, id, signature, Key(), "Approved protocol"), ct).ConfigureAwait(false);

        EffectivityId effectivity = EffectivityId.New();
        await OkAsync(new DeclareEffectivity(tenant, effectivity, id, EffectivityScope.Study(), Tick(), Key(), "Study-wide"), ct).ConfigureAwait(false);
        ArtifactVersionId ethics = await EthicsApprovalAsync(tenant, study, ct).ConfigureAwait(false);
        await OkAsync(new ChangeEffectivityStatus(tenant, effectivity, EffectivityStatus.Effective, Tick(), [ethics], Key(), "Ethics approval received"), ct).ConfigureAwait(false);
        return id;
    }

    private async Task<ConceptRef> DefineAsync(TenantId tenant, string label, CancellationToken ct) =>
        await OkAsync(new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, label, $"{label} (definition).", Key(), "Defined for the form"), ct).ConfigureAwait(false);

    private async Task<ArtifactVersionId> EthicsApprovalAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        string bytes = $"ethics-{Guid.NewGuid():N}";
        ArtifactVersionId version = ArtifactVersionId.New();
        var content = new ArtifactContent(ContentHash.OfBytes(Encoding.UTF8.GetBytes(bytes)), bytes.Length, "application/pdf", $"blob://evidence/{bytes}");
        await OkAsync(new RegisterArtifact(tenant, ArtifactId.New(), version, ArtifactKind.EthicsApproval, study, "Ethics approval letter", content, Key(), "Filed approval"), ct).ConfigureAwait(false);
        return version;
    }

    internal sealed record Subject(TenantId Tenant, StudyId Study, StudySiteId StudySite, EnrollmentId Enrollment)
    {
        public NodeRef Scope(string kind, ObservationId observation) => kind switch
        {
            NodeKinds.Study => NodeRef.For(Study),
            NodeKinds.StudySite => NodeRef.For(StudySite),
            NodeKinds.Enrollment => NodeRef.For(Enrollment),
            _ => NodeRef.For(observation),
        };
    }

    internal sealed record Form(Subject Subject, ProtocolVersionId Version, CollectionInstanceId Instance)
    {
        public NodeRef Scope(string kind, ObservationId observation) =>
            kind == NodeKinds.CollectionInstance ? NodeRef.For(Instance) : Subject.Scope(kind, observation);
    }
}
