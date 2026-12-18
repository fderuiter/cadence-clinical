using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Protocol.Design;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// The eCRF form endpoints through the real kernel host on PostgreSQL (ADR-2601, ADR-2622): a gateway-signed coordinator
/// opens a form, saves pages of values and reads the form back in layout order with its completeness; a stale page is
/// refused whole, and a caller without a grant can neither read nor save. Skipped unless <c>CADENCE_TEST_POSTGRES</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class ExecutionFormHostPostgresTests(FolioEcrfPostgresFixture fixture)
    : IClassFixture<FolioEcrfPostgresFixture>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, AllowOutOfOrderMetadataProperties = true };
    private const string Crc = "crc@execution-forms.test";
    private const string Stranger = "stranger@execution-forms.test";

    private readonly FolioEcrfScenario _scenario = new(fixture);
    private readonly SqlCommandCollector _sql = new();
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose()
    {
        _host?.Dispose();
        _sql.Dispose();
    }

    /// <summary>
    /// The coordinator opens the week 12 vital signs form, which reads back empty and incomplete with its items in the
    /// specification's order; a page with the systolic value saves at revision 1 and leaves the diastolic value missing;
    /// a page edited from a stale revision is refused whole with its stable code; the next page completes the form.
    /// </summary>
    [Fact(DisplayName = "HostForm_OpensSavesPagesAndDerivesCompleteness_AndRefusesAStalePage")]
    public async Task HostFormOpensSavesPagesAndDerivesCompletenessAndRefusesAStalePage()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, enrollment, collectedAt) = await SeedAsync(ct);
        using var crc = Client(code, Crc);

        var opened = await SendAsync<FormStateResponse>(crc, HttpMethod.Post, string.Empty, "Week 12 visit performed", new
        {
            enrollment_id = enrollment.Value,
            collection_spec_id = SpecId,
            planned_activity_id = VisitId,
            collected_at = collectedAt,
        }, HttpStatusCode.Created, ct);
        opened.Version.Should().Be(1);

        var empty = await SendAsync<FormResponse>(crc, HttpMethod.Get, $"/{opened.FormId:D}", null, null, HttpStatusCode.OK, ct);
        empty.CollectionTitle.Should().Be("Vital signs");
        empty.Items.Select(i => (i.ItemId, i.Required, i.Revision)).Should().Equal((Systolic, true, 0), (Diastolic, true, 0), (Comment, false, 0));
        empty.Complete.Should().BeFalse();
        empty.MissingRequired.Should().Equal(Systolic, Diastolic);

        var saved = await SendAsync<FormSavedResponse>(crc, HttpMethod.Put, $"/{opened.FormId:D}/values", SaveReason,
            Page((Systolic, Quantity(128), 0)), HttpStatusCode.OK, ct);
        saved.Values.Should().ContainSingle().Which.Should().Match<FormSavedValueResponse>(v => v.ItemId == Systolic && v.Revision == 1 && v.Changed);

        var partial = await SendAsync<FormResponse>(crc, HttpMethod.Get, $"/{opened.FormId:D}", null, null, HttpStatusCode.OK, ct);
        partial.Items[0].Value.Should().Be(new QuantityValue(128m, "mm[Hg]"));
        partial.Items[0].RecordedBy.Should().Be(Crc);
        partial.MissingRequired.Should().Equal(Diastolic);

        using (var stale = await crc.SendAsync(Request(HttpMethod.Put, $"/{opened.FormId:D}/values", SaveReason, Page((Systolic, Quantity(130), 0), (Diastolic, Quantity(80), 0))), ct))
        {
            stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await ProblemCodeAsync(stale, ct)).Should().Be(CollectionErrors.RevisionStale.Code);
        }

        await SendAsync<FormSavedResponse>(crc, HttpMethod.Put, $"/{opened.FormId:D}/values", SaveReason,
            Page((Diastolic, Quantity(82), 0)), HttpStatusCode.OK, ct);
        var complete = await SendAsync<FormResponse>(crc, HttpMethod.Get, $"/{opened.FormId:D}", null, null, HttpStatusCode.OK, ct);
        complete.Complete.Should().BeTrue();
        complete.MissingRequired.Should().BeEmpty();
        complete.Items.Select(i => (i.ItemId, i.Revision)).Should().Equal((Systolic, 1), (Diastolic, 1), (Comment, 0));
        complete.Version.Should().Be(3);
    }

    /// <summary>
    /// Verifies WORK-NFR-713 through the eCRF collection workflow on PostgreSQL: opening a form with
    /// <c>collected_time_zone</c> and saving values via <c>PUT /api/v1/execution/forms/{formId}/values</c>
    /// persists <c>observed_time_zone</c> and <c>observed_offset_minutes</c> on recorded observations (both when
    /// inherited from the form and when sent explicitly per value), propagates the form's zone onto
    /// <see cref="RecordUnaskedCollectionItem"/> placeholders, and rejects invalid IANA zones with 422.
    /// </summary>
    [Fact(DisplayName = "HostForm_PreservesSiteTimeZone_OnFormValuesAndUnaskedItems_AndRejectsInvalidZone")]
    public async Task HostFormPreservesSiteTimeZoneOnFormValuesAndUnaskedItemsAndRejectsInvalidZone()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenantId, enrollment, collectedAt) = await SeedWithTenantAsync(ct);
        using var crc = Client(code, Crc);

        var nyZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var berlinZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var collectedAtNy = TimeZoneInfo.ConvertTime(collectedAt, nyZone);
        var expectedNyOffset = checked((short)(collectedAtNy.Offset.Ticks / TimeSpan.TicksPerMinute));
        var expectedBerlinOffset = checked((short)(berlinZone.GetUtcOffset(collectedAtNy).Ticks / TimeSpan.TicksPerMinute));

        var opened = await SendAsync<FormStateResponse>(crc, HttpMethod.Post, string.Empty, "Site local visit capture", new
        {
            enrollment_id = enrollment.Value,
            collection_spec_id = SpecId,
            planned_activity_id = VisitId,
            collected_at = collectedAtNy,
            collected_time_zone = "America/New_York",
        }, HttpStatusCode.Created, ct);

        var saved = await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"/{opened.FormId:D}/values",
            SaveReason,
            new
            {
                values = new object[]
                {
                    new { item_id = Systolic, value = Quantity(126), expected_revision = 0 },
                    new { item_id = Diastolic, value = Quantity(81), expected_revision = 0, observed_time_zone = "Europe/Berlin" },
                },
            },
            HttpStatusCode.OK,
            ct);

        var systolicObsId = saved.Values.Single(v => v.ItemId == Systolic).ObservationId;
        var diastolicObsId = saved.Values.Single(v => v.ItemId == Diastolic).ObservationId;

        using var systolicGet = await crc.GetAsync($"/api/v1/kernel/observations/observation:{systolicObsId:D}", ct);
        var systolicText = await systolicGet.Content.ReadAsStringAsync(ct);
        systolicGet.StatusCode.Should().Be(HttpStatusCode.OK, systolicText);
        var systolicRead = JsonSerializer.Deserialize<Cadence.Kernel.Api.KernelObservationResponse>(systolicText, Json)!;
        systolicRead.ObservedTimeZone.Should().Be("America/New_York");
        systolicRead.ObservedOffsetMinutes.Should().Be(expectedNyOffset);

        using var diastolicGet = await crc.GetAsync($"/api/v1/kernel/observations/observation:{diastolicObsId:D}", ct);
        var diastolicText = await diastolicGet.Content.ReadAsStringAsync(ct);
        diastolicGet.StatusCode.Should().Be(HttpStatusCode.OK, diastolicText);
        var diastolicRead = JsonSerializer.Deserialize<Cadence.Kernel.Api.KernelObservationResponse>(diastolicText, Json)!;
        diastolicRead.ObservedTimeZone.Should().Be("Europe/Berlin");
        diastolicRead.ObservedOffsetMinutes.Should().Be(expectedBerlinOffset);

        // Invalid IANA zone on form value save must be rejected with 422 ObservedAtInvalid.
        using (var invalidZone = await crc.SendAsync(
            Request(
                HttpMethod.Put,
                $"/{opened.FormId:D}/values",
                SaveReason,
                new
                {
                    values = new object[]
                    {
                        new { item_id = Comment, value = new { type = "text", value = "Bad zone" }, expected_revision = 0, observed_time_zone = "Mars/Olympus_Mons" },
                    },
                }),
            ct))
        {
            invalidZone.StatusCode.Should().Be((HttpStatusCode)422);
            (await ProblemCodeAsync(invalidZone, ct)).Should().Be(ObservationErrors.ObservedAtInvalid.Code);
        }

        // Unasked placeholder observation must also inherit the form's collected_time_zone and offset.
        var unasked = await _scenario.OkAsync(
            new RecordUnaskedCollectionItem(
                tenantId,
                CollectionInstanceId.FromGuid(opened.FormId),
                enrollment,
                Comment,
                ObservationId: null,
                FolioEcrfScenario.Key(),
                "Missing data query placeholder"),
            ct);
        var unaskedRecord = await fixture.ObservationRecords.FindAsync(tenantId, unasked.ObservationId, ct);
        unaskedRecord.Should().NotBeNull();
        unaskedRecord!.ObservedAtTimeZone.Should().Be("America/New_York");
        unaskedRecord.ObservedAtOffsetMinutes.Should().Be(expectedNyOffset);
    }

    /// <summary>A caller with no grant at the form's study site can neither read it (403) nor save to it (403, audited as denied).</summary>
    [Fact(DisplayName = "HostForm_WithoutAGrant_IsNotVisibleAndNotSaved")]
    public async Task HostFormWithoutAGrantIsNotVisibleAndNotSaved()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, enrollment, collectedAt) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var stranger = Client(code, Stranger);
        var opened = await SendAsync<FormStateResponse>(crc, HttpMethod.Post, string.Empty, "Week 12 visit performed", new
        {
            enrollment_id = enrollment.Value,
            collection_spec_id = SpecId,
            planned_activity_id = VisitId,
            collected_at = collectedAt,
        }, HttpStatusCode.Created, ct);

        using (var hidden = await stranger.SendAsync(Request(HttpMethod.Get, $"/{opened.FormId:D}", null, null), ct))
        {
            hidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using (var denied = await stranger.SendAsync(Request(HttpMethod.Put, $"/{opened.FormId:D}/values", SaveReason, Page((Systolic, Quantity(128), 0))), ct))
        {
            denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await ProblemCodeAsync(denied, ct)).Should().Be(KernelErrors.AuthorizationDenied.Code);
        }

        var read = await SendAsync<FormResponse>(crc, HttpMethod.Get, $"/{opened.FormId:D}", null, null, HttpStatusCode.OK, ct);
        read.Items.Should().OnlyContain(i => i.Value == null);
    }

    /// <summary>
    /// Listing an enrollment's forms returns opened form summaries in opening order with completeness and recorded counts
    /// for a caller who may see the enrollment, refuses a missing enrollment_id with 400, and refuses an unauthorized
    /// caller with 403 without exposing whether forms exist.
    /// </summary>
    [Fact(DisplayName = "HostForm_ListForEnrollment_ReturnsAuthorizedSummaries_AndRefusesUnauthorizedCaller")]
    public async Task HostFormListForEnrollmentReturnsAuthorizedSummariesAndRefusesUnauthorizedCaller()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, enrollment, collectedAt) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var stranger = Client(code, Stranger);

        var initial = await SendAsync<FormSummaryResponse[]>(crc, HttpMethod.Get, $"?enrollment_id={enrollment.Value:D}", null, null, HttpStatusCode.OK, ct);
        initial.Should().BeEmpty();

        var opened = await SendAsync<FormStateResponse>(crc, HttpMethod.Post, string.Empty, "Week 12 visit performed", new
        {
            enrollment_id = enrollment.Value,
            collection_spec_id = SpecId,
            planned_activity_id = VisitId,
            collected_at = collectedAt,
        }, HttpStatusCode.Created, ct);

        var afterOpen = await SendAsync<FormSummaryResponse[]>(crc, HttpMethod.Get, $"?enrollment_id={enrollment.Value:D}", null, null, HttpStatusCode.OK, ct);
        afterOpen.Should().ContainSingle().Which.Should().Match<FormSummaryResponse>(s =>
            s.FormId == opened.FormId
            && s.EnrollmentId == enrollment.Value
            && s.CollectionSpecId == SpecId
            && s.CollectionTitle == "Vital signs"
            && s.PlannedActivityId == VisitId
            && !s.Complete
            && s.ItemCount == 3
            && s.RecordedCount == 0
            && s.Version == 1);

        await SendAsync<FormSavedResponse>(crc, HttpMethod.Put, $"/{opened.FormId:D}/values", SaveReason,
            Page((Systolic, Quantity(124), 0), (Diastolic, Quantity(78), 0)), HttpStatusCode.OK, ct);

        var afterSave = await SendAsync<FormSummaryResponse[]>(crc, HttpMethod.Get, $"?enrollment_id={enrollment.Value:D}", null, null, HttpStatusCode.OK, ct);
        afterSave.Should().ContainSingle().Which.Should().Match<FormSummaryResponse>(s =>
            s.FormId == opened.FormId
            && s.Complete
            && s.ItemCount == 3
            && s.RecordedCount == 2
            && s.Version == 2);

        using (var missingQuery = await crc.SendAsync(Request(HttpMethod.Get, string.Empty, null, null), ct))
        {
            missingQuery.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        using var hidden = await stranger.SendAsync(Request(HttpMethod.Get, $"?enrollment_id={enrollment.Value:D}", null, null), ct);
        hidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
