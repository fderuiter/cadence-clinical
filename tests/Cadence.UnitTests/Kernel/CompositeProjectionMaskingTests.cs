using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.References;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Acceptance verification for <c>CORE-FEAT-730</c>: independent nested and referenced projection masking across
/// composite clinical reads (observation assertions, locks, audit entries, form references, enrollment schedule
/// effective versions, and lineage dependents).
/// </summary>
[Trait("Category", "Unit")]
public sealed class CompositeProjectionMaskingTests
{
    private static readonly DateTimeOffset T0 = FakeClock.DefaultStart;
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly Actor Reader = Actor.Person("monitor@site.test");

    /// <summary>CORE-FEAT-730 #1: Nested blinded assertions, out-of-scope locks, audit entries, and masked form references are stripped independently.</summary>
    [Fact(DisplayName = "CompositeProjectionMasker_Observation_MasksRestrictedNestedAssertionsLocksAuditAndForm")]
    public async Task ObservationMasksRestrictedNestedAssertionsLocksAuditAndForm()
    {
        var obsId = ObservationId.New();
        var visibleAssertionId = AssertionId.New();
        var blindedAssertionId = AssertionId.New();
        var visibleLockId = AssertionId.New();
        var hiddenLockId = AssertionId.New();
        var restrictedFormId = CollectionInstanceId.New();
        var hiddenScope = NodeRef.For(StudySiteId.New());
        var visibleScope = NodeRef.For(StudySiteId.New());

        var visibility = new StubNodeVisibility(new Dictionary<NodeRef, MaskReason>
        {
            [NodeRef.For(blindedAssertionId)] = MaskReason.Blinded,
            [NodeRef.For(hiddenLockId)] = MaskReason.NotPermitted,
            [NodeRef.For(restrictedFormId)] = MaskReason.NotPermitted,
            [hiddenScope] = MaskReason.NotPermitted,
        });

        var record = new ObservationRecord(
            ObservationId: obsId,
            EnrollmentId: EnrollmentId.New(),
            ParticipantId: ParticipantId.New(),
            StudyId: StudyId.New(),
            Concept: ConceptRef.New(),
            Value: new QuantityValue(120m, "mmHg"),
            ObservedAt: T0,
            Version: 1,
            Locks:
            [
                new LockView(visibleLockId, LockKind.Locked, visibleScope, AttestationId.New(), T0, "user:pi", "Site lock"),
                new LockView(hiddenLockId, LockKind.Locked, hiddenScope, AttestationId.New(), T0, "user:admin", "Study lock"),
            ],
            Revisions:
            [
                new ObservationRevisionView(1, new QuantityValue(120m, "mmHg"), "Initial capture", "user:crc", T0, null),
            ],
            Assertions:
            [
                new AssertionView(visibleAssertionId, AssertionKind.Verified, NodeRef.For(obsId), 1, "Verified", "user:cra", T0, "SDV", null, null),
                new AssertionView(blindedAssertionId, AssertionKind.Reviewed, NodeRef.For(obsId), 1, "Unblinded review note", "user:dm", T0, "Review", null, null),
            ],
            Audit:
            [
                new ObservationAuditView(1, T0, "user:crc", "observation.record", NodeRef.For(obsId).ToString(), 1, "Captured"),
                new ObservationAuditView(2, T0, "user:dm", "assertion.record", NodeRef.For(blindedAssertionId).ToString(), 1, "Blinded assertion"),
                new ObservationAuditView(3, T0, "user:dm", "assertion.retract", "Assertion", 1, "Hidden assertion audit"),
            ],
            CollectionInstanceId: restrictedFormId,
            ItemId: "ITEM-1",
            ExpectedValueKind: ObservationValueKind.Quantity,
            ExpectedUnit: "mmHg");

        var masker = new CompositeProjectionMasker(visibility);
        var projected = await masker.ProjectObservationAsync(Tenant, Reader, record, TestContext.Current.CancellationToken);

        projected.Assertions.Should().ContainSingle(a => a.AssertionId == visibleAssertionId);
        projected.Locks.Should().ContainSingle(l => l.LockId == visibleLockId);
        projected.Audit.Should().ContainSingle(a => a.Sequence == 1);
        projected.CollectionInstanceId.Should().BeNull();
        projected.ItemId.Should().BeNull();
        projected.ExpectedValueKind.Should().BeNull();
    }

