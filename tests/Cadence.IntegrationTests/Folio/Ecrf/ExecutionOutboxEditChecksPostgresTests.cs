using System;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Execution;
using Cadence.IntegrationTests.Kernel;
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

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.Folio.Ecrf;

/// <summary>
/// End-to-end PostgreSQL integration tests for pre-commit form preview (<c>POST /api/v1/execution/forms/{formId}/preview</c>),
/// post-commit outbox collection edit checks (<c>EvaluateEditChecksOnCollectionChanged</c>), idempotent replay, automatic
/// discrepancy query closure on resolution, and <c>CollectionItem.Admits</c> enforcement on <c>CorrectObservation</c>.
/// </summary>
[Collection(ExecutionFormMemoryQuotaCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ExecutionOutboxEditChecksPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>, IDisposable
{
    private const string Crc = "crc@edit-checks.test";
    private const string Investigator = "pi@edit-checks.test";
    private const string Monitor = "cra@edit-checks.test";
    private const string DataManager = "dm@edit-checks.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly KernelCollectionScenario _scenario = new(fixture);
    private ExecutionFormProjectionPerfPostgresTests.DelegatingRecordsSpy? _recordsSpy;
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact(DisplayName = "PreviewSaveReplayAndClear_PreviewsWithoutWrites_OpensIdempotentAutoQuery_AndClosesWhenCleared")]
    [KernelRule("K-RULE-3")]
    [KernelRule("K-FIND-1")]
    public async Task PreviewSaveReplayAndClearPreviewsWithoutWritesOpensIdempotentAutoQueryAndClosesWhenCleared()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, _, form) = await SeedStudyWithPinnedRulePackAsync(ct);
        await RelayAsync(ct);

        using var crc = Client(code, Crc);
        using var pi = Client(code, Investigator);
        using var monitor = Client(code, Monitor);

        // Site coordinator cannot sign; Principal Investigator can sign.
        var crcFormView = await SendAsync<FormResponse>(crc, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}", null, null, HttpStatusCode.OK, ct);
        crcFormView.CanSign.Should().BeFalse();
        var piFormView = await SendAsync<FormResponse>(pi, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}", null, null, HttpStatusCode.OK, ct);
        piFormView.CanSign.Should().BeTrue();

        int auditsBeforePreview;
        int runsBeforePreview;
        await using (var db = fixture.CreateAdminContext())
        {
            auditsBeforePreview = await db.ProvenanceActivities.CountAsync(a => a.TenantId == tenant, ct);
            runsBeforePreview = await db.Set<ValidationRun>().CountAsync(r => r.TenantId == tenant, ct);
        }

        // 1. Pre-commit preview returns item-level warnings with zero writes or audit entries.
        var preview = await SendAsync<FormPreviewResponse>(
            crc,
            HttpMethod.Post,
            $"{FormEndpoints.RoutePrefix}/{form:D}/preview",
            reason: null,
            new
            {
                values = new object[]
                {
                    new { item_id = Systolic, value = new { type = "quantity", value = 240m, unit = "mm[Hg]" } },
                    new { item_id = Diastolic, value = new { type = "quantity", value = 85m, unit = "mm[Hg]" } },
                },
            },
            HttpStatusCode.OK,
            ct);
        preview.Warnings.Should().ContainSingle(w => w.RuleId == "VS_SBP_HIGH" && w.ItemId == Systolic);

        await using (var db = fixture.CreateAdminContext())
        {
            (await db.ProvenanceActivities.CountAsync(a => a.TenantId == tenant, ct)).Should().Be(auditsBeforePreview);
            (await db.Set<ValidationRun>().CountAsync(r => r.TenantId == tenant, ct)).Should().Be(runsBeforePreview);
            (await db.Observations.CountAsync(o => o.TenantId == tenant, ct)).Should().Be(0);
        }

        // 2. Saving out-of-range values commits immediately (K-RULE-3).
        var saved = await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            SaveReason,
            new
            {
                values = new object[]
                {
                    new { item_id = Systolic, value = new { type = "quantity", value = 240m, unit = "mm[Hg]" }, expected_revision = 0 },
                    new { item_id = Diastolic, value = new { type = "quantity", value = 85m, unit = "mm[Hg]" }, expected_revision = 0 },
                },
            },
            HttpStatusCode.OK,
            ct);
        saved.Values.Should().HaveCount(2);
        saved.Form.Should().NotBeNull();
        saved.Form!.FormId.Should().Be(form);
        saved.Form.Version.Should().Be(saved.Version);
        saved.Form.Complete.Should().BeTrue();
        saved.Form.CanSign.Should().BeFalse();
        var sbpObs = saved.Values.Single(v => v.ItemId == Systolic).ObservationId;

        // Outbox consumer evaluates study collections and opens one automated FormQuery.
        await RelayAsync(ct);

        var queriesAfterViolation = await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        var autoQuery = queriesAfterViolation.Should().ContainSingle().Subject;
        autoQuery.Status.Should().Be("open");
        autoQuery.ItemId.Should().Be(Systolic);
        autoQuery.RaisedBy.Should().Be($"svc:{EvaluateEditChecksOnCollectionChanged.Name}");

        // 3. Replaying outbox messages is idempotent: no duplicate validation runs or queries.
        await fixture.ExecuteAdminAsync(
            $"UPDATE kernel.outbox_messages SET dispatched_at = NULL WHERE tenant_id = '{tenant.Value:D}'", ct);
        await RelayAsync(ct);

        var queriesAfterReplay = await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        queriesAfterReplay.Should().ContainSingle(q => q.QueryId == autoQuery.QueryId);

        // Also raise a human monitor query on the same observation to ensure auto-closure leaves human queries open.
        var humanQuery = await SendAsync<FormQueryResponse>(
            monitor,
            HttpMethod.Post,
            $"{FormEndpoints.RoutePrefix}/{form:D}/queries",
            "Manual monitor check",
            new { observation_id = sbpObs, revision = 1, text = "Confirm cuff size used." },
            HttpStatusCode.Created,
            ct);

        // 4. Updating value into valid range resolves the finding and closes only the automated query.
        await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            "Corrected transcription error",
            new
            {
                values = new object[]
                {
                    new { item_id = Systolic, value = new { type = "quantity", value = 122m, unit = "mm[Hg]" }, expected_revision = 1 },
                },
            },
            HttpStatusCode.OK,
            ct);
        await RelayAsync(ct);

        var queriesAfterClear = await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        queriesAfterClear.Single(q => q.QueryId == autoQuery.QueryId).Should().Match<FormQueryResponse>(q =>
            q.Status == "closed" && q.Origin == "system");
        queriesAfterClear.Single(q => q.QueryId == humanQuery.QueryId).Should().Match<FormQueryResponse>(q =>
            q.Status == "answered" && q.Origin == "manual" && q.OwnerRole == "monitor" && q.LastAnsweredBy == Crc);

        var findingsResponse = await SendAsync<JsonElement>(
            monitor, HttpMethod.Get, $"/api/v1/kernel/studies/study:{study.Value:D}/validation/findings", null, null, HttpStatusCode.OK, ct);
        findingsResponse.GetProperty("findings").EnumerateArray()
            .Should().ContainSingle(f => f.GetProperty("rule_id").GetString() == "VS_SBP_HIGH" && f.GetProperty("status").GetString() == "Resolved");
    }

    [Fact(DisplayName = "CorrectObservation_OnNotAskedQuantityItem_ExposesExpectedUnitAndRejectsTextValue")]
    public async Task CorrectObservationOnNotAskedQuantityItemExposesExpectedUnitAndRejectsTextValue()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, _, enrollment, form) = await SeedStudyWithPinnedRulePackAsync(ct);
        await RelayAsync(ct);

        using var crc = Client(code, Crc);
        using var pi = Client(code, Investigator);
        using var monitor = Client(code, Monitor);

        // Monitor raises a query on blank Systolic item -> creates NotAsked observation at revision 1.
        var raised = await SendAsync<FormQueryResponse>(
            monitor,
            HttpMethod.Post,
            $"{FormEndpoints.RoutePrefix}/{form:D}/queries",
            "Blank required item",
            new { item_id = Systolic, text = "Systolic BP is missing." },
            HttpStatusCode.Created,
            ct);

        var obsDetail = await SendAsync<JsonElement>(
            pi, HttpMethod.Get, $"/api/v1/kernel/observations/observation:{raised.ObservationId:D}", null, null, HttpStatusCode.OK, ct);
        obsDetail.GetProperty("expected_value_kind").GetString().Should().Be("Quantity");
        obsDetail.GetProperty("expected_unit").GetString().Should().Be("mm[Hg]");
        obsDetail.GetProperty("item_id").GetString().Should().Be(Systolic);

        // Attempting to correct NotAsked quantity item with plain text is rejected with 422 K.Collection.ValuesInvalid.
        using (var rejected = await pi.SendAsync(
            Request(
                HttpMethod.Post,
                $"/api/v1/kernel/observations/observation:{raised.ObservationId:D}/corrections",
                "Attempted text correction",
                new
                {
                    enrollment_ref = $"enrollment:{enrollment.Value:D}",
                    value = new { type = "text", value = "one twenty" },
                    expected_version = 1,
                }),
            ct))
        {
            rejected.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            using var problem = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync(ct));
            problem.RootElement.GetProperty("code").GetString().Should().Be(CollectionErrors.ValuesInvalid.Code);
        }

        // Correcting with a valid quantity in mm[Hg] succeeds and auto-answers the open manual query on relay.
        var corrected = await SendAsync<JsonElement>(
            pi,
            HttpMethod.Post,
            $"/api/v1/kernel/observations/observation:{raised.ObservationId:D}/corrections",
            "Entered verified systolic BP",
            new
            {
                enrollment_ref = $"enrollment:{enrollment.Value:D}",
                value = new { type = "quantity", value = 124m, unit = "mm[Hg]" },
                expected_version = 1,
            },
            HttpStatusCode.OK,
            ct);
        corrected.GetProperty("revision").GetInt32().Should().Be(2);
        await RelayAsync(ct);

        var queriesAfterStandaloneCorrection = await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        queriesAfterStandaloneCorrection.Single(q => q.QueryId == raised.QueryId).Should().Match<FormQueryResponse>(q =>
            q.Status == "answered" && q.Origin == "manual" && q.OwnerRole == "monitor" && q.LastAnsweredBy == Investigator);

        // Editing the form later preserves the quantity unit without errors.
        var editedForm = await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            "Follow-up cuff check",
            new
            {
                values = new object[]
                {
                    new { item_id = Systolic, value = new { type = "quantity", value = 128m, unit = "mm[Hg]" }, expected_revision = 2 },
                },
            },
            HttpStatusCode.OK,
            ct);
        editedForm.Values.Should().ContainSingle(v => v.ItemId == Systolic && v.Revision == 3);
        var reloadedForm = await SendAsync<FormResponse>(
            crc, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}", null, null, HttpStatusCode.OK, ct);
        var sbpAfterEdit = reloadedForm.Items.Single(v => v.ItemId == Systolic);
        sbpAfterEdit.Revision.Should().Be(3);
        (sbpAfterEdit.Value as QuantityValue)!.Unit.Should().Be("mm[Hg]");
    }

    [Fact(DisplayName = "FormAndObservationEndpoints_HydrateCodelistOptions_AndRejectInvalidCodesWith422")]
    public async Task FormAndObservationEndpointsHydrateCodelistOptionsAndRejectInvalidCodesWith422()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, _, enrollment, form) = await SeedStudyWithPinnedRulePackAsync(ct);
        await RelayAsync(ct);

        using var crc = Client(code, Crc);
        using var pi = Client(code, Investigator);

        var loadedForm = await SendAsync<FormResponse>(
            crc, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}", null, null, HttpStatusCode.OK, ct);
        var posItem = loadedForm.Items.Single(i => i.ItemId == Position);
        posItem.CodeSystemVersionId.Should().NotBeNull();
        posItem.Codelist.Should().Be(PositionCodelist);
        posItem.CodelistOptions.Should().NotBeNull();
        posItem.CodelistOptions!.Select(o => o.Code).Should().Equal("SITTING", "SUPINE");
        var csVersionId = posItem.CodeSystemVersionId!.Value;

        // Saving a code outside the item's codelist returns HTTP 422 K.Collection.ValuesInvalid.
        using (var rejectedSave = await crc.SendAsync(
            Request(
                HttpMethod.Put,
                $"{FormEndpoints.RoutePrefix}/{form:D}/values",
                "Invalid coded entry",
                new
                {
                    values = new object[]
                    {
                        new
                        {
                            item_id = Position,
                            value = new { type = "coded", code_system_version_id = csVersionId, code = "Y" },
                            expected_revision = 0,
                        },
                    },
                }),
            ct))
        {
            rejectedSave.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            using var problem = JsonDocument.Parse(await rejectedSave.Content.ReadAsStringAsync(ct));
            problem.RootElement.GetProperty("code").GetString().Should().Be(CollectionErrors.ValuesInvalid.Code);
            problem.RootElement.GetProperty("errors").TryGetProperty(Position, out _).Should().BeTrue();
        }

        // Saving a valid codelist code succeeds with HTTP 200.
        var saved = await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            "Recorded sitting position",
            new
            {
                values = new object[]
                {
                    new
                    {
                        item_id = Position,
                        value = new { type = "coded", code_system_version_id = csVersionId, code = "SITTING" },
                        expected_revision = 0,
                    },
                },
            },
            HttpStatusCode.OK,
            ct);
        var posObsId = saved.Values.Single(v => v.ItemId == Position).ObservationId;
        await RelayAsync(ct);

        // Observation GET hydrates expected_codelist and expected_codelist_options.
        var obsDetail = await SendAsync<JsonElement>(
            pi, HttpMethod.Get, $"/api/v1/kernel/observations/observation:{posObsId:D}", null, null, HttpStatusCode.OK, ct);
        obsDetail.GetProperty("expected_value_kind").GetString().Should().Be("Coded");
        obsDetail.GetProperty("expected_codelist").GetString().Should().Be(PositionCodelist);
        obsDetail.GetProperty("expected_codelist_options").EnumerateArray()
            .Select(o => o.GetProperty("code").GetString())
            .Should().Equal("SITTING", "SUPINE");

        // Observation correction rejects out-of-codelist code with HTTP 422 and accepts a valid codelist code.
        using (var rejectedCorrection = await pi.SendAsync(
            Request(
                HttpMethod.Post,
                $"/api/v1/kernel/observations/observation:{posObsId:D}/corrections",
                "Invalid coded correction",
                new
                {
                    enrollment_ref = $"enrollment:{enrollment.Value:D}",
                    value = new { type = "coded", code_system_version_id = csVersionId, code = "Y" },
                    expected_version = 1,
                }),
            ct))
        {
            rejectedCorrection.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            using var problem = JsonDocument.Parse(await rejectedCorrection.Content.ReadAsStringAsync(ct));
            problem.RootElement.GetProperty("code").GetString().Should().Be(CollectionErrors.ValuesInvalid.Code);
        }

        var corrected = await SendAsync<JsonElement>(
            pi,
            HttpMethod.Post,
            $"/api/v1/kernel/observations/observation:{posObsId:D}/corrections",
            "Corrected to supine",
            new
            {
                enrollment_ref = $"enrollment:{enrollment.Value:D}",
                value = new { type = "coded", code_system_version_id = csVersionId, code = "SUPINE" },
                expected_version = 1,
            },
            HttpStatusCode.OK,
            ct);
        corrected.GetProperty("revision").GetInt32().Should().Be(2);
        await RelayAsync(ct);
    }

    [Fact(DisplayName = "OdmImportApprovePinAndObservationCorrection_CompilesRulePack_AndEvaluatesOnObservationCorrected")]
    public async Task OdmImportApprovePinAndObservationCorrectionCompilesRulePackAndEvaluatesOnObservationCorrected()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, study, enrollment, form) = await SeedStudyWithPinnedRulePackAsync(ct);
        await RelayAsync(ct);

        using var crc = Client(code, Crc);
        using var pi = Client(code, Investigator);
        using var monitor = Client(code, Monitor);
        using var dm = Client(code, DataManager);

        const string odmXml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <ODM xmlns="http://www.cdisc.org/ns/odm/v1.3" ODMVersion="1.3.2" FileType="Snapshot" FileOID="ODM-EC-1" CreationDateTime="2026-01-01T00:00:00Z">
              <Study OID="S.EC">
                <GlobalVariables>
                  <StudyName>ODM Edit Check Import</StudyName>
                  <StudyDescription>ODM rule compilation</StudyDescription>
                  <ProtocolName>ODM-EC</ProtocolName>
                </GlobalVariables>
                <MetaDataVersion OID="MDV.1" Name="v1">
                  <Protocol>
                    <StudyEventRef StudyEventOID="SE.W12" OrderNumber="1" Mandatory="Yes" />
                  </Protocol>
                  <StudyEventDef OID="SE.W12" Name="Week 12" Repeating="No" Type="Scheduled">
                    <FormRef FormOID="cs.vitals" OrderNumber="1" Mandatory="Yes" />
                    <FormRef FormOID="cs.ae" OrderNumber="2" Mandatory="No" />
                  </StudyEventDef>
                  <FormDef OID="cs.vitals" Name="Vital Signs" Repeating="No">
                    <ItemGroupRef ItemGroupOID="IG.VS" OrderNumber="1" Mandatory="Yes" />
                  </FormDef>
                  <FormDef OID="cs.ae" Name="Adverse Events" Repeating="No">
                    <ItemGroupRef ItemGroupOID="IG.AE" OrderNumber="1" Mandatory="No" />
                  </FormDef>
                  <ItemGroupDef OID="IG.VS" Name="Vital Signs" Repeating="No">
                    <ItemRef ItemOID="item.sbp" OrderNumber="1" Mandatory="Yes" />
                    <ItemRef ItemOID="item.dbp" OrderNumber="2" Mandatory="Yes" CollectionExceptionConditionOID="COND.DBP_EXEMPT" />
                  </ItemGroupDef>
                  <ItemGroupDef OID="IG.AE" Name="Adverse Events" Repeating="No">
                    <ItemRef ItemOID="item.ae_term" OrderNumber="1" Mandatory="No" />
                  </ItemGroupDef>
                  <ItemDef OID="item.sbp" Name="Systolic BP" DataType="float">
                    <RangeCheck Comparator="LE" SoftHard="Hard">
                      <CheckValue>210</CheckValue>
                      <ErrorMessage><TranslatedText xml:lang="en">Systolic BP must not exceed 210 mm[Hg].</TranslatedText></ErrorMessage>
                    </RangeCheck>
                  </ItemDef>
                  <ItemDef OID="item.dbp" Name="Diastolic BP" DataType="float" />
                  <ItemDef OID="item.ae_term" Name="Adverse Event Term" DataType="text" />
                  <ConditionDef OID="COND.DBP_EXEMPT" Name="Diastolic exempt when SBP below 60">
                    <Description><TranslatedText xml:lang="en">Diastolic BP is required unless SBP &lt; 60.</TranslatedText></Description>
                    <FormalExpression Context="Cadence">item.sbp &lt; 60</FormalExpression>
                  </ConditionDef>
                  <ConditionDef OID="COND.BP_NEEDS_AE" Name="Elevated SBP requires AE log">
                    <Description><TranslatedText xml:lang="en">Systolic BP above 180 requires an Adverse Event entry.</TranslatedText></Description>
                    <FormalExpression Context="XPath">item.sbp &gt; 180 and cs.ae/IG.AE/item.ae_term = ''</FormalExpression>
                  </ConditionDef>
                </MetaDataVersion>
              </Study>
            </ODM>
            """;

        var imported = await SendAsync<JsonElement>(
            dm,
            HttpMethod.Post,
            $"/api/v1/kernel/studies/study:{study.Value:D}/protocol-imports",
            "Import ODM with RangeCheck and ConditionDef",
            new { format = "odm_xml", content = odmXml, replace_forms = true },
            HttpStatusCode.Created,
            ct);
        var packRef = imported.GetProperty("imported_rule_pack").GetProperty("ref").GetString()!;
        imported.GetProperty("imported_rule_pack").GetProperty("rule_count").GetInt32().Should().Be(3);

        // Save initial in-range values (SBP = 130, DBP = 80).
        var saved = await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            SaveReason,
            new
            {
                values = new object[]
                {
                    new { item_id = Systolic, value = new { type = "quantity", value = 130m, unit = "mm[Hg]" }, expected_revision = 0 },
                    new { item_id = Diastolic, value = new { type = "quantity", value = 80m, unit = "mm[Hg]" }, expected_revision = 0 },
                },
            },
            HttpStatusCode.OK,
            ct);
        var sbpObs = saved.Values.Single(v => v.ItemId == Systolic).ObservationId;
        await RelayAsync(ct);

        // Approve the imported rule pack with a single-use step-up signature token and pin it on the study.
        var approvePath = $"/api/v1/kernel/library-items/{packRef}/approve";
        var sigToken = TestSecurityContext.CreateSigToken(
            DataManager,
            Cadence.Kernel.Api.KernelValidationEndpoints.ApproveLibraryItemAction(packRef),
            Cadence.Kernel.Api.KernelValidationEndpoints.ApproveLibraryItemSemanticAction);
        using (var approveReq = Request(HttpMethod.Post, approvePath, "Approve imported ODM edit checks", new { }))
        {
            approveReq.Headers.Add(GatewayHeaders.SigToken, sigToken);
            using var approveRes = await dm.SendAsync(approveReq, ct);
            approveRes.StatusCode.Should().Be(HttpStatusCode.OK, await approveRes.Content.ReadAsStringAsync(ct));
        }

        await SendAsync<JsonElement>(
            dm,
            HttpMethod.Put,
            $"/api/v1/kernel/studies/study:{study.Value:D}/standards",
            "Pin imported ODM rule pack",
            new { rule_pack_refs = new[] { packRef } },
            HttpStatusCode.OK,
            ct);

        // Correct observation to 195 mm[Hg] (> 180) via /observations/{ref}/corrections -> ObservationCorrected triggers outbox edit checks!
        await SendAsync<JsonElement>(
            pi,
            HttpMethod.Post,
            $"/api/v1/kernel/observations/observation:{sbpObs:D}/corrections",
            "Source worksheet showed 195",
            new
            {
                enrollment_ref = $"enrollment:{enrollment.Value:D}",
                value = new { type = "quantity", value = 195m, unit = "mm[Hg]" },
                expected_version = 1,
            },
            HttpStatusCode.OK,
            ct);
        await RelayAsync(ct);

        var queriesAfterCorrection = await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        var autoQuery = queriesAfterCorrection.Should().ContainSingle(q => q.Status == "open").Subject;
        autoQuery.ItemId.Should().Be(Systolic);

        // Previewing the rule pack over study collection records reflects the active violation without mutating state.
        var packPreview = await SendAsync<JsonElement>(
            dm,
            HttpMethod.Post,
            $"/api/v1/kernel/studies/study:{study.Value:D}/rule-packs/{packRef}/preview",
            "Preview rule pack",
            new { },
            HttpStatusCode.OK,
            ct);
        packPreview.GetProperty("violations").GetArrayLength().Should().Be(1);

        // Saving the sibling cs.ae form with an AE term resolves the cross-form finding on cs.vitals and closes autoQuery!
        var openedAe = await SendAsync<JsonElement>(
            crc,
            HttpMethod.Post,
            FormEndpoints.RoutePrefix,
            "Open AE form for elevated BP",
            new
            {
                enrollment_id = enrollment.Value,
                collection_spec_id = "cs.ae",
                planned_activity_id = VisitId,
                collected_at = SystemClock.Instance.UtcNow.AddMinutes(-5),
            },
            HttpStatusCode.Created,
            ct);
        var aeFormId = openedAe.GetProperty("form_id").GetGuid();
        await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{aeFormId:D}/values",
            "Recorded hypertensive urgency AE",
            new
            {
                values = new object[]
                {
                    new { item_id = "item.ae_term", value = new { type = "text", value = "Transient hypertension" }, expected_revision = 0 },
                },
            },
            HttpStatusCode.OK,
            ct);
        await RelayAsync(ct);

        var queriesAfterResolution = await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        queriesAfterResolution.Single(q => q.QueryId == autoQuery.QueryId).Status.Should().Be("closed");
    }

    [Fact(DisplayName = "WarmPreviewTypingBurst_ZeroParsesZeroFindAsync_HitsDelegateCache_PreservesBlindingAndInvalidatesMutableDraft")]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-AUTH-5")]
    [KernelRule("K-ID-2")]
    public async Task WarmPreviewTypingBurstZeroParsesZeroFindAsyncHitsDelegateCachePreservesBlindingAndInvalidatesMutableDraft()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        const string QualifiedPharmacist = "pharmacist.qualified@edit-checks.test";
        const string ExpiredPharmacist = "pharmacist.expired@edit-checks.test";
        const string OutsiderCrc = "outsider.crc@edit-checks.test";

        var baseNow = SystemClock.Instance.UtcNow;
        fixture.Clock.Set(baseNow.AddDays(-12));

        var code = $"T-PV-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, code, "Warm preview burst tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.Protocol.NewStudyAsync(tenant, ct);

        // Define concepts: SBP, DBP, AE Term, Blinded Randomization Arm, and an unreferenced panel concept.
        var systolic = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic BP.", KernelProtocolScenario.Key(), "Define concept"), ct);
        var diastolic = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Diastolic BP", "Diastolic BP.", KernelProtocolScenario.Key(), "Define concept"), ct);
        var aeTerm = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.DataElement, "AE Term", "Adverse event term.", KernelProtocolScenario.Key(), "Define concept"), ct);
        var blindedArm = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Randomization Treatment Assignment", "Blinded investigational arm.", KernelProtocolScenario.Key(), "Define concept"), ct);
        var unreferencedPanelConcept = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.DataElement, "Unreferenced Panel Field", "Unreferenced panel item.", KernelProtocolScenario.Key(), "Define concept"), ct);

        // Build a frozen protocol version whose serialized Content exceeds the 85 KB LOH threshold (>110 KB JSON, >220 KB UTF-16 string).
        var largePanelItems = Enumerable.Range(1, 700)
            .Select(i => new Cadence.Kernel.Protocol.Design.CollectionItem(
                $"item.panel_{i:D4}",
                unreferencedPanelConcept,
                ValueKind: ObservationValueKind.Text))
            .ToArray();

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
                    [SpecId, "cs.ae", "cs.dispense"],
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
                    ]),
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.ae",
                    "Adverse Events",
                    [
                        new Cadence.Kernel.Protocol.Design.CollectionItem("item.ae_term", aeTerm, ValueKind: ObservationValueKind.Text),
                    ]),
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.dispense",
                    "Investigational Drug Dispense",
                    [
                        new Cadence.Kernel.Protocol.Design.CollectionItem("item.arm", blindedArm, ValueKind: ObservationValueKind.Text, Required: true),
                    ]),
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.large_unreferenced",
                    "Large Unreferenced Genomics Panel",
                    largePanelItems),
            ],
        };

        var protocolJson = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.Write(design);
        protocolJson.Length.Should().BeGreaterThan(90_000, "serialized protocol JSON must exceed the 85 KB Large Object Heap threshold");

        var versionId = ProtocolVersionId.New();
        (await _scenario.Protocol.CreateDraftAsync(tenant, study, versionId, ct, protocolJson)).IsSuccess.Should().BeTrue();
        var inReview = await _scenario.Protocol.OkAsync(new SubmitProtocolVersionForReview(tenant, versionId, KernelProtocolScenario.Key(), "Submit for review"), ct);
        var signature = await _scenario.Protocol.OkAsync(_scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, KernelProtocolScenario.Target(inReview)), ct);
        await _scenario.Protocol.OkAsync(new ApproveProtocolVersion(tenant, versionId, signature, KernelProtocolScenario.Key(), "Approve protocol"), ct);

        var ethicsBytes = System.Text.Encoding.UTF8.GetBytes($"ethics-{Guid.NewGuid():N}");
        var ethicsVersion = ArtifactVersionId.New();
        await _scenario.Protocol.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                ethicsVersion,
                ArtifactKind.EthicsApproval,
                study,
                "Ethics approval",
                new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://evidence/ethics-pv.pdf"),
                KernelProtocolScenario.Key(),
                "Filed ethics"),
            ct);
        var effectivity = EffectivityId.New();
        await _scenario.Protocol.OkAsync(
            new DeclareEffectivity(tenant, effectivity, versionId, Cadence.Kernel.Execution.EffectivityScope.Study(), _scenario.Tick(), KernelProtocolScenario.Key(), "Study-wide"), ct);
        await _scenario.Protocol.OkAsync(
            new ChangeEffectivityStatus(tenant, effectivity, Cadence.Kernel.Execution.EffectivityStatus.Effective, _scenario.Tick(), [ethicsVersion], KernelProtocolScenario.Key(), "Made effective"), ct);

        var siteA = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var siteB = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.Observations.ScreenAsync(tenant, siteA, ct);

        // Require an active "unblind_training" qualification for enrollment.unblind on this study (K-AUTH-5).
        await _scenario.Protocol.OkAsync(
            new DefineQualificationRequirement(
                tenant,
                QualificationRequirementId.New(),
                "enrollment.unblind",
                "unblind_training",
                null,
                AuthorityScope.Study(study),
                _scenario.Tick(),
                null,
                KernelProtocolScenario.Key(),
                "Unblinding requires valid training"),
            ct);

        var trainingBytes = System.Text.Encoding.UTF8.GetBytes($"training-{Guid.NewGuid():N}");
        var trainingVersion = ArtifactVersionId.New();
        await _scenario.Protocol.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                trainingVersion,
                ArtifactKind.TrainingRecord,
                study,
                "Unblinding training certificate",
                new ArtifactContent(ContentHash.OfBytes(trainingBytes), trainingBytes.Length, "application/pdf", "blob://evidence/training-pv.pdf"),
                KernelProtocolScenario.Key(),
                "Filed training certificate"),
            ct);

        var trainingRegisteredAt = _scenario.Tick();
        await _scenario.Protocol.OkAsync(
            new RecordQualification(
                tenant,
                QualificationId.New(),
                Actor.Person(QualifiedPharmacist),
                QualificationKind.Training,
                "unblind_training",
                null,
                trainingVersion,
                trainingRegisteredAt,
                baseNow.AddDays(30),
                KernelProtocolScenario.Key(),
                "Active pharmacist unblinding training"),
            ct);
        await _scenario.Protocol.OkAsync(
            new RecordQualification(
                tenant,
                QualificationId.New(),
                Actor.Person(ExpiredPharmacist),
                QualificationKind.Training,
                "unblind_training",
                null,
                trainingVersion,
                trainingRegisteredAt,
                baseNow.AddDays(-2),
                KernelProtocolScenario.Key(),
                "Expired pharmacist unblinding training"),
            ct);

        fixture.Clock.Set(baseNow.AddHours(-1));

        foreach (var (actor, capabilities, scope) in new (Actor, string[], AuthorityScope)[]
        {
            (Actor.Person(Crc), ["collection.open", "collection.record"], AuthorityScope.StudySite(siteA)),
            (Actor.Person(OutsiderCrc), ["collection.open", "collection.record"], AuthorityScope.StudySite(siteB)),
            (Actor.Person(QualifiedPharmacist), ["collection.open", "collection.record", "enrollment.unblind"], AuthorityScope.StudySite(siteA)),
            (Actor.Person(ExpiredPharmacist), ["collection.open", "collection.record", "enrollment.unblind"], AuthorityScope.StudySite(siteA)),
            (Actor.ServiceAccount("execution-forms"), ["execution.form.open"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount("execution-queries"), ["observation.query", "observation.query.answer", "assertion.retract"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(AlertMonitorOnVerifiedObservationCorrected.Name), ["execution.query.manage"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(EvaluateEditChecksOnCollectionChanged.Name), ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"], AuthorityScope.Tenant()),
        })
        {
            foreach (var capability in capabilities)
            {
                await _scenario.Protocol.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, capability, null, scope, _scenario.Tick(), null, false, KernelProtocolScenario.Key(), "Granted for preview test"),
                    ct);
            }
        }

        // Pin a RulePack containing single-form, unblinded cross-form, and blinded cross-form edit checks.
        var sbpVar = new VariableExpression(Systolic);
        var aeVar = new VariableExpression("cs.ae.item.ae_term");
        var armVar = new VariableExpression("cs.dispense.item.arm");
        var pack = new RulePack(
            RuleAuthority.Study,
            "Warm Preview Burst Pack",
            [
                new Rule(
                    "VS_SBP_HIGH",
                    1,
                    RuleAuthority.Study,
                    new SourceCitation("Test Validation Plan", "§1", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Warning,
                    new ComparisonExpression(ComparisonOperator.Greater, sbpVar, new LiteralExpression(RuleValue.FromNumber(200m))),
                    "Systolic BP exceeds 200 mm[Hg].",
                    "Confirm cuff reading.",
                    EffectivePeriod.Always),
                new Rule(
                    "VS_CROSS_AE",
                    1,
                    RuleAuthority.Study,
                    new SourceCitation("Test Validation Plan", "§2", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Warning,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new ComparisonExpression(ComparisonOperator.Greater, sbpVar, new LiteralExpression(RuleValue.FromNumber(200m))),
                            new ComparisonExpression(ComparisonOperator.Equal, aeVar, new LiteralExpression(RuleValue.FromText("HEADACHE"))),
                        ]),
                    "Elevated SBP accompanies reported headache AE.",
                    "Review AE correlation.",
                    EffectivePeriod.Always),
                new Rule(
                    "VS_CROSS_BLINDED_ARM",
                    1,
                    RuleAuthority.Study,
                    new SourceCitation("Test Validation Plan", "§3", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Warning,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new ComparisonExpression(ComparisonOperator.Greater, sbpVar, new LiteralExpression(RuleValue.FromNumber(200m))),
                            new ComparisonExpression(ComparisonOperator.Equal, armVar, new LiteralExpression(RuleValue.FromText("ACTIVE_DRUG"))),
                        ]),
                    "Active treatment arm hypertension check.",
                    "Unblinded pharmacist review.",
                    EffectivePeriod.Always),
            ]);
        var packItemId = LibraryItemId.New();
        var draftedPack = await _scenario.Protocol.OkAsync(
            new DraftLibraryItem(tenant, packItemId, LibraryItemKind.RulePack, "warm-preview-checks", pack.Title, RulePackJson.ToJson(pack), [], KernelProtocolScenario.Key(), "Drafted pack"),
            ct);
        var packAttestation = await _scenario.Protocol.OkAsync(
            _scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.LibraryItem, packItemId.Value, draftedPack.ContentHash)),
            ct);
        await _scenario.Protocol.OkAsync(
            new ApproveLibraryItem(tenant, packItemId, packAttestation, KernelProtocolScenario.Key(), "Approved pack"),
            ct);
        var standardId = await RegisterApprovedCdashStandardAsync(tenant, ct);
        await _scenario.Protocol.OkAsync(
            new DeclareStudyStandards(tenant, study, StudyStandardsProfileId.New(), [standardId], [], [packItemId], KernelProtocolScenario.Key(), "Pinned pack"),
            ct);

        var subject = new KernelObservationScenario.Subject(tenant, study, siteA, enrollment);
        var vitalsId = (await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), SpecId), ct)).CollectionInstanceId;
        var aeId = (await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), "cs.ae"), ct)).CollectionInstanceId;
        var dispenseId = (await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), "cs.dispense"), ct)).CollectionInstanceId;

        await _scenario.Protocol.OkAsync(
            Save(new Form(subject, versionId, aeId), new CollectedValue("item.ae_term", new TextValue("HEADACHE"), 0)), ct);
        await _scenario.Protocol.OkAsync(
            Save(new Form(subject, versionId, dispenseId), new CollectedValue("item.arm", new TextValue("ACTIVE_DRUG"), 0)), ct);
        await RelayAsync(ct);

        using var crc = Client(code, Crc);
        using var outsider = Client(code, OutsiderCrc);
        using var qualifiedPharmacist = Client(code, QualifiedPharmacist);
        using var expiredPharmacist = Client(code, ExpiredPharmacist);

        var previewUrl = $"{FormEndpoints.RoutePrefix}/{vitalsId.Value:D}/preview";

        // 1. HTTP contract status codes: 400 invalid payload, 404 unknown form, 403 unauthorized enrollment.
        using (var badPayload = await crc.SendAsync(Request(HttpMethod.Post, previewUrl, null, new { values = (object?)null }), ct))
        {
            badPayload.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        using (var missingForm = await crc.SendAsync(
            Request(HttpMethod.Post, $"{FormEndpoints.RoutePrefix}/{Guid.CreateVersion7():D}/preview", null, new { values = Array.Empty<object>() }), ct))
        {
            missingForm.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        using (var forbidden = await outsider.SendAsync(
            Request(HttpMethod.Post, previewUrl, null, new { values = Array.Empty<object>() }), ct))
        {
            forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 2. Blinding & qualification parity (K-AUTH-4, K-AUTH-5) against full CollectionInstanceRecord baseline.
        object OverlayBody(decimal sbpValue) => new
        {
            values = new object[]
            {
                new { item_id = Systolic, value = new { type = "quantity", value = sbpValue, unit = "mm[Hg]" } },
                new { item_id = Diastolic, value = new { type = "quantity", value = 85m, unit = "mm[Hg]" } },
            },
        };

        var crcPreview = await SendAsync<FormPreviewResponse>(crc, HttpMethod.Post, previewUrl, null, OverlayBody(225m), HttpStatusCode.OK, ct);
        crcPreview.Warnings.Select(w => w.RuleId).Should().Equal("VS_SBP_HIGH", "VS_CROSS_AE");

        var expiredPreview = await SendAsync<FormPreviewResponse>(expiredPharmacist, HttpMethod.Post, previewUrl, null, OverlayBody(225m), HttpStatusCode.OK, ct);
        expiredPreview.Warnings.Should().BeEquivalentTo(crcPreview.Warnings, "expired qualification denies enrollment.unblind (K-AUTH-5)");

        var unblindedPreview = await SendAsync<FormPreviewResponse>(qualifiedPharmacist, HttpMethod.Post, previewUrl, null, OverlayBody(225m), HttpStatusCode.OK, ct);
        unblindedPreview.Warnings.Select(w => w.RuleId).Should().Equal("VS_SBP_HIGH", "VS_CROSS_AE", "VS_CROSS_BLINDED_ARM");

        // Compare against full CollectionInstanceRecord PreviewFormAsync baseline from host DI.
        using (var scope = _host!.Services.CreateScope())
        {
            var validation = scope.ServiceProvider.GetRequiredService<ICollectionValidationService>();
            var fullRecord = (await fixture.CollectionInstanceRecords.FindAsync(tenant, vitalsId, ct))!;
            var overlayMap = new System.Collections.Generic.Dictionary<string, ObservationValue?>(StringComparer.Ordinal)
            {
                [Systolic] = new QuantityValue(225m, "mm[Hg]"),
                [Diastolic] = new QuantityValue(85m, "mm[Hg]"),
            };
            var asOf = DateOnly.FromDateTime(SystemClock.Instance.UtcNow.UtcDateTime);
            var baselineBlinded = await validation.PreviewFormAsync(tenant, fullRecord, overlayMap, asOf, unblinded: false, ct);
            var baselineUnblinded = await validation.PreviewFormAsync(tenant, fullRecord, overlayMap, asOf, unblinded: true, ct);

            crcPreview.Warnings.Select(w => (w.RuleId, w.ItemId, w.Message))
                .Should().Equal(baselineBlinded.Select(w => (w.RuleId, w.ItemId, w.Message)));
            unblindedPreview.Warnings.Select(w => (w.RuleId, w.ItemId, w.Message))
                .Should().Equal(baselineUnblinded.Select(w => (w.RuleId, w.ItemId, w.Message)));
        }

        // 3. Warm 10-pause typing burst for both unblinded and blinded callers:
        //    zero ProtocolDesignDocument.Read, zero RulePackJson.Read, zero FindAsync, zero validation_findings SQL,
        //    zero RulePack recompilations, zero LOH protocol/rule-pack string projections, and bounded burst allocations
        //    (process-wide Gen2 GC counts are not asserted because concurrent runner activity can trigger them).
        var evaluator = (Cadence.Rules.Evaluation.DotNetRuleEvaluator)_host.Services.GetRequiredService<Cadence.Rules.Evaluation.IRuleEvaluator>();
        var hostProtocolReader = _host.Services.GetRequiredService<Cadence.Kernel.Protocol.IProtocolVersionReader>();
        using var sql = ExecutionFormProjectionPerfPostgresTests.EfSqlCounter.Start();

        // Confirm that hydrating raw >90 KB ProtocolVersion.Content places the UTF-16 string directly in Gen2 (LOH).
        var rawContent = await hostProtocolReader.GetContentAsync(tenant, versionId, ct);
        rawContent.Should().NotBeNull();
        rawContent!.Length.Should().BeGreaterThan(90_000);
        GC.GetGeneration(rawContent).Should().Be(GC.MaxGeneration,
            "hydrating >90 KB UTF-16 ProtocolVersion.Content (>180 KB) allocates directly on the Large Object Heap");

        foreach (var (client, isBlinded, maxSelectsPerPause) in new (HttpClient Client, bool IsBlinded, int MaxSelectsPerPause)[]
        {
            (qualifiedPharmacist, false, 8),
            (crc, true, 10),
        })
        {
            // Warm up caches and connection pool once before measuring the 10-pause typing burst.
            await SendAsync<FormPreviewResponse>(client, HttpMethod.Post, previewUrl, null, OverlayBody(221m), HttpStatusCode.OK, ct);

            var beforeBurstBytes = GC.GetTotalAllocatedBytes(precise: true);
            var compiledBefore = evaluator.CompiledPackCount;
            _recordsSpy!.Reset();
            sql.Reset();

            using (var designReads = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.MeasureReads())
            using (var rulePackReads = RulePackJson.MeasureReads())
            {
                for (var pause = 0; pause < 10; pause++)
                {
                    var resp = await SendAsync<FormPreviewResponse>(
                        client,
                        HttpMethod.Post,
                        previewUrl,
                        null,
                        OverlayBody(222m + pause),
                        HttpStatusCode.OK,
                        ct);
                    resp.Warnings.Should().HaveCount(isBlinded ? 2 : 3);
                }

                designReads.Count.Should().Be(0, "warm preview must execute zero ProtocolDesignDocument.Read calls");
                rulePackReads.Count.Should().Be(0, "warm preview must execute zero RulePackJson.Read calls");
            }

            var burstAllocatedBytes = GC.GetTotalAllocatedBytes(precise: true) - beforeBurstBytes;
            var compiledDelta = evaluator.CompiledPackCount - compiledBefore;

            _recordsSpy.FindCalls.Should().Be(0, "warm preview must execute zero FindAsync calls");
            _recordsSpy.FindHeaderCalls.Should().Be(10);
            compiledDelta.Should().Be(0, "warm preview must hit DotNetRuleEvaluator's ConditionalWeakTable delegate cache");
            sql.Commands.Should().NotContain(cmd => cmd.Contains("validation_findings", StringComparison.OrdinalIgnoreCase),
                "preview must execute zero LoadActiveErrorFindingTargetsAsync finding-ledger queries");
            sql.Commands.Should().NotContain(cmd => cmd.Contains("concept_mappings", StringComparison.OrdinalIgnoreCase),
                "blinded concept text lookup must skip concept_mappings");
            sql.Commands.Where(cmd => cmd.Contains("protocol_versions", StringComparison.OrdinalIgnoreCase))
                .Should().NotContain(cmd => cmd.Contains("content,", StringComparison.OrdinalIgnoreCase) || cmd.Contains(".content", StringComparison.OrdinalIgnoreCase),
                    "warm frozen protocol version lookups must read scalar ContentHash only, never >85 KB LOH Content strings");
            sql.Commands.Where(cmd => cmd.Contains("library_items", StringComparison.OrdinalIgnoreCase))
                .Should().NotContain(cmd => cmd.Contains("spec_json", StringComparison.OrdinalIgnoreCase),
                    "warm pinned rule pack lookups must read scalar ContentHash only, never SpecJson strings");
            sql.SelectCount.Should().BeLessThanOrEqualTo(10 * maxSelectsPerPause);
            burstAllocatedBytes.Should().BeLessThan(16 * 1024 * 1024,
                "warm 10-pause typing burst (~12.6 MB baseline) must stay tightly bounded without per-keystroke protocol or rule-pack projections");
        }

        // 4. Mutable Draft protocol version (ContentHash is null) caches unchanged reads via SHA-256 digest and invalidates on edit.
        var (_, draftStudy) = await _scenario.Protocol.NewStudyAsync(tenant, ct);
        var draftId = ProtocolVersionId.New();
        var draftDesignV1 = ProtocolDesignSamples.MinimalDesign();
        (await _scenario.Protocol.CreateDraftAsync(tenant, draftStudy, draftId, ct, Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.Write(draftDesignV1)))
            .IsSuccess.Should().BeTrue();
        using (var reads = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.MeasureReads())
        {
            (await hostProtocolReader.GetDesignAsync(tenant, draftId, ct)).Should().NotBeNull();
            reads.Count.Should().Be(1);
        }

        using (var reads = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.MeasureReads())
        {
            (await hostProtocolReader.GetDesignAsync(tenant, draftId, ct)).Should().NotBeNull();
            reads.Count.Should().Be(0, "unchanged mutable Draft version reuses chunked SHA-256 digest cache");
        }

        var draftDesignV2 = draftDesignV1 with
        {
            CollectionSpecs =
            [
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.revised_draft",
                    "Revised Draft Form",
                    [new Cadence.Kernel.Protocol.Design.CollectionItem("item.revised", systolic)]),
            ],
        };
        await _scenario.Protocol.OkAsync(
            new ReviseProtocolDraft(
                tenant,
                draftId,
                Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.Write(draftDesignV2),
                null,
                KernelProtocolScenario.Key(),
                "Revised mutable draft"),
            ct);

        using (var reads = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.MeasureReads())
        {
            var refreshed = await hostProtocolReader.GetDesignAsync(tenant, draftId, ct);
            reads.Count.Should().Be(1, "revised mutable Draft version invalidates digest cache and re-parses");
            refreshed!.CollectionSpecs.Select(s => s.Id).Should().Contain("cs.revised_draft");
        }
    }

    private async Task<(string Code, TenantId Tenant, StudyId Study, EnrollmentId Enrollment, Guid Form)> SeedStudyWithPinnedRulePackAsync(CancellationToken ct)
    {
        fixture.Clock.Set(SystemClock.Instance.UtcNow.AddHours(-2));
        var code = $"T-EC-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, code, "Outbox edit checks tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.Protocol.NewStudyAsync(tenant, ct);
        await EffectiveVitalsAndAeVersionAsync(tenant, study, ct);
        var studySite = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.Observations.ScreenAsync(tenant, studySite, ct);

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
                await _scenario.Protocol.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, capability, null, scope, _scenario.Tick(), null, false, KernelProtocolScenario.Key(), "Granted for test"),
                    ct);
            }
        }

        // Draft, approve, and pin a RulePack checking Systolic > 220 on cs.vitals.
        var sbpVar = new VariableExpression(Systolic);
        var pack = new RulePack(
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
        var packJson = RulePackJson.ToJson(pack);
        var itemId = LibraryItemId.New();
        var drafted = await _scenario.Protocol.OkAsync(
            new DraftLibraryItem(tenant, itemId, LibraryItemKind.RulePack, "vitals-checks", pack.Title, packJson, [], KernelProtocolScenario.Key(), "Drafted rule pack"),
            ct);
        var attestation = await _scenario.Protocol.OkAsync(
            _scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.LibraryItem, itemId.Value, drafted.ContentHash)),
            ct);
        await _scenario.Protocol.OkAsync(
            new ApproveLibraryItem(tenant, itemId, attestation, KernelProtocolScenario.Key(), "Approved rule pack"),
            ct);
        var standardId = await RegisterApprovedCdashStandardAsync(tenant, ct);
        await _scenario.Protocol.OkAsync(
            new DeclareStudyStandards(tenant, study, StudyStandardsProfileId.New(), [standardId], [], [itemId], KernelProtocolScenario.Key(), "Pinned rule pack"),
            ct);

        var subject = new KernelObservationScenario.Subject(tenant, study, studySite, enrollment);
        var opened = await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
        return (code, tenant, study, enrollment, opened.CollectionInstanceId.Value);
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
        await _scenario.Protocol.OkAsync(
            new RegisterStandardVersion(tenant, standardId, standardPkg, null, KernelProtocolScenario.Key(), "Registered CDASHIG"),
            ct);
        var standardSummary = (await fixture.Standards.FindStandardVersionAsync(tenant, standardId, ct))!;
        var stdAttestation = await _scenario.Protocol.OkAsync(
            _scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.StandardVersion, standardId.Value, standardSummary.ContentHash)),
            ct);
        await _scenario.Protocol.OkAsync(
            new ApproveStandardVersion(tenant, standardId, stdAttestation, KernelProtocolScenario.Key(), "Approved CDASHIG"),
            ct);
        return standardId;
    }

    private async Task EffectiveVitalsAndAeVersionAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        var codeSystemId = await _scenario.Protocol.OkAsync(
            new RegisterCodeSystem(
                tenant,
                CodeSystemId.New(),
                "https://terminology.sponsor.test/vitals",
                "Sponsor Vitals Terminology",
                "Sponsor",
                LicenseClass.Open,
                KernelProtocolScenario.Key(),
                "Register terminology"),
            ct);
        var csVersion = await _scenario.Protocol.OkAsync(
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
                ],
                KernelProtocolScenario.Key(),
                "Import terminology"),
            ct);

        var systolic = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic BP.", KernelProtocolScenario.Key(), "Define concept"), ct);
        var diastolic = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Diastolic BP", "Diastolic BP.", KernelProtocolScenario.Key(), "Define concept"), ct);
        var position = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Body Position", "Body position.", KernelProtocolScenario.Key(), "Define concept"), ct);
        var aeTerm = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.DataElement, "AE Term", "Adverse event term.", KernelProtocolScenario.Key(), "Define concept"), ct);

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
                    [SpecId, "cs.ae"],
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
            ],
        };

        var id = ProtocolVersionId.New();
        var draft = await _scenario.Protocol.CreateDraftAsync(tenant, study, id, ct, Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.Write(design));
        draft.IsSuccess.Should().BeTrue(draft.Error?.Message);
        var inReview = await _scenario.Protocol.OkAsync(new SubmitProtocolVersionForReview(tenant, id, KernelProtocolScenario.Key(), "Ready for review"), ct);
        var signature = await _scenario.Protocol.OkAsync(_scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, KernelProtocolScenario.Target(inReview)), ct);
        await _scenario.Protocol.OkAsync(new ApproveProtocolVersion(tenant, id, signature, KernelProtocolScenario.Key(), "Approved protocol"), ct);

        var effectivity = EffectivityId.New();
        await _scenario.Protocol.OkAsync(
            new DeclareEffectivity(tenant, effectivity, id, Cadence.Kernel.Execution.EffectivityScope.Study(), _scenario.Tick(), KernelProtocolScenario.Key(), "Study-wide"), ct);
        var ethicsBytes = System.Text.Encoding.UTF8.GetBytes($"ethics-{Guid.NewGuid():N}");
        var ethicsVersion = ArtifactVersionId.New();
        var ethicsContent = new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://evidence/ethics.pdf");
        await _scenario.Protocol.OkAsync(
            new RegisterArtifact(tenant, ArtifactId.New(), ethicsVersion, ArtifactKind.EthicsApproval, study, "Ethics approval", ethicsContent, KernelProtocolScenario.Key(), "Artifact filed"), ct);
        await _scenario.Protocol.OkAsync(
            new ChangeEffectivityStatus(tenant, effectivity, Cadence.Kernel.Execution.EffectivityStatus.Effective, _scenario.Tick(), [ethicsVersion], KernelProtocolScenario.Key(), "Made effective"), ct);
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
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.AddDeclaredKernelErrorsCheck();
                services.RemoveAll<ICollectionInstanceRecords>();
                _recordsSpy = new ExecutionFormProjectionPerfPostgresTests.DelegatingRecordsSpy(fixture.CollectionInstanceRecords);
                services.AddSingleton<ICollectionInstanceRecords>(_recordsSpy);
                services.RemoveAll<KernelBackgroundOptions>();
                services.AddSingleton(new KernelBackgroundOptions { RelayInterval = TimeSpan.FromHours(1) });
            }));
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
        request.Headers.Add(FormEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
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
