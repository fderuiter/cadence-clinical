using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

/// <summary>
/// The Execution module's form rules that need no database (ADR-2622): the layout a form opens with, how a form read
/// derives its order and completeness from the kernel record, enrollment form summary read-authority checks, and the
/// application role grant.
/// </summary>
public sealed partial class ExecutionFormModuleTests
{
    private static readonly DateTimeOffset At = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    /// <summary>A layout that repeats an item, or names an empty or overlong one, is not a form layout.</summary>
    [Theory(DisplayName = "FormInstance_Open_RefusesALayoutThatIsNotOne")]
    [InlineData("sbp", "sbp")]
    [InlineData("sbp", " ")]
    public void FormInstanceOpenRefusesALayoutThatIsNotOne(string first, string second)
    {
        var open = () => Open([first, second]);
        var overlong = () => Open([new string('x', FormInstance.ElementIdMaxLength + 1)]);

        open.Should().Throw<ArgumentException>();
        overlong.Should().Throw<ArgumentException>();
        Open(["sbp", "dbp"]).ItemOrder.Should().Equal("sbp", "dbp");
    }

    /// <summary>
    /// A form read lists the items in the module's layout, then any item the layout does not name; a required item is
    /// missing until it has a value, and a reasoned missing value counts as one.
    /// </summary>
    [Fact(DisplayName = "FormResponse_FollowsTheLayout_AndDerivesCompleteness")]
    public void FormResponseFollowsTheLayoutAndDerivesCompleteness()
    {
        var record = Record(
            [Item("sbp", required: true), Item("dbp", required: true), Item("comment"), Item("pulse", required: true)],
            Value("dbp", new MissingValue(NullFlavor.NotDone, "Cuff unavailable")));

        var response = FormResponse.From(record, ["comment", "dbp", "sbp"]);

        response.Items.Select(i => i.ItemId).Should().Equal("comment", "dbp", "sbp", "pulse");
        response.CollectionTitle.Should().Be("Vital signs");
        response.MissingRequired.Should().Equal("sbp", "pulse");
        response.Complete.Should().BeFalse();
        response.Items.Single(i => i.ItemId == "dbp").Revision.Should().Be(1);
        response.Items.Single(i => i.ItemId == "sbp").Revision.Should().Be(0);

        var complete = FormResponse.From(Record([Item("dbp", required: true)], Value("dbp", new MissingValue(NullFlavor.NotDone))), null);
        complete.Complete.Should().BeTrue();
        complete.MissingRequired.Should().BeEmpty();

        var unasked = FormResponse.From(Record([Item("dbp", required: true)], Value("dbp", new MissingValue(NullFlavor.NotAsked))), null);
        unasked.Complete.Should().BeFalse();
        unasked.MissingRequired.Should().Equal("dbp");
        unasked.Items.Single().Revision.Should().Be(1);

        var optionalBlank = FormResponse.From(Record([Item("comment", required: false), Item("notes", required: false)]), null);
        optionalBlank.MissingRequired.Should().BeEmpty();
        optionalBlank.Complete.Should().BeFalse("a non-empty form with zero recorded values must not report Complete");

        var optionalUnasked = FormResponse.From(
            Record([Item("comment", required: false)], Value("comment", new MissingValue(NullFlavor.NotAsked))),
            null);
        optionalUnasked.Complete.Should().BeFalse("NotAsked does not count as a recorded value");

        var optionalRecorded = FormResponse.From(
            Record([Item("comment", required: false), Item("notes", required: false)], Value("comment", new TextValue("Patient rested 5 min"))),
            null);
        optionalRecorded.Complete.Should().BeTrue();

        var zeroItems = FormResponse.From(Record([]), null);
        zeroItems.Complete.Should().BeTrue();
    }

