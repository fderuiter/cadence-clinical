using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// Pinning a rule pack over HTTP and submitting the protocol work in either order (CAD-3366): a pin never declares a
/// standard for the study, so K-STD-1 asks for mappings only where someone declared one.
/// </summary>
public sealed partial class ExecutionOutboxEditChecksPostgresTests
{
    private const string DesignLead = "design-lead@edit-checks.test";

    /// <summary>
    /// On a tenant with an approved standard, a pack pinned before or after the protocol is submitted runs once the
    /// study is effective, and the study has declared no standard.
    /// </summary>
    [Theory(DisplayName = "PinRulePack_BeforeOrAfterSubmission_SubmitsAndRunsOnceEffective")]
    [InlineData(true)]
    [InlineData(false)]
    [KernelRule("K-STD-1")]
    public async Task PinRulePackBeforeOrAfterSubmissionSubmitsAndRunsOnceEffective(bool pinFirst)
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study) = await SeedStudyOnTenantWithApprovedStandardAsync(ct);
        var version = await DraftVitalsAndAeVersionAsync(tenant, study, ct);
        var pack = await ApprovedSystolicPackAsync(tenant, ct);
        using var lead = Client(code, DesignLead);

        if (pinFirst)
        {
            await PinAsync(lead, study, [pack], ct);
        }

        var inReview = await SendAsync<JsonElement>(
            lead, HttpMethod.Post, $"/api/v1/kernel/protocol-versions/{NodeRef.For(version)}/submit-for-review", "Ready for review", null, HttpStatusCode.OK, ct);
        await ApproveAndMakeEffectiveAsync(
            tenant, study, new ProtocolVersionState(version, study, 1, ProtocolVersionStatus.InReview, inReview.GetProperty("content_hash").GetString()), ct);

        if (!pinFirst)
        {
            await PinAsync(lead, study, [pack], ct);
        }

        var profile = await fixture.Standards.FindStudyStandardsAsync(tenant, study, ct);
        profile!.StandardVersions.Should().BeEmpty("pinning a rule pack declares no standard");
        profile.LibraryPins.Should().Equal(pack);

        var queries = await QueriesAfterSystolicAsync(code, tenant, study, 230m, ct);
        queries.Should().ContainSingle(q => q.Status == "open").Which.ItemId.Should().Be(Systolic);

        // The last pack can be unpinned, and pinned again.
        await PinAsync(lead, study, [], ct);
        (await fixture.Standards.FindStudyStandardsAsync(tenant, study, ct))!.LibraryPins.Should().BeEmpty();
        await PinAsync(lead, study, [pack], ct);
    }

    /// <summary>
    /// A study that declared a standard on purpose keeps it when a pack is pinned, and K-STD-1 still refuses to submit
    /// a protocol whose collected Concepts have no mapping in it.
    /// </summary>
    [Fact(DisplayName = "PinRulePack_StudyThatDeclaredAStandard_KeepsItAndStillNeedsMappings")]
    [KernelRule("K-STD-1")]
    public async Task PinRulePackStudyThatDeclaredAStandardKeepsItAndStillNeedsMappings()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study) = await SeedStudyOnTenantWithApprovedStandardAsync(ct);
        var standard = (await fixture.Standards.ListStandardVersionsAsync(tenant, ct)).Single().Id;
        await _scenario.OkAsync(
            new DeclareStudyStandards(tenant, study, StudyStandardsProfileId.New(), [standard], [], [], FolioEcrfScenario.Key(), "Declared CDASHIG on purpose"), ct);
        var version = await DraftVitalsAndAeVersionAsync(tenant, study, ct);
        var pack = await ApprovedSystolicPackAsync(tenant, ct);
        using var lead = Client(code, DesignLead);

        await PinAsync(lead, study, [pack], ct);

        (await fixture.Standards.FindStudyStandardsAsync(tenant, study, ct))!.StandardVersions.Should().Equal(standard);
        var refused = await SendAsync<JsonElement>(
            lead,
            HttpMethod.Post,
            $"/api/v1/kernel/protocol-versions/{NodeRef.For(version)}/submit-for-review",
            "Ready for review",
            null,
            HttpStatusCode.UnprocessableEntity,
            ct);
        refused.GetProperty("title").GetString().Should().Be(StandardsErrors.MappingMissing.Code);
    }

    private async Task<(string Code, TenantId Tenant, StudyId Study)> SeedStudyOnTenantWithApprovedStandardAsync(CancellationToken ct)
    {
        fixture.Clock.Set(SystemClock.Instance.UtcNow.AddHours(-2));
        var code = $"T-PO-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(new ProvisionTenant(tenant, code, "Pin order tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        await RegisterApprovedCdashStandardAsync(tenant, ct);
        await GrantAsync(tenant, Actor.Person(DesignLead), AuthorityScope.Tenant(), ["protocol.submit_for_review", "study.declare_standards"], ct);
        return (code, tenant, study);
    }

    private async Task GrantAsync(TenantId tenant, Actor actor, AuthorityScope scope, string[] capabilities, CancellationToken ct)
    {
        foreach (var capability in capabilities)
        {
            await _scenario.OkAsync(
                new IssueGrant(tenant, GrantId.New(), actor, capability, null, scope, _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Granted for test"), ct);
        }
    }

    private async Task<LibraryItemId> ApprovedSystolicPackAsync(TenantId tenant, CancellationToken ct)
    {
        var systolic = new VariableExpression(Systolic);
        var pack = new RulePack(
            RuleAuthority.Study,
            "Pin order edit checks",
            [
                new Rule(
                    "VS_SBP_HIGH",
                    1,
                    RuleAuthority.Study,
                    new SourceCitation("Test Validation Plan", "Section 1", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Warning,
                    new ComparisonExpression(ComparisonOperator.Greater, systolic, new LiteralExpression(RuleValue.FromNumber(220m))),
                    "Systolic blood pressure exceeds 220 mm[Hg].",
                    "Verify cuff reading against source worksheet.",
                    EffectivePeriod.Always),
            ]);
        var id = LibraryItemId.New();
        var drafted = await _scenario.OkAsync(
            new DraftLibraryItem(tenant, id, LibraryItemKind.RulePack, "pin-order-checks", pack.Title, RulePackJson.ToJson(pack), [], FolioEcrfScenario.Key(), "Drafted rule pack"), ct);
        var attestation = await _scenario.OkAsync(
            _scenario.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.LibraryItem, id.Value, drafted.ContentHash)), ct);
        await _scenario.OkAsync(new ApproveLibraryItem(tenant, id, attestation, FolioEcrfScenario.Key(), "Approved rule pack"), ct);
        return id;
    }

    private static Task<JsonElement> PinAsync(HttpClient client, StudyId study, LibraryItemId[] packs, CancellationToken ct) =>
        SendAsync<JsonElement>(
            client,
            HttpMethod.Put,
            $"/api/v1/kernel/studies/{NodeRef.For(study)}/standards",
            "Pin the study's rule packs",
            new { rule_pack_refs = packs.Select(p => NodeRef.For(p).ToString()).ToArray() },
            HttpStatusCode.OK,
            ct);

    private async Task<FormQueryResponse[]> QueriesAfterSystolicAsync(string code, TenantId tenant, StudyId study, decimal value, CancellationToken ct)
    {
        var studySite = await _scenario.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.ScreenAsync(tenant, studySite, ct);
        await GrantAsync(tenant, Actor.Person(Crc), AuthorityScope.StudySite(studySite), ["collection.open", "collection.record"], ct);
        await GrantAsync(tenant, Actor.Person(Monitor), AuthorityScope.Study(study), ["execution.query.raise", "execution.query.manage"], ct);
        await GrantAsync(tenant, Actor.ServiceAccount("execution-forms"), AuthorityScope.Tenant(), ["execution.form.open"], ct);
        await GrantAsync(tenant, Actor.ServiceAccount("execution-queries"), AuthorityScope.Tenant(), ["observation.query", "observation.query.answer", "assertion.retract"], ct);
        await GrantAsync(
            tenant,
            Actor.ServiceAccount(EvaluateEditChecksOnCollectionChanged.Name),
            AuthorityScope.Tenant(),
            ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"],
            ct);

        var subject = new FolioEcrfScenario.Subject(tenant, study, studySite, enrollment);
        var opened = await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
        var form = opened.CollectionInstanceId.Value;
        await RelayAsync(ct);

        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);
        await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            SaveReason,
            new { values = new object[] { new { item_id = Systolic, value = new { type = "quantity", value, unit = "mm[Hg]" }, expected_revision = 0 } } },
            HttpStatusCode.OK,
            ct);
        await RelayAsync(ct);
        return await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
    }
}
