using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

public sealed partial class ExecutionFormModuleTests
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

    private static FormInstance Open(string[] layout) =>
        FormInstance.Open(
            CollectionInstanceId.New(), TenantId.New(), EnrollmentId.New(), ParticipantId.New(), StudyId.New(), ProtocolVersionId.New(),
            "cs.vitals", "act.week12", At, layout);

    private static CollectionItem Item(string id, bool required = false) => new(id, ConceptRef.New(), Required: required);

    private static CollectedValueView Value(string item, ObservationValue value) =>
        new(item, ObservationId.New(), ConceptRef.New(), value, At, 1, "crc@example.test", At);

    private static CollectionInstanceRecord Record(CollectionItem[] items, params CollectedValueView[] values) =>
        new(
            CollectionInstanceId.New(), EnrollmentId.New(), ParticipantId.New(), StudyId.New(), StudySiteId.New(), ProtocolVersionId.New(),
            "cs.vitals", "act.week12", At, "crc@example.test", At, 1 + values.Length, items, values, [], [], [], null, "Vital signs");

    private static CollectionInstanceRecord RecordWithCodelists(
        CollectionItem[] items,
        IReadOnlyDictionary<string, IReadOnlyList<CodelistOptionView>> itemCodelists,
        params CollectedValueView[] values) =>
        new(
            CollectionInstanceId.New(), EnrollmentId.New(), ParticipantId.New(), StudyId.New(), StudySiteId.New(), ProtocolVersionId.New(),
            "cs.vitals", "act.week12", At, "crc@example.test", At, 1 + values.Length, items, values, [], [], [], null, "Vital signs",
            ItemCodelists: itemCodelists);

    private sealed class FixedTenantResolver(TenantId tenant) : IKernelTenantResolver
    {
        public ValueTask<KernelTenantResolution> ResolveAsync(ClaimsPrincipal caller, CancellationToken cancellationToken) =>
            ValueTask.FromResult(KernelTenantResolution.Resolved(tenant));
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }

    private sealed class FixedChangeReason(string reason) : IKernelChangeReason
    {
        public string? Read(HttpContext context) => reason;
    }

    private sealed class StubReadAccess(
        bool canSee,
        bool canSign = false,
        bool? canUnblind = null,
        bool canRecord = true,
        ProblemExplanation? captureExplanation = null) : IKernelReadAccess
    {
        public NodeRef? CheckedNode { get; private set; }

        public ValueTask<bool> CanSeeAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken)
        {
            CheckedNode = node;
            return ValueTask.FromResult(canSee);
        }

        public ValueTask<bool> CanExerciseAsync(TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken)
        {
            if (Capability.IsUnblinding(capability.Token))
            {
                return ValueTask.FromResult(canUnblind ?? canSign);
            }

            if (capability.Token == "collection.record")
            {
                return ValueTask.FromResult(canRecord);
            }

            return ValueTask.FromResult(canSign);
        }

        public ValueTask<(bool Permitted, ProblemExplanation? Explanation)> ExplainExerciseAsync(
            TenantId tenant,
            Capability capability,
            NodeRef resource,
            CancellationToken cancellationToken)
        {
            if (capability.Token == "collection.record" && !canRecord)
            {
                return ValueTask.FromResult<(bool, ProblemExplanation?)>((false, captureExplanation));
            }

            return ValueTask.FromResult<(bool, ProblemExplanation?)>((true, null));
        }
    }

    private sealed class InMemoryFormContextFactory(string dbName) : IModuleTenantContextFactory<ExecutionModuleDbContext>
    {
        public ExecutionModuleDbContext Create(TenantId tenant)
        {
            var options = new DbContextOptionsBuilder<ExecutionModuleDbContext>()
                .UseInMemoryDatabase($"{dbName}-{tenant.Value:N}")
                .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemory)
                .Options;
            return new ExecutionModuleDbContext(options);
        }
    }

    private sealed class ThrowingProtocolVersionReader : IProtocolVersionReader
    {
        public Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Protocol versions should not be queried when blinding sets are precomputed.");

        public Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Protocol versions should not be queried when blinding sets are precomputed.");

        public Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Protocol versions should not be queried when blinding sets are precomputed.");

        public Task<ProtocolDesign?> GetDesignAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Protocol designs should not be queried when blinding sets are precomputed.");

        public Task<IReadOnlyDictionary<ProtocolVersionId, ProtocolDesign>> GetDesignsForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Protocol designs should not be queried when blinding sets are precomputed.");
    }

    private sealed class ThrowingConceptRegistry : IConceptRegistry
    {
        public Task<ConceptVersionView?> ResolveAsync(TenantId tenant, ConceptRef concept, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Concepts should not be queried when blinding sets are precomputed.");

        public Task<IReadOnlyDictionary<ConceptRef, ConceptVersionView>> ResolveManyAsync(TenantId tenant, IReadOnlyCollection<ConceptRef> concepts, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Concepts should not be queried when blinding sets are precomputed.");

        public Task<ConceptVersionView?> GetCurrentAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Concepts should not be queried when blinding sets are precomputed.");

        public Task<IReadOnlyDictionary<ConceptId, ConceptVersionView>> GetCurrentManyAsync(TenantId tenant, IReadOnlyCollection<ConceptId> concepts, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Concepts should not be queried when blinding sets are precomputed.");

        public Task<ConceptVersionView?> FindBiomedicalConceptAsync(TenantId tenant, string cdiscConceptCode, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CodeSystemVersionView?> FindCodeSystemVersionAsync(TenantId tenant, string codeSystemUri, string version, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CodeSystemEntryView>> LookupAsync(TenantId tenant, Cadence.Kernel.Knowledge.Coding coding, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CodeSystemEntryView>> GetGroupAsync(TenantId tenant, CodeSystemVersionId version, string groupCode, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ConceptMappingView>> ResolveCodingAsync(TenantId tenant, Cadence.Kernel.Knowledge.Coding coding, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ConceptMappingView>> GetMappingsAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class CountingProtocolVersionReader(
        StudyId studyId,
        ProtocolVersionId versionId,
        ProtocolDesign design) : IProtocolVersionReader
    {
        public int GetDesignsForStudyCalls { get; private set; }
        public int SingleGetDesignCalls { get; private set; }

        public Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProtocolVersionSummary>>([]);

        public Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<ProtocolVersionSummary?>(null);

        public Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<SoaMatrix?>(null);

        public Task<ProtocolDesign?> GetDesignAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken)
        {
            SingleGetDesignCalls++;
            return Task.FromResult(version == versionId ? design : null);
        }

        public Task<IReadOnlyDictionary<ProtocolVersionId, ProtocolDesign>> GetDesignsForStudyAsync(
            TenantId tenant,
            StudyId study,
            CancellationToken cancellationToken)
        {
            GetDesignsForStudyCalls++;
            IReadOnlyDictionary<ProtocolVersionId, ProtocolDesign> result = study == studyId
                ? new Dictionary<ProtocolVersionId, ProtocolDesign> { [versionId] = design }
                : new Dictionary<ProtocolVersionId, ProtocolDesign>();
            return Task.FromResult(result);
        }
    }

    private sealed class CountingConceptRegistry(
        IReadOnlyDictionary<ConceptRef, ConceptVersionView> pinned,
        IReadOnlyDictionary<ConceptId, ConceptVersionView> current) : IConceptRegistry
    {
        public int SingleResolveCalls { get; private set; }
        public int SingleGetCurrentCalls { get; private set; }
        public int ResolveManyCalls { get; private set; }
        public int GetCurrentManyCalls { get; private set; }

        public Task<ConceptVersionView?> ResolveAsync(TenantId tenant, ConceptRef concept, CancellationToken cancellationToken = default)
        {
            SingleResolveCalls++;
            return Task.FromResult(pinned.GetValueOrDefault(concept));
        }

        public Task<IReadOnlyDictionary<ConceptRef, ConceptVersionView>> ResolveManyAsync(
            TenantId tenant,
            IReadOnlyCollection<ConceptRef> concepts,
            CancellationToken cancellationToken = default)
        {
            ResolveManyCalls++;
            IReadOnlyDictionary<ConceptRef, ConceptVersionView> found = concepts
                .Where(pinned.ContainsKey)
                .Distinct()
                .ToDictionary(c => c, c => pinned[c]);
            return Task.FromResult(found);
        }

        public Task<ConceptVersionView?> GetCurrentAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default)
        {
            SingleGetCurrentCalls++;
            return Task.FromResult(current.GetValueOrDefault(concept));
        }

        public Task<IReadOnlyDictionary<ConceptId, ConceptVersionView>> GetCurrentManyAsync(
            TenantId tenant,
            IReadOnlyCollection<ConceptId> concepts,
            CancellationToken cancellationToken = default)
        {
            GetCurrentManyCalls++;
            IReadOnlyDictionary<ConceptId, ConceptVersionView> found = concepts
                .Where(current.ContainsKey)
                .Distinct()
                .ToDictionary(c => c, c => current[c]);
            return Task.FromResult(found);
        }

        public Task<ConceptVersionView?> FindBiomedicalConceptAsync(TenantId tenant, string cdiscConceptCode, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CodeSystemVersionView?> FindCodeSystemVersionAsync(TenantId tenant, string codeSystemUri, string version, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CodeSystemEntryView>> LookupAsync(TenantId tenant, Cadence.Kernel.Knowledge.Coding coding, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CodeSystemEntryView>> GetGroupAsync(TenantId tenant, CodeSystemVersionId version, string groupCode, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ConceptMappingView>> ResolveCodingAsync(TenantId tenant, Cadence.Kernel.Knowledge.Coding coding, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ConceptMappingView>> GetMappingsAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubCollectionInstanceRecords(
        IReadOnlyList<CollectionInstanceSummary> summaries,
        IReadOnlyList<CollectionInstanceRecord>? findQueue = null,
        IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>? headers = null) : ICollectionInstanceRecords
    {
        private readonly Queue<CollectionInstanceRecord> _records = new(findQueue ?? []);
        public int FindCalls { get; private set; }
        public int FindHeaderCalls { get; private set; }
        public int ListCalls { get; private set; }
        public ProtocolDesign? LastGoverningDesign { get; private set; }

        public Task<CollectionInstanceRecord?> FindAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken) =>
            FindAsync(tenant, instance, governingDesign: null, cancellationToken);

        public Task<CollectionInstanceRecord?> FindAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            ProtocolDesign? governingDesign,
            CancellationToken cancellationToken = default)
        {
            FindCalls++;
            LastGoverningDesign = governingDesign;
            return Task.FromResult(_records.Count > 0 ? _records.Dequeue() : null);
        }

        public Task<CollectionInstanceHeader?> FindHeaderAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            CancellationToken cancellationToken = default)
        {
            FindHeaderCalls++;
            if (headers is not null && headers.TryGetValue(instance, out var header))
            {
                return Task.FromResult<CollectionInstanceHeader?>(header);
            }

            return Task.FromResult(_records.Count > 0 ? CollectionInstanceHeader.From(_records.Peek()) : null);
        }

        public Task<IReadOnlyList<CollectionInstanceSummary>> ListForEnrollmentAsync(
            TenantId tenant,
            EnrollmentId enrollment,
            CancellationToken cancellationToken)
        {
            ListCalls++;
            return Task.FromResult(summaries);
        }
    }

    private sealed class RecordingValidationService(IReadOnlyList<CollectionPreviewWarning> warnings) : ICollectionValidationService
    {
        public int PreviewByIdCalls { get; private set; }
        public int PreviewHeaderCalls { get; private set; }
        public int PreviewRecordCalls { get; private set; }
        public bool? LastUnblinded { get; private set; }

        public Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
            TenantId tenant,
            CollectionInstanceId formId,
            IReadOnlyDictionary<string, ObservationValue?> draftValues,
            DateOnly asOf,
            CancellationToken cancellationToken = default)
        {
            PreviewByIdCalls++;
            return Task.FromResult(warnings);
        }

        public Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
            TenantId tenant,
            CollectionInstanceHeader target,
            IReadOnlyDictionary<string, ObservationValue?> draftValues,
            DateOnly asOf,
            bool unblinded,
            CancellationToken cancellationToken = default)
        {
            PreviewHeaderCalls++;
            LastUnblinded = unblinded;
            return Task.FromResult(warnings);
        }

        public Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
            TenantId tenant,
            CollectionInstanceRecord target,
            IReadOnlyDictionary<string, ObservationValue?> draftValues,
            DateOnly asOf,
            CancellationToken cancellationToken = default)
        {
            PreviewRecordCalls++;
            return Task.FromResult(warnings);
        }

        public Task<CollectionRulePackPreviewResult> PreviewRulePackAsync(
            TenantId tenant, StudyId studyId, LibraryItemId rulePackId, DateOnly asOf, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CommandResult<CollectionValidationResult>> ValidateStudyCollectionsAsync(
            TenantId tenant, StudyId studyId, DateOnly asOf, DateTimeOffset evaluatedAt, string idempotencyKey, string reasonForChange,
            CommandMetadata? metadata = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubCommandSender(CollectedValuesState saved, string? protocolContentToRead = null) : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            if (command is RecordCollectedValues)
            {
                if (protocolContentToRead is not null)
                {
                    _ = ProtocolDesignDocument.Read(protocolContentToRead);
                }

                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)saved));
            }

            throw new NotSupportedException();
        }
    }

    private sealed class StubOpenCommandSender(CollectionInstanceState state) : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default) =>
            command is OpenCollectionInstance
                ? Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state))
                : throw new NotSupportedException();
    }

    private sealed class StubProtocolVersionReader(ProtocolVersionId versionId, ProtocolDesign design) : IProtocolVersionReader
    {
        public Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProtocolVersionSummary>>([]);

        public Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<ProtocolVersionSummary?>(null);

        public Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<SoaMatrix?>(version == versionId ? ScheduleOfActivities.Compile(design) : null);

        public Task<ProtocolDesign?> GetDesignAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult(version == versionId ? design : null);
    }

    private sealed class RecordingDeviationSink : IVisitWindowDeviationSink
    {
        public List<VisitWindowDeviationDetected> Events { get; } = [];

        public ValueTask NotifyAsync(VisitWindowDeviationDetected deviation, CancellationToken cancellationToken = default)
        {
            Events.Add(deviation);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubCommandContext(TenantId tenantId, IKernelUnitOfWork work) : ICommandContext
    {
        public TenantId TenantId => tenantId;
        public Actor Actor => Actor.Person("crc.user");
        public DateTimeOffset RecordedAt => At;
        public IKernelUnitOfWork Work => work;
    }

    private sealed class RecordingModuleUnitOfWork : IKernelUnitOfWork
    {
        public List<AggregateRootBase> Added { get; } = [];
        public List<object> RaisedEvents { get; } = [];

        public Task<TAggregate?> FindAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult<TAggregate?>(null);

        public Task<bool> ExistsAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult(false);

        public Task<TAggregate?> ReadAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult<TAggregate?>(null);

        public Task<IReadOnlyList<TAggregate>> ReadAllAsync<TAggregate>(
            Expression<Func<TAggregate, bool>> filter,
            CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult<IReadOnlyList<TAggregate>>([]);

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

        public void Raise(object domainEvent, DateTimeOffset? occurredValid = null) => RaisedEvents.Add(domainEvent);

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
