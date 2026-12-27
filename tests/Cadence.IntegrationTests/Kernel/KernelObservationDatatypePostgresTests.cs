using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// A value of another type than the governing protocol declares for its concept is refused before anything is written,
/// whether it is recorded on its own, corrected, or saved with a form (spec §10.2, ADR-2623). A value of the right type
/// is recorded however extreme it is: ranges are edit checks, which never refuse a fact (ADR-2624). Skipped unless
/// <c>CADENCE_TEST_POSTGRES</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelObservationDatatypePostgresTests(KernelPostgresFixture fixture) : IClassFixture<KernelPostgresFixture>
{
    private readonly KernelCollectionScenario _forms = new(fixture);

    /// <summary>One value of every type a pressure is not.</summary>
    public static TheoryData<string> OtherTypes => new("text", "boolean", "dateTime", "coded");

    /// <summary>A pressure recorded on its own as anything but a quantity is refused with 422 and writes nothing.</summary>
    [Theory(DisplayName = "DirectRecord_OfAnotherType_IsRefusedAndWritesNothing")]
    [MemberData(nameof(OtherTypes))]
    public async Task DirectRecordOfAnotherTypeIsRefusedAndWritesNothing(string type)
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        var concept = await ConceptOfAsync(form, Diastolic, ct);
        var before = await CountsAsync(form, ct);

        var refused = await fixture.Sender.SendAsync(Record(form, concept, ValueOf(type)), cancellationToken: ct);

        refused.IsSuccess.Should().BeFalse("a value of another type is not recorded");
        refused.Error!.Code.Should().Be(ObservationErrors.ValueInvalid.Code);
        refused.Error.HttpStatus.Should().Be(422);
        refused.Error.Message.Should().Contain(nameof(ObservationValueKind.Quantity));
        (await CountsAsync(form, ct)).Should().Be(before, "a refused observation writes nothing");
    }

    /// <summary>
    /// Naming another version of the concept is no way around its type: a revision changes a concept's label and
    /// definition, not what kind of value it takes.
    /// </summary>
    [Fact(DisplayName = "DirectRecord_NamingAnotherConceptVersion_IsHeldToTheSameType")]
    public async Task DirectRecordNamingAnotherConceptVersionIsHeldToTheSameType()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        var pinned = await ConceptOfAsync(form, Diastolic, ct);
        var revised = await _forms.Protocol.OkAsync(
            new ReviseConcept(
                form.Subject.Tenant, pinned.ConceptId, "Diastolic pressure", "Diastolic blood pressure, seated.", KernelProtocolScenario.Key(), "Clarified definition"),
            ct);
        revised.Version.Should().Be(pinned.Version + 1);

        var refused = await fixture.Sender.SendAsync(Record(form, revised, new TextValue("eighty")), cancellationToken: ct);

        refused.IsSuccess.Should().BeFalse("a value of another type is not recorded");
        refused.Error!.Code.Should().Be(ObservationErrors.ValueInvalid.Code);
    }

    /// <summary>
    /// An observation recorded on its own keeps its type when it is corrected; the reason it was not obtained fits any
    /// concept (K-FACT-3).
    /// </summary>
    [Fact(DisplayName = "DirectCorrection_ToAnotherType_IsRefused_AndToAMissingValueIsKept")]
    [KernelRule("K-FACT-3")]
    public async Task DirectCorrectionToAnotherTypeIsRefusedAndToAMissingValueIsKept()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        var concept = await ConceptOfAsync(form, Diastolic, ct);
        var recorded = await _forms.Protocol.OkAsync(Record(form, concept, Mmhg(80)), ct);
        var before = await CountsAsync(form, ct);

        var refused = await fixture.Sender.SendAsync(
            KernelObservationScenario.Correct(form.Subject.Tenant, recorded, new TextValue("eighty")), cancellationToken: ct);

        refused.IsSuccess.Should().BeFalse("a value of another type is not recorded");
        refused.Error!.Code.Should().Be(ObservationErrors.ValueInvalid.Code);
        (await CountsAsync(form, ct)).Should().Be(before, "a refused correction writes nothing");

        var missing = new MissingValue(NullFlavor.NotDone, "Cuff unavailable");
        var corrected = await _forms.Protocol.OkAsync(KernelObservationScenario.Correct(form.Subject.Tenant, recorded, missing), ct);
        corrected.Value.Should().Be(missing);
        corrected.Revision.Should().Be(2);
    }

    /// <summary>One value of the wrong type refuses the whole form save, the valid value beside it included.</summary>
    [Theory(DisplayName = "GroupedSave_WithOneValueOfAnotherType_IsRefusedWhole")]
    [MemberData(nameof(OtherTypes))]
    public async Task GroupedSaveWithOneValueOfAnotherTypeIsRefusedWhole(string type)
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        var before = await CountsAsync(form, ct);

        var refused = await fixture.Sender.SendAsync(
            Save(form, Value(Systolic, Mmhg(120)), Value(Diastolic, ValueOf(type))), cancellationToken: ct);

        refused.IsSuccess.Should().BeFalse("a value of another type is not recorded");
        refused.Error!.Code.Should().Be(CollectionErrors.ValuesInvalid.Code);
        refused.Error.HttpStatus.Should().Be(422);
        refused.Error.Errors!.Keys.Should().Equal(Diastolic);
        (await CountsAsync(form, ct)).Should().Be(before, "a refused save writes nothing");
    }

    /// <summary>
    /// A concept the protocol collects under two types takes either on its own, because a single observation names the
    /// concept and not the item; a type neither item declares is still refused.
    /// </summary>
    [Fact(DisplayName = "DirectRecord_OfAConceptCollectedUnderTwoTypes_TakesEither")]
    public async Task DirectRecordOfAConceptCollectedUnderTwoTypesTakesEither()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        var systolic = await ConceptOfAsync(form, Systolic, ct);
        (await ConceptOfAsync(form, Comment, ct)).Should().Be(systolic, "the form collects a quantity and a comment on this concept");

        await _forms.Protocol.OkAsync(Record(form, systolic, Mmhg(120)), ct);
        await _forms.Protocol.OkAsync(Record(form, systolic, new TextValue("Taken twice")), ct);
        var refused = await fixture.Sender.SendAsync(Record(form, systolic, new BooleanValue(true)), cancellationToken: ct);

        refused.IsSuccess.Should().BeFalse("a value of another type is not recorded");
        refused.Error!.Code.Should().Be(ObservationErrors.ValueInvalid.Code);
    }

    /// <summary>
    /// A value far outside any expected range is still a fact of the right type, so both paths record it (K-RULE-3).
    /// So is a value of a concept the protocol does not collect, which nothing types.
    /// </summary>
    [Fact(DisplayName = "OutOfRangeAndUncollectedValues_AreRecorded_OnBothPaths")]
    [KernelRule("K-RULE-3")]
    public async Task OutOfRangeAndUncollectedValuesAreRecordedOnBothPaths()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        var concept = await ConceptOfAsync(form, Diastolic, ct);

        var direct = await _forms.Protocol.OkAsync(Record(form, concept, Mmhg(900)), ct);
        var grouped = await _forms.Protocol.OkAsync(Save(form, Value(Diastolic, Mmhg(900))), ct);
        var uncollected = await _forms.Protocol.OkAsync(Record(form, new ConceptRef(ConceptId.New(), 1), new TextValue("Left arm")), ct);

        direct.Value.Should().Be(Mmhg(900));
        grouped.Values.Single().Value.Should().Be(Mmhg(900));
        uncollected.Value.Should().Be(new TextValue("Left arm"));
    }

    /// <summary>
    /// A correction is a new entry, so it answers to the protocol known to govern the observed time when it is made, even
    /// when that protocol was made effective, from an earlier date, after the first value was recorded. The
    /// first value stays as it was entered (K-FACT-1).
    /// </summary>
    [Fact(DisplayName = "DirectCorrection_AfterAProtocolIsMadeEffectiveFromEarlier_IsHeldToItsType")]
    public async Task DirectCorrectionAfterAProtocolIsMadeEffectiveFromEarlierIsHeldToItsType()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var subject = await _forms.Observations.NewEnrollmentAsync(ct);
        var concept = await _forms.DefineAsync(subject.Tenant, "Diastolic blood pressure", ct);
        var from = _forms.Tick();
        var recorded = await _forms.Protocol.OkAsync(Record(subject, concept, new TextValue("eighty")), ct);
        await _forms.EffectiveVersionAsync(subject.Tenant, subject.Study, ct, diastolicConcept: concept, effectiveFrom: from);

        var refused = await fixture.Sender.SendAsync(
            KernelObservationScenario.Correct(subject.Tenant, recorded, new TextValue("eighty-two")), cancellationToken: ct);

        refused.IsSuccess.Should().BeFalse("a value of another type is not recorded");
        refused.Error!.Code.Should().Be(ObservationErrors.ValueInvalid.Code);
        await _forms.Protocol.OkAsync(KernelObservationScenario.Correct(subject.Tenant, recorded, Mmhg(82)), ct);
        (await fixture.ObservationRecords.FindAsync(subject.Tenant, recorded.ObservationId, ct))!.Revisions.Select(r => r.Value)
            .Should().Equal(new TextValue("eighty"), Mmhg(82));
    }

    /// <summary>
    /// Content that is valid JSON but not a design declares no types, so it never stands between a site and a fact:
    /// the observation is recorded and corrected as if the protocol did not collect the concept.
    /// </summary>
    [Fact(DisplayName = "DirectRecord_UnderContentThatIsNotADesign_IsRecorded")]
    public async Task DirectRecordUnderContentThatIsNotADesignIsRecorded()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await _forms.NewFormAsync(ct);
        var concept = await ConceptOfAsync(form, Diastolic, ct);
        await ReplaceContentAsync(form.Version, """{"title":"Written before designs were structured"}""", ct);

        var recorded = await _forms.Protocol.OkAsync(Record(form, concept, new TextValue("eighty")), ct);
        var corrected = await _forms.Protocol.OkAsync(
            KernelObservationScenario.Correct(form.Subject.Tenant, recorded, new TextValue("eighty-two")), ct);

        corrected.Value.Should().Be(new TextValue("eighty-two"));
    }

    // Approved content is immutable and submission checks it, so only the server's superuser can put it in this state.
    private async Task ReplaceContentAsync(ProtocolVersionId version, string content, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString!);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "SET session_replication_role = replica; UPDATE kernel.protocol_versions SET content = @content WHERE id = @id", connection);
        command.Parameters.AddWithValue("content", content);
        command.Parameters.AddWithValue("id", version.Value);
        (await command.ExecuteNonQueryAsync(ct)).Should().Be(1);
    }

    private static ObservationValue ValueOf(string type) => type switch
    {
        "text" => new TextValue("80"),
        "boolean" => new BooleanValue(true),
        "dateTime" => new DateTimeValue("2026-03-14"),
        "coded" => new CodedValue(CodeSystemVersionId.New(), "C49488"),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a value type."),
    };

    private RecordObservation Record(Form form, ConceptRef concept, ObservationValue value) => Record(form.Subject, concept, value);

    private RecordObservation Record(KernelObservationScenario.Subject subject, ConceptRef concept, ObservationValue value) =>
        new(
            subject.Tenant,
            ObservationId.New(),
            subject.Enrollment,
            concept,
            value,
            _forms.Tick(),
            KernelProtocolScenario.Key(),
            KernelObservationScenario.EntryReason);

    private async Task<ConceptRef> ConceptOfAsync(Form form, string itemId, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(form.Subject.Tenant);
        var version = await db.ProtocolVersions.AsNoTracking().SingleAsync(v => v.Id == form.Version, ct);
        return ProtocolDesignDocument.Read(version.Content).Design!.CollectionSpecs
            .SelectMany(s => s.Items)
            .Single(i => i.Id == itemId)
            .Concept;
    }

    private async Task<(int Observations, int Revisions, int Audit, int Events, int Outbox)> CountsAsync(Form form, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(form.Subject.Tenant);
        return (
            await db.Observations.CountAsync(ct),
            await db.ObservationRevisions.CountAsync(ct),
            await db.AuditEntries.CountAsync(ct),
            await db.DomainEvents.CountAsync(ct),
            await db.OutboxMessages.CountAsync(ct));
    }
}