    /// <summary>CORE-FEAT-730 #2: Hidden retracting assertion references on a visible assertion are redacted cleanly.</summary>
    [Fact(DisplayName = "CompositeProjectionMasker_Observation_RedactsHiddenRetractedByReference")]
    public async Task ObservationRedactsHiddenRetractedByReference()
    {
        var obsId = ObservationId.New();
        var visibleAssertionId = AssertionId.New();
        var hiddenRetractorId = AssertionId.New();

        var visibility = new StubNodeVisibility(new Dictionary<NodeRef, MaskReason>
        {
            [NodeRef.For(hiddenRetractorId)] = MaskReason.Blinded,
        });

        var record = new ObservationRecord(
            ObservationId: obsId,
            EnrollmentId: EnrollmentId.New(),
            ParticipantId: ParticipantId.New(),
            StudyId: StudyId.New(),
            Concept: ConceptRef.New(),
            Value: new TextValue("Normal"),
            ObservedAt: T0,
            Version: 1,
            Locks: [],
            Revisions: [new ObservationRevisionView(1, new TextValue("Normal"), "Initial", "user:crc", T0, null)],
            Assertions:
            [
                new AssertionView(visibleAssertionId, AssertionKind.Verified, NodeRef.For(obsId), 1, "Verified", "user:cra", T0, "SDV", hiddenRetractorId, T0.AddMinutes(5)),
            ],
            Audit: []);

        var masker = new CompositeProjectionMasker(visibility);
        var projected = await masker.ProjectObservationAsync(Tenant, Reader, record, TestContext.Current.CancellationToken);

        projected.Assertions.Should().ContainSingle();
        projected.Assertions[0].RetractedBy.Should().BeNull();
        projected.Assertions[0].RetractedAt.Should().BeNull();
    }

    /// <summary>CORE-FEAT-730 #3: Non-governing effective protocol versions outside caller scope are filtered from enrollment schedules.</summary>
    [Fact(DisplayName = "CompositeProjectionMasker_EffectiveVersions_FiltersUnauthorizedNonGoverningVersions")]
    public async Task EffectiveVersionsFiltersUnauthorizedNonGoverningVersions()
    {
        var visibleVersion = ProtocolVersionId.New();
        var hiddenVersion = ProtocolVersionId.New();
        var visibility = new StubNodeVisibility(new Dictionary<NodeRef, MaskReason>
        {
            [NodeRef.For(hiddenVersion)] = MaskReason.NotPermitted,
        });

        var versions = new List<EffectiveVersion>
        {
            new(visibleVersion, 1, EffectivityId.New(), EffectivityLevel.StudySite),
            new(hiddenVersion, 2, EffectivityId.New(), EffectivityLevel.Study),
        };

        var masker = new CompositeProjectionMasker(visibility);
        var filtered = await masker.FilterEffectiveVersionsAsync(Tenant, Reader, versions, TestContext.Current.CancellationToken);

        filtered.Should().ContainSingle(v => v.ProtocolVersionId == visibleVersion);
    }

    /// <summary>CORE-FEAT-730 #4: Authorized-only dependents projection removes masked entries and recomputes totals/counts.</summary>
    [Fact(DisplayName = "CompositeProjectionMasker_AuthorizedDependents_OmitsMaskedObjectsAndRecomputesCounts")]
    public void AuthorizedDependentsOmitsMaskedObjectsAndRecomputesCounts()
    {
        var root = NodeRef.For(ProtocolVersionId.New());
        var visibleObs = NodeRef.For(ObservationId.New());
        var report = new DependentsReport(
            Start: root.ToString(),
            Depth: 3,
            ValidAt: T0,
            KnownAt: T0,
            Groups:
            [
                new DependentGroup(
                    NodeKinds.Observation,
                    Count: 2,
                    Objects:
                    [
                        new LineageNode("n1", NodeKinds.Observation, visibleObs, Mask: null, Distance: 1),
                        new LineageNode("n2", NodeKinds.Observation, Ref: null, Mask: MaskReason.Blinded, Distance: 1),
                    ]),
                new DependentGroup(
                    NodeKinds.Assertion,
                    Count: 1,
                    Objects:
                    [
                        new LineageNode("n3", NodeKinds.Assertion, Ref: null, Mask: MaskReason.NotPermitted, Distance: 2),
                    ]),
            ],
            Total: 3,
            Truncated: false);

        var masker = new CompositeProjectionMasker(new StubNodeVisibility(new Dictionary<NodeRef, MaskReason>()));
        var projected = masker.ProjectAuthorizedDependents(report);

        projected.Total.Should().Be(1);
        projected.Groups.Should().ContainSingle();
        projected.Groups[0].Kind.Should().Be(NodeKinds.Observation);
        projected.Groups[0].Count.Should().Be(1);
        projected.Groups[0].Objects.Should().ContainSingle(o => o.Ref == visibleObs && o.Mask == null);
    }

    private sealed class StubNodeVisibility(IReadOnlyDictionary<NodeRef, MaskReason> masks) : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken)
        {
            var result = new Dictionary<NodeRef, MaskReason>();
            foreach (var node in nodes)
            {
                if (masks.TryGetValue(node.Unversioned(), out var reason))
                {
                    result[node] = reason;
                }
            }

            return ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(result);
        }

        public ValueTask<bool> CoversScopeAsync(TenantId tenant, Actor reader, NodeRef scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult(!masks.ContainsKey(scope.Unversioned()));
    }
}
