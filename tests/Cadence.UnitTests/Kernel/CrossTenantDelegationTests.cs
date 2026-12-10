using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.References;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Acceptance verification for <c>CORE-FEAT-729</c>
/// (<c>ADR-PLATFORM-20261209-cross-tenant-delegation-and-deferred-workload-reauthorization</c>):
/// <list type="number">
/// <item>Active, explicitly scoped cross-tenant delegation intersected with a live parent grant succeeds.</item>
/// <item>Tenant linkage alone without an explicit delegation grants zero operations.</item>
/// <item>Revoking the delegation, revoking the parent grant, or passing expiry immediately blocks access.</item>
/// <item>Out-of-scope resources and blinded evidence without unblind capability are denied with uniform non-disclosing reason.</item>
/// </list>
/// </summary>
[Trait("Category", "Unit")]
public sealed class CrossTenantDelegationTests
{
    private static readonly DateTimeOffset T0 = FakeClock.DefaultStart;
    private static readonly TenantId CroTenant = TenantId.New();
    private static readonly TenantId SponsorTenant = TenantId.New();
    private static readonly OrganizationId SponsorOrg = OrganizationId.New();
    private static readonly StudyId StudyA = StudyId.New();
    private static readonly StudyId StudyB = StudyId.New();
    private static readonly StudySiteId SiteA1 = StudySiteId.New();
    private static readonly Actor CroMonitor = Actor.Person("monitor@cro.test");
    private static readonly Actor SponsorAdmin = Actor.Person("admin@sponsor.test");
    private static readonly Capability ExportStudy = new("study.export", VerbClass.Read);
    private static readonly Capability ReadObservation = new("observation.read", VerbClass.Read);

    /// <summary>CORE-FEAT-729 #1: Active cross-tenant delegation intersected with live delegator parent grant succeeds.</summary>
    [Fact(DisplayName = "CrossTenantDelegation_ActiveScopedDelegationWithLiveParentGrant_Permits")]
    public async Task ActiveScopedDelegationWithLiveParentGrantPermits()
    {
        var (store, delegationStore, evaluator) = CreateHarness();
        var parentGrant = CreateGrant(SponsorTenant, SponsorAdmin, ExportStudy.Token, AuthorityScope.Study(StudyA), withGrantOption: true);
        store.AddGrant(parentGrant);
        store.SetPath(NodeRef.For(StudyA), new ScopePath(SponsorOrg, StudyA, null, null));

        delegationStore.Link(CroTenant, SponsorTenant);
        delegationStore.AddDelegation(new CrossTenantDelegation(
            Guid.NewGuid(),
            CroTenant,
            SponsorTenant,
            CroMonitor,
            parentGrant.Id,
            FrozenSet.Create(StringComparer.Ordinal, ExportStudy.Token),
            AuthorityScope.Study(StudyA),
            ValidFrom: T0.AddHours(-1),
            ValidTo: T0.AddHours(4)));

        var decision = await evaluator.EvaluateAsync(
            new CrossTenantAuthorizationRequest(CroMonitor, CroTenant, SponsorTenant, ExportStudy, NodeRef.For(StudyA), T0, T0),
            TestContext.Current.CancellationToken);

        decision.Permitted.Should().BeTrue();
    }

    /// <summary>CORE-FEAT-729 #2: Tenant linkage alone without an explicit delegation denies every operation.</summary>
    [Fact(DisplayName = "CrossTenantDelegation_LinkedTenantsWithoutExplicitDelegation_DeniesZeroSpillover")]
    public async Task LinkedTenantsWithoutExplicitDelegationDeniesZeroSpillover()
    {
        var (store, delegationStore, evaluator) = CreateHarness();
        var parentGrant = CreateGrant(SponsorTenant, SponsorAdmin, ExportStudy.Token, AuthorityScope.Study(StudyA), withGrantOption: true);
        store.AddGrant(parentGrant);
        store.SetPath(NodeRef.For(StudyA), new ScopePath(SponsorOrg, StudyA, null, null));

        // Tenants are actively linked, but NO explicit CrossTenantDelegation exists.
        delegationStore.Link(CroTenant, SponsorTenant);

        var decision = await evaluator.EvaluateAsync(
            new CrossTenantAuthorizationRequest(CroMonitor, CroTenant, SponsorTenant, ExportStudy, NodeRef.For(StudyA), T0, T0),
            TestContext.Current.CancellationToken);

        decision.Permitted.Should().BeFalse();
        decision.Conditions.Should().ContainSingle(c => c.Code == AuthorityEvaluator.GrantCondition && !c.Met);
    }

