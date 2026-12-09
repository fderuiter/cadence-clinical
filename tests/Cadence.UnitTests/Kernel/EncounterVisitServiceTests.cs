using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Clinical;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Verifies all 5 P0 <c>bc-08</c> Encounters and Visits requirements (<c>WORK-FEAT-746</c>, <c>747</c>,
/// <c>749</c>, <c>751</c>, <c>752</c>) across authorized, boundary, and missing-grant scenarios.
/// </summary>
public sealed class EncounterVisitServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(Now);
    private readonly InMemoryEncounterVisitStore _store = new();
    private readonly EncounterVisitService _service;
    private readonly TenantId _tenant = TenantId.New();

    public EncounterVisitServiceTests()
    {
        _service = new EncounterVisitService(_store, _clock);
    }

    private static ClinicalCallerAuthority FullAuthority(params string[] types) =>
        new(
            "clinician@site.test",
            new HashSet<string>(StringComparer.Ordinal)
            {
                EncounterVisitCapabilities.RecordEncounter,
                EncounterVisitCapabilities.ReadEncounter,
                EncounterVisitCapabilities.EditEncounter,
                EncounterVisitCapabilities.VoidEncounter,
                EncounterVisitCapabilities.RestoreEncounter,
                EncounterVisitCapabilities.EditVisit,
                EncounterVisitCapabilities.ReadVisit,
            },
            new HashSet<string>(types, StringComparer.Ordinal),
            AllowsAllEncounterTypes: types.Length == 0);

    private static ClinicalCallerAuthority NoGrants() =>
        new("unauthorized@site.test", new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));

    [Fact]
    public async Task WorkFeat746_RecordEncounter_AuthorizedBoundaryAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = ParticipantId.New();
        _store.RegisterPatient(_tenant, patient);
        var occurredAt = Now.AddHours(-1);

        // Authorized operation
        var created = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patient, "ClinicVisit", occurredAt, null, FullAuthority("ClinicVisit"), ct);
        created.IsSuccess.Should().BeTrue();
        created.Value!.ParticipantId.Should().Be(patient);
        created.Value.EncounterType.Should().Be("ClinicVisit");
        created.Value.OccurredAt.Should().Be(occurredAt);

        // Boundary: missing patient fails and creates nothing
        var beforeCount = _store.Encounters.Count;
        var missingPatient = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), ParticipantId.Empty, "ClinicVisit", occurredAt, null, FullAuthority("ClinicVisit"), ct);
        missingPatient.IsSuccess.Should().BeFalse();
        missingPatient.Error.Should().Be(EncounterVisitErrors.PatientRequired);
        _store.Encounters.Count.Should().Be(beforeCount);

        // Boundary: future occurrence time fails
        var future = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patient, "ClinicVisit", Now.AddMinutes(5), null, FullAuthority("ClinicVisit"), ct);
        future.IsSuccess.Should().BeFalse();
        future.Error.Should().Be(EncounterVisitErrors.OccurredAtInFuture);

        // Missing grant: denied and no clinical change committed
        var denied = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patient, "ClinicVisit", occurredAt, null, NoGrants(), ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(EncounterVisitErrors.Unauthorized);
        _store.Encounters.Count.Should().Be(beforeCount);
    }

    [Fact]
    public async Task WorkFeat747_ConstrainVisitLinkage_AuthorizedBoundaryAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var patientA = ParticipantId.New();
        var patientB = ParticipantId.New();
        _store.RegisterPatient(_tenant, patientA);
        _store.RegisterPatient(_tenant, patientB);

        var closedVisit = ClinicalVisit.Create(VisitId.New(), _tenant, patientA, Now.AddHours(-6), Now.AddHours(-2)).Value!;
        await _store.SaveVisitAsync(closedVisit, ct);

        // Authorized: encounter for same patient inside closed visit period
        var linked = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patientA, "Vitals", Now.AddHours(-4), closedVisit.Id, FullAuthority(), ct);
        linked.IsSuccess.Should().BeTrue();
        linked.Value!.VisitId.Should().Be(closedVisit.Id);

        // Boundary: different patient fails and invalid link is absent
        var wrongPatient = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patientB, "Vitals", Now.AddHours(-4), closedVisit.Id, FullAuthority(), ct);
        wrongPatient.IsSuccess.Should().BeFalse();
        wrongPatient.Error.Should().Be(EncounterVisitErrors.VisitPatientMismatch);

        // Boundary: encounter after visit stop fails
        var afterStop = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patientA, "Vitals", Now.AddHours(-1), closedVisit.Id, FullAuthority(), ct);
        afterStop.IsSuccess.Should().BeFalse();
        afterStop.Error.Should().Be(EncounterVisitErrors.VisitPeriodViolation);

        // Open visit has no upper stop bound (still enforces non-future occurrence)
        var openVisit = ClinicalVisit.Create(VisitId.New(), _tenant, patientA, Now.AddHours(-3), null).Value!;
        await _store.SaveVisitAsync(openVisit, ct);
        var openLinked = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patientA, "Vitals", Now.AddMinutes(-10), openVisit.Id, FullAuthority(), ct);
        openLinked.IsSuccess.Should().BeTrue();
        openLinked.Value!.VisitId.Should().Be(openVisit.Id);

        // Missing grant: denied
        var denied = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patientA, "Vitals", Now.AddHours(-4), closedVisit.Id, NoGrants(), ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(EncounterVisitErrors.Unauthorized);
    }

    [Fact]
    public async Task WorkFeat749_MaintainVisitPeriod_AuthorizedBoundaryAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = ParticipantId.New();
        _store.RegisterPatient(_tenant, patient);
        var visit = ClinicalVisit.Create(VisitId.New(), _tenant, patient, Now.AddHours(-5), null).Value!;
        await _store.SaveVisitAsync(visit, ct);

        var encounter = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patient, "FollowUp", Now.AddHours(-3), visit.Id, FullAuthority(), ct);
        encounter.IsSuccess.Should().BeTrue();

        // Boundary: proposed stop earlier than linked encounter fails and visit remains open
        var invalidClose = await _service.UpdateVisitPeriodAsync(
            _tenant, visit.Id, visit.StartedAt, Now.AddHours(-4), FullAuthority(), ct);
        invalidClose.IsSuccess.Should().BeFalse();
        invalidClose.Error.Should().Be(EncounterVisitErrors.VisitPeriodExcludesEncounters);
        (await _store.FindVisitAsync(_tenant, visit.Id, ct))!.IsActive.Should().BeTrue();

        // Missing grant: denied and visit remains open
        var denied = await _service.UpdateVisitPeriodAsync(
            _tenant, visit.Id, visit.StartedAt, Now.AddHours(-1), NoGrants(), ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(EncounterVisitErrors.Unauthorized);
        (await _store.FindVisitAsync(_tenant, visit.Id, ct))!.IsActive.Should().BeTrue();

        // Authorized: proposed stop includes linked encounter -> stored and leaves active results
        var closed = await _service.UpdateVisitPeriodAsync(
            _tenant, visit.Id, visit.StartedAt, Now.AddHours(-1), FullAuthority(), ct);
        closed.IsSuccess.Should().BeTrue();
        closed.Value!.StoppedAt.Should().Be(Now.AddHours(-1));
        closed.Value.IsActive.Should().BeFalse();

        var activeVisits = await _service.ListActiveVisitsAsync(_tenant, patient, FullAuthority(), ct);
        activeVisits.IsSuccess.Should().BeTrue();
        activeVisits.Value.Should().BeEmpty();
    }

    [Fact]
    public async Task WorkFeat751_FilterEncounterCollectionsByTargetAuthority_AuthorizedBoundaryAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = ParticipantId.New();
        _store.RegisterPatient(_tenant, patient);

        var permitted = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patient, "RoutineClinic", Now.AddHours(-2), null, FullAuthority(), ct);
        var restricted = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patient, "RestrictedPsych", Now.AddHours(-1), null, FullAuthority(), ct);
        permitted.IsSuccess.Should().BeTrue();
        restricted.IsSuccess.Should().BeTrue();

        // Authorized caller with view authority only for RoutineClinic
        var scopedCaller = FullAuthority("RoutineClinic");
        var cohort = await _service.ListPatientCohortEncountersAsync(_tenant, patient, scopedCaller, ct);
        cohort.IsSuccess.Should().BeTrue();
        cohort.Value!.Encounters.Should().ContainSingle(e => e.Id == permitted.Value!.Id);
        cohort.Value.Count.Should().Be(1);

        // Editing type requires authority on BOTH stored and proposed types
        var editRestricted = await _service.UpdateEncounterTypeAsync(
            _tenant, restricted.Value!.Id, "RoutineClinic", scopedCaller, ct);
        editRestricted.IsSuccess.Should().BeFalse();
        editRestricted.Error.Should().Be(EncounterVisitErrors.Unauthorized);

        var editToRestricted = await _service.UpdateEncounterTypeAsync(
            _tenant, permitted.Value!.Id, "RestrictedPsych", scopedCaller, ct);
        editToRestricted.IsSuccess.Should().BeFalse();
        editToRestricted.Error.Should().Be(EncounterVisitErrors.Unauthorized);

        // Boundary: patient with exclusively restricted encounters -> none returned
        var restrictedOnlyPatient = ParticipantId.New();
        _store.RegisterPatient(_tenant, restrictedOnlyPatient);
        await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), restrictedOnlyPatient, "RestrictedPsych", Now.AddHours(-1), null, FullAuthority(), ct);

        var emptyCohort = await _service.ListPatientCohortEncountersAsync(_tenant, restrictedOnlyPatient, scopedCaller, ct);
        emptyCohort.IsSuccess.Should().BeTrue();
        emptyCohort.Value!.Encounters.Should().BeEmpty();
        emptyCohort.Value.Count.Should().Be(0);

        // Missing grant: denied, no restricted record or count returned
        var denied = await _service.ListPatientCohortEncountersAsync(_tenant, patient, NoGrants(), ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(EncounterVisitErrors.Unauthorized);
    }

    [Fact]
    public async Task WorkFeat752_VoidAndRestoreEncounterParticipation_AuthorizedBoundaryAndMissingGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = ParticipantId.New();
        _store.RegisterPatient(_tenant, patient);

        var recorded = await _service.RecordEncounterAsync(
            _tenant, EncounterId.New(), patient, "ClinicVisit", Now.AddHours(-2), null, FullAuthority(), ct);
        var encounter = recorded.Value!;
        var activePart = encounter.AddParticipation(ParticipationId.New(), "dr-active", "Attending");
        var independentPart = encounter.AddParticipation(ParticipationId.New(), "dr-withdrawn", "Consulting");
        independentPart.WithdrawIndependently("Removed prior to encounter void", "steward@site.test", Now.AddHours(-1)).Should().BeNull();
        var obsId = ObservationId.New();
        encounter.AttachObservation(obsId);
        await _store.SaveEncounterAsync(encounter, ct);

        // Boundary: blank reason fails and encounter stays active
        var blankVoid = await _service.VoidEncounterAsync(_tenant, encounter.Id, "   ", FullAuthority(), ct);
        blankVoid.IsSuccess.Should().BeFalse();
        blankVoid.Error.Should().Be(EncounterVisitErrors.WithdrawalReasonRequired);
        encounter.IsVoided.Should().BeFalse();

        // Missing grant: denied and encounter stays active
        var deniedVoid = await _service.VoidEncounterAsync(_tenant, encounter.Id, "Duplicate entry", NoGrants(), ct);
        deniedVoid.IsSuccess.Should().BeFalse();
        deniedVoid.Error.Should().Be(EncounterVisitErrors.Unauthorized);
        encounter.IsVoided.Should().BeFalse();

        // Authorized void cascades to active participation and contained observation
        var voided = await _service.VoidEncounterAsync(_tenant, encounter.Id, "Entered on wrong chart", FullAuthority(), ct);
        voided.IsSuccess.Should().BeTrue();
        encounter.IsVoided.Should().BeTrue();
        activePart.IsVoided.Should().BeTrue();
        activePart.VoidedByEncounter.Should().BeTrue();
        independentPart.IsVoided.Should().BeTrue();
        independentPart.VoidedByEncounter.Should().BeFalse();
        _store.CascadedVoidedObservations.Should().Contain(obsId);

        // Missing grant on restore: denied
        var deniedRestore = await _service.RestoreEncounterAsync(_tenant, encounter.Id, NoGrants(), ct);
        deniedRestore.IsSuccess.Should().BeFalse();
        deniedRestore.Error.Should().Be(EncounterVisitErrors.Unauthorized);

        // Authorized restore revives encounter-voided participation but keeps independently withdrawn one withdrawn
        var restored = await _service.RestoreEncounterAsync(_tenant, encounter.Id, FullAuthority(), ct);
        restored.IsSuccess.Should().BeTrue();
        encounter.IsVoided.Should().BeFalse();
        activePart.IsVoided.Should().BeFalse();
        independentPart.IsVoided.Should().BeTrue();
        independentPart.VoidReason.Should().Be("Removed prior to encounter void");
    }

    private sealed class InMemoryEncounterVisitStore : IEncounterVisitStore
    {
        private readonly HashSet<(TenantId, ParticipantId)> _patients = [];
        private readonly Dictionary<VisitId, ClinicalVisit> _visits = [];
        public Dictionary<EncounterId, ClinicalEncounter> Encounters { get; } = [];
        public HashSet<ObservationId> CascadedVoidedObservations { get; } = [];

        public void RegisterPatient(TenantId tenantId, ParticipantId participantId) => _patients.Add((tenantId, participantId));

        public Task<bool> PatientExistsAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct) =>
            Task.FromResult(_patients.Contains((tenantId, participantId)));

        public Task<ClinicalVisit?> FindVisitAsync(TenantId tenantId, VisitId visitId, CancellationToken ct) =>
            Task.FromResult(_visits.TryGetValue(visitId, out var v) && v.TenantId == tenantId ? v : null);

        public Task SaveVisitAsync(ClinicalVisit visit, CancellationToken ct)
        {
            _visits[visit.Id] = visit;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ClinicalVisit>> ListActiveVisitsAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ClinicalVisit>>(
                _visits.Values.Where(v => v.TenantId == tenantId && v.ParticipantId == participantId && v.IsActive).ToArray());

        public Task<ClinicalEncounter?> FindEncounterAsync(TenantId tenantId, EncounterId encounterId, CancellationToken ct) =>
            Task.FromResult(Encounters.TryGetValue(encounterId, out var e) && e.TenantId == tenantId ? e : null);

        public Task SaveEncounterAsync(ClinicalEncounter encounter, CancellationToken ct)
        {
            Encounters[encounter.Id] = encounter;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ClinicalEncounter>> ListEncountersForVisitAsync(TenantId tenantId, VisitId visitId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ClinicalEncounter>>(
                Encounters.Values.Where(e => e.TenantId == tenantId && e.VisitId == visitId).ToArray());

        public Task<IReadOnlyList<ClinicalEncounter>> ListEncountersForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ClinicalEncounter>>(
                Encounters.Values.Where(e => e.TenantId == tenantId && e.ParticipantId == participantId).ToArray());

        public Task CascadeVoidObservationsAsync(TenantId tenantId, IReadOnlyList<ObservationId> observationIds, string reason, string actorId, DateTimeOffset recordedAt, CancellationToken ct)
        {
            foreach (var id in observationIds)
            {
                CascadedVoidedObservations.Add(id);
            }

            return Task.CompletedTask;
        }
    }
}
