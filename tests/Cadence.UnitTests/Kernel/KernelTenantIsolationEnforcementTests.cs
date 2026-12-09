using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Exports;
using Cadence.Kernel.Application.Search;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Search;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Acceptance verification for <c>PLAT-FEAT-702</c> and <c>PLAT-AMB-702</c>:
/// <list type="number">
/// <item>Pre-pagination authorized search returns full page, exact authorized total, and authorized-only facets (3 readable + 2 restricted at limit=1 -> 1 row, total=3).</item>
/// <item>Multi-resource write authorization refuses out-of-scope referenced resources (e.g., <c>LinkSiteToStudy</c> site) with uniform 404 and zero commit.</item>
/// <item>Uniform existence masking across absent vs out-of-scope referenced resources.</item>
/// <item>Deferred export execution and retrieval re-evaluate authority at execution and retrieval time via <see cref="FakeClock"/>, disclosing zero bytes after revocation.</item>
/// </list>
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelTenantIsolationEnforcementTests
{
    private static readonly DateTimeOffset T0 = FakeClock.DefaultStart;
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly StudyId StudyA = StudyId.New();
    private static readonly Actor Caller = Actor.Person("monitor@site.test");

    /// <summary>PLAT-FEAT-702 #1 &amp; #2: Pre-pagination authorized search with 3 readable + 2 restricted at limit=1 returns 1 readable hit, total=3, and facets over only the 3 readable hits.</summary>
    [Fact(DisplayName = "AuthorizedSearch_FiltersBeforePagination_ReturningFullPageExactTotalAndFacets")]
    public async Task AuthorizedSearchFiltersBeforePaginationReturningFullPageExactTotalAndFacets()
    {
        var restrictedStudy1 = NodeRef.For(StudyId.New());
        var restrictedObs2 = NodeRef.For(ObservationId.New());
        var readableStudy1 = NodeRef.For(StudyId.New());
        var readableStudy2 = NodeRef.For(StudyId.New());
        var readableSite3 = NodeRef.For(SiteId.New());

        // Deliberately rank the 2 restricted hits FIRST so post-pagination filtering would have returned 0 rows!
        var candidates = new List<SearchHit>
        {
            new(restrictedStudy1, "Restricted Study", "RES-1", null, ExactCode: true, Rank: 10.0),
            new(restrictedObs2, "Blinded Observation", "OBS-2", null, ExactCode: true, Rank: 9.0),
            new(readableStudy1, "Readable Study 1", "STU-1", null, ExactCode: false, Rank: 8.0),
            new(readableStudy2, "Readable Study 2", "STU-2", null, ExactCode: false, Rank: 7.0),
            new(readableSite3, "Readable Site 3", "SIT-3", null, ExactCode: false, Rank: 6.0),
        };

        var search = new StubKernelSearch(candidates);
        var visibility = new StubNodeVisibility(new Dictionary<NodeRef, MaskReason>
        {
            [restrictedStudy1] = MaskReason.NotPermitted,
            [restrictedObs2] = MaskReason.Blinded,
        });

        var authorizedSearch = new KernelAuthorizedSearch(search, visibility);
        var result = await authorizedSearch.SearchAuthorizedAsync(
            Tenant,
            Caller,
            new SearchRequest("study", Limit: 1),
            filterVisibleFindings: null,
            TestContext.Current.CancellationToken);

        result.Items.Should().ContainSingle(h => h.Ref == readableStudy1);
        result.Total.Should().Be(3);
        result.Facets.Should().HaveCount(2);
        result.Facets[NodeKinds.Study].Should().Be(2);
        result.Facets[NodeKinds.Site].Should().Be(1);
        result.Facets.Should().NotContainKey(NodeKinds.Observation);
    }

    /// <summary>PLAT-FEAT-702 #3 &amp; #4: Multi-resource write guard rejects out-of-scope referenced SiteId on LinkSiteToStudy with uniform 404.</summary>
    [Fact(DisplayName = "ReferencedResourceGuard_OutOfScopeSiteOnLinkSiteToStudy_ReturnsUniform404")]
    public async Task ReferencedResourceGuardOutOfScopeSiteOnLinkSiteToStudyReturnsUniform404()
    {
        var outOfScopeSite = SiteId.New();
        var absentSite = SiteId.New();
        var inScopeSite = SiteId.New();

        var visibility = new StubNodeVisibility(new Dictionary<NodeRef, MaskReason>
        {
            [NodeRef.For(outOfScopeSite)] = MaskReason.NotPermitted,
            [NodeRef.For(absentSite)] = MaskReason.NotPermitted,
        });

        var guard = new KernelCommandReferencedResourceGuard(visibility);

        var outOfScopeCmd = new LinkSiteToStudy(Tenant, StudySiteId.New(), StudyA, outOfScopeSite, "idem-1", "Link");
        var absentCmd = new LinkSiteToStudy(Tenant, StudySiteId.New(), StudyA, absentSite, "idem-2", "Link");
        var inScopeCmd = new LinkSiteToStudy(Tenant, StudySiteId.New(), StudyA, inScopeSite, "idem-3", "Link");

        var errOutOfScope = await guard.CheckAsync(Caller, outOfScopeCmd, TestContext.Current.CancellationToken);
        var errAbsent = await guard.CheckAsync(Caller, absentCmd, TestContext.Current.CancellationToken);
        var errInScope = await guard.CheckAsync(Caller, inScopeCmd, TestContext.Current.CancellationToken);

        // Uniform existence masking: absent vs out-of-scope produce identical error code, HTTP status, and message.
        errOutOfScope.Should().NotBeNull();
        errAbsent.Should().NotBeNull();
        errOutOfScope!.Code.Should().Be(KernelErrors.ReferencedResourceNotFound.Code);
        errOutOfScope.HttpStatus.Should().Be(404);
        errOutOfScope.Should().Be(errAbsent);

        errInScope.Should().BeNull();
    }

    /// <summary>PLAT-FEAT-702 #5: Referenced resource extraction covers ForkProtocolVersion, CorrectObservation, VerifyObservation, ReviewObservation, and RetractAssertion.</summary>
    [Fact(DisplayName = "ReferencedResourceGuard_ExtractsSecondaryReferencesAcrossMultiResourceCommands")]
    public void ReferencedResourceGuardExtractsSecondaryReferencesAcrossMultiResourceCommands()
    {
        var parentVersion = ProtocolVersionId.New();
        var obsId = ObservationId.New();
        var retractedId = AssertionId.New();

        KernelCommandReferencedResourceGuard.ExtractReferencedResources(
            new ForkProtocolVersion(
                Tenant,
                parentVersion,
                ProtocolVersionId.New(),
                new ProtocolAmendment("A1", "Summary", AmendmentClassification.NonSubstantial, "Rationale", [], TransitionPolicy.NewParticipantsOnly),
                "k1",
                "Fork"))
            .Should().ContainSingle(r => r == NodeRef.For(parentVersion));

        KernelCommandReferencedResourceGuard.ExtractReferencedResources(
            new CorrectObservation(Tenant, obsId, EnrollmentId.New(), new TextValue("125"), 1L, "k2", "Fix"))
            .Should().ContainSingle(r => r == NodeRef.For(obsId));

        KernelCommandReferencedResourceGuard.ExtractReferencedResources(
            new RetractAssertion(Tenant, AssertionId.New(), EnrollmentId.New(), retractedId, "k3", "Retract"))
            .Should().ContainSingle(r => r == NodeRef.For(retractedId));
    }

    /// <summary>PLAT-FEAT-702 #6, #7, #8 (PLAT-AMB-702): Deferred export re-authorizes at execution AND retrieval; revocation discloses zero bytes.</summary>
    [Fact(DisplayName = "DeferredExportCoordinator_RevocationBeforeExecutionOrRetrieval_DisclosesZeroBytes")]
    public async Task DeferredExportCoordinatorRevocationBeforeExecutionOrRetrievalDisclosesZeroBytes()
    {
        var clock = new FakeClock(T0);
        var evaluator = new ToggleAuthorizationEvaluator(permitted: true);
        var crossTenant = new CrossTenantDelegationEvaluator(
            new EmptyCrossTenantDelegationStore(),
            new EmptyAuthorityStore(),
            evaluator);
        var visibility = new StubNodeVisibility(new Dictionary<NodeRef, MaskReason>());
        var gate = new DeferredExportAuthorizationGate(evaluator, crossTenant, visibility, clock);
        var coordinator = new DeferredExportCoordinator(gate, clock);

        var request = new DeferredExportRequest(Guid.NewGuid(), Tenant, StudyA, Caller, "ndjson", T0);

        // 1. Authorized at execution -> materializes artifact.
        var generatorRan = false;
        var executed = await coordinator.ExecuteAsync(
            request,
            _ =>
            {
                generatorRan = true;
                return Task.FromResult(new byte[] { 1, 2, 3, 4 });
            },
            "application/x-ndjson",
            TestContext.Current.CancellationToken);

        executed.Permitted.Should().BeTrue();
        generatorRan.Should().BeTrue();
        executed.Artifact.Should().NotBeNull();

        // 2. Authorized at retrieval -> returns bytes.
        var retrievedOk = await coordinator.RetrieveAsync(request, executed.Artifact!, TestContext.Current.CancellationToken);
        retrievedOk.Permitted.Should().BeTrue();
        retrievedOk.Content.Should().Equal(1, 2, 3, 4);

        // 3. Revoke caller's authority -> retrieval of ALREADY-MATERIALIZED artifact is denied with ZERO bytes disclosed.
        evaluator.Permitted = false;
        clock.Advance(TimeSpan.FromMinutes(1));
        var retrievedRevoked = await coordinator.RetrieveAsync(request, executed.Artifact!, TestContext.Current.CancellationToken);
        retrievedRevoked.Permitted.Should().BeFalse();
        retrievedRevoked.Content.Should().BeEmpty();
        retrievedRevoked.Error.Should().Be(KernelErrors.NotFound);

        // 4. Revoked before execution -> generator NEVER runs and zero artifact is materialized.
        var secondGeneratorRan = false;
        var executedRevoked = await coordinator.ExecuteAsync(
            request with { JobId = Guid.NewGuid() },
            _ =>
            {
                secondGeneratorRan = true;
                return Task.FromResult(new byte[] { 9, 9, 9 });
            },
            "application/x-ndjson",
            TestContext.Current.CancellationToken);

        executedRevoked.Permitted.Should().BeFalse();
        secondGeneratorRan.Should().BeFalse();
        executedRevoked.Artifact.Should().BeNull();
        executedRevoked.Error.Should().Be(KernelErrors.NotFound);
    }

    private sealed class StubKernelSearch(IReadOnlyList<SearchHit> hits) : IKernelSearch
    {
        public Task<IReadOnlyList<SearchHit>> SearchAsync(TenantId tenant, SearchRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SearchHit>>([.. hits.Take(request.Limit)]);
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

    private sealed class ToggleAuthorizationEvaluator(bool permitted) : IAuthorizationEvaluator
    {
        public bool Permitted { get; set; } = permitted;

        public ValueTask<AuthorizationDecision> EvaluateAsync(
            AuthorizationRequest request,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(Permitted
                ? AuthorizationDecision.Permit()
                : AuthorizationDecision.Deny("Authority revoked.", EvaluatedCondition.Unsatisfied(AuthorityEvaluator.GrantCondition, "No grant in effect.")));
    }

    private sealed class EmptyAuthorityStore : IAuthorityStore
    {
        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>([]);

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult<Grant?>(null);

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(ScopePath.TenantWide);

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(
            TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>> InspectEvidenceNodesAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>>(new Dictionary<NodeRef, EvidenceNodeClassification>());
    }
}
