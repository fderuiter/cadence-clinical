using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Verifies <c>bc-07</c> Patient Identity Stewardship (<c>WORK-FEAT-744</c>, <c>WORK-FEAT-745</c>)
/// across authorized, boundary, and missing-grant scenarios.
/// </summary>
public sealed class PatientIdentityStewardshipTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(Now);
    private readonly InMemoryStewardshipStore _store = new();
    private readonly PatientIdentityStewardshipService _service;
    private readonly TenantId _tenant = TenantId.New();

    public PatientIdentityStewardshipTests()
    {
        _service = new PatientIdentityStewardshipService(_store, _clock);
    }

    [Fact]
    public async Task WorkFeat744_WithdrawPatientIdentifier_AuthorizedBoundaryAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = ParticipantId.New();
        _store.AddPatient(new PatientStewardshipRecord(_tenant, patient));
        var id1 = new PatientIdentifierRecord(Guid.CreateVersion7(), _tenant, patient, "MRN", "MRN-1001");
        var id2 = new PatientIdentifierRecord(Guid.CreateVersion7(), _tenant, patient, "MRN", "MRN-1002");
        _store.AddIdentifier(id1);
        _store.AddIdentifier(id2);

        var stewardGrants = new HashSet<string>(StringComparer.Ordinal) { PatientStewardshipCapabilities.WithdrawIdentifier };
        var noGrants = new HashSet<string>(StringComparer.Ordinal);

        // Boundary: blank reason fails and identifier remains active
        var blank = await _service.WithdrawIdentifierAsync(_tenant, id1.Id, "  ", "steward@site.test", stewardGrants, ct);
        blank.IsSuccess.Should().BeFalse();
        blank.Error.Should().Be(PatientStewardshipErrors.WithdrawalReasonRequired);
        id1.IsVoided.Should().BeFalse();

        // Missing grant: denied and no change committed
        var denied = await _service.WithdrawIdentifierAsync(_tenant, id1.Id, "Typo", "viewer@site.test", noGrants, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(PatientStewardshipErrors.Unauthorized);
        id1.IsVoided.Should().BeFalse();

        // Authorized: withdraw id1 -> excluded from routine lookup while id2 still resolves the patient
        var withdrawn = await _service.WithdrawIdentifierAsync(_tenant, id1.Id, "Duplicate MRN assigned in error", "steward@site.test", stewardGrants, ct);
        withdrawn.IsSuccess.Should().BeTrue();
        id1.IsVoided.Should().BeTrue();

        (await _service.LookupActivePatientByIdentifierAsync(_tenant, "MRN", "MRN-1001", ct)).Should().BeNull();
        (await _service.LookupActivePatientByIdentifierAsync(_tenant, "MRN", "MRN-1002", ct)).Should().Be(patient);
    }

    [Fact]
    public async Task WorkFeat745_ConsolidateDuplicateIdentities_AuthorizedBoundaryAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var survivor = ParticipantId.New();
        var duplicate = ParticipantId.New();
        _store.AddPatient(new PatientStewardshipRecord(_tenant, survivor));
        _store.AddPatient(new PatientStewardshipRecord(_tenant, duplicate));

        var visit = ClinicalVisit.Create(VisitId.New(), _tenant, duplicate, Now.AddHours(-4), null).Value!;
        var enc1 = ClinicalEncounter.Record(EncounterId.New(), _tenant, duplicate, "Intake", Now.AddHours(-3), Now, visit).Value!;
        var enc2 = ClinicalEncounter.Record(EncounterId.New(), _tenant, duplicate, "Vitals", Now.AddHours(-2), Now, visit).Value!;
        var groupObsId = ObservationId.New();
        var groupObs = new PatientObservationLink(groupObsId, _tenant, duplicate, parentGroupId: null);
        var childObs1 = new PatientObservationLink(ObservationId.New(), _tenant, duplicate, parentGroupId: groupObsId);
        var childObs2 = new PatientObservationLink(ObservationId.New(), _tenant, duplicate, parentGroupId: groupObsId);

        _store.AddVisit(visit);
        _store.AddEncounter(enc1);
        _store.AddEncounter(enc2);
        _store.AddObservation(groupObs);
        _store.AddObservation(childObs1);
        _store.AddObservation(childObs2);

        var stewardGrants = new HashSet<string>(StringComparer.Ordinal) { PatientStewardshipCapabilities.ConsolidatePatients };
        var noGrants = new HashSet<string>(StringComparer.Ordinal);

        // Boundary: self-consolidation fails and reassociates nothing
        var selfMerge = await _service.ConsolidateDuplicatePatientsAsync(_tenant, survivor, survivor, "Self merge", "steward@site.test", stewardGrants, ct);
        selfMerge.IsSuccess.Should().BeFalse();
        selfMerge.Error.Should().Be(PatientStewardshipErrors.SelfConsolidationForbidden);
        _store.MovedLinks.Should().BeEmpty();

        // Missing grant: denied and no clinical change committed
        var denied = await _service.ConsolidateDuplicatePatientsAsync(_tenant, survivor, duplicate, "Duplicate registration", "viewer@site.test", noGrants, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(PatientStewardshipErrors.Unauthorized);
        visit.ParticipantId.Should().Be(duplicate);

        // Authorized consolidation: duplicate voided, survivor owns visit, 2 encounters, and grouped observation hierarchy preserved
        var consolidated = await _service.ConsolidateDuplicatePatientsAsync(
            _tenant, survivor, duplicate, "Confirmed duplicate chart", "steward@site.test", stewardGrants, ct);
        consolidated.IsSuccess.Should().BeTrue();
        consolidated.Value!.MovedLinks.Should().HaveCount(6);

        var dupRecord = (await _store.FindPatientAsync(_tenant, duplicate, ct))!;
        dupRecord.IsVoided.Should().BeTrue();
        dupRecord.SupersededByParticipantId.Should().Be(survivor);

        visit.ParticipantId.Should().Be(survivor);
        enc1.ParticipantId.Should().Be(survivor);
        enc2.ParticipantId.Should().Be(survivor);
        groupObs.ParticipantId.Should().Be(survivor);
        childObs1.ParticipantId.Should().Be(survivor);
        childObs2.ParticipantId.Should().Be(survivor);
        childObs1.ParentGroupId.Should().Be(groupObsId);
        childObs2.ParentGroupId.Should().Be(groupObsId);
    }

    private sealed class InMemoryStewardshipStore : IPatientIdentityStewardshipStore
    {
        private readonly Dictionary<ParticipantId, PatientStewardshipRecord> _patients = [];
        private readonly Dictionary<Guid, PatientIdentifierRecord> _identifiers = [];
        private readonly List<ClinicalVisit> _visits = [];
        private readonly List<ClinicalEncounter> _encounters = [];
        private readonly List<PatientObservationLink> _observations = [];
        public List<MovedRecordLink> MovedLinks { get; } = [];

        public void AddPatient(PatientStewardshipRecord record) => _patients[record.ParticipantId] = record;
        public void AddIdentifier(PatientIdentifierRecord id) => _identifiers[id.Id] = id;
        public void AddVisit(ClinicalVisit visit) => _visits.Add(visit);
        public void AddEncounter(ClinicalEncounter encounter) => _encounters.Add(encounter);
        public void AddObservation(PatientObservationLink obs) => _observations.Add(obs);

        public Task<PatientIdentifierRecord?> FindIdentifierAsync(TenantId tenantId, Guid identifierId, CancellationToken ct) =>
            Task.FromResult(_identifiers.TryGetValue(identifierId, out var r) && r.TenantId == tenantId ? r : null);

        public Task<ParticipantId?> FindActivePatientByIdentifierAsync(TenantId tenantId, string identifierType, string value, CancellationToken ct)
        {
            var match = _identifiers.Values.FirstOrDefault(i =>
                i.TenantId == tenantId
                && !i.IsVoided
                && string.Equals(i.IdentifierType, identifierType, StringComparison.Ordinal)
                && string.Equals(i.Value, value, StringComparison.Ordinal));
            return Task.FromResult<ParticipantId?>(match?.ParticipantId);
        }

        public Task<PatientStewardshipRecord?> FindPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct) =>
            Task.FromResult(_patients.TryGetValue(participantId, out var p) && p.TenantId == tenantId ? p : null);

        public Task<IReadOnlyList<ClinicalVisit>> ListVisitsForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ClinicalVisit>>(_visits.Where(v => v.TenantId == tenantId && v.ParticipantId == participantId).ToArray());

        public Task<IReadOnlyList<ClinicalEncounter>> ListEncountersForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ClinicalEncounter>>(_encounters.Where(e => e.TenantId == tenantId && e.ParticipantId == participantId).ToArray());

        public Task<IReadOnlyList<PatientObservationLink>> ListObservationsForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientObservationLink>>(_observations.Where(o => o.TenantId == tenantId && o.ParticipantId == participantId).ToArray());

        public Task SaveIdentifierAsync(PatientIdentifierRecord identifier, CancellationToken ct)
        {
            _identifiers[identifier.Id] = identifier;
            return Task.CompletedTask;
        }

        public Task CommitConsolidationAsync(
            TenantId tenantId,
            PatientStewardshipRecord duplicate,
            IReadOnlyList<ClinicalVisit> movedVisits,
            IReadOnlyList<ClinicalEncounter> movedEncounters,
            IReadOnlyList<PatientObservationLink> movedObservations,
            IReadOnlyList<MovedRecordLink> movedLinks,
            CancellationToken ct)
        {
            _patients[duplicate.ParticipantId] = duplicate;
            MovedLinks.AddRange(movedLinks);
            return Task.CompletedTask;
        }
    }
}
