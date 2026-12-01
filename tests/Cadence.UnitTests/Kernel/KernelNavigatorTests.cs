using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// The kernel-computed zoom path and children (ADR-2481 §4.3, Canvas PX-1): portfolio → study → country → study
/// site → participant, with a site-less participant directly under its study.
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelNavigatorTests
{
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly NodeRef TenantNode = NodeRef.For(Tenant);
    private static readonly StudyId Study = StudyId.New();
    private static readonly NodeRef StudyNode = NodeRef.For(Study);
    private static readonly StudySiteId StudySite = StudySiteId.New();
    private static readonly NodeRef StudySiteNode = NodeRef.For(StudySite);

    private readonly FakeScopeGraph _graph = new();

    public KernelNavigatorTests()
    {
        _graph.Add(new ScopeNode(new NodeSummary(TenantNode, "Acme Pharma", "ACME"), ZoomParent: null));
        _graph.Add(new ScopeNode(new NodeSummary(StudyNode, "A Phase 3 Study", "ABC-301", "Active"), TenantNode));
        _graph.Add(new ScopeNode(new NodeSummary(StudySiteNode, "Charité Berlin", "DE-017", "Active"), StudyNode, Group: "DE"));
    }

    /// <summary>
    /// A participant's enrollment at a study site zooms portfolio → study → country → study site → enrollment, and each object
    /// level carries its NodeRef.
    /// </summary>
    [Fact(DisplayName = "ZoomPath_EnrollmentAtSite")]
    [KernelRule("K-ID-7")]
    public async Task ZoomPathEnrollmentAtSite()
    {
        var enrollment = NodeRef.For(EnrollmentId.New(), version: 4);
        _graph.Add(new ScopeNode(new NodeSummary(enrollment, "Enrollment", "017-004"), ZoomRules.EnrollmentParent(Study, StudySite)));

        var path = await new KernelNavigator(_graph).GetZoomPathAsync(Tenant, enrollment, TestContext.Current.CancellationToken);

        path.Should().NotBeNull();
        path!.Select(s => (s.Level, s.Label)).Should().Equal(
            (NodeKinds.Tenant, "ACME"),
            (NodeKinds.Study, "ABC-301"),
            (ZoomLevels.Country, "DE"),
            (NodeKinds.StudySite, "DE-017"),
            (NodeKinds.Enrollment, "017-004"));
        path.Select(s => s.Ref).Should().Equal(TenantNode, StudyNode, null, StudySiteNode, enrollment);
    }

    /// <summary>
    /// An enrollment with no responsible study site (a decentralised trial) resolves directly under its study,
    /// without error and without a country level.
    /// </summary>
    [Fact(DisplayName = "ZoomPath_SitelessEnrollmentResolvesUnderStudy")]
    [KernelRule("K-ID-7")]
    public async Task ZoomPathSitelessEnrollmentResolvesUnderStudy()
    {
        var enrollment = NodeRef.For(EnrollmentId.New());
        ZoomRules.EnrollmentParent(Study, responsibleStudySite: null).Should().Be(StudyNode);
        ZoomRules.EnrollmentParent(Study, StudySiteId.Empty).Should().Be(StudyNode);
        _graph.Add(new ScopeNode(new NodeSummary(enrollment, "Enrollment", "DCT-001"), ZoomRules.EnrollmentParent(Study, null)));

        var path = await new KernelNavigator(_graph).GetZoomPathAsync(Tenant, enrollment, TestContext.Current.CancellationToken);

        path!.Select(s => s.Level).Should().Equal(NodeKinds.Tenant, NodeKinds.Study, NodeKinds.Enrollment);
    }

    /// <summary>A missing object has no summary, path or children; the navigator never invents one.</summary>
    [Fact(DisplayName = "Navigator_UnknownNodeResolvesToNull")]
    public async Task NavigatorUnknownNodeResolvesToNull()
    {
        var navigator = new KernelNavigator(_graph);
        var missing = NodeRef.For(StudyId.New());
        var ct = TestContext.Current.CancellationToken;

        (await navigator.ResolveAsync(Tenant, missing, ct)).Should().BeNull();
        (await navigator.GetZoomPathAsync(Tenant, missing, ct)).Should().BeNull();
        (await navigator.GetChildrenAsync(Tenant, missing, ct)).Should().BeNull();
    }

    /// <summary>Children are asked for by the unversioned reference and returned with their counts.</summary>
    [Fact(DisplayName = "Navigator_ChildrenOfStudy")]
    public async Task NavigatorChildrenOfStudy()
    {
        var child = new ScopeChild(new NodeSummary(StudySiteNode, "Charité Berlin", "DE-017"), ChildCount: 12, Group: "DE");
        _graph.Children[StudyNode] = [child];

        var children = await new KernelNavigator(_graph).GetChildrenAsync(Tenant, StudyNode.AtVersion(3), TestContext.Current.CancellationToken);

        children.Should().Equal(child);
    }

    /// <summary>
    /// A node whose intermediate parent row is absent falls back to its declared fallback parent (for example its
    /// study) or to the tenant root without throwing <see cref="InvalidOperationException"/>.
    /// </summary>
    [Fact(DisplayName = "ZoomPath_MissingParent_FallsBackToFallbackOrTenantRoot")]
    [KernelRule("K-ID-7")]
    public async Task ZoomPathMissingParentFallsBackToFallbackOrTenantRoot()
    {
        var orphanSite = NodeRef.For(StudySiteId.New());
        _graph.Add(new ScopeNode(new NodeSummary(orphanSite, "Orphan site", "DE-999"), NodeRef.For(StudyId.New()), Group: "DE"));

        var orphanFindingWithStudyFallback = NodeRef.For(Cadence.Kernel.Validation.ValidationFindingId.New());
        _graph.Add(new ScopeNode(
            new NodeSummary(orphanFindingWithStudyFallback, "Orphan finding", "R1"),
            NodeRef.For(CollectionInstanceId.New()),
            FallbackParent: StudyNode));

        var orphanWithMissingFallback = NodeRef.For(CollectionInstanceId.New());
        _graph.Add(new ScopeNode(
            new NodeSummary(orphanWithMissingFallback, "Orphan form", "VS"),
            NodeRef.For(EnrollmentId.New()),
            FallbackParent: NodeRef.For(StudyId.New())));

        var navigator = new KernelNavigator(_graph);
        var ct = TestContext.Current.CancellationToken;

        var orphanPath = await navigator.GetZoomPathAsync(Tenant, orphanSite, ct);
        orphanPath.Should().NotBeNull();
        orphanPath!.Select(s => s.Level).Should().Equal(NodeKinds.Tenant, ZoomLevels.Country, NodeKinds.StudySite);
        orphanPath[0].Ref.Should().Be(TenantNode);

        var studyFallbackPath = await navigator.GetZoomPathAsync(Tenant, orphanFindingWithStudyFallback, ct);
        studyFallbackPath.Should().NotBeNull();
        studyFallbackPath!.Select(s => s.Level).Should().Equal(NodeKinds.Tenant, NodeKinds.Study, NodeKinds.ValidationFinding);
        studyFallbackPath.Select(s => s.Ref).Should().Equal(TenantNode, StudyNode, orphanFindingWithStudyFallback);

        var missingFallbackPath = await navigator.GetZoomPathAsync(Tenant, orphanWithMissingFallback, ct);
        missingFallbackPath.Should().NotBeNull();
        missingFallbackPath!.Select(s => s.Level).Should().Equal(NodeKinds.Tenant, NodeKinds.CollectionInstance);
        missingFallbackPath.Select(s => s.Ref).Should().Equal(TenantNode, orphanWithMissingFallback);
    }

    /// <summary>A hierarchy that loops is reported, not silently cut short.</summary>
    [Fact(DisplayName = "ZoomPath_Cycle_ThrowsInvalidOperationException")]
    public async Task ZoomPathCycleThrowsInvalidOperationException()
    {
        var loopA = NodeRef.For(StudyId.New());
        var loopB = NodeRef.For(StudyId.New());
        _graph.Add(new ScopeNode(new NodeSummary(loopA, "A"), loopB));
        _graph.Add(new ScopeNode(new NodeSummary(loopB, "B"), loopA));
        var navigator = new KernelNavigator(_graph);
        var ct = TestContext.Current.CancellationToken;

        await FluentActions.Awaiting(() => navigator.GetZoomPathAsync(Tenant, loopA, ct)).Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>
    /// Concepts resolve under the tenant, and collection instances and observations resolve under their parent enrollment.
    /// </summary>
    [Fact(DisplayName = "ZoomPath_ConceptCollectionInstanceAndObservation")]
    [KernelRule("K-ID-7")]
    public async Task ZoomPathConceptCollectionInstanceAndObservation()
    {
        var enrollment = NodeRef.For(EnrollmentId.New(), version: 1);
        var concept = NodeRef.For(ConceptId.New(), version: 2);
        var form = NodeRef.For(CollectionInstanceId.New(), version: 1);
        var observation = NodeRef.For(ObservationId.New(), version: 1);
        _graph.Add(new ScopeNode(new NodeSummary(enrollment, "017-004", "017-004"), ZoomRules.EnrollmentParent(Study, StudySite)));
        _graph.Add(new ScopeNode(new NodeSummary(concept, "Systolic Blood Pressure", "C25298", "Active"), TenantNode));
        _graph.Add(new ScopeNode(new NodeSummary(form, "Vital Signs (Screening)"), enrollment));
        _graph.Add(new ScopeNode(new NodeSummary(observation, "Systolic Blood Pressure: 120 mm[Hg]"), enrollment));
        var navigator = new KernelNavigator(_graph);
        var ct = TestContext.Current.CancellationToken;

        var conceptPath = await navigator.GetZoomPathAsync(Tenant, concept, ct);
        var formPath = await navigator.GetZoomPathAsync(Tenant, form, ct);
        var observationPath = await navigator.GetZoomPathAsync(Tenant, observation, ct);

        conceptPath!.Select(s => (s.Level, s.Label)).Should().Equal(
            (NodeKinds.Tenant, "ACME"),
            (NodeKinds.Concept, "C25298"));
        formPath!.Select(s => (s.Level, s.Label)).Should().Equal(
            (NodeKinds.Tenant, "ACME"),
            (NodeKinds.Study, "ABC-301"),
            (ZoomLevels.Country, "DE"),
            (NodeKinds.StudySite, "DE-017"),
            (NodeKinds.Enrollment, "017-004"),
            (NodeKinds.CollectionInstance, "Vital Signs (Screening)"));
        observationPath!.Select(s => (s.Level, s.Label)).Should().Equal(
            (NodeKinds.Tenant, "ACME"),
            (NodeKinds.Study, "ABC-301"),
            (ZoomLevels.Country, "DE"),
            (NodeKinds.StudySite, "DE-017"),
            (NodeKinds.Enrollment, "017-004"),
            (NodeKinds.Observation, "Systolic Blood Pressure: 120 mm[Hg]"));
    }

    /// <summary>
    /// Batch scope resolution deduplicates repeated subjects and shared ancestors across forms and enrollments, never
    /// queries the tenant root, and produces the exact same unversioned scope chains as single-node zoom paths.
    /// </summary>
    [Fact(DisplayName = "ResolveScopes_DeduplicatesSharedSubjectsAndAncestorsInDepthBoundedBatches")]
    [KernelRule("K-ID-7")]
    public async Task ResolveScopesDeduplicatesSharedSubjectsAndAncestorsInDepthBoundedBatches()
    {
        var enrollmentA = NodeRef.For(EnrollmentId.New());
        var enrollmentB = NodeRef.For(EnrollmentId.New());
        var formA = NodeRef.For(CollectionInstanceId.New());
        var formB = NodeRef.For(CollectionInstanceId.New());
        _graph.Add(new ScopeNode(new NodeSummary(enrollmentA, "017-001", "017-001"), ZoomRules.EnrollmentParent(Study, StudySite)));
        _graph.Add(new ScopeNode(new NodeSummary(enrollmentB, "017-002", "017-002"), ZoomRules.EnrollmentParent(Study, StudySite)));
        _graph.Add(new ScopeNode(new NodeSummary(formA, "Vitals A"), enrollmentA));
        _graph.Add(new ScopeNode(new NodeSummary(formB, "Vitals B"), enrollmentB));

        var observations = new List<NodeRef>();
        for (var i = 0; i < 20; i++)
        {
            var obs = NodeRef.For(ObservationId.New(), version: (i % 3) + 1);
            var parentForm = i < 10 ? formA : formB;
            _graph.Add(new ScopeNode(new NodeSummary(obs.Unversioned(), $"Obs {i}"), parentForm));
            observations.Add(obs);
        }

        var standaloneObs = NodeRef.For(ObservationId.New(), version: 1);
        _graph.Add(new ScopeNode(new NodeSummary(standaloneObs.Unversioned(), "Standalone HR"), enrollmentA));
        var concept = NodeRef.For(ConceptId.New(), version: 2);
        _graph.Add(new ScopeNode(new NodeSummary(concept.Unversioned(), "Systolic BP", "C25298"), TenantNode));

        var navigator = new KernelNavigator(_graph);
        var ct = TestContext.Current.CancellationToken;

        // Include duplicate versioned references and the tenant root itself.
        List<NodeRef> batch = [.. observations, observations[0].AtVersion(99), standaloneObs, concept, TenantNode];
        _graph.ParentLookupBatches.Clear();

        var resolved = await navigator.ResolveScopesAsync(Tenant, batch, ct);

        // Depth-bounded BFS levels:
        // 1: 20 form observations + 1 standalone observation + 1 concept (22 unique non-tenant leaves)
        // 2: 2 forms + 1 enrollmentA (3 unique parents; enrollmentA is already queried here!)
        // 3: 1 studySite (from enrollmentA) + 1 enrollmentB (from formB) (2 unique parents)
        // 4: 1 study (from studySite; enrollmentB's studySite was already resolved in level 3!)
        _graph.ParentLookupBatches.Should().HaveCount(4);
        var allQueriedNodes = _graph.ParentLookupBatches.SelectMany(b => b).ToList();
        allQueriedNodes.Should().OnlyHaveUniqueItems("each unique non-tenant node is queried at most once across the entire BFS walk");
        allQueriedNodes.Should().NotContain(TenantNode, "the tenant root terminates the walk without hitting the scope graph");

        foreach (var subject in batch)
        {
            var key = subject.Unversioned();
            resolved.Should().ContainKey(key);
            var path = await navigator.GetZoomPathAsync(Tenant, subject, ct);
            var expected = path!.Where(s => s.Ref is not null).Select(s => s.Ref!.Unversioned().ToString()).ToArray();
            resolved[key].Should().Equal(expected);
        }
    }

    /// <summary>
    /// Batch scope resolution matches single-node fallback, siteless enrollment, and unknown-subject rules.
    /// </summary>
    [Fact(DisplayName = "ResolveScopes_MatchesSingleNodeFallbackSitelessAndUnknownRules")]
    [KernelRule("K-ID-7")]
    public async Task ResolveScopesMatchesSingleNodeFallbackSitelessAndUnknownRules()
    {
        var sitelessEnrollment = NodeRef.For(EnrollmentId.New());
        _graph.Add(new ScopeNode(new NodeSummary(sitelessEnrollment, "DCT-001", "DCT-001"), ZoomRules.EnrollmentParent(Study, null)));

        var orphanFindingWithStudyFallback = NodeRef.For(Cadence.Kernel.Validation.ValidationFindingId.New());
        _graph.Add(new ScopeNode(
            new NodeSummary(orphanFindingWithStudyFallback, "Orphan finding", "R1"),
            NodeRef.For(CollectionInstanceId.New()),
            FallbackParent: StudyNode));

        var orphanWithMissingFallback = NodeRef.For(CollectionInstanceId.New());
        _graph.Add(new ScopeNode(
            new NodeSummary(orphanWithMissingFallback, "Orphan form", "VS"),
            NodeRef.For(EnrollmentId.New()),
            FallbackParent: NodeRef.For(StudyId.New())));

        var unknownSubject = NodeRef.For(ObservationId.New(), version: 2);
        var navigator = new KernelNavigator(_graph);
        var ct = TestContext.Current.CancellationToken;

        (await navigator.ResolveScopesAsync(Tenant, [], ct)).Should().BeEmpty();

        NodeRef[] subjects = [sitelessEnrollment, orphanFindingWithStudyFallback, orphanWithMissingFallback, unknownSubject];
        var resolved = await navigator.ResolveScopesAsync(Tenant, subjects, ct);

        resolved[sitelessEnrollment].Should().Equal(TenantNode.ToString(), StudyNode.ToString(), sitelessEnrollment.ToString());
        resolved[orphanFindingWithStudyFallback].Should().Equal(TenantNode.ToString(), StudyNode.ToString(), orphanFindingWithStudyFallback.ToString());
        resolved[orphanWithMissingFallback].Should().Equal(TenantNode.ToString(), orphanWithMissingFallback.ToString());
        resolved[unknownSubject.Unversioned()].Should().Equal(TenantNode.ToString(), unknownSubject.Unversioned().ToString());
    }

    /// <summary>A cycle in batched parent links throws <see cref="InvalidOperationException"/> rather than looping.</summary>
    [Fact(DisplayName = "ResolveScopes_Cycle_ThrowsInvalidOperationException")]
    public async Task ResolveScopesCycleThrowsInvalidOperationException()
    {
        var loopA = NodeRef.For(StudyId.New());
        var loopB = NodeRef.For(StudyId.New());
        _graph.Add(new ScopeNode(new NodeSummary(loopA, "A"), loopB));
        _graph.Add(new ScopeNode(new NodeSummary(loopB, "B"), loopA));
        var navigator = new KernelNavigator(_graph);
        var ct = TestContext.Current.CancellationToken;

        await FluentActions.Awaiting(() => navigator.ResolveScopesAsync(Tenant, [loopA], ct))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    private sealed class FakeScopeGraph : IKernelScopeGraph
    {
        private readonly Dictionary<NodeRef, ScopeNode> _nodes = [];

        public Dictionary<NodeRef, IReadOnlyList<ScopeChild>> Children { get; } = [];

        public List<IReadOnlyList<NodeRef>> ParentLookupBatches { get; } = [];

        public void Add(ScopeNode node) => _nodes[node.Summary.Ref.Unversioned()] = node;

        public Task<ScopeNode?> FindAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult(tenant == Tenant ? _nodes.GetValueOrDefault(node.Unversioned()) : null);

        public Task<IReadOnlyDictionary<NodeRef, ScopeParent>> FindParentsManyAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken)
        {
            ParentLookupBatches.Add([.. nodes]);
            var found = new Dictionary<NodeRef, ScopeParent>();
            if (tenant == Tenant)
            {
                foreach (var node in nodes)
                {
                    var key = node.Unversioned();
                    if (_nodes.TryGetValue(key, out var scopeNode))
                    {
                        found[key] = new ScopeParent(scopeNode.ZoomParent, scopeNode.FallbackParent);
                    }
                }
            }

            return Task.FromResult<IReadOnlyDictionary<NodeRef, ScopeParent>>(found);
        }

        public Task<IReadOnlyList<ScopeChild>> ChildrenAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult(Children.GetValueOrDefault(node) ?? []);
    }
}
