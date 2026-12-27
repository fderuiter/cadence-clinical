using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Bitemporal;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

public sealed partial class ExecutionFormProjectionDedupeTests
{
    private static async Task<HttpContext> ContextWithTenantAsync(TenantId tenant, IServiceProvider? services = null)
    {
        var http = new DefaultHttpContext();
        if (services is not null)
        {
            http.RequestServices = services;
        }

        var filter = new KernelTenantFilter(new FixedTenantResolver(tenant));
        await filter.InvokeAsync(new DefaultEndpointFilterInvocationContext(http), static _ => ValueTask.FromResult<object?>(null));
        return http;
    }

    private sealed class FixedTenantResolver(TenantId tenant) : IKernelTenantResolver
    {
        public ValueTask<KernelTenantResolution> ResolveAsync(ClaimsPrincipal caller, CancellationToken cancellationToken) =>
            ValueTask.FromResult(KernelTenantResolution.Resolved(tenant));
    }

    private sealed class FixedChangeReason(string reason) : IKernelChangeReason
    {
        public string? Read(HttpContext context) => reason;
    }

    private sealed class MinimalCollectionInstanceRecords(IReadOnlyList<CollectionInstanceRecord> records) : ICollectionInstanceRecords
    {
        private readonly Dictionary<CollectionInstanceId, CollectionInstanceRecord> _byId =
            records.ToDictionary(r => r.CollectionInstanceId);

        public Task<CollectionInstanceRecord?> FindAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.GetValueOrDefault(instance));

