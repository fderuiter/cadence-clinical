using System;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Validation;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

public sealed partial class ExecutionOutboxEditChecksPostgresTests
{
    private async Task<(string Code, TenantId Tenant, StudyId Study, EnrollmentId Enrollment, Guid Form)> SeedStudyWithPinnedRulePackAsync(
        CancellationToken ct, string specId = SpecId, string? packKey = null, JsonElement? packContent = null)
    {
        fixture.Clock.Set(SystemClock.Instance.UtcNow.AddHours(-2));
        var code = $"T-EC-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, code, "Outbox edit checks tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        await EffectiveVitalsAndAeVersionAsync(tenant, study, ct);
        var studySite = await _scenario.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.ScreenAsync(tenant, studySite, ct);

        foreach (var (actor, capabilities, scope) in new (Actor, string[], AuthorityScope)[]
        {
            (Actor.Person(Crc), ["collection.open", "collection.record", "execution.query.answer"], AuthorityScope.StudySite(studySite)),
            (Actor.Person(Investigator), ["collection.record", "collection.sign", "observation.correct", "execution.query.answer"], AuthorityScope.StudySite(studySite)),
            (Actor.Person(Monitor), ["collection.record_unasked", "execution.query.raise", "execution.query.manage"], AuthorityScope.Study(study)),
            (Actor.Person(DataManager), ["concept.define", "protocol.draft", "protocol.amend", "protocol.revise_draft", "library_item.draft", "library_item.approve", "attestation.sign", "standard.register", "standard.approve", "study.declare_standards"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount("execution-forms"), ["execution.form.open"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount("execution-queries"), ["observation.query", "observation.query.answer", "assertion.retract"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(AlertMonitorOnVerifiedObservationCorrected.Name), ["execution.query.manage"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(EvaluateEditChecksOnCollectionChanged.Name), ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"], AuthorityScope.Tenant()),
        })
        {
            foreach (var capability in capabilities)
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, capability, null, scope, _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Granted for test"),
                    ct);
            }
        }

        var standardId = await RegisterApprovedCdashStandardAsync(tenant, ct);
        await PinRulePackAsync(tenant, study, standardId, packKey ?? "vitals-checks", packContent ?? RulePackJson.ToJson(SystolicHighPack()), ct);

        var subject = new FolioEcrfScenario.Subject(tenant, study, studySite, enrollment);
        var opened = await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), specId), ct);
        return (code, tenant, study, enrollment, opened.CollectionInstanceId.Value);
    }

