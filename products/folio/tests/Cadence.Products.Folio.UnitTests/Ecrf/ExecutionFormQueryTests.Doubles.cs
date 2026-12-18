using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Background;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

public sealed partial class ExecutionFormQueryTests
{
    private static IDisposable PermitWrites(ModuleDbContext context) =>
        (IDisposable)typeof(ModuleDbContext)
            .GetMethod("PermitCommandWrites", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(context, null)!;

    private static (FormQuery Query, KernelAssertionStep Step) Raise(
        string text = "Confirm the value",
        FormQueryOrigin origin = FormQueryOrigin.Manual,
        string? assignee = null) =>
        FormQuery.Raise(
            FormQueryId.New(),
            TenantId.New(),
            CollectionInstanceId.New(),
            EnrollmentId.New(),
            "item.sbp",
            ObservationId.New(),
            1,
            text,
            AssertionId.New(),
            "cra",
            At,
            "Source data verification",
            origin,
            assignee: assignee);

    private static async Task<HttpContext> ContextWithTenantAsync(TenantId tenant)
    {
        var http = new DefaultHttpContext();
        var filter = new KernelTenantFilter(new FixedTenantResolver(tenant));
        await filter.InvokeAsync(new DefaultEndpointFilterInvocationContext(http), static _ => ValueTask.FromResult<object?>(null));
        return http;
    }

    private sealed class FixedTenantResolver(TenantId tenant) : IKernelTenantResolver
    {
        public ValueTask<KernelTenantResolution> ResolveAsync(ClaimsPrincipal caller, CancellationToken cancellationToken) =>
            ValueTask.FromResult(KernelTenantResolution.Resolved(tenant));
    }

    private sealed class UnreachableContextFactory : IModuleTenantContextFactory<ExecutionModuleDbContext>
    {
        public ExecutionModuleDbContext Create(TenantId tenant) =>
            throw new InvalidOperationException("Database should not be queried when validation or visibility short-circuits.");
    }

    private sealed class InMemoryQueryContextFactory(string dbName) : IModuleTenantContextFactory<ExecutionModuleDbContext>
    {
        private static readonly IServiceProvider InMemoryQueryServiceProvider = BuildInMemoryQueryServiceProvider();

        private static IServiceProvider BuildInMemoryQueryServiceProvider()
        {
            var services = new ServiceCollection();
            services.AddEntityFrameworkInMemoryDatabase();
            services.Replace(ServiceDescriptor.Singleton<IModelCustomizer, InMemoryQueryModelCustomizer>());
            return services.BuildServiceProvider();
        }

        public ExecutionModuleDbContext Create(TenantId tenant)
        {
            var options = new DbContextOptionsBuilder<ExecutionModuleDbContext>()
                .UseInMemoryDatabase($"{dbName}-{tenant.Value:N}")
                .UseInternalServiceProvider(InMemoryQueryServiceProvider)
                .Options;
            return new ExecutionModuleDbContext(options);
        }
    }

    private sealed class InMemoryQueryModelCustomizer(ModelCustomizerDependencies dependencies) : ModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            modelBuilder.Entity<FormQuery>().Ignore(q => q.Periods);
            modelBuilder.Ignore<FormQueryPeriod>();
        }
    }

    private sealed class StubQueryForms(IEnumerable<CollectionInstanceRecord>? records = null) : ICollectionInstanceRecords
    {
        private readonly Dictionary<CollectionInstanceId, CollectionInstanceRecord> _records =
            records?.ToDictionary(r => r.CollectionInstanceId) ?? [];

        public int FindCalls { get; private set; }

        public int FindHeadersCalls { get; private set; }

        public Task<CollectionInstanceRecord?> FindAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken)
        {
            FindCalls++;
            return Task.FromResult(_records.GetValueOrDefault(instance));
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceRecord>> FindManyAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceRecord>>(
                instances.Distinct().Where(_records.ContainsKey).ToDictionary(id => id, id => _records[id]));

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>> FindHeadersAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            CancellationToken cancellationToken = default)
        {
            FindHeadersCalls++;
            return Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>>(
                instances
                    .Distinct()
                    .Where(_records.ContainsKey)
                    .ToDictionary(
                        id => id,
                        id => new CollectionInstanceHeader(
                            id,
                            _records[id].StudyId,
                            _records[id].StudySiteId,
                            _records[id].EnrollmentId,
                            _records[id].CollectionSpecId,
                            _records[id].PlannedActivityId)));
        }

        public Task<IReadOnlyList<CollectionInstanceSummary>> ListForEnrollmentAsync(TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CollectionInstanceSummary>>([]);
    }

    private sealed class RecordingQueryForms(
        IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader> headers,
        IReadOnlyDictionary<(CollectionInstanceId, ObservationId), CollectionQueryTarget> targets,
        IReadOnlyDictionary<ObservationId, CollectionObservationProjection> projections,
        IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>? batchTargets = null) : ICollectionInstanceRecords
    {
        public int FindCalls { get; private set; }
        public int FindHeaderCalls { get; private set; }
        public int FindHeadersCalls { get; private set; }
        public int FindQueryTargetCalls { get; private set; }
        public int FindQueryTargetsCalls { get; private set; }
        public int FindObservationProjectionsCalls { get; private set; }
        public bool QueryTargetCheckedUnderLock { get; private set; }
        private bool _scopesShared;

        public void MarkScopesShared() => _scopesShared = true;

        public Task<CollectionInstanceRecord?> FindAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken)
        {
            FindCalls++;
            throw new InvalidOperationException("Full FindAsync must not be called on slim query paths.");
        }

        public Task<CollectionInstanceHeader?> FindHeaderAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            CancellationToken cancellationToken = default)
        {
            FindHeaderCalls++;
            return Task.FromResult(headers.TryGetValue(instance, out var header) ? header : null);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>> FindHeadersAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            CancellationToken cancellationToken = default)
        {
            FindHeadersCalls++;
            IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader> found = instances
                .Distinct()
                .Where(headers.ContainsKey)
                .ToDictionary(id => id, id => headers[id]);
            return Task.FromResult(found);
        }

        public Task<CollectionQueryTarget?> FindQueryTargetAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            ObservationId? observation = null,
            string? itemId = null,
            bool checkLocks = true,
            CancellationToken cancellationToken = default)
        {
            FindQueryTargetCalls++;
            QueryTargetCheckedUnderLock = _scopesShared && checkLocks;
            return Task.FromResult(
                observation is { } obs && targets.TryGetValue((instance, obs), out var target) ? target : null);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>> FindQueryTargetsAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            IReadOnlySet<EnrollmentId> unblindedEnrollments,
            CancellationToken cancellationToken = default)
        {
            FindQueryTargetsCalls++;
            if (batchTargets is null)
            {
                return Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>>(
                    new Dictionary<CollectionInstanceId, CollectionInstanceQueryTarget>());
            }

            IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget> found = instances
                .Distinct()
                .Where(batchTargets.ContainsKey)
                .ToDictionary(id => id, id => batchTargets[id]);
            return Task.FromResult(found);
        }

        public Task<IReadOnlyDictionary<ObservationId, CollectionObservationProjection>> FindObservationProjectionsAsync(
            TenantId tenant,
            IReadOnlyCollection<ObservationId> observations,
            IReadOnlyCollection<CollectionInstanceId>? instances = null,
            CancellationToken cancellationToken = default)
        {
            FindObservationProjectionsCalls++;
            IReadOnlyDictionary<ObservationId, CollectionObservationProjection> found = observations
                .Distinct()
                .Where(projections.ContainsKey)
                .ToDictionary(id => id, id => projections[id]);
            return Task.FromResult(found);
        }

        public Task<IReadOnlyList<CollectionInstanceSummary>> ListForEnrollmentAsync(TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CollectionInstanceSummary>>([]);
    }

    private sealed class InMemoryExecutionContextFactory(string databaseName) : IModuleTenantContextFactory<ExecutionModuleDbContext>
    {
        public ExecutionModuleDbContext Create(TenantId tenant)
        {
            var options = new DbContextOptionsBuilder<ExecutionModuleDbContext>()
                .UseInMemoryDatabase(databaseName)
                .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemory)
                .Options;
            return new ExecutionModuleDbContext(options);
        }
    }

    private sealed class RecordingNavigator(
        IReadOnlyDictionary<NodeRef, NodeSummary> summaries,
        StudyId? knownStudy = null,
        IReadOnlyList<StudyEnrollmentNode>? enrollments = null) : IKernelNavigator
    {
        public int ResolveCalls { get; private set; }
        public int ResolveManyCalls { get; private set; }
        public IReadOnlyList<NodeRef> LastResolvedBatch { get; private set; } = [];

        public Task<NodeSummary?> ResolveAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default)
        {
            ResolveCalls++;
            return Task.FromResult(summaries.GetValueOrDefault(node.Unversioned()));
        }

        public Task<IReadOnlyDictionary<NodeRef, NodeSummary>> ResolveManyAsync(
            TenantId tenant,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken = default)
        {
            ResolveManyCalls++;
            var distinct = nodes.Select(n => n.Unversioned()).Distinct().ToList();
            LastResolvedBatch = distinct;
            IReadOnlyDictionary<NodeRef, NodeSummary> found = distinct
                .Where(summaries.ContainsKey)
                .ToDictionary(n => n, n => summaries[n]);
            return Task.FromResult(found);
        }

        public Task<IReadOnlyList<StudyEnrollmentNode>?> GetStudyEnrollmentsAsync(
            TenantId tenant,
            StudyId study,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudyEnrollmentNode>?>(knownStudy == study ? enrollments ?? [] : null);

        public Task<IReadOnlyList<ZoomStep>?> GetZoomPathAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ZoomStep>?>(null);

        public Task<IReadOnlyList<ScopeChild>?> GetChildrenAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScopeChild>?>(null);
    }

    private sealed class StubBatchReadAccess(
        IEnumerable<NodeRef> visible,
        IEnumerable<EnrollmentId>? unblindedEnrollments = null) : IKernelReadAccess
    {
        private readonly HashSet<NodeRef> _visible = [.. visible.Select(n => n.Unversioned())];
        private readonly HashSet<EnrollmentId> _unblinded = [.. unblindedEnrollments ?? []];

        public int FilterVisibleCalls { get; private set; }

        public int CanUnblindCalls { get; private set; }

        public int CanUnblindManyCalls { get; private set; }

        public IReadOnlyList<EnrollmentId> LastUnblindEnrollmentBatch { get; private set; } = [];

        public ValueTask<bool> CanSeeAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_visible.Contains(node.Unversioned()));

        public ValueTask<IReadOnlySet<NodeRef>> FilterVisibleAsync(TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken)
        {
            FilterVisibleCalls++;
            return ValueTask.FromResult<IReadOnlySet<NodeRef>>(
                nodes.Select(n => n.Unversioned()).Where(_visible.Contains).ToHashSet());
        }

        public ValueTask<bool> CanUnblindAsync(TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken)
        {
            CanUnblindCalls++;
            return ValueTask.FromResult(_unblinded.Contains(enrollment));
        }

        public ValueTask<IReadOnlySet<EnrollmentId>> CanUnblindManyAsync(
            TenantId tenant,
            IReadOnlyCollection<EnrollmentId> enrollments,
            CancellationToken cancellationToken)
        {
            CanUnblindManyCalls++;
            LastUnblindEnrollmentBatch = [.. enrollments];
            return ValueTask.FromResult<IReadOnlySet<EnrollmentId>>(
                enrollments.Where(_unblinded.Contains).ToHashSet());
        }
    }

    private sealed class StubStudyNavigator(StudyId knownStudy, IReadOnlyList<StudyEnrollmentNode> enrollments) : IKernelNavigator
    {
        public int GetStudyEnrollmentsCalls { get; private set; }

        public Task<NodeSummary?> ResolveAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<NodeSummary?>(null);

        public Task<IReadOnlyList<ZoomStep>?> GetZoomPathAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ZoomStep>?>(null);

        public Task<IReadOnlyList<ScopeChild>?> GetChildrenAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScopeChild>?>(null);

        public Task<IReadOnlyList<StudyEnrollmentNode>?> GetStudyEnrollmentsAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken = default)
        {
            GetStudyEnrollmentsCalls++;
            return Task.FromResult<IReadOnlyList<StudyEnrollmentNode>?>(study == knownStudy ? enrollments : null);
        }
    }

    private sealed class StubLeaderLock(bool acquire) : IKernelLeaderLock
    {
        public async Task<bool> TryRunAsync(string job, Func<CancellationToken, Task> pass, CancellationToken cancellationToken)
        {
            if (!acquire)
            {
                return false;
            }

            await pass(cancellationToken);
            return true;
        }
    }

    private sealed class StubTenantDirectory(IReadOnlyList<TenantId> active) : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<TenantId?>(null);

        public Task<IReadOnlyList<TenantId>> ListActiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(active);
    }

    private sealed class StubStudyDirectory(IReadOnlyDictionary<TenantId, IReadOnlyList<StudyDirectoryEntry>> byTenant) : IStudyDirectory
    {
        public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult(byTenant.TryGetValue(tenant, out var studies) ? studies : (IReadOnlyList<StudyDirectoryEntry>)[]);

        public Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(null);

        public Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(null);

        public Task<IReadOnlyList<OrganizationDirectoryEntry>> ListOrganizationsAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationDirectoryEntry>>([]);

        public Task<OrganizationDirectoryEntry?> FindOrganizationAsync(TenantId tenant, OrganizationId organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<OrganizationDirectoryEntry?> FindOrganizationByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<IReadOnlyList<SiteDirectoryEntry>> ListSitesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SiteDirectoryEntry>>([]);

        public Task<SiteDirectoryEntry?> FindSiteAsync(TenantId tenant, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<SiteDirectoryEntry?> FindSiteByCodeAsync(
            TenantId tenant,
            string siteCode,
            OrganizationId? institutionId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>([]);

        public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);

        public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(
            TenantId tenant,
            StudyId studyId,
            SiteId siteId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);
    }

    private sealed class StubEntitlementReader(IReadOnlyDictionary<TenantId, TenantEntitlementSnapshot> byTenant) : ITenantEntitlementReader
    {
        public Task<TenantEntitlementSnapshot> GetEntitlementsAsync(
            TenantId tenantId,
            DateTimeOffset asOf,
            CancellationToken cancellationToken,
            DateTimeOffset? knownAt = null) =>
            Task.FromResult(byTenant[tenantId]);
    }

    private sealed class RecordingEscalationService(
        ModuleServiceActor serviceActor,
        List<(TenantId Tenant, StudyId Study, Actor? ServiceActor, string Reason)> calls) : IFormQueryEscalationService
    {
        public Task<CommandResult<FormQueryEscalationPassResult>> RunStudyPassAsync(
            TenantId tenantId,
            StudyId studyId,
            string? reasonForChange = null,
            CancellationToken cancellationToken = default)
        {
            calls.Add((tenantId, studyId, serviceActor.Actor, reasonForChange ?? string.Empty));
            var digests = new[]
            {
                new FormQueryAgingDigestState(Guid.NewGuid(), studyId, null, "study", "study_lead", new DateOnly(2026, 6, 15), At, "CAD-101", null, 2, []),
                new FormQueryAgingDigestState(Guid.NewGuid(), studyId, StudySiteId.New(), "site:1", "site_investigator", new DateOnly(2026, 6, 15), At, "CAD-101", "01", 2, []),
            };
            return Task.FromResult(CommandResult<FormQueryEscalationPassResult>.Success(new FormQueryEscalationPassResult(2, digests)));
        }
    }
}