        public Task<IReadOnlyList<CollectionInstanceSummary>> ListForEnrollmentAsync(
            TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CollectionInstanceSummary>>([]);

        public Task<IReadOnlyList<CollectionInstanceRecord>> ListRecordsForEnrollmentAsync(
            TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CollectionInstanceRecord>>([.. _byId.Values.Where(r => r.EnrollmentId == enrollment)]);
    }

    private sealed class CountingCollectionInstanceRecords(
        IReadOnlyList<CollectionInstanceSummary>? summaries = null,
        IReadOnlyList<CollectionInstanceRecord>? findQueue = null,
        IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceRecord>? recordsById = null,
        IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>? headers = null,
        IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceScopeState>? scopeStates = null,
        IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>? queryTargets = null,
        IReadOnlyDictionary<ObservationId, int>? observationRevisions = null,
        IReadOnlyList<CollectionRuleInput>? ruleInputs = null,
        bool throwOnFind = false,
        bool throwOnListRecords = false) : ICollectionInstanceRecords
    {
        private readonly Queue<CollectionInstanceRecord> _findQueue = new(findQueue ?? []);
        public int FindCalls { get; private set; }
        public int FindManyCalls { get; private set; }
        public int FindHeaderCalls { get; private set; }
        public int FindHeadersCalls { get; private set; }
        public int FindScopeStateCalls { get; private set; }
        public int FindQueryTargetsCalls { get; private set; }
        public int ListSummariesCalls { get; private set; }
        public int ListRecordsCalls { get; private set; }
        public int ListRuleInputsCalls { get; private set; }
        public IReadOnlyCollection<CollectionInstanceId> LastQueriedTargetIds { get; private set; } = [];

        public Task<CollectionInstanceRecord?> FindAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken)
        {
            FindCalls++;
            if (throwOnFind)
            {
                throw new InvalidOperationException("Full FindAsync must not be called on narrow read paths.");
            }

            if (recordsById is not null && recordsById.TryGetValue(instance, out var mapped))
            {
                return Task.FromResult<CollectionInstanceRecord?>(mapped);
            }

            return Task.FromResult(_findQueue.Count > 0 ? _findQueue.Dequeue() : null);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceRecord>> FindManyAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            CancellationToken cancellationToken)
        {
            FindManyCalls++;
            if (recordsById is null)
            {
                return Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceRecord>>(
                    new Dictionary<CollectionInstanceId, CollectionInstanceRecord>());
            }

            return Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceRecord>>(
                instances.Where(recordsById.ContainsKey).ToDictionary(id => id, id => recordsById[id]));
        }

        public Task<IReadOnlyDictionary<ObservationId, int>> FindObservationRevisionsAsync(
            TenantId tenant,
            IReadOnlyCollection<ObservationId> observations,
            IReadOnlyCollection<CollectionInstanceId>? instances = null,
            CancellationToken cancellationToken = default)
        {
            if (observationRevisions is null)
            {
                return Task.FromResult<IReadOnlyDictionary<ObservationId, int>>(new Dictionary<ObservationId, int>());
            }

            return Task.FromResult<IReadOnlyDictionary<ObservationId, int>>(
                observations.Where(observationRevisions.ContainsKey).ToDictionary(id => id, id => observationRevisions[id]));
        }

        public Task<CollectionInstanceHeader?> FindHeaderAsync(
            TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken = default)
        {
            FindHeaderCalls++;
            return Task.FromResult(headers is not null && headers.TryGetValue(instance, out var h) ? h : null);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>> FindHeadersAsync(
            TenantId tenant, IReadOnlyCollection<CollectionInstanceId> instances, CancellationToken cancellationToken = default)
        {
            FindHeadersCalls++;
            if (headers is null)
            {
                return Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>>(
                    new Dictionary<CollectionInstanceId, CollectionInstanceHeader>());
            }

            return Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>>(
                instances.Where(headers.ContainsKey).ToDictionary(id => id, id => headers[id]));
        }

        public Task<CollectionInstanceScopeState?> FindScopeStateAsync(
            TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken = default)
        {
            FindScopeStateCalls++;
            return Task.FromResult(scopeStates is not null && scopeStates.TryGetValue(instance, out var s) ? s : null);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>> FindQueryTargetsAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            IReadOnlySet<EnrollmentId> unblindedEnrollments,
            CancellationToken cancellationToken = default)
        {
            FindQueryTargetsCalls++;
            LastQueriedTargetIds = [.. instances];
            if (queryTargets is null)
            {
                return Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>>(
                    new Dictionary<CollectionInstanceId, CollectionInstanceQueryTarget>());
            }

            return Task.FromResult<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>>(
                instances.Where(queryTargets.ContainsKey).ToDictionary(id => id, id => queryTargets[id]));
        }

        public Task<IReadOnlyList<CollectionInstanceSummary>> ListForEnrollmentAsync(
            TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken)
        {
            ListSummariesCalls++;
            return Task.FromResult(summaries ?? []);
        }

        public Task<IReadOnlyList<CollectionInstanceRecord>> ListRecordsForEnrollmentAsync(
            TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken)
        {
            ListRecordsCalls++;
            if (throwOnListRecords)
            {
                throw new InvalidOperationException("ListRecordsForEnrollmentAsync must not be called.");
            }

            return Task.FromResult<IReadOnlyList<CollectionInstanceRecord>>([]);
        }

        public Task<IReadOnlyList<CollectionRuleInput>> ListRuleInputsForEnrollmentAsync(
            TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken = default)
        {
            ListRuleInputsCalls++;
            return Task.FromResult(ruleInputs ?? []);
        }
    }

    private sealed class StubReadAccess(bool canSee, bool canUnblind = true, bool canSign = false) : IKernelReadAccess
    {
        public ValueTask<bool> CanSeeAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            ValueTask.FromResult(canSee);

        public ValueTask<IReadOnlySet<NodeRef>> FilterVisibleAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlySet<NodeRef>>(canSee ? nodes.Select(n => n.Unversioned()).ToHashSet() : new HashSet<NodeRef>());

        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(
                canSee
                    ? new Dictionary<NodeRef, MaskReason>()
                    : nodes.ToDictionary(n => n, _ => MaskReason.NotPermitted));

        public ValueTask<bool> CanExerciseAsync(TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult(canSign);

        public ValueTask<bool> CanUnblindAsync(TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken) =>
            ValueTask.FromResult(canUnblind);
    }

    private sealed class RecordingCommandSender(CollectedValuesState saved) : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command, CommandMetadata? metadata = null, CancellationToken cancellationToken = default) =>
            command is RecordCollectedValues
                ? Task.FromResult(CommandResult<TResult>.Success((TResult)(object)saved))
                : throw new NotSupportedException();
    }