    /// <summary>A pack checking Systolic &gt; 220 on <c>cs.vitals</c>, with no declared variable.</summary>
    private static RulePack SystolicHighPack()
    {
        var sbpVar = new VariableExpression(Systolic);
        return new RulePack(
            RuleAuthority.Study,
            "Vital Signs Edit Checks",
            [
                new Rule(
                    "VS_SBP_HIGH",
                    1,
                    RuleAuthority.Study,
                    new SourceCitation("Test Validation Plan", "Section 1", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Warning,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new FunctionExpression(RuleFunction.IsNotEmpty, [sbpVar]),
                            new ComparisonExpression(ComparisonOperator.Greater, sbpVar, new LiteralExpression(RuleValue.FromNumber(220m))),
                        ]),
                    "Systolic blood pressure exceeds 220 mm[Hg].",
                    "Verify cuff reading against source worksheet.",
                    EffectivePeriod.Always),
            ]);
    }

    /// <summary>Drafts, approves and pins a rule pack for the study, revising its declared standards when it has them.</summary>
    private async Task PinRulePackAsync(TenantId tenant, StudyId study, StandardVersionId standardId, string key, JsonElement content, CancellationToken ct)
    {
        var itemId = LibraryItemId.New();
        var drafted = await _scenario.OkAsync(
            new DraftLibraryItem(tenant, itemId, LibraryItemKind.RulePack, key, "Edit checks", content, [], FolioEcrfScenario.Key(), "Drafted rule pack"),
            ct);
        var attestation = await _scenario.OkAsync(
            _scenario.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.LibraryItem, itemId.Value, drafted.ContentHash)),
            ct);
        await _scenario.OkAsync(
            new ApproveLibraryItem(tenant, itemId, attestation, FolioEcrfScenario.Key(), "Approved rule pack"),
            ct);
        var declared = await fixture.Standards.FindStudyStandardsAsync(tenant, study, ct);
        await _scenario.OkAsync(
            new DeclareStudyStandards(tenant, study, declared?.Id ?? StudyStandardsProfileId.New(), [standardId], [], [itemId], FolioEcrfScenario.Key(), "Pinned rule pack"),
            ct);
    }

    private async Task<StandardVersionId> RegisterApprovedCdashStandardAsync(TenantId tenant, CancellationToken ct)
    {
        var standardId = StandardVersionId.New();
        var standardPkg = new StandardPackage(
            "CDASHIG",
            "2.3",
            "CDISC CDASHIG v2.3",
            "CDISC",
            "/mdr/cdashig/2-3",
            new DateOnly(2023, 9, 29),
            [
                new DatasetDefinitionData(
                    "VS",
                    "Vital Signs",
                    "Findings",
                    "One record per measurement",
                    1,
                    [
                        new VariableDefinitionData(
                            "VSORRES",
                            "Result in Original Units",
                            1,
                            StandardDataType.Num,
                            "Result Qualifier",
                            VariableCore.Expected,
                            [],
                            [],
                            null,
                            null),
                    ]),
            ],
            [],
            []);
        await _scenario.OkAsync(
            new RegisterStandardVersion(tenant, standardId, standardPkg, null, FolioEcrfScenario.Key(), "Registered CDASHIG"),
            ct);
        var standardSummary = (await fixture.Standards.FindStandardVersionAsync(tenant, standardId, ct))!;
        var stdAttestation = await _scenario.OkAsync(
            _scenario.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.StandardVersion, standardId.Value, standardSummary.ContentHash)),
            ct);
        await _scenario.OkAsync(
            new ApproveStandardVersion(tenant, standardId, stdAttestation, FolioEcrfScenario.Key(), "Approved CDASHIG"),
            ct);
        return standardId;
    }

    private async Task EffectiveVitalsAndAeVersionAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        var id = await DraftVitalsAndAeVersionAsync(tenant, study, ct);
        var inReview = await _scenario.OkAsync(new SubmitProtocolVersionForReview(tenant, id, FolioEcrfScenario.Key(), "Ready for review"), ct);
        await ApproveAndMakeEffectiveAsync(tenant, study, inReview, ct);
    }

    private async Task<ProtocolVersionId> DraftVitalsAndAeVersionAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        var codeSystemId = await _scenario.OkAsync(
            new RegisterCodeSystem(
                tenant,
                CodeSystemId.New(),
                "https://terminology.sponsor.test/vitals",
                "Sponsor Vitals Terminology",
                "Sponsor",
                LicenseClass.Open,
                FolioEcrfScenario.Key(),
                "Register terminology"),
            ct);
        var csVersion = await _scenario.OkAsync(
            new ImportCodeSystemVersion(
                tenant,
                CodeSystemVersionId.New(),
                codeSystemId,
                "2026-03",
                new DateOnly(2026, 3, 1),
                new TerminologyPackage(new string('b', 64), "vitals-ct.json", "https://terminology.sponsor.test/vitals/2026-03.json", 512, "json"),
                [
                    new CodeSystemEntryData("SUPINE", "Supine", PositionCodelist, "SUPINE"),
                    new CodeSystemEntryData("SITTING", "Sitting", PositionCodelist, "SITTING"),
                    new CodeSystemEntryData("Y", "Yes", "C66742", "Y"),
                    new CodeSystemEntryData("AUTO", "Automatic", ObsModeCodelist, "AUTO"),
                    new CodeSystemEntryData("MANUAL", "Manual", ObsModeCodelist, "MANUAL"),
                ],
                FolioEcrfScenario.Key(),
                "Import terminology"),
            ct);

        var systolic = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic BP.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var diastolic = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Diastolic BP", "Diastolic BP.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var position = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Body Position", "Body position.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var aeTerm = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.DataElement, "AE Term", "Adverse event term.", FolioEcrfScenario.Key(), "Define concept"), ct);

        var design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs = [new Cadence.Kernel.Protocol.Design.Epoch("ep.treatment", "Treatment", 1)],
            PlannedActivities =
            [
                new Cadence.Kernel.Protocol.Design.PlannedActivity(
                    VisitId,
                    "Week 12 visit",
                    "ep.treatment",
                    [Cadence.Kernel.Protocol.Design.ActivityLocation.Site],
                    [SpecId, "cs.ae", ObsSpecId],
                    new Cadence.Kernel.Protocol.Design.ActivityTiming(84, 3, 3)),
            ],
            CollectionSpecs =
            [
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    SpecId,
                    "Vital signs",
                    [
                        new Cadence.Kernel.Protocol.Design.CollectionItem(Systolic, systolic, "mm[Hg]", Required: true),
                        new Cadence.Kernel.Protocol.Design.CollectionItem(Diastolic, diastolic, "mm[Hg]", Required: true),
                        new Cadence.Kernel.Protocol.Design.CollectionItem(Comment, systolic, ValueKind: ObservationValueKind.Text),
                        new Cadence.Kernel.Protocol.Design.CollectionItem(
                            Position,
                            position,
                            Terminology: new Cadence.Kernel.Protocol.Design.TerminologyBinding(csVersion, PositionCodelist),
                            ValueKind: ObservationValueKind.Coded),
                    ]),
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.ae",
                    "Adverse Events",
                    [
                        new Cadence.Kernel.Protocol.Design.CollectionItem("item.ae_term", aeTerm, ValueKind: ObservationValueKind.Text),
                    ]),
                // The ARC-01 observation form, with the item ids its compiled design uses.
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    ObsSpecId,
                    "Device observation",
                    [
                        new Cadence.Kernel.Protocol.Design.CollectionItem(ObsSignal, systolic, "1"),
                        new Cadence.Kernel.Protocol.Design.CollectionItem(
                            ObsMode,
                            position,
                            Terminology: new Cadence.Kernel.Protocol.Design.TerminologyBinding(csVersion, ObsModeCodelist),
                            ValueKind: ObservationValueKind.Coded),
                        new Cadence.Kernel.Protocol.Design.CollectionItem(ObsReason, aeTerm, ValueKind: ObservationValueKind.Text),
                    ]),
            ],
        };

        var id = ProtocolVersionId.New();
        var draft = await _scenario.CreateDraftAsync(tenant, study, id, ct, Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.Write(design));
        draft.IsSuccess.Should().BeTrue(draft.Error?.Message);
        return id;
    }

    private async Task ApproveAndMakeEffectiveAsync(TenantId tenant, StudyId study, ProtocolVersionState inReview, CancellationToken ct)
    {
        var id = inReview.ProtocolVersionId;
        var signature = await _scenario.OkAsync(_scenario.AttestCommand(tenant, AttestationMeaning.Approved, FolioEcrfScenario.Target(inReview)), ct);
        await _scenario.OkAsync(new ApproveProtocolVersion(tenant, id, signature, FolioEcrfScenario.Key(), "Approved protocol"), ct);

        var effectivity = EffectivityId.New();
        await _scenario.OkAsync(
            new DeclareEffectivity(tenant, effectivity, id, Cadence.Kernel.Execution.EffectivityScope.Study(), _scenario.Tick(), FolioEcrfScenario.Key(), "Study-wide"), ct);
        var ethicsBytes = System.Text.Encoding.UTF8.GetBytes($"ethics-{Guid.NewGuid():N}");
        var ethicsVersion = ArtifactVersionId.New();
        var ethicsContent = new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://evidence/ethics.pdf");
        await _scenario.OkAsync(
            new RegisterArtifact(tenant, ArtifactId.New(), ethicsVersion, ArtifactKind.EthicsApproval, study, "Ethics approval", ethicsContent, FolioEcrfScenario.Key(), "Artifact filed"), ct);
        await _scenario.OkAsync(
            new ChangeEffectivityStatus(tenant, effectivity, Cadence.Kernel.Execution.EffectivityStatus.Effective, _scenario.Tick(), [ethicsVersion], FolioEcrfScenario.Key(), "Made effective"), ct);
    }

    private async Task RelayAsync(CancellationToken ct)
    {
        var now = SystemClock.Instance.UtcNow;
        fixture.Clock.Set(now);
        for (var pass = 0; pass < 40; pass++)
        {
            var relayed = await fixture.OutboxRelay.RelayBatchAsync(10_000, ct);
            await using var db = fixture.CreateAdminContext();
            var errors = await db.OutboxMessages
                .Where(m => m.LastError != null)
                .Select(m => m.LastError!)
                .ToListAsync(ct);
            errors.Should().BeEmpty(string.Join(" | ", errors));

            var remaining = await db.OutboxMessages
                .AnyAsync(m => m.DispatchedAt == null && (m.NextAttemptAt == null || m.NextAttemptAt <= now), ct);
            if (!remaining && !relayed.MoreDue)
            {
                break;
            }

            await Task.Delay(25, ct);
        }
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= FolioEcrfTestHost.Start(
            fixture.ConnectionString,
            configureServices: services =>
            {
                services.AddDeclaredKernelErrorsCheck();
                services.RemoveAll<ICollectionInstanceRecords>();
                _recordsSpy = new ExecutionFormProjectionPerfPostgresTests.DelegatingRecordsSpy(fixture.CollectionInstanceRecords);
                services.AddSingleton<ICollectionInstanceRecords>(_recordsSpy);
                services.RemoveAll<KernelBackgroundOptions>();
                services.AddSingleton(new KernelBackgroundOptions { RelayInterval = TimeSpan.FromHours(1) });
            });
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(method, path, reason, body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? reason, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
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
}
