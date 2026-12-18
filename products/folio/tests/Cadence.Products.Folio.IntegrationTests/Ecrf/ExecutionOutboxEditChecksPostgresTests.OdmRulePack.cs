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

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

public sealed partial class ExecutionOutboxEditChecksPostgresTests
{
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
}