    /// <summary>
    /// Form items with terminology bindings expose their pinned code-system version, codelist code, and hydrated codelist
    /// options while items pinned to a code-system version without a codelist expose null options.
    /// </summary>
    [Fact(DisplayName = "FormResponse_MapsItemTerminology_AndCodelistOptions")]
    public void FormResponseMapsItemTerminologyAndCodelistOptions()
    {
        var csVersion = CodeSystemVersionId.New();
        var position = new CollectionItem(
            "position",
            ConceptRef.New(),
            Terminology: new TerminologyBinding(csVersion, "C71148"),
            ValueKind: ObservationValueKind.Coded,
            Required: true);
        var llt = new CollectionItem(
            "ae_llt",
            ConceptRef.New(),
            Terminology: new TerminologyBinding(csVersion),
            ValueKind: ObservationValueKind.Coded);
        IReadOnlyDictionary<string, IReadOnlyList<CodelistOptionView>> codelists =
            new Dictionary<string, IReadOnlyList<CodelistOptionView>>(StringComparer.Ordinal)
            {
                ["position"] =
                [
                    new CodelistOptionView("SITTING", "Sitting", "SITTING"),
                    new CodelistOptionView("SUPINE", "Supine", "SUPINE"),
                ],
            };

        var response = FormResponse.From(RecordWithCodelists([position, llt], codelists), null);

        var posItem = response.Items.Single(i => i.ItemId == "position");
        posItem.ValueKind.Should().Be("Coded");
        posItem.CodeSystemVersionId.Should().Be(csVersion.Value);
        posItem.Codelist.Should().Be("C71148");
        posItem.CodelistOptions.Should().Equal(
            new CodelistOptionView("SITTING", "Sitting", "SITTING"),
            new CodelistOptionView("SUPINE", "Supine", "SUPINE"));

        var lltItem = response.Items.Single(i => i.ItemId == "ae_llt");
        lltItem.ValueKind.Should().Be("Coded");
        lltItem.CodeSystemVersionId.Should().Be(csVersion.Value);
        lltItem.Codelist.Should().BeNull();
        lltItem.CodelistOptions.Should().BeNull();

        var blindedResponse = FormResponse.From(
            RecordWithCodelists([position, llt], codelists, Value("position", new CodedValue(csVersion, "SITTING"))),
            null,
            blindedItemIds: new HashSet<string>(StringComparer.Ordinal) { "position" });
        var blindedPos = blindedResponse.Items.Single(i => i.ItemId == "position");
        blindedPos.Value.Should().Be(new MissingValue(NullFlavor.Masked));
        blindedPos.CodeSystemVersionId.Should().BeNull();
        blindedPos.Codelist.Should().BeNull();
        blindedPos.CodelistOptions.Should().BeNull();

        var blindedNotAsked = FormResponse.From(
            RecordWithCodelists([position], codelists, Value("position", new MissingValue(NullFlavor.NotAsked))),
            null,
            blindedItemIds: new HashSet<string>(StringComparer.Ordinal) { "position" });
        blindedNotAsked.Items.Single(i => i.ItemId == "position").Value.Should().Be(new MissingValue(NullFlavor.NotAsked));
        blindedNotAsked.Items.Single(i => i.ItemId == "position").CodelistOptions.Should().BeNull();

        var recordWithBlindedObs = RecordWithCodelists(
            [position],
            codelists,
            Value("position", new CodedValue(csVersion, "SITTING"))) with
        {
            BlindedItemIds = new HashSet<string>(StringComparer.Ordinal) { "position" },
        };
        recordWithBlindedObs.MaskBlinded().ItemCodelists.Should().BeNull();
    }

    /// <summary>
    /// Listing an enrollment's forms validates enrollment_id (400), checks read access on the enrollment before touching
    /// records (403), and returns mapped form summaries when visible (200).
    /// </summary>
    [Fact(DisplayName = "FormEndpoints_ListForEnrollment_EnforcesReadAuthority_AndMapsSummaries")]
    public async Task FormEndpointsListForEnrollmentEnforcesReadAuthorityAndMapsSummaries()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var enrollment = EnrollmentId.New();
        var summary = new CollectionInstanceSummary(
            CollectionInstanceId.New(),
            enrollment,
            ParticipantId.New(),
            StudyId.New(),
            StudySiteId.New(),
            ProtocolVersionId.New(),
            "cs.vitals",
            "act.week12",
            At,
            "crc@example.test",
            At,
            2,
            false,
            3,
            1,
            "Vital signs");
        var http = await ContextWithTenantAsync(tenant);
        var records = new StubCollectionInstanceRecords([summary]);