    /// <summary>CORE-FEAT-729 #3: Revoking delegation, revoking parent grant, or passing expiry immediately blocks access.</summary>
    [Fact(DisplayName = "CrossTenantDelegation_RevocationOrExpiry_ImmediatelyBlocksSubsequentAccess")]
    public async Task RevocationOrExpiryImmediatelyBlocksSubsequentAccess()
    {
        var (store, delegationStore, evaluator) = CreateHarness();
        var parentGrant = CreateGrant(SponsorTenant, SponsorAdmin, ExportStudy.Token, AuthorityScope.Study(StudyA), withGrantOption: true);
        store.AddGrant(parentGrant);
        store.SetPath(NodeRef.For(StudyA), new ScopePath(SponsorOrg, StudyA, null, null));
        delegationStore.Link(CroTenant, SponsorTenant);

        var delegation = new CrossTenantDelegation(
            Guid.NewGuid(),
            CroTenant,
            SponsorTenant,
            CroMonitor,
            parentGrant.Id,
            FrozenSet.Create(StringComparer.Ordinal, ExportStudy.Token),
            AuthorityScope.Study(StudyA),
            ValidFrom: T0.AddHours(-1),
            ValidTo: T0.AddHours(2));
        delegationStore.AddDelegation(delegation);

        // Active at T0.
        var active = await evaluator.EvaluateAsync(
            new CrossTenantAuthorizationRequest(CroMonitor, CroTenant, SponsorTenant, ExportStudy, NodeRef.For(StudyA), T0, T0),
            TestContext.Current.CancellationToken);
        active.Permitted.Should().BeTrue();

        // Expired at T0 + 2h -> immediately denied.
        var expired = await evaluator.EvaluateAsync(
            new CrossTenantAuthorizationRequest(CroMonitor, CroTenant, SponsorTenant, ExportStudy, NodeRef.For(StudyA), T0.AddHours(2), T0.AddHours(2)),
            TestContext.Current.CancellationToken);
        expired.Permitted.Should().BeFalse();

        // Revoked delegation at T0 + 10m -> immediately denied at T0 + 10m.
        delegationStore.ReplaceDelegation(delegation with { RevokedAt = T0.AddMinutes(10) });
        var revokedDelegation = await evaluator.EvaluateAsync(
            new CrossTenantAuthorizationRequest(CroMonitor, CroTenant, SponsorTenant, ExportStudy, NodeRef.For(StudyA), T0.AddMinutes(10), T0.AddMinutes(10)),
            TestContext.Current.CancellationToken);
        revokedDelegation.Permitted.Should().BeFalse();

        // Restore delegation, but revoke parent grant -> immediately denied (cascading parent revocation).
        delegationStore.ReplaceDelegation(delegation);
        store.RevokeGrant(parentGrant.Id, T0.AddMinutes(5));
        var revokedParent = await evaluator.EvaluateAsync(
            new CrossTenantAuthorizationRequest(CroMonitor, CroTenant, SponsorTenant, ExportStudy, NodeRef.For(StudyA), T0.AddMinutes(5), T0.AddMinutes(5)),
            TestContext.Current.CancellationToken);
        revokedParent.Permitted.Should().BeFalse();
    }

    /// <summary>CORE-FEAT-729 #4: Out-of-scope study or blinded observation without unblind fails uniformly with zero metadata leak.</summary>
    [Fact(DisplayName = "CrossTenantDelegation_OutOfScopeAndBlindedEvidence_DeniedUniformlyWithoutDisclosure")]
    public async Task OutOfScopeAndBlindedEvidenceDeniedUniformlyWithoutDisclosure()
    {
        var (store, delegationStore, evaluator) = CreateHarness();
        var parentGrant = CreateGrant(SponsorTenant, SponsorAdmin, ReadObservation.Token, AuthorityScope.Study(StudyA), withGrantOption: true);
        store.AddGrant(parentGrant);
        store.SetPath(NodeRef.For(StudyA), new ScopePath(SponsorOrg, StudyA, null, null));
        store.SetPath(NodeRef.For(StudyB), new ScopePath(SponsorOrg, StudyB, null, null));

        var blindedObs = NodeRef.For(ObservationId.New());
        var blindedPath = new ScopePath(SponsorOrg, StudyA, "US", SiteA1);
        store.SetPath(blindedObs, blindedPath);
        store.MarkBlinded(blindedObs, blindedPath);

        delegationStore.Link(CroTenant, SponsorTenant);
        delegationStore.AddDelegation(new CrossTenantDelegation(
            Guid.NewGuid(),
            CroTenant,
            SponsorTenant,
            CroMonitor,
            parentGrant.Id,
            FrozenSet.Create(StringComparer.Ordinal, ReadObservation.Token),
            AuthorityScope.Study(StudyA),
            ValidFrom: T0.AddHours(-1),
            ValidTo: T0.AddHours(4)));

        // Out-of-scope StudyB denied with uniform reason.
        var outOfScope = await evaluator.EvaluateAsync(
            new CrossTenantAuthorizationRequest(CroMonitor, CroTenant, SponsorTenant, ReadObservation, NodeRef.For(StudyB), T0, T0),
            TestContext.Current.CancellationToken);
        outOfScope.Permitted.Should().BeFalse();
        outOfScope.Reason.Should().NotContain(StudyB.Value.ToString("D"));

        // Blinded observation in StudyA denied because neither delegation nor parent carries enrollment.unblind.
        var blinded = await evaluator.EvaluateAsync(
            new CrossTenantAuthorizationRequest(CroMonitor, CroTenant, SponsorTenant, ReadObservation, blindedObs, T0, T0),
            TestContext.Current.CancellationToken);
        blinded.Permitted.Should().BeFalse();
        blinded.Reason.Should().Be(outOfScope.Reason);
    }

