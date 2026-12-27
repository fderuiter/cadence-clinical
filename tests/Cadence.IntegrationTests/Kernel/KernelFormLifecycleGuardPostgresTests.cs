using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Folio.Ecrf;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// The form lifecycle over the real kernel host on PostgreSQL (CAD-3301): a change planned on an older revision is
/// refused, an approval or withdrawal commits its signature, state and consequences together or not at all, and a
/// withdrawn version is no longer selected for new forms. Forms belong to the protocol version that designs them, so
/// their lifecycle is the version's (spec §6.2, §7.1).
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelFormLifecycleGuardPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>, IDisposable
{
    private const string Designer = "designer@form-lifecycle.test";
    private const string SecondDesigner = "designer.two@form-lifecycle.test";
    private const string Approver = "approver@form-lifecycle.test";
    private const string SecondApprover = "approver.two@form-lifecycle.test";
    private const string BaseForm = "F.VS";

    private const string BaseOdm = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ODM xmlns="http://www.cdisc.org/ns/odm/v1.3" FileOID="ODM.GUARD.1" FileType="Snapshot" ODMVersion="1.3.2" CreationDateTime="2026-03-01T00:00:00Z">
          <Study OID="S.GUARD">
            <GlobalVariables>
              <StudyName>Form Lifecycle Study</StudyName>
              <StudyDescription>Integration</StudyDescription>
              <ProtocolName>GUARD-101</ProtocolName>
            </GlobalVariables>
            <MetaDataVersion OID="MDV.1" Name="v1">
              <Protocol>
                <StudyEventRef StudyEventOID="SE.SCR" OrderNumber="1" Mandatory="Yes"/>
              </Protocol>
              <StudyEventDef OID="SE.SCR" Name="Screening" Repeating="No" Type="Scheduled">
                <FormRef FormOID="F.VS" OrderNumber="1" Mandatory="Yes"/>
              </StudyEventDef>
              <FormDef OID="F.VS" Name="Vital Signs" Repeating="No">
                <ItemGroupRef ItemGroupOID="IG.VS" OrderNumber="1" Mandatory="Yes"/>
              </FormDef>
              <ItemGroupDef OID="IG.VS" Name="Vitals" Repeating="No">
                <ItemRef ItemOID="IT.SYS" OrderNumber="1" Mandatory="Yes"/>
              </ItemGroupDef>
              <ItemDef OID="IT.SYS" Name="SYSBP" DataType="integer">
                <Alias Context="prompt" Name="Systolic Blood Pressure"/>
                <Alias Context="CDASH" Name="extCodeID: C25298"/>
              </ItemDef>
            </MetaDataVersion>
          </Study>
        </ODM>
        """;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly KernelCollectionScenario _scenario = new(fixture);
    private readonly SendGate _gate = new();
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose()
    {
        _host?.Dispose();
        _gate.Dispose();
    }

    [Fact(DisplayName = "TwoPeopleEditOneDraftAtOnce_FirstEditIsKept_SecondIsRefused")]
    public async Task TwoPeopleEditOneDraftAtOnceFirstEditIsKeptSecondIsRefused()
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var draft = await ImportBaseAsync(study, ct);
        using var first = Client(study, Designer);
        using var second = Client(study, SecondDesigner);
        var templates = await TemplatesAsync(first, ct);

        // Both requests read the same draft and plan their merge before either one is written.
        _gate.HoldUntil<ImportProtocolDraft>(2);
        var responses = await Task.WhenAll(
            first.SendAsync(Import(study, new { template_ids = new[] { templates["DM"] } }), ct),
            second.SendAsync(Import(study, new { template_ids = new[] { templates["AE"] } }), ct));

        responses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await CodeAsync(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict), ct)).Should().Be(KernelErrors.ConcurrencyConflict.Code);

        // The refused person loads the draft again and repeats the edit: nobody's form is lost.
        var kept = await FormsAsync(study, draft, ct);
        kept.Should().HaveCount(2).And.Contain(BaseForm);
        _gate.Open();
        var (retry, template) = responses[0].StatusCode == HttpStatusCode.Conflict ? (first, templates["DM"]) : (second, templates["AE"]);
        await ExpectAsync(retry, Import(study, new { template_ids = new[] { template } }), HttpStatusCode.OK, ct);
        (await FormsAsync(study, draft, ct)).Should().HaveCount(3).And.Contain(kept);
    }

    [Fact(DisplayName = "ImportNamingTheRevisionItWasPlannedOn_IsRefusedOnceTheDraftHasMoved")]
    public async Task ImportNamingTheRevisionItWasPlannedOnIsRefusedOnceTheDraftHasMoved()
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var draft = await ImportBaseAsync(study, ct);
        using var designer = Client(study, Designer);
        var templates = await TemplatesAsync(designer, ct);
        var loaded = await PinnedAsync(study, draft, ct);

        await ExpectAsync(designer, Import(study, new { template_ids = new[] { templates["DM"] } }), HttpStatusCode.OK, ct);
        await ExpectConflictAsync(designer, Import(study, new { template_ids = new[] { templates["AE"] }, expected_version_ref = loaded }), ct);

        (await FormsAsync(study, draft, ct)).Should().HaveCount(2);
        await ExpectAsync(
            designer,
            Import(study, new { template_ids = new[] { templates["AE"] }, expected_version_ref = await PinnedAsync(study, draft, ct) }),
            HttpStatusCode.OK,
            ct);
    }

    [Fact(DisplayName = "SubmittingADraftSomeoneElseChanged_IsRefused_AndLeavesItADraft")]
    public async Task SubmittingADraftSomeoneElseChangedIsRefusedAndLeavesItADraft()
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var draft = await ImportBaseAsync(study, ct);
        using var designer = Client(study, Designer);
        using var second = Client(study, SecondDesigner);
        var loaded = await PinnedAsync(study, draft, ct);
        await ExpectAsync(second, Import(study, new { template_ids = new[] { (await TemplatesAsync(second, ct))["AE"] } }), HttpStatusCode.OK, ct);

        await ExpectConflictAsync(designer, Transition(loaded, "submit-for-review"), ct);

        (await StatusAsync(study, draft, ct)).Should().Be(ProtocolVersionStatus.Draft);
        await ExpectAsync(designer, Transition(await PinnedAsync(study, draft, ct), "submit-for-review"), HttpStatusCode.OK, ct);
    }

    [Theory(DisplayName = "ReviewDecisionOnARevisionThatHasMoved_IsRefused_AndSignsNothing")]
    [InlineData("return-to-draft")]
    [InlineData("approve")]
    [InlineData("withdraw")]
    public async Task ReviewDecisionOnARevisionThatHasMovedIsRefusedAndSignsNothing(string decision)
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var version = await ImportBaseAsync(study, ct);
        using var designer = Client(study, Designer);
        using var approver = Client(study, Approver);
        await ExpectAsync(designer, Transition(Ref(version), "submit-for-review"), HttpStatusCode.OK, ct);
        var reviewed = await PinnedAsync(study, version, ct);

        // While the approver reads, the version goes back to draft, gains a form and returns to review.
        await ExpectAsync(approver, Transition(Ref(version), "return-to-draft"), HttpStatusCode.OK, ct);
        await ExpectAsync(designer, Import(study, new { template_ids = new[] { (await TemplatesAsync(designer, ct))["AE"] } }), HttpStatusCode.OK, ct);
        await ExpectAsync(designer, Transition(Ref(version), "submit-for-review"), HttpStatusCode.OK, ct);

        await ExpectConflictAsync(approver, Decide(reviewed, decision, Approver), ct);

        (await StatusAsync(study, version, ct)).Should().Be(ProtocolVersionStatus.InReview);
        (await SignaturesAsync(study, version, ct)).Should().BeEmpty("a refused decision leaves no signature behind");
        await ExpectAsync(approver, Decide(await PinnedAsync(study, version, ct), decision, Approver), HttpStatusCode.OK, ct);
    }

    [Fact(DisplayName = "TwoPeopleApproveOneRevisionAtOnce_OneApprovalStands_WithOneSignature")]
    [KernelRule("K-TX-1")]
    public async Task TwoPeopleApproveOneRevisionAtOnceOneApprovalStandsWithOneSignature()
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var version = await InReviewAsync(study, ct);
        using var first = Client(study, Approver);
        using var second = Client(study, SecondApprover);
        var reviewed = await PinnedAsync(study, version, ct);

        _gate.HoldUntil<ApproveProtocolVersion>(2);
        var responses = await Task.WhenAll(
            first.SendAsync(Decide(reviewed, "approve", Approver), ct),
            second.SendAsync(Decide(reviewed, "approve", SecondApprover), ct));

        responses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        var signature = (await SignaturesAsync(study, version, ct)).Should().ContainSingle("only the approval that stands is signed").Subject;
        signature.Signer.Should().Be(responses[0].StatusCode == HttpStatusCode.OK ? Approver : SecondApprover);
        (await CodeAsync(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict), ct)).Should().Be(KernelErrors.ConcurrencyConflict.Code);
        (await TrainingGatesAsync(study, version, ct)).Should().Be(6);
    }

    [Fact(DisplayName = "ApprovingAndReturningOneRevisionAtOnce_KeepsExactlyOneDecision")]
    [KernelRule("K-TX-1")]
    public async Task ApprovingAndReturningOneRevisionAtOnceKeepsExactlyOneDecision()
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var version = await InReviewAsync(study, ct);
        using var first = Client(study, Approver);
        using var second = Client(study, SecondApprover);
        var reviewed = await PinnedAsync(study, version, ct);

        // The return commits while the approval is on its way to the kernel.
        _gate.HoldUntil<ApproveProtocolVersion>(2);
        var approving = first.SendAsync(Decide(reviewed, "approve", Approver), ct);
        await _gate.WaitForAsync(1, ct);
        await ExpectAsync(second, Transition(reviewed, "return-to-draft"), HttpStatusCode.OK, ct);
        _gate.Open();
        using var approved = await approving;

        approved.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await StatusAsync(study, version, ct)).Should().Be(ProtocolVersionStatus.Draft);
        (await SignaturesAsync(study, version, ct)).Should().BeEmpty("the approval that lost must not leave an Approved signature on a draft");
        (await CodeAsync(approved, ct)).Should().Be(KernelErrors.ConcurrencyConflict.Code);
    }

    [Theory(DisplayName = "ApprovalThatFailsPartWay_SavesNothing_AndTheSameRequestThenSucceeds")]
    [InlineData("protocol_versions")]
    [InlineData("qualification_requirements")]
    [KernelRule("K-TX-1")]
    [KernelRule("K-TX-3")]
    public async Task ApprovalThatFailsPartWaySavesNothingAndTheSameRequestThenSucceeds(string failingTable)
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var version = await InReviewAsync(study, ct);
        using var approver = Client(study, Approver);
        var reviewed = await PinnedAsync(study, version, ct);
        var key = KernelProtocolScenario.Key();

        await using (await RefuseWritesAsync(failingTable, study.Tenant, ct))
        {
            await ExpectFailureAsync(approver, Decide(reviewed, "approve", Approver, key), ct);
        }

        (await StatusAsync(study, version, ct)).Should().Be(ProtocolVersionStatus.InReview);
        (await SignaturesAsync(study, version, ct)).Should().BeEmpty("a failed approval leaves no Approved signature");
        (await TrainingGatesAsync(study, version, ct)).Should().Be(0);

        await ExpectAsync(approver, Decide(reviewed, "approve", Approver, key), HttpStatusCode.OK, ct);
        await ExpectAsync(approver, Decide(reviewed, "approve", Approver, key), HttpStatusCode.OK, ct);
        (await StatusAsync(study, version, ct)).Should().Be(ProtocolVersionStatus.Approved);
        (await SignaturesAsync(study, version, ct)).Should().ContainSingle();
        (await TrainingGatesAsync(study, version, ct)).Should().Be(6);
    }

    [Theory(DisplayName = "WithdrawalThatFailsPartWay_SavesNothing_AndTheSameRequestThenSucceeds")]
    [InlineData("protocol_versions")]
    [InlineData("effectivities")]
    [KernelRule("K-TX-1")]
    [KernelRule("K-TX-3")]
    public async Task WithdrawalThatFailsPartWaySavesNothingAndTheSameRequestThenSucceeds(string failingTable)
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var version = await _scenario.EffectiveVersionAsync(study.Tenant, study.Id, ct);
        using var approver = Client(study, Approver);
        var approved = await PinnedAsync(study, version, ct);
        var key = KernelProtocolScenario.Key();

        await using (await RefuseWritesAsync(failingTable, study.Tenant, ct))
        {
            await ExpectFailureAsync(approver, Decide(approved, "withdraw", Approver, key), ct);
        }

        (await StatusAsync(study, version, ct)).Should().Be(ProtocolVersionStatus.Approved);
        (await SignaturesAsync(study, version, ct)).Should().NotContain(s => s.Meaning == AttestationMeaning.Withdrawn);
        (await EffectivityStatusesAsync(study, version, ct)).Should().Equal(EffectivityStatus.Effective);

        await ExpectAsync(approver, Decide(approved, "withdraw", Approver, key), HttpStatusCode.OK, ct);
        await ExpectAsync(approver, Decide(approved, "withdraw", Approver, key), HttpStatusCode.OK, ct);
        (await StatusAsync(study, version, ct)).Should().Be(ProtocolVersionStatus.Withdrawn);
        (await EffectivityStatusesAsync(study, version, ct)).Should().Equal(EffectivityStatus.Withdrawn);
    }

    [Fact(DisplayName = "WithdrawnVersion_IsNotSelectedForNewForms_ButItsHistoryAndOpenFormsRemain")]
    [KernelRule("K-TIME-4")]
    public async Task WithdrawnVersionIsNotSelectedForNewFormsButItsHistoryAndOpenFormsRemain()
    {
        var ct = Begin();
        var study = await NewStudyAsync(ct);
        var version = await _scenario.EffectiveVersionAsync(study.Tenant, study.Id, ct);
        var studySite = await _scenario.Observations.AddStudySiteAsync(study.Tenant, study.Id, ct);
        var secondSite = await _scenario.Observations.AddStudySiteAsync(study.Tenant, study.Id, ct);
        var subject = new KernelObservationScenario.Subject(
            study.Tenant, study.Id, studySite, await _scenario.Observations.ScreenAsync(study.Tenant, studySite, ct));
        var beforeWithdrawal = _scenario.Tick();
        var open = await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), beforeWithdrawal), ct);

        using var approver = Client(study, Approver);
        await ExpectAsync(approver, Decide(await PinnedAsync(study, version, ct), "withdraw", Approver), HttpStatusCode.OK, ct);
        fixture.Clock.Set(SystemClock.Instance.UtcNow.AddSeconds(5));

        var refused = await fixture.Sender.SendAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), cancellationToken: ct);
        (refused.Error?.Code).Should().Be(CollectionErrors.NoGoverningVersion.Code, "a withdrawn version opens no new form");
        var activation = await fixture.Sender.SendAsync(
            new ActivateStudySite(study.Tenant, secondSite, KernelProtocolScenario.Key(), "Activate the second site"), cancellationToken: ct);
        (activation.Error?.Code).Should().Be(EffectivityErrors.NoEffectiveVersion.Code, "a withdrawn version activates no site");

        // What was collected and what was in force stays: the open form saves, and a visit made before the withdrawal can still be entered.
        await _scenario.Protocol.OkAsync(
            Save(new Form(subject, version, open.CollectionInstanceId), Value(Systolic, Mmhg(121)), Value(Diastolic, Mmhg(79))), ct);
        var late = await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), beforeWithdrawal), ct);
        late.ProtocolVersionId.Should().Be(version);
        var asOfVisit = await fixture.Effectivity.EffectiveAtAsync(study.Tenant, studySite, beforeWithdrawal, fixture.Clock.UtcNow, ct);
        asOfVisit.Should().ContainSingle(v => v.ProtocolVersionId == version);
        (await fixture.Effectivity.EffectiveAtAsync(study.Tenant, studySite, fixture.Clock.UtcNow, fixture.Clock.UtcNow, ct)).Should().BeEmpty();
    }

    private CancellationToken Begin()
    {
        fixture.SkipIfUnavailable();

        // The host runs on the real clock; the fixture's scenarios happen in the hour before.
        fixture.Clock.Set(SystemClock.Instance.UtcNow.AddHours(-1));
        return TestContext.Current.CancellationToken;
    }

    private async Task<StudyUnderTest> NewStudyAsync(CancellationToken ct)
    {
        var code = $"T-FLG-{Guid.NewGuid():N}"[..17];
        var tenant = TenantId.New();
        await _scenario.Protocol.OkAsync(new ProvisionTenant(tenant, code, "Form Lifecycle Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.Protocol.NewStudyAsync(tenant, ct);
        await GrantAsync(
            tenant,
            "FORM_DESIGNER",
            ["concept.define", "code_system.register", "code_system.import_version", "protocol.draft", "protocol.revise_draft", "protocol.submit_for_review", "protocol.return_to_draft", "protocol.amend"],
            [Designer, SecondDesigner],
            ct);
        await GrantAsync(
            tenant,
            "FORM_APPROVER",
            ["protocol.approve", "protocol.withdraw", "protocol.return_to_draft", "attestation.sign", "qualification_requirement.define"],
            [Approver, SecondApprover],
            ct);
        await using var db = fixture.CreateContext(tenant);
        return new StudyUnderTest(tenant, code, study, await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.StudyCode).SingleAsync(ct));
    }

    private async Task GrantAsync(TenantId tenant, string roleCode, string[] capabilities, string[] people, CancellationToken ct)
    {
        var role = await _scenario.Protocol.OkAsync(
            new DefineRole(tenant, RoleId.New(), roleCode, roleCode, capabilities, KernelProtocolScenario.Key(), "Define the test role"), ct);
        foreach (var person in people)
        {
            await _scenario.Protocol.OkAsync(
                new IssueGrant(tenant, GrantId.New(), Actor.Person(person), null, role.RoleId, AuthorityScope.Tenant(), _scenario.Tick(), null, false, KernelProtocolScenario.Key(), "Grant the test role"),
                ct);
        }
    }

    private async Task<ProtocolVersionId> ImportBaseAsync(StudyUnderTest study, CancellationToken ct)
    {
        using var designer = Client(study, Designer);
        await ExpectAsync(
            designer,
            Import(study, new { format = "odm_xml", file_name = "vitals.xml", content = BaseOdm }),
            HttpStatusCode.Created,
            ct);
        await using var db = fixture.CreateContext(study.Tenant);
        return await db.ProtocolVersions.AsNoTracking().Where(v => v.StudyId == study.Id).Select(v => v.Id).SingleAsync(ct);
    }

    private async Task<ProtocolVersionId> InReviewAsync(StudyUnderTest study, CancellationToken ct)
    {
        var version = await ImportBaseAsync(study, ct);
        using var designer = Client(study, Designer);
        await ExpectAsync(designer, Transition(Ref(version), "submit-for-review"), HttpStatusCode.OK, ct);
        return version;
    }

    private static async Task<Dictionary<string, string>> TemplatesAsync(HttpClient client, CancellationToken ct)
    {
        var templates = await client.GetFromJsonAsync<JsonElement>("/api/v1/kernel/protocol-templates", ct);
        return templates.EnumerateArray()
            .Where(t => t.GetProperty("file_name").GetString() is "DM_XML.xml" or "AE_XML.xml")
            .ToDictionary(t => t.GetProperty("file_name").GetString()![..2], t => t.GetProperty("id").GetString()!, StringComparer.Ordinal);
    }

    private static string Ref(ProtocolVersionId version) => NodeRef.For(version).ToString();

    /// <summary>The version's reference pinned to the revision it has now, which is what a person has loaded.</summary>
    private async Task<string> PinnedAsync(StudyUnderTest study, ProtocolVersionId version, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(study.Tenant);
        return NodeRef.For(version, await db.ProtocolVersions.AsNoTracking().Where(v => v.Id == version).Select(v => v.VersionIndex).SingleAsync(ct)).ToString();
    }

    private async Task<ProtocolVersionStatus> StatusAsync(StudyUnderTest study, ProtocolVersionId version, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(study.Tenant);
        return await db.ProtocolVersions.AsNoTracking().Where(v => v.Id == version).Select(v => v.Status).SingleAsync(ct);
    }

    private async Task<IReadOnlyList<string>> FormsAsync(StudyUnderTest study, ProtocolVersionId version, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(study.Tenant);
        var content = await db.ProtocolVersions.AsNoTracking().Where(v => v.Id == version).Select(v => v.Content).SingleAsync(ct);
        return [.. ProtocolDesignDocument.Read(content).Design!.CollectionSpecs.Select(s => s.Id)];
    }

    private async Task<IReadOnlyList<(AttestationMeaning Meaning, string Signer)>> SignaturesAsync(StudyUnderTest study, ProtocolVersionId version, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(study.Tenant);
        var rows = await db.Attestations.AsNoTracking()
            .Where(a => a.TargetKind == AttestationTarget.ProtocolVersionKind && a.TargetId == version.Value)
            .Select(a => new { a.Meaning, a.ActorId })
            .ToListAsync(ct);
        return [.. rows.Select(r => (r.Meaning, r.ActorId))];
    }

    private async Task<int> TrainingGatesAsync(StudyUnderTest study, ProtocolVersionId version, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(study.Tenant);
        return await db.QualificationRequirements.AsNoTracking().CountAsync(r => r.ProtocolVersionId == version, ct);
    }

    private async Task<IReadOnlyList<EffectivityStatus>> EffectivityStatusesAsync(StudyUnderTest study, ProtocolVersionId version, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(study.Tenant);
        return await db.Effectivities.AsNoTracking().Where(e => e.ProtocolVersionId == version).Select(e => e.Status).ToListAsync(ct);
    }

    /// <summary>Makes PostgreSQL refuse the tenant's writes to <paramref name="table"/> until disposed, as a failure part way through a save would.</summary>
    private async Task<IAsyncDisposable> RefuseWritesAsync(string table, TenantId tenant, CancellationToken ct)
    {
        var name = $"refuse_{Guid.NewGuid():N}";
        await AdminAsync(
            $"""
            CREATE FUNCTION {KernelDbContext.Schema}.{name}() RETURNS trigger LANGUAGE plpgsql AS $body$
            BEGIN
                IF NEW.tenant_id = '{tenant.Value:D}'::uuid THEN
                    RAISE EXCEPTION 'injected failure on {table}' USING ERRCODE = '58000';
                END IF;
                RETURN NEW;
            END $body$;
            CREATE TRIGGER {name} BEFORE INSERT OR UPDATE ON {KernelDbContext.Schema}.{table}
                FOR EACH ROW EXECUTE FUNCTION {KernelDbContext.Schema}.{name}();
            """,
            ct);
        return new Restore(() => AdminAsync(
            $"DROP TRIGGER {name} ON {KernelDbContext.Schema}.{table}; DROP FUNCTION {KernelDbContext.Schema}.{name}();", CancellationToken.None));
    }

    private async Task AdminAsync(string sql, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    private HttpClient Client(StudyUnderTest study, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.AddDeclaredKernelErrorsCheck();
                _gate.Wrap(services);
            }));
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: study.TenantCode));
    }

    private static HttpRequestMessage Import(StudyUnderTest study, object body) =>
        Request($"studies/{study.Code}/protocol-imports", body, KernelProtocolScenario.Key());

    private static HttpRequestMessage Transition(string versionRef, string transition) =>
        Request($"protocol-versions/{versionRef}/{transition}", null, KernelProtocolScenario.Key());

    /// <summary>A review decision by <paramref name="signer"/>, with a fresh step-up token when the decision is signed.</summary>
    private static HttpRequestMessage Decide(string versionRef, string decision, string signer, string? key = null)
    {
        var request = Request($"protocol-versions/{versionRef}/{decision}", new { }, key ?? KernelProtocolScenario.Key());
        var token = decision switch
        {
            "approve" => TestSecurityContext.CreateSigToken(
                signer,
                KernelProtocolGovernanceEndpoints.ApproveProtocolVersionAction(versionRef),
                KernelProtocolGovernanceEndpoints.ApproveProtocolVersionSemanticAction),
            "withdraw" => TestSecurityContext.CreateSigToken(
                signer,
                KernelProtocolGovernanceEndpoints.WithdrawProtocolVersionAction(versionRef),
                KernelProtocolGovernanceEndpoints.WithdrawProtocolVersionSemanticAction),
            _ => null,
        };
        if (token is not null)
        {
            request.Headers.Add(GatewayHeaders.SigToken, token);
        }

        return request;
    }

    private static HttpRequestMessage Request(string path, object? body, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/kernel/{path}", UriKind.Relative))
        {
            Content = body is null ? null : JsonContent.Create(body, options: Json),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add(GatewayHeaders.ChangeReason, "Form lifecycle integration test");
        return request;
    }

    private static async Task ExpectAsync(HttpClient client, HttpRequestMessage request, HttpStatusCode expected, CancellationToken ct)
    {
        using (request)
        using (var response = await client.SendAsync(request, ct))
        {
            response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync(ct));
        }
    }

    private static async Task ExpectConflictAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
    {
        using (request)
        using (var response = await client.SendAsync(request, ct))
        {
            response.StatusCode.Should().Be(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(ct));
            (await CodeAsync(response, ct)).Should().Be(KernelErrors.ConcurrencyConflict.Code);
        }
    }

    private static async Task ExpectFailureAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
    {
        using (request)
        using (var response = await client.SendAsync(request, ct))
        {
            ((int)response.StatusCode).Should().BeGreaterThanOrEqualTo(500, await response.Content.ReadAsStringAsync(ct));
        }
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private sealed record StudyUnderTest(TenantId Tenant, string TenantCode, StudyId Id, string Code);

    private sealed class Restore(Func<Task> restore) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await restore();
    }

    /// <summary>
    /// Holds each command of one type just before the host's sender runs it until the expected number have arrived, so
    /// that requests which each read the same state meet at the write.
    /// </summary>
    private sealed class SendGate : IDisposable
    {
        private readonly SemaphoreSlim _arrived = new(0);
        private Type? _type;
        private int _expected;
        private int _count;
        private TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void HoldUntil<TCommand>(int arrivals)
        {
            _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _count = 0;
            _expected = arrivals;
            _type = typeof(TCommand);
        }

        public async Task WaitForAsync(int arrivals, CancellationToken ct)
        {
            for (var i = 0; i < arrivals; i++)
            {
                (await _arrived.WaitAsync(TimeSpan.FromMinutes(1), ct)).Should().BeTrue("the command must reach the kernel");
            }
        }

        public void Open()
        {
            _type = null;
            _open.TrySetResult();
        }

        public void Dispose()
        {
            _open.TrySetResult();
            _arrived.Dispose();
        }

        public void Wrap(IServiceCollection services)
        {
            var inner = services.Last(d => d.ServiceType == typeof(IKernelCommandSender));
            services.Remove(inner);
            services.Add(new ServiceDescriptor(
                typeof(IKernelCommandSender),
                provider => new GatedSender(this, (IKernelCommandSender)inner.ImplementationFactory!(provider)),
                inner.Lifetime));
        }

        private async Task ArriveAsync(Type command, CancellationToken ct)
        {
            if (command != _type)
            {
                return;
            }

            _arrived.Release();
            if (Interlocked.Increment(ref _count) >= _expected)
            {
                _open.TrySetResult();
            }

            await _open.Task.WaitAsync(TimeSpan.FromMinutes(1), ct);
        }

        private sealed class GatedSender(SendGate gate, IKernelCommandSender inner) : IKernelCommandSender
        {
            public async Task<CommandResult<TResult>> SendAsync<TResult>(
                ICommand<TResult> command, CommandMetadata? metadata = null, CancellationToken cancellationToken = default)
            {
                ArgumentNullException.ThrowIfNull(command);
                await gate.ArriveAsync(command.GetType(), cancellationToken);
                return await inner.SendAsync(command, metadata, cancellationToken);
            }
        }
    }
}