    private sealed class DelegatingQuerySender(Func<object, CancellationToken, Task<CommandResult<FormQueryState>>> handler) : IKernelCommandSender
    {
        public async Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command, CommandMetadata? metadata = null, CancellationToken cancellationToken = default)
        {
            var result = await handler(command, cancellationToken);
            if (!result.IsSuccess)
            {
                return CommandResult<TResult>.Failure(result.Error!);
            }

            return result.Replayed
                ? CommandResult<TResult>.Replay((TResult)(object)result.Value!)
                : CommandResult<TResult>.Success((TResult)(object)result.Value!);
        }
    }

    private sealed class DigestCommandSender : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command, CommandMetadata? metadata = null, CancellationToken cancellationToken = default)
        {
            if (command is GenerateFormQueryAgingDigest digest)
            {
                var state = new FormQueryAgingDigestState(
                    digest.DigestId,
                    digest.StudyId,
                    digest.StudySiteId,
                    digest.StudySiteId?.ToString() ?? "study",
                    digest.RecipientRole,
                    digest.DigestDate,
                    At,
                    digest.StudyCode,
                    digest.SiteCode,
                    digest.Entries.Count,
                    digest.Entries);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state));
            }

            throw new NotSupportedException($"Unexpected command {command.GetType().Name}");
        }
    }

    private sealed class CountingNavigator(
        StudyId studyId,
        StudySiteId siteId,
        EnrollmentId enrollmentId,
        string siteCode,
        string subjectCode,
        IReadOnlyList<StudyEnrollmentNode>? extraEnrollments = null,
        bool directEnrollmentUnderStudy = false) : IKernelNavigator
    {
        private readonly Dictionary<NodeRef, NodeSummary> _nodes = new()
        {
            [NodeRef.For(studyId)] = new NodeSummary(NodeRef.For(studyId), "Study 01", "STUDY-01", "Active"),
            [NodeRef.For(siteId)] = new NodeSummary(NodeRef.For(siteId), $"Site {siteCode}", siteCode, "Active"),
            [NodeRef.For(enrollmentId)] = new NodeSummary(NodeRef.For(enrollmentId), subjectCode, subjectCode, "Enrolled"),
        };

        public int ResolveCalls { get; private set; }
        public int ResolveManyCalls { get; private set; }
        public int GetChildrenCalls { get; private set; }
        public int GetStudyEnrollmentsCalls { get; private set; }

        public Task<NodeSummary?> ResolveAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default)
        {
            ResolveCalls++;
            return Task.FromResult(_nodes.GetValueOrDefault(node.Unversioned()));
        }

        public Task<IReadOnlyDictionary<NodeRef, NodeSummary>> ResolveManyAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken = default)
        {
            ResolveManyCalls++;
            return Task.FromResult<IReadOnlyDictionary<NodeRef, NodeSummary>>(
                nodes.Select(n => n.Unversioned()).Where(_nodes.ContainsKey).ToDictionary(n => n, n => _nodes[n]));
        }

        public Task<IReadOnlyList<ZoomStep>?> GetZoomPathAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ZoomStep>?>(null);

        public Task<IReadOnlyList<ScopeChild>?> GetChildrenAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default)
        {
            GetChildrenCalls++;
            if (node.Unversioned() == NodeRef.For(studyId))
            {
                if (directEnrollmentUnderStudy)
                {
                    return Task.FromResult<IReadOnlyList<ScopeChild>?>(
                        [new ScopeChild(_nodes[NodeRef.For(enrollmentId)], null)]);
                }

                return Task.FromResult<IReadOnlyList<ScopeChild>?>(
                    [new ScopeChild(_nodes[NodeRef.For(siteId)], 1)]);
            }

            if (node.Unversioned() == NodeRef.For(siteId))
            {
                return Task.FromResult<IReadOnlyList<ScopeChild>?>(
                    [new ScopeChild(_nodes[NodeRef.For(enrollmentId)], null)]);
            }

            return Task.FromResult<IReadOnlyList<ScopeChild>?>([]);
        }

        public Task<IReadOnlyList<StudyEnrollmentNode>?> GetStudyEnrollmentsAsync(
            TenantId tenant, StudyId study, CancellationToken cancellationToken = default)
        {
            GetStudyEnrollmentsCalls++;
            if (study != studyId)
            {
                return Task.FromResult<IReadOnlyList<StudyEnrollmentNode>?>(null);
            }

            var list = new List<StudyEnrollmentNode>
            {
                new(
                    enrollmentId,
                    subjectCode,
                    directEnrollmentUnderStudy ? null : siteId,
                    directEnrollmentUnderStudy ? null : siteCode),
            };
            if (extraEnrollments is not null)
            {
                list.AddRange(extraEnrollments);
            }

            return Task.FromResult<IReadOnlyList<StudyEnrollmentNode>?>(list);
        }
    }

    private sealed class SqliteExecutionContextFactory : IModuleTenantContextFactory<ExecutionModuleDbContext>, IAsyncDisposable
    {
        // One internal EF Core service provider for every test database here, as TestEfServiceProviders does for the
        // other suites: options built with ReplaceService each add a ServiceProviderCache entry to the test process,
        // and EF Core throws ManyServiceProvidersCreatedWarning once that cache holds more than twenty.
        private static readonly IServiceProvider InternalServices = new ServiceCollection()
            .AddEntityFrameworkSqlite()
            .Replace(ServiceDescriptor.Singleton<IModelCustomizer, SqliteExecutionModelCustomizer>())
            .BuildServiceProvider();

        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<ExecutionModuleDbContext> _options;

        private SqliteExecutionContextFactory(SqliteConnection connection, DbContextOptions<ExecutionModuleDbContext> options)
        {
            _connection = connection;
            _options = options;
        }

        public static async Task<SqliteExecutionContextFactory> CreateAsync(CancellationToken ct)
        {
            var connection = new SqliteConnection("DataSource=:memory:");
            await connection.OpenAsync(ct);
            var options = new DbContextOptionsBuilder<ExecutionModuleDbContext>()
                .UseSqlite(connection)
                .UseInternalServiceProvider(InternalServices)
                .Options;
            await using var setup = new ExecutionModuleDbContext(options);
            await setup.Database.EnsureCreatedAsync(ct);
            return new SqliteExecutionContextFactory(connection, options);
        }

        public ExecutionModuleDbContext Create(TenantId tenant) => new(_options);

        public ValueTask DisposeAsync() => _connection.DisposeAsync();
    }

    private sealed class SqliteExecutionModelCustomizer(ModelCustomizerDependencies dependencies)
        : RelationalModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            var dtoConverter = new DateTimeOffsetToBinaryConverter();
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTimeOffset) || property.ClrType == typeof(DateTimeOffset?))
                    {
                        property.SetValueConverter(dtoConverter);
                    }
                }
            }

            modelBuilder.Entity<FormQueryPeriod>().ComplexProperty<TemporalPeriod>(nameof(IBitemporalEntity.Period), period =>
            {
                period.Property(p => p.Valid)
                    .HasConversion(r => FormatRange(r), s => ParseRange(s))
                    .HasColumnType("TEXT");
                period.Property(p => p.Recorded)
                    .HasConversion(r => FormatRange(r), s => ParseRange(s))
                    .HasColumnType("TEXT");
            });
        }

        private static string FormatRange(TimeRange range) =>
            range.End is { } end
                ? $"{range.Start.ToString("O", CultureInfo.InvariantCulture)}|{end.ToString("O", CultureInfo.InvariantCulture)}"
                : $"{range.Start.ToString("O", CultureInfo.InvariantCulture)}|";

        private static TimeRange ParseRange(string raw)
        {
            var parts = raw.Split('|');
            var start = DateTimeOffset.Parse(parts[0], CultureInfo.InvariantCulture);
            DateTimeOffset? end = parts.Length > 1 && parts[1].Length > 0
                ? DateTimeOffset.Parse(parts[1], CultureInfo.InvariantCulture)
                : null;
            return new TimeRange(start, end);
        }
    }

    private sealed class AcceptingQueryProjector : IFormQueryKernelProjector
    {
        public Task LockAsync(ICommandContext context, ObservationId observationId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<KernelError?> ProjectAsync(
            ICommandContext context,
            FormQuery query,
            int revision,
            string actorId,
            string reasonForChange,
            IReadOnlyList<KernelAssertionStep> steps,
            CancellationToken cancellationToken) => Task.FromResult<KernelError?>(null);
    }
}