    private static (InMemoryAuthorityStore Store, InMemoryCrossTenantDelegationStore Delegations, CrossTenantDelegationEvaluator Evaluator) CreateHarness()
    {
        var store = new InMemoryAuthorityStore();
        var delegations = new InMemoryCrossTenantDelegationStore();
        var sameTenant = new AuthorityEvaluator(store, new KernelAuthorityOptions(FrozenSet<string>.Empty));
        var evaluator = new CrossTenantDelegationEvaluator(delegations, store, sameTenant);
        return (store, delegations, evaluator);
    }

    private static Grant CreateGrant(TenantId tenant, Actor holder, string capability, AuthorityScope scope, bool withGrantOption)
    {
        var result = Grant.Issue(
            GrantId.New(),
            tenant,
            holder,
            capability: capability,
            roleId: null,
            scope: scope,
            validFrom: T0.AddHours(-2),
            validTo: T0.AddHours(24),
            withGrantOption: withGrantOption,
            parentGrantId: null,
            issuedBy: SponsorAdmin,
            recordedAt: T0.AddHours(-2));
        return result.Value!;
    }

    private sealed class InMemoryCrossTenantDelegationStore : ICrossTenantDelegationStore
    {
        private readonly HashSet<(TenantId, TenantId)> _links = [];
        private readonly List<CrossTenantDelegation> _delegations = [];

        public void Link(TenantId source, TenantId target) => _links.Add((source, target));

        public void AddDelegation(CrossTenantDelegation delegation) => _delegations.Add(delegation);

        public void ReplaceDelegation(CrossTenantDelegation updated)
        {
            _delegations.RemoveAll(d => d.DelegationId == updated.DelegationId);
            _delegations.Add(updated);
        }

        public Task<bool> AreTenantsLinkedAsync(TenantId sourceTenant, TenantId targetTenant, CancellationToken cancellationToken) =>
            Task.FromResult(_links.Contains((sourceTenant, targetTenant)));

        public Task<IReadOnlyList<CrossTenantDelegation>> FindDelegationsAsync(
            TenantId sourceTenant,
            TenantId targetTenant,
            Actor delegateActor,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CrossTenantDelegation>>(
                [.. _delegations.Where(d => d.SourceTenantId == sourceTenant && d.TargetTenantId == targetTenant && d.Delegate == delegateActor)]);
    }

    private sealed class InMemoryAuthorityStore : IAuthorityStore
    {
        private readonly Dictionary<GrantId, Grant> _grants = [];
        private readonly Dictionary<NodeRef, ScopePath> _paths = [];
        private readonly Dictionary<NodeRef, EvidenceNodeClassification> _blinded = [];

        public void AddGrant(Grant grant) => _grants[grant.Id] = grant;

        public void RevokeGrant(GrantId id, DateTimeOffset at)
        {
            if (_grants.TryGetValue(id, out var existing))
            {
                existing.Revoke(at, at);
            }
        }

        public void SetPath(NodeRef node, ScopePath path) => _paths[node.Unversioned()] = path;

        public void MarkBlinded(NodeRef node, ScopePath path) =>
            _blinded[node.Unversioned()] = new EvidenceNodeClassification(path, IsBlinded: true);

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>([.. _grants.Values.Where(g => g.TenantId == tenant && g.Grantee == actor)]);

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(_grants.TryGetValue(grant, out var found) && found.TenantId == tenant ? found : null);

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(_paths.GetValueOrDefault(resource.Unversioned(), ScopePath.TenantWide));

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(
            TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>> InspectEvidenceNodesAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>>(
                nodes.Where(n => _blinded.ContainsKey(n.Unversioned())).ToDictionary(n => n, n => _blinded[n.Unversioned()]));
    }
}
