using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Evidence;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Verifies <c>bc-09</c> Observations and Corrections (<c>WORK-FEAT-757</c> via <c>ADR-2621</c> parity
/// projection adapter, <c>WORK-FEAT-759</c> grouped withdrawal, and <c>WORK-FEAT-760</c> unpaged counts).
/// </summary>
public sealed class ObservationParityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 16, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(Now);
    private readonly InMemoryObservationParityStore _store = new();
    private readonly ObservationParityService _service;
    private readonly TenantId _tenant = TenantId.New();

    public ObservationParityTests()
    {
        _service = new ObservationParityService(_store, _clock);
    }

    private ManagedObservationEntry SeedObservation(
        ParticipantId participant,
        string conceptCode,
        decimal numericValue,
        DateTimeOffset observedAt,
        ObservationId? parentGroupId = null)
    {
        var obs = Observation.Record(
            ObservationId.New(),
            _tenant,
            EnrollmentId.New(),
            participant,
            StudyId.New(),
            new ConceptRef(ConceptId.New(), 1),
            new QuantityValue(numericValue, "mm[Hg]"),
            observedAt,
            "Initial clinical capture",
            "crc@site.test",
            observedAt).Value!;
        var entry = new ManagedObservationEntry(obs, conceptCode, parentGroupId);
        _store.Add(entry);
        return entry;
    }

    [Fact]
    public async Task WorkFeat757_AmendFinalObservation_ProjectionNoOpAndUnauthorized()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = ParticipantId.New();
        var entry = SeedObservation(patient, "SYSBP", 142m, Now.AddHours(-2));
        var originalRevisionId = entry.Observation.Revisions[0].Id;

        var grants = new HashSet<string>(StringComparer.Ordinal) { ObservationParityCapabilities.CorrectObservation };
        var noGrants = new HashSet<string>(StringComparer.Ordinal);

        // Boundary: unchanged save emits no new revision and voids no predecessor
        var unchanged = await _service.AmendFinalObservationAsync(
            _tenant, entry.Id, new QuantityValue(142m, "mm[Hg]"), "Rechecked same value", "crc@site.test", grants, ct);
        unchanged.IsSuccess.Should().BeTrue();
        unchanged.Value!.Amended.Should().BeFalse();
        unchanged.Value.PredecessorVoided.Should().BeFalse();
        entry.Observation.Revisions.Should().HaveCount(1);

        // Missing grant: denied and no clinical change committed
        var denied = await _service.AmendFinalObservationAsync(
            _tenant, entry.Id, new QuantityValue(126m, "mm[Hg]"), "Corrected cuff calibration", "viewer@site.test", noGrants, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(ObservationParityErrors.Unauthorized);
        entry.Observation.Revisions.Should().HaveCount(1);

        // Authorized: changed value appends ADR-2621 revision under stable ObservationId and projects predecessor/successor chain
        var amended = await _service.AmendFinalObservationAsync(
            _tenant, entry.Id, new QuantityValue(126m, "mm[Hg]"), "Corrected cuff calibration", "crc@site.test", grants, ct);
        amended.IsSuccess.Should().BeTrue();
        amended.Value!.ObservationId.Should().Be(entry.Id);
        amended.Value.Amended.Should().BeTrue();
        amended.Value.PredecessorVoided.Should().BeTrue();
        amended.Value.PredecessorRevisionId.Should().Be(originalRevisionId);
        amended.Value.PredecessorRevisionNumber.Should().Be(1);
        amended.Value.SuccessorRevisionNumber.Should().Be(2);
        amended.Value.PredecessorVoidReason.Should().Be("Corrected cuff calibration");
        amended.Value.CurrentValue.Should().Be(new QuantityValue(126m, "mm[Hg]"));
        entry.Observation.Revisions.Should().HaveCount(2);
    }

    [Fact]
    public async Task WorkFeat759_WithdrawGroupedObservation_AuthorizedBlankRollbackAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = ParticipantId.New();
        var group = SeedObservation(patient, "VITALS_PANEL", 1m, Now.AddHours(-2));
        var member1 = SeedObservation(patient, "SYSBP", 120m, Now.AddHours(-2), group.Id);
        var member2 = SeedObservation(patient, "DIABP", 80m, Now.AddHours(-2), group.Id);

        var grants = new HashSet<string>(StringComparer.Ordinal) { ObservationParityCapabilities.WithdrawObservation };
        var noGrants = new HashSet<string>(StringComparer.Ordinal);

        // Boundary: blank reason fails and every active member remains active
        var blank = await _service.WithdrawGroupAsync(_tenant, group.Id, "   ", "steward@site.test", grants, ct);
        blank.IsSuccess.Should().BeFalse();
        blank.Error.Should().Be(ObservationParityErrors.WithdrawalReasonRequired);
        group.IsVoided.Should().BeFalse();
        member1.IsVoided.Should().BeFalse();
        member2.IsVoided.Should().BeFalse();

        // Missing grant: denied and no change committed
        var denied = await _service.WithdrawGroupAsync(_tenant, group.Id, "Entered on wrong visit", "viewer@site.test", noGrants, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(ObservationParityErrors.Unauthorized);
        group.IsVoided.Should().BeFalse();

        // Authorized: group and both active members are voided atomically
        var withdrawn = await _service.WithdrawGroupAsync(_tenant, group.Id, "Entered on wrong visit", "steward@site.test", grants, ct);
        withdrawn.IsSuccess.Should().BeTrue();
        withdrawn.Value!.NewlyVoidedMemberIds.Should().BeEquivalentTo([member1.Id, member2.Id]);
        group.IsVoided.Should().BeTrue();
        member1.IsVoided.Should().BeTrue();
        member2.IsVoided.Should().BeTrue();
        member1.VoidReason.Should().Be("Entered on wrong visit");
    }

    [Fact]
    public async Task WorkFeat760_CountMatchingObservations_DefaultFilterIncludeVoidedAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = ParticipantId.New();
        SeedObservation(patient, "SYSBP", 118m, Now.AddHours(-4));
        SeedObservation(patient, "SYSBP", 120m, Now.AddHours(-3));
        SeedObservation(patient, "SYSBP", 122m, Now.AddHours(-2));
        var withdrawnObs = SeedObservation(patient, "SYSBP", 125m, Now.AddHours(-1));

        var withdrawGrants = new HashSet<string>(StringComparer.Ordinal) { ObservationParityCapabilities.WithdrawObservation };
        (await _service.WithdrawGroupAsync(_tenant, withdrawnObs.Id, "Invalid reading", "steward@site.test", withdrawGrants, ct)).IsSuccess.Should().BeTrue();

        var readGrants = new HashSet<string>(StringComparer.Ordinal) { ObservationParityCapabilities.ReadObservation };
        var noGrants = new HashSet<string>(StringComparer.Ordinal);

        // Authorized: 3 active + 1 withdrawn; pageSize=1 returns 1 listed row and unpaged count = 3
        var defaultFilter = new ObservationQueryFilter(_tenant, patient, "SYSBP", IncludeVoided: false, Page: 1, PageSize: 1);
        var listed = await _service.ListObservationsAsync(defaultFilter, readGrants, ct);
        var count = await _service.CountObservationsAsync(defaultFilter, readGrants, ct);
        listed.IsSuccess.Should().BeTrue();
        listed.Value.Should().HaveCount(1);
        count.IsSuccess.Should().BeTrue();
        count.Value.Should().Be(3);

        // Boundary: explicit IncludeVoided=true includes withdrawn record in both unpaged match set and count
        var includeVoidedFilter = new ObservationQueryFilter(_tenant, patient, "SYSBP", IncludeVoided: true, Page: 1, PageSize: 10);
        var listedAll = await _service.ListObservationsAsync(includeVoidedFilter, readGrants, ct);
        var countAll = await _service.CountObservationsAsync(includeVoidedFilter, readGrants, ct);
        listedAll.IsSuccess.Should().BeTrue();
        listedAll.Value.Should().HaveCount(4);
        countAll.IsSuccess.Should().BeTrue();
        countAll.Value.Should().Be(4);

        // Missing grant: denied, no restricted record or count returned
        (await _service.ListObservationsAsync(defaultFilter, noGrants, ct)).Error.Should().Be(ObservationParityErrors.Unauthorized);
        (await _service.CountObservationsAsync(defaultFilter, noGrants, ct)).Error.Should().Be(ObservationParityErrors.Unauthorized);
    }

    [Fact]
    public void WorkFeat755_RecordGroup_CreatesValuelessContainerAndLinksChildMembers()
    {
        var enrollmentId = EnrollmentId.New();
        var participantId = ParticipantId.New();
        var studyId = StudyId.New();
        var panelConcept = new ConceptRef(ConceptId.New(), 1);
        var systolicConcept = new ConceptRef(ConceptId.New(), 1);

        var groupResult = Observation.RecordGroup(
            ObservationId.New(),
            _tenant,
            enrollmentId,
            participantId,
            studyId,
            panelConcept,
            Now.AddMinutes(-10),
            "Vitals panel capture",
            "crc@site.test",
            Now);

        groupResult.IsSuccess.Should().BeTrue();
        var group = groupResult.Value!;
        group.IsGroup.Should().BeTrue();
        group.Value.Should().Be(new MissingValue(NullFlavor.NotApplicable));
        group.ParentGroupId.Should().BeNull();

        var childResult = Observation.Record(
            ObservationId.New(),
            _tenant,
            enrollmentId,
            participantId,
            studyId,
            systolicConcept,
            new QuantityValue(122m, "mm[Hg]"),
            Now.AddMinutes(-10),
            "Systolic member",
            "crc@site.test",
            Now,
            parentGroupId: group.Id);

        childResult.IsSuccess.Should().BeTrue();
        childResult.Value!.IsGroup.Should().BeFalse();
        childResult.Value.ParentGroupId.Should().Be(group.Id);
    }

    [Fact]
    public void WorkFeat756_ObservationLinkedToEncounter_PreservesEncounterIdAndAuthoritativeParticipant()
    {
        var encounterId = Cadence.Kernel.Clinical.EncounterId.New();
        var authoritativeParticipant = ParticipantId.New();
        var obsResult = Observation.Record(
            ObservationId.New(),
            _tenant,
            EnrollmentId.New(),
            authoritativeParticipant,
            StudyId.New(),
            new ConceptRef(ConceptId.New(), 1),
            new QuantityValue(98.6m, "[degF]"),
            Now.AddMinutes(-5),
            "Encounter-linked temperature",
            "crc@site.test",
            Now,
            encounterId: encounterId);

        obsResult.IsSuccess.Should().BeTrue();
        obsResult.Value!.EncounterId.Should().Be(encounterId);
        obsResult.Value.ParticipantId.Should().Be(authoritativeParticipant);
    }

    [Fact]
    public void WorkFeat758_MultiRevisionObservation_PreservesOrderedPredecessorChain()
    {
        var obs = Observation.Record(
            ObservationId.New(),
            _tenant,
            EnrollmentId.New(),
            ParticipantId.New(),
            StudyId.New(),
            new ConceptRef(ConceptId.New(), 1),
            new QuantityValue(182m, "mm[Hg]"),
            Now.AddHours(-3),
            "Initial entry",
            "crc@site.test",
            Now.AddHours(-3)).Value!;

        obs.Correct(new QuantityValue(140m, "mm[Hg]"), "First correction", "crc@site.test", Now.AddHours(-2)).Should().BeNull();
        obs.Correct(new QuantityValue(126m, "mm[Hg]"), "Second correction", "crc@site.test", Now.AddHours(-1)).Should().BeNull();

        obs.Revisions.Select(r => r.Number).Should().Equal(1, 2, 3);
        var asOf2 = obs.Revisions.Where(r => r.Number <= 2).OrderBy(r => r.Number).ToList();
        asOf2.Should().HaveCount(2);
        asOf2[^1].Value.Should().Be(new QuantityValue(140m, "mm[Hg]"));
    }

    private sealed class InMemoryObservationParityStore : IObservationParityStore
    {
        private readonly Dictionary<ObservationId, ManagedObservationEntry> _entries = [];

        public void Add(ManagedObservationEntry entry) => _entries[entry.Id] = entry;

        public Task<ManagedObservationEntry?> FindAsync(TenantId tenantId, ObservationId observationId, CancellationToken ct) =>
            Task.FromResult(_entries.TryGetValue(observationId, out var e) && e.TenantId == tenantId ? e : null);

        public Task<IReadOnlyList<ManagedObservationEntry>> ListGroupMembersAsync(TenantId tenantId, ObservationId groupId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ManagedObservationEntry>>(
                _entries.Values.Where(e => e.TenantId == tenantId && e.ParentGroupId == groupId).ToArray());

        public Task<IReadOnlyList<ManagedObservationEntry>> ListByTenantAsync(TenantId tenantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ManagedObservationEntry>>(
                _entries.Values.Where(e => e.TenantId == tenantId).ToArray());

        public Task SaveBatchAsync(IReadOnlyList<ManagedObservationEntry> entries, CancellationToken ct)
        {
            foreach (var entry in entries)
            {
                _entries[entry.Id] = entry;
            }

            return Task.CompletedTask;
        }
    }
}
