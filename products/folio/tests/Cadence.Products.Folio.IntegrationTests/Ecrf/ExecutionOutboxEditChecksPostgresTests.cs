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

/// <summary>
/// End-to-end PostgreSQL integration tests for pre-commit form preview (<c>POST /api/v1/execution/forms/{formId}/preview</c>),
/// post-commit outbox collection edit checks (<c>EvaluateEditChecksOnCollectionChanged</c>), idempotent replay, automatic
/// discrepancy query closure on resolution, and <c>CollectionItem.Admits</c> enforcement on <c>CorrectObservation</c>.
/// </summary>
[Collection(ExecutionFormMemoryQuotaCollection.Name)]
[Trait("Category", "Integration")]
public sealed partial class ExecutionOutboxEditChecksPostgresTests(FolioEcrfPostgresFixture fixture)
    : IClassFixture<FolioEcrfPostgresFixture>, IDisposable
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

    private readonly FolioEcrfScenario _scenario = new(fixture);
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
}