        var missing = await FormEndpoints.ListForEnrollmentAsync(null, http, records, new StubReadAccess(true), ct);
        missing.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        var emptyGuid = await FormEndpoints.ListForEnrollmentAsync(Guid.Empty, http, records, new StubReadAccess(true), ct);
        emptyGuid.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        records.ListCalls.Should().Be(0);

        var access = new StubReadAccess(false);
        var denied = await FormEndpoints.ListForEnrollmentAsync(enrollment.Value, http, records, access, ct);
        denied.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        access.CheckedNode.Should().Be(NodeRef.For(enrollment));
        records.ListCalls.Should().Be(0);

        var allowed = await FormEndpoints.ListForEnrollmentAsync(enrollment.Value, http, records, new StubReadAccess(true), ct);
        var ok = allowed.Result.Should().BeOfType<Ok<IReadOnlyList<FormSummaryResponse>>>().Subject;
        ok.Value.Should().ContainSingle().Which.Should().Match<FormSummaryResponse>(s =>
            s.FormId == summary.CollectionInstanceId.Value
            && s.EnrollmentId == enrollment.Value
            && s.CollectionSpecId == "cs.vitals"
            && s.CollectionTitle == "Vital signs"
            && s.PlannedActivityId == "act.week12"
            && !s.Complete
            && s.ItemCount == 3
            && s.RecordedCount == 1
            && s.Version == 2);
        records.ListCalls.Should().Be(1);
    }

    /// <summary>
    /// The grant gives the role read, insert and update on the module's schema, delete only on the used signature tokens,
    /// and refuses a name that is not a role.
    /// </summary>
    [Fact(DisplayName = "ExecutionModuleDatabase_GrantAppRoleSql_GrantsTheModuleSchema_AndRefusesBadNames")]
    public void ExecutionModuleDatabaseGrantAppRoleSqlGrantsTheModuleSchemaAndRefusesBadNames()
    {
        var sql = ExecutionModuleDatabase.GrantAppRoleSql("cadence_app");
        var injected = () => ExecutionModuleDatabase.GrantAppRoleSql("app\"; DROP SCHEMA execution; --");

        sql.Should().Contain("GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA \"execution\" TO \"cadence_app\"")
            .And.Contain("REVOKE ALL ON \"execution\".\"__ef_migrations_history\" FROM \"cadence_app\"")
            .And.Contain("GRANT DELETE ON \"execution\".\"consumed_signature_tokens\" TO \"cadence_app\"");
        sql.Split('\n').Where(line => line.Contains("DELETE", StringComparison.Ordinal)).Should().ContainSingle();
        injected.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// Previewing form values resolves narrow header metadata through <see cref="ICollectionInstanceRecords.FindHeaderAsync"/>
    /// without calling full <see cref="ICollectionInstanceRecords.FindAsync(TenantId, CollectionInstanceId, CancellationToken)"/>,
    /// checks enrollment visibility on <see cref="CollectionInstanceHeader.EnrollmentId"/> only, and forwards the header
    /// directly to <see cref="ICollectionValidationService.PreviewFormAsync(TenantId, CollectionInstanceHeader, IReadOnlyDictionary{string, ObservationValue?}, DateOnly, bool, CancellationToken)"/>.
    /// </summary>
    [Fact(DisplayName = "FormEndpoints_PreviewAsync_ForwardsNarrowHeaderWithoutFindAsync")]
    public async Task FormEndpointsPreviewAsyncForwardsNarrowHeaderWithoutFindAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var record = Record(
            [Item("sbp", required: true), Item("dbp", required: true)],
            Value("sbp", new QuantityValue(140m, "mm[Hg]")));
        var validation = new RecordingValidationService(
        [
            new CollectionPreviewWarning("vitals.pack", "R1", 1, ValidationSeverity.Warning, "cs.vitals", "sbp", "High systolic BP"),
        ]);
        var services = new ServiceCollection()
            .AddSingleton<ICollectionValidationService>(validation)
            .BuildServiceProvider();
        var http = await ContextWithTenantAsync(tenant, services);
        var records = new StubCollectionInstanceRecords([], [record]);
        var readAccess = new StubReadAccess(canSee: true, canUnblind: true);
        var request = new PreviewFormValuesRequest([new PreviewFormItemValueRequest("sbp", new QuantityValue(185m, "mm[Hg]"))]);

        var response = await FormEndpoints.PreviewAsync(
            record.CollectionInstanceId.Value, request, http, records, readAccess, new FixedClock(At), ct);

        var ok = response.Result.Should().BeOfType<Ok<FormPreviewResponse>>().Subject;
        ok.Value!.FormId.Should().Be(record.CollectionInstanceId.Value);
        ok.Value.Warnings.Should().ContainSingle().Which.RuleId.Should().Be("R1");
        records.FindHeaderCalls.Should().Be(1);
        records.FindCalls.Should().Be(0);
        readAccess.CheckedNode.Should().Be(NodeRef.For(record.EnrollmentId));
        validation.PreviewHeaderCalls.Should().Be(1);
        validation.LastUnblinded.Should().BeTrue();
        validation.PreviewRecordCalls.Should().Be(0);
        validation.PreviewByIdCalls.Should().Be(0);
    }

    /// <summary>
    /// Previewing form values preserves 400/404/403 status codes and forwards blinded (<c>false</c>) when the caller
    /// cannot exercise <c>enrollment.unblind</c>.
    /// </summary>
    [Fact(DisplayName = "FormEndpoints_PreviewAsync_EnforcesStatusCodesAndUnblindProbeOnHeader")]
    public async Task FormEndpointsPreviewAsyncEnforcesStatusCodesAndUnblindProbeOnHeader()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var record = Record([Item("sbp", required: true)]);
        var validation = new RecordingValidationService([]);
        var services = new ServiceCollection()
            .AddSingleton<ICollectionValidationService>(validation)
            .BuildServiceProvider();
        var http = await ContextWithTenantAsync(tenant, services);
        var headers = new Dictionary<CollectionInstanceId, CollectionInstanceHeader>
        {
            [record.CollectionInstanceId] = CollectionInstanceHeader.From(record),
        };
        var records = new StubCollectionInstanceRecords([], headers: headers);
        var clock = new FixedClock(At);

        var badNull = await FormEndpoints.PreviewAsync(
            record.CollectionInstanceId.Value, null, http, records, new StubReadAccess(true), clock, ct);
        badNull.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        var badBlankItem = await FormEndpoints.PreviewAsync(
            record.CollectionInstanceId.Value,
            new PreviewFormValuesRequest([new PreviewFormItemValueRequest("   ", new TextValue("x"))]),
            http,
            records,
            new StubReadAccess(true),
            clock,
            ct);
        badBlankItem.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        records.FindHeaderCalls.Should().Be(0);

        var validReq = new PreviewFormValuesRequest([new PreviewFormItemValueRequest("sbp", new QuantityValue(130m, "mm[Hg]"))]);
        var missing = await FormEndpoints.PreviewAsync(
            Guid.NewGuid(), validReq, http, records, new StubReadAccess(true), clock, ct);
        missing.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status404NotFound);

        var hiddenAccess = new StubReadAccess(canSee: false);
        var forbidden = await FormEndpoints.PreviewAsync(
            record.CollectionInstanceId.Value, validReq, http, records, hiddenAccess, clock, ct);
        forbidden.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        hiddenAccess.CheckedNode.Should().Be(NodeRef.For(record.EnrollmentId));
        validation.PreviewHeaderCalls.Should().Be(0);

        var blindedAccess = new StubReadAccess(canSee: true, canUnblind: false);
        var blindedOk = await FormEndpoints.PreviewAsync(
            record.CollectionInstanceId.Value, validReq, http, records, blindedAccess, clock, ct);
        blindedOk.Result.Should().BeOfType<Ok<FormPreviewResponse>>();
        validation.PreviewHeaderCalls.Should().Be(1);
        validation.LastUnblinded.Should().BeFalse();
        records.FindCalls.Should().Be(0);
    }

    /// <summary>
    /// Saving form values returns the hydrated <see cref="FormResponse"/> in the same response so callers do not issue a
    /// follow-up <c>GET /forms/{formId}</c> round-trip.
    /// </summary>
    [Fact(DisplayName = "FormEndpoints_SaveAsync_ReturnsHydratedFormResponse")]
    public async Task FormEndpointsSaveAsyncReturnsHydratedFormResponse()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var sbpObs = ObservationId.New();
        var initial = Record([Item("sbp", required: true)]);
        var updated = new CollectionInstanceRecord(
            initial.CollectionInstanceId,
            initial.EnrollmentId,
            initial.ParticipantId,
            initial.StudyId,
            initial.StudySiteId,
            initial.ProtocolVersionId,
            initial.CollectionSpecId,
            initial.PlannedActivityId,
            initial.CollectedAt,
            initial.OpenedBy,
            initial.OpenedAt,
            2,
            initial.Items,
            [new CollectedValueView("sbp", sbpObs, ConceptRef.New(), new QuantityValue(124m, "mm[Hg]"), At, 1, "crc@example.test", At)],
            [],
            [],
            [],
            "hash-v2",
            "Vital signs");
        var validDesign = new ProtocolDesign
        {
            Title = "Vital Signs Protocol",
            CollectionSpecs = [new CollectionSpec("cs.vitals", "Vital signs", initial.Items)],
        };
        var validDesignJson = ProtocolDesignDocument.Write(validDesign);
        var http = await ContextWithTenantAsync(tenant);
        http.Request.Headers[FormEndpoints.IdempotencyKeyHeader] = "idem-save-1";
        var records = new StubCollectionInstanceRecords(
            [],
            [updated],
            headers: new Dictionary<CollectionInstanceId, CollectionInstanceHeader>
            {
                [initial.CollectionInstanceId] = CollectionInstanceHeader.From(initial),
            });
        var sender = new StubCommandSender(
            new CollectedValuesState(
                initial.CollectionInstanceId,
                2,
                [new CollectedValueState("sbp", sbpObs, new QuantityValue(124m, "mm[Hg]"), 1, true)]),
            protocolContentToRead: validDesignJson);
        var request = new SaveFormValuesRequest(
            [new FormValueRequest("sbp", new QuantityValue(124m, "mm[Hg]"), 0, null, null)]);

        int protocolReads;
        Results<Ok<FormSavedResponse>, ProblemHttpResult> response;
        using (var readScope = ProtocolDesignDocument.MeasureReads())
        {
            response = await FormEndpoints.SaveAsync(
                initial.CollectionInstanceId.Value,
                request,
                http,
                records,
                sender,
                new FixedChangeReason("Initial vitals entry"),
                ct,
                contexts: null,
                access: new StubReadAccess(true, canSign: true));
            protocolReads = readScope.Count;
        }

        var ok = response.Result.Should().BeOfType<Ok<FormSavedResponse>>().Subject;
        ok.Value!.Version.Should().Be(2);
        ok.Value.Values.Should().ContainSingle().Which.Revision.Should().Be(1);
        ok.Value.Form.Should().NotBeNull();
        ok.Value.Form!.Version.Should().Be(2);
        ok.Value.Form.Complete.Should().BeTrue();
        ok.Value.Form.CanSign.Should().BeTrue();
        ok.Value.Form.Items.Should().ContainSingle().Which.Revision.Should().Be(1);
        records.FindHeaderCalls.Should().Be(1, "pre-save authorization resolves EnrollmentId via FindHeaderAsync");
        records.FindCalls.Should().Be(1, "only the post-save hydrated FormResponse read calls FindAsync");
        records.LastGoverningDesign.Should().NotBeNull();
        records.LastGoverningDesign!.Title.Should().Be("Vital Signs Protocol");
        protocolReads.Should().Be(1, "SaveAsync parses governing protocol content at most once per request");
    }
}
