using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Application.Evidence;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit tests for <see cref="RecordObservationHandler"/> and <see cref="RecordObservationGroupHandler"/> enforcing
/// encounter subject alignment (<c>K.Observation.EncounterSubjectMismatch</c>) and cross-enrollment parent group
/// isolation (<c>K.Observation.GroupParentEnrollmentMismatch</c>).
/// </summary>
[Trait("Category", "Unit")]
public sealed class ObservationHierarchyCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "RecordObservation_RefusesEncounterOfDifferentParticipant_AndPersistsNothing")]
    public async Task RecordObservationRefusesEncounterOfDifferentParticipantAndPersistsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var study = StudyId.New();
        var site = StudySiteId.New();
        var participantA = ParticipantId.New();
        var participantB = ParticipantId.New();

        var enrollmentA = CreateEnrollment(tenant, participantA, study, site, "SUBJ-A");
        var encounterB = ClinicalEncounter.Record(
            EncounterId.New(), tenant, participantB, "VITALS", Now.AddHours(-1), Now).Value!;

        var work = new FakeUnitOfWork();
        work.Seed(enrollmentA);
        work.Seed(encounterB);

        var handler = new RecordObservationHandler();
        var result = await handler.HandleAsync(
            new RecordObservation(
                tenant,
                ObservationId.New(),
                enrollmentA.Id,
                new ConceptRef(ConceptId.New(), 1),
                new QuantityValue(120m, "mm[Hg]"),
                Now.AddMinutes(-10),
                "idem-1",
                "Recorded during visit",
                EncounterId: encounterB.Id),
            new FakeCommandContext(tenant, Now, work),
            ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(ObservationErrors.EncounterSubjectMismatch);
        work.Added.Should().BeEmpty();
    }

    [Fact(DisplayName = "RecordObservationGroup_RefusesEncounterOfDifferentParticipant_AndPersistsNothing")]
    public async Task RecordObservationGroupRefusesEncounterOfDifferentParticipantAndPersistsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var study = StudyId.New();
        var site = StudySiteId.New();
        var participantA = ParticipantId.New();
        var participantB = ParticipantId.New();

        var enrollmentA = CreateEnrollment(tenant, participantA, study, site, "SUBJ-A");
        var encounterB = ClinicalEncounter.Record(
            EncounterId.New(), tenant, participantB, "VITALS", Now.AddHours(-1), Now).Value!;

        var work = new FakeUnitOfWork();
        work.Seed(enrollmentA);
        work.Seed(encounterB);

        var handler = new RecordObservationGroupHandler();
        var result = await handler.HandleAsync(
            new RecordObservationGroup(
                tenant,
                ObservationId.New(),
                enrollmentA.Id,
                new ConceptRef(ConceptId.New(), 1),
                Now.AddMinutes(-10),
                [
                    new ObservationGroupMemberInput(
                        ObservationId.New(),
                        new ConceptRef(ConceptId.New(), 1),
                        new QuantityValue(120m, "mm[Hg]")),
                ],
                "idem-2",
                "Recorded vitals panel",
                EncounterId: encounterB.Id),
            new FakeCommandContext(tenant, Now, work),
            ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(ObservationErrors.EncounterSubjectMismatch);
        work.Added.Should().BeEmpty();
    }

    [Fact(DisplayName = "RecordObservation_ReconcilesSubmittedParticipant_WhenEncounterMatchesEnrollment")]
    public async Task RecordObservationReconcilesSubmittedParticipantWhenEncounterMatchesEnrollment()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var study = StudyId.New();
        var site = StudySiteId.New();
        var participantA = ParticipantId.New();
        var wrongSubmittedParticipant = ParticipantId.New();

        var enrollmentA = CreateEnrollment(tenant, participantA, study, site, "SUBJ-A");
        var encounterA = ClinicalEncounter.Record(
            EncounterId.New(), tenant, participantA, "VITALS", Now.AddHours(-1), Now).Value!;

        var work = new FakeUnitOfWork();
        work.Seed(enrollmentA);
        work.Seed(encounterA);

        var handler = new RecordObservationHandler();
        var result = await handler.HandleAsync(
            new RecordObservation(
                tenant,
                ObservationId.New(),
                enrollmentA.Id,
                new ConceptRef(ConceptId.New(), 1),
                new QuantityValue(122m, "mm[Hg]"),
                Now.AddMinutes(-10),
                "idem-3",
                "Captured during encounter",
                EncounterId: encounterA.Id,
                SubmittedParticipantId: wrongSubmittedParticipant),
            new FakeCommandContext(tenant, Now, work),
            ct);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ParticipantId.Should().Be(participantA);
        var added = work.Added.Should().ContainSingle().Which.Should().BeOfType<Observation>().Subject;
        added.Revisions.Should().ContainSingle().Which.ReasonForChange
            .Should().Contain("Encounter subject reconciled to authoritative encounter patient");
    }

    [Fact(DisplayName = "RecordObservation_RefusesParentGroupOfDifferentEnrollment_AndPersistsNothing")]
    public async Task RecordObservationRefusesParentGroupOfDifferentEnrollmentAndPersistsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var study = StudyId.New();
        var site = StudySiteId.New();
        var enrollmentA = CreateEnrollment(tenant, ParticipantId.New(), study, site, "SUBJ-A");
        var enrollmentB = CreateEnrollment(tenant, ParticipantId.New(), study, site, "SUBJ-B");
        var groupB = Observation.RecordGroup(
            ObservationId.New(),
            tenant,
            enrollmentB.Id,
            enrollmentB.ParticipantId,
            study,
            new ConceptRef(ConceptId.New(), 1),
            Now.AddMinutes(-15),
            "Group B",
            "crc@site.test",
            Now).Value!;

        var work = new FakeUnitOfWork();
        work.Seed(enrollmentA);
        work.Seed(enrollmentB);
        work.Seed(groupB);

        var handler = new RecordObservationHandler();
        var result = await handler.HandleAsync(
            new RecordObservation(
                tenant,
                ObservationId.New(),
                enrollmentA.Id,
                new ConceptRef(ConceptId.New(), 1),
                new QuantityValue(120m, "mm[Hg]"),
                Now.AddMinutes(-10),
                "idem-4",
                "Cross-enrollment parent attempt",
                ParentGroupId: groupB.Id),
            new FakeCommandContext(tenant, Now, work),
            ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(ObservationErrors.GroupParentEnrollmentMismatch);
        work.Added.Should().BeEmpty();
    }

    [Fact(DisplayName = "RecordObservationGroup_RefusesMemberOverrideToDifferentEnrollmentGroup_AndPersistsNothing")]
    public async Task RecordObservationGroupRefusesMemberOverrideToDifferentEnrollmentGroupAndPersistsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var study = StudyId.New();
        var site = StudySiteId.New();
        var enrollmentA = CreateEnrollment(tenant, ParticipantId.New(), study, site, "SUBJ-A");
        var enrollmentB = CreateEnrollment(tenant, ParticipantId.New(), study, site, "SUBJ-B");
        var groupB = Observation.RecordGroup(
            ObservationId.New(),
            tenant,
            enrollmentB.Id,
            enrollmentB.ParticipantId,
            study,
            new ConceptRef(ConceptId.New(), 1),
            Now.AddMinutes(-15),
            "Group B",
            "crc@site.test",
            Now).Value!;

        var work = new FakeUnitOfWork();
        work.Seed(enrollmentA);
        work.Seed(enrollmentB);
        work.Seed(groupB);

        var handler = new RecordObservationGroupHandler();
        var result = await handler.HandleAsync(
            new RecordObservationGroup(
                tenant,
                ObservationId.New(),
                enrollmentA.Id,
                new ConceptRef(ConceptId.New(), 1),
                Now.AddMinutes(-10),
                [
                    new ObservationGroupMemberInput(
                        ObservationId.New(),
                        new ConceptRef(ConceptId.New(), 1),
                        new QuantityValue(120m, "mm[Hg]"),
                        ParentGroupId: groupB.Id),
                ],
                "idem-5",
                "Cross-enrollment member parent override attempt"),
            new FakeCommandContext(tenant, Now, work),
            ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(ObservationErrors.GroupParentEnrollmentMismatch);
        work.Added.Should().BeEmpty();
    }

    private static Enrollment CreateEnrollment(
        TenantId tenant,
        ParticipantId participant,
        StudyId study,
        StudySiteId site,
        string code)
    {
        SubjectCode.TryFrom(code, out var subject).Should().BeTrue();
        return Enrollment.Screen(EnrollmentId.New(), tenant, participant, study, site, subject, Now.AddDays(-1), Now).Value!;
    }

    private sealed class FakeCommandContext(TenantId tenantId, DateTimeOffset recordedAt, IKernelUnitOfWork work) : ICommandContext
    {
        public Actor Actor => Actor.Person("crc@unit.test");

        public TenantId TenantId => tenantId;

        public DateTimeOffset RecordedAt => recordedAt;

        public IKernelUnitOfWork Work => work;
    }

    private sealed class FakeUnitOfWork : IKernelUnitOfWork
    {
        private readonly Dictionary<(Type Type, object Id), AggregateRootBase> _store = [];

        public List<AggregateRootBase> Added { get; } = [];

        public void Seed<TAggregate>(TAggregate aggregate)
            where TAggregate : AggregateRootBase
        {
            var idProp = typeof(TAggregate).GetProperty("Id")!;
            _store[(typeof(TAggregate), idProp.GetValue(aggregate)!)] = aggregate;
        }

        public Task<TAggregate?> FindAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            ReadAsync<TAggregate>(id, cancellationToken);

        public Task<bool> ExistsAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult(_store.ContainsKey((typeof(TAggregate), id)));

        public Task<TAggregate?> ReadAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult(_store.TryGetValue((typeof(TAggregate), id), out var found) ? (TAggregate)found : null);

        public Task<IReadOnlyList<TAggregate>> ReadAllAsync<TAggregate>(
            Expression<Func<TAggregate, bool>> filter, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase
        {
            var predicate = filter.Compile();
            IReadOnlyList<TAggregate> matches = _store.Values
                .OfType<TAggregate>()
                .Where(predicate)
                .ToList();
            return Task.FromResult(matches);
        }

        public Task LockAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.CompletedTask;

        public Task LockCollectionAsync(CollectionInstanceId instance, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task ShareScopesAsync(IReadOnlyList<NodeRef> scopes, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task LockScopeAsync(NodeRef scope, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public void Add(AggregateRootBase aggregate) => Added.Add(aggregate);

        public void Raise(object domainEvent, DateTimeOffset? occurredValid = null)
        {
        }

        public void LinkInput(NodeRef input, LineageEdgeKind kind, DateTimeOffset? validFrom = null, NodeRef? target = null)
        {
        }

        public void IncludePart(NodeRef part, bool newVersion)
        {
        }

        public void LinkPart(NodeRef from, NodeRef to, LineageEdgeKind kind)
        {
        }
    }
}
