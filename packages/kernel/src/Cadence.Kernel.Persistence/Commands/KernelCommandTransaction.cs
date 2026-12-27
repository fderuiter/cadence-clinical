using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Governance;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>
/// One command's persistence (spec §5.1): tracks its single aggregate (K-TX-1) or DI-registered multi-aggregate
/// exceptions, its declared lineage inputs and its events, then writes state, provenance, lineage, events, the audit
/// link, outbox rows, the idempotency record and any participant sidecars in one PostgreSQL transaction (K-TX-2,
/// K-LIN-2, ADR-2458). The aggregate may be the kernel's or a module's: a module's context is opened on this command's
/// connection and enlisted in the same transaction, so its rows commit or roll back with the kernel's (ADR-2600).
/// </summary>
internal sealed partial class KernelCommandTransaction(
    KernelDbContext db,
    CommandExecution execution,
    Action<CommitStage>? faultInjector,
    IReadOnlyList<IModuleCommandStore>? moduleStores = null,
    IReadOnlyList<IKernelTransactionCommitParticipant>? commitParticipants = null,
    IReadOnlyList<IKernelMultiAggregateRule>? multiAggregateRules = null,
    IReadOnlyList<IKernelSqlErrorClassifier>? sqlErrorClassifiers = null,
    KernelWriteAuthorityGuard? writeAuthorityGuard = null) : IKernelCommandTransaction, IKernelUnitOfWork, IIdentityVaultStaging, ILegalHoldStaging
{
    private readonly IReadOnlyList<IKernelTransactionCommitParticipant> _commitParticipants = commitParticipants ?? [];
    private readonly IReadOnlyList<IKernelMultiAggregateRule> _multiAggregateRules = multiAggregateRules ?? [];
    private readonly IReadOnlyList<IKernelSqlErrorClassifier> _sqlErrorClassifiers = sqlErrorClassifiers ?? [];

    private readonly List<(object Event, DateTimeOffset? OccurredValid)> _events = [];
    private readonly List<(NodeRef Input, LineageEdgeKind Kind, DateTimeOffset? ValidFrom, NodeRef? Target)> _inputs = [];
    private readonly Dictionary<NodeRef, bool> _parts = [];
    private readonly List<(NodeRef From, NodeRef To, LineageEdgeKind Kind)> _partEdges = [];
    private readonly List<IIdentityVaultWrite> _vaultWrites = [];
    private readonly List<ILegalHoldWrite> _legalHoldWrites = [];
    private readonly List<(IModuleCommandStore Store, ModuleDbContext Context)> _modules = [];
    private readonly HashSet<(Type Type, string Key)> _claimed = [];
    private CollectionInstanceId? _collection;
    private long? _lockKey;
    private bool _scopeLocked;
    private NodeRef? _lockedScope;
    private readonly List<long> _sharedKeys = [];
    private bool _connectionHeld;
    private AuthorizationDecision? _permit;
    private NodeRef? _proposal;
    private IKernelMultiAggregateRule? _appliedRule;

    public IKernelUnitOfWork Work => this;

    private ICommand Command => execution.Command;

    public void Add(AggregateRootBase aggregate)
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        var entry = StoreFor(aggregate.GetType()).Add(aggregate);
        Claim(aggregate.GetType(), KernelAuditAndEventStager.KeyText(entry));
    }

    public void Raise(object domainEvent, DateTimeOffset? occurredValid = null)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        _ = EventAttribute(domainEvent.GetType());
        _events.Add((domainEvent, occurredValid));
    }

    public void LinkInput(NodeRef input, LineageEdgeKind kind, DateTimeOffset? validFrom = null, NodeRef? target = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Version is null)
        {
            throw new ArgumentException($"K-LIN: lineage inputs name a version; '{input}' does not.", nameof(input));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown lineage edge kind.");
        }

        if (!_inputs.Contains((input, kind, validFrom, target)))
        {
            _inputs.Add((input, kind, validFrom, target));
        }
    }

    public void IncludePart(NodeRef part, bool newVersion)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (part.Version is null)
        {
            throw new ArgumentException($"K-LIN: parts name a version; '{part}' does not.", nameof(part));
        }

        if (_parts.TryGetValue(part, out var declared) && declared != newVersion)
        {
            throw new InvalidOperationException($"K-LIN: {part} is declared both as a new version and as an existing one.");
        }

        _parts[part] = newVersion;
    }

    public void LinkPart(NodeRef from, NodeRef to, LineageEdgeKind kind)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (from.Version is null || to.Version is null)
        {
            throw new ArgumentException($"K-LIN: lineage edges join versions; '{from}' → '{to}' does not.", nameof(from));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown lineage edge kind.");
        }

        if (from == to)
        {
            throw new ArgumentException($"K-LIN: {from} cannot depend on itself.", nameof(to));
        }

        if (!_partEdges.Contains((from, to, kind)))
        {
            _partEdges.Add((from, to, kind));
        }
    }

    public void StageVaultWrite(IIdentityVaultWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);
        _vaultWrites.Add(write);
    }

    public void StageLegalHoldWrite(ILegalHoldWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);
        _legalHoldWrites.Add(write);
    }

    public void RecordPermit(AuthorizationDecision permit)
    {
        ArgumentNullException.ThrowIfNull(permit);
        _permit = permit;
    }

    public void RecordProposalExecution(NodeRef proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        if (proposal.Kind != NodeKinds.Proposal || proposal.Version is null)
        {
            throw new ArgumentException($"K-AI-2: '{proposal}' is not a proposal version.", nameof(proposal));
        }

        _proposal = proposal;
    }

    public async Task<IdempotentOutcome?> FindPriorOutcomeAsync(CancellationToken cancellationToken)
    {
        var scope = IdempotencyScopeResolver.Resolve(execution);
        var hasScopedKey = scope.SponsorId != Guid.Empty || scope.StudyId != Guid.Empty || scope.DelegatedClientId.Length > 0;
        if (!hasScopedKey)
        {
            return await db.IdempotencyRecords.AsNoTracking()
                .Where(r => r.TenantId == Command.TenantId
                    && r.SponsorId == scope.SponsorId
                    && r.StudyId == scope.StudyId
                    && r.DelegatedClientId == scope.DelegatedClientId
                    && r.CommandType == scope.CommandType
                    && r.IdempotencyKey == Command.IdempotencyKey)
                .Select(r => new IdempotentOutcome(r.RequestHash, r.ResultJson, r.RecordedAt, r.ActivityId, r.DigestVersion))
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return await db.IdempotencyRecords.AsNoTracking()
            .Where(r => r.TenantId == Command.TenantId
                && r.CommandType == scope.CommandType
                && r.IdempotencyKey == Command.IdempotencyKey
                && ((r.SponsorId == scope.SponsorId && r.StudyId == scope.StudyId && r.DelegatedClientId == scope.DelegatedClientId)
                    || (r.SponsorId == Guid.Empty && r.StudyId == Guid.Empty && r.DelegatedClientId == string.Empty && r.DigestVersion == IdempotencyDigestVersions.LegacyV0)))
            .OrderByDescending(r => r.DigestVersion)
            .Select(r => new IdempotentOutcome(r.RequestHash, r.ResultJson, r.RecordedAt, r.ActivityId, r.DigestVersion))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<CommitOutcome> CommitAsync(string resultJson, CancellationToken cancellationToken)
    {
        using var writes = db.PermitPipelineWrites();
#pragma warning disable RS0030 // Kernel contexts register no retrying execution strategy (KernelDatabase.UseKernelNpgsql; KernelExecutionStrategyTests), so EF permits this transaction and the commit pipeline keeps its own conflict handling.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning restore RS0030
        foreach (var (_, context) in _modules)
        {
            await context.Database.UseTransactionAsync(transaction.GetDbTransaction(), cancellationToken).ConfigureAwait(false);
        }

        var commitContext = new KernelTransactionCommitContext(
            db, transaction.GetDbTransaction(), execution, _events, _vaultWrites, _legalHoldWrites, _scopeLocked, _lockedScope);
        ChangedAggregate? aggregate = null;
        try
        {
            await EnforceWriteAuthorityAsync(cancellationToken).ConfigureAwait(false);

            var changed = StampAggregates();
            aggregate = changed.FirstOrDefault();
            Fault(CommitStage.StateStamped);

            KernelAuditAndEventStager.AddProvenance(db, execution, _events, "Committed", aggregate, _permit, _proposal);
            Fault(CommitStage.ProvenanceStaged);

            KernelLineageStager.StageAll(db, execution, changed, aggregate, _inputs, _parts, _partEdges, _proposal);
            Fault(CommitStage.LineageStaged);

            foreach (var (domainEvent, occurredValid) in _events)
            {
                var attribute = EventAttribute(domainEvent.GetType());
                KernelAuditAndEventStager.AddEvent(
                    db, execution, attribute.Type, attribute.SchemaVersion,
                    JsonSerializer.SerializeToElement(domainEvent, domainEvent.GetType(), KernelCommandPipelineJson.Options),
                    occurredValid, (_appliedRule?.SubjectOf(domainEvent, changed) ?? aggregate)?.Subject);
            }

            Fault(CommitStage.EventsStaged);

            AuditEntryRecord? primaryAudit = null;
            if (changed.Count == 0)
            {
                primaryAudit = await KernelAuditAndEventStager.AppendAuditAsync(db, execution, _events, "NoChange", null, cancellationToken).ConfigureAwait(false);
            }

            foreach (var written in changed)
            {
                var appended = await KernelAuditAndEventStager.AppendAuditAsync(db, execution, _events, written.Action, written, cancellationToken).ConfigureAwait(false);
                primaryAudit ??= appended;
            }

            await NotifyAuditAppendedAsync("Committed", primaryAudit?.Hash ?? string.Empty, failureReason: null, cancellationToken).ConfigureAwait(false);
            Fault(CommitStage.AuditAppended);

            var scope = IdempotencyScopeResolver.Resolve(execution);
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                TenantId = Command.TenantId,
                SponsorId = scope.SponsorId,
                StudyId = scope.StudyId,
                DelegatedClientId = scope.DelegatedClientId,
                IdempotencyKey = Command.IdempotencyKey,
                CommandType = scope.CommandType,
                RequestHash = execution.RequestHash,
                DigestVersion = IdempotencyDigestVersions.CanonicalV1,
                ResultJson = resultJson,
                ActivityId = execution.ActivityId,
                RecordedAt = execution.RecordedAt,
            });
            Fault(CommitStage.IdempotencyStaged);

            foreach (var (_, context) in _modules)
            {
                using var moduleWrites = context.PermitCommandWrites();
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            Fault(CommitStage.ModuleWritten);

            foreach (var participant in _commitParticipants)
            {
                var earlyOutcome = await participant.BeforeSaveAsync(commitContext, cancellationToken).ConfigureAwait(false);
                if (earlyOutcome is { } outcome)
                {
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    return outcome;
                }
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            Fault(CommitStage.Saved);

            foreach (var participant in _commitParticipants)
            {
                await participant.AfterSaveBeforeVaultFenceAsync(commitContext, cancellationToken).ConfigureAwait(false);
            }

            Fault(CommitStage.VaultWritten);

            foreach (var participant in _commitParticipants)
            {
                await participant.BeforeTransactionCommitAsync(commitContext, cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            foreach (var participant in _commitParticipants)
            {
                participant.AfterCommit(commitContext);
            }

            return CommitOutcome.Committed;
        }
        catch (UnauthorizedAccessException)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (WriteAuthorityFencedException)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return CommitOutcome.WriteAuthorityFenced;
        }
        catch (PostgresException ex) when (ex.SqlState == RecoveryEpochSql.FencedSqlState)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return CommitOutcome.WriteAuthorityFenced;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: RecoveryEpochSql.FencedSqlState })
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return CommitOutcome.WriteAuthorityFenced;
        }
        catch (PostgresException ex) when (TryClassifySqlError(ex, out var classified))
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return classified;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return CommitOutcome.UniqueConflict;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return CommitOutcome.ConcurrencyConflict;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return UniqueViolationOutcome(unique.TableName, aggregate);
        }
    }

    public async Task RecordDenialAsync(AuthorizationDecision denial, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(denial);
        using var writes = db.PermitPipelineWrites();
#pragma warning disable RS0030 // Kernel contexts register no retrying execution strategy (KernelDatabase.UseKernelNpgsql; KernelExecutionStrategyTests), so EF permits this transaction and the commit pipeline keeps its own conflict handling.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning restore RS0030
        try
        {
            await EnforceWriteAuthorityAsync(cancellationToken).ConfigureAwait(false);
            KernelAuditAndEventStager.AddProvenance(db, execution, _events, "Denied", aggregate: null, denial, proposal: null);
            var payload = JsonSerializer.SerializeToElement(
                new { command = execution.CommandType, idempotencyKey = Command.IdempotencyKey, reason = denial.Reason, conditions = KernelAuditAndEventStager.Conditions(denial) },
                KernelCommandPipelineJson.Options);
            KernelAuditAndEventStager.AddEvent(db, execution, KernelAuditAndEventStager.DecisionDeniedEvent, 1, payload, occurredValid: null);
            var deniedAudit = await KernelAuditAndEventStager.AppendAuditAsync(db, execution, _events, "Denied", aggregate: null, cancellationToken, changes: payload.GetRawText(), outcome: "Denied").ConfigureAwait(false);
            await NotifyAuditAppendedAsync("Denied", deniedAudit.Hash, denial.Reason, cancellationToken).ConfigureAwait(false);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (WriteAuthorityFencedException)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (PostgresException ex) when (ex.SqlState == RecoveryEpochSql.FencedSqlState)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw new WriteAuthorityFencedException(writeAuthorityGuard?.HostEpoch ?? 0, -1);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: RecoveryEpochSql.FencedSqlState })
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw new WriteAuthorityFencedException(writeAuthorityGuard?.HostEpoch ?? 0, -1);
        }
    }

    public async Task RecordRefusalAsync(KernelError refusal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        db.ChangeTracker.Clear();
        _events.Clear();
        _inputs.Clear();
        _parts.Clear();
        _partEdges.Clear();
        _vaultWrites.Clear();
        _legalHoldWrites.Clear();

        using var writes = db.PermitPipelineWrites();
#pragma warning disable RS0030 // Kernel contexts register no retrying execution strategy (KernelDatabase.UseKernelNpgsql; KernelExecutionStrategyTests), so EF permits this transaction and the commit pipeline keeps its own conflict handling.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning restore RS0030
        try
        {
            await EnforceWriteAuthorityAsync(cancellationToken).ConfigureAwait(false);
            KernelAuditAndEventStager.AddProvenance(db, execution, _events, "Refused", aggregate: null, _permit, proposal: null);
            var payload = JsonSerializer.SerializeToElement(
                new
                {
                    command = execution.CommandType,
                    idempotencyKey = Command.IdempotencyKey,
                    code = refusal.Code,
                    reason = refusal.Message,
                    producer = refusal.Explanation?.Producer,
                    conditions = refusal.Explanation?.Conditions.Select(c => new { c.Code, c.Description, c.Met, evidence = c.Evidence.Select(e => e.ToString()) }),
                },
                KernelCommandPipelineJson.Options);
            var refusedAudit = await KernelAuditAndEventStager.AppendAuditAsync(db, execution, _events, "Refused", aggregate: null, cancellationToken, changes: payload.GetRawText(), outcome: "Refused").ConfigureAwait(false);
            await NotifyAuditAppendedAsync("Refused", refusedAudit.Hash, refusal.Message, cancellationToken).ConfigureAwait(false);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (WriteAuthorityFencedException)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (PostgresException ex) when (ex.SqlState == RecoveryEpochSql.FencedSqlState)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw new WriteAuthorityFencedException(writeAuthorityGuard?.HostEpoch ?? 0, -1);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: RecoveryEpochSql.FencedSqlState })
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw new WriteAuthorityFencedException(writeAuthorityGuard?.HostEpoch ?? 0, -1);
        }
    }

    private async Task NotifyAuditAppendedAsync(string outcome, string auditEntryHash, string? failureReason, CancellationToken cancellationToken)
    {
        var auditContext = new KernelTransactionAuditContext(db, execution, _events, outcome, auditEntryHash, failureReason);
        foreach (var participant in _commitParticipants)
        {
            await participant.OnAuditAppendedAsync(auditContext, cancellationToken).ConfigureAwait(false);
        }
    }

    private bool TryClassifySqlError(PostgresException exception, out CommitOutcome outcome)
    {
        foreach (var classifier in _sqlErrorClassifiers)
        {
            if (classifier.TryClassify(exception, out outcome))
            {
                return true;
            }
        }

        outcome = default;
        return false;
    }

    private static CommitOutcome UniqueViolationOutcome(string? table, ChangedAggregate? aggregate)
    {
        if (string.Equals(table, "idempotency_records", StringComparison.Ordinal))
        {
            return CommitOutcome.IdempotencyRace;
        }

        return aggregate?.Action == "Updated" && table is "lineage_nodes" or "lineage_edges"
            ? CommitOutcome.ConcurrencyConflict
            : CommitOutcome.UniqueConflict;
    }

    private Task EnforceWriteAuthorityAsync(CancellationToken cancellationToken) =>
        writeAuthorityGuard is null ? Task.CompletedTask : writeAuthorityGuard.EnforceInTransactionAsync(db, cancellationToken);

    private List<ChangedAggregate> StampAggregates()
    {
        var changed = db.ChangeTracker.Entries<AggregateRootBase>()
            .Select(e => (Entry: e, Module: (string?)null))
            .Concat(_modules.SelectMany(m => m.Context.ChangeTracker.Entries<AggregateRootBase>().Select(e => (Entry: e, Module: (string?)m.Store.Module))))
            .Where(e => e.Entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        var multiContext = new KernelMultiAggregateContext(execution, _claimed, _collection, _scopeLocked, _lockedScope);
        foreach (var rule in _multiAggregateRules)
        {
            if (rule.TryOrder(multiContext, changed, out var ordered))
            {
                changed = ordered;
                _appliedRule = rule;
                break;
            }
        }

        if (_appliedRule is null && changed.Count > 1)
        {
            throw new InvalidOperationException($"K-TX-1: changed {changed.Count} aggregates.");
        }

        return [.. changed.Select(c => KernelAuditAndEventStager.Stamp(execution, c.Entry, c.Module))];
    }

    private void Fault(CommitStage stage) => faultInjector?.Invoke(stage);

    private static KernelEventAttribute EventAttribute(Type eventType) =>
        eventType.GetCustomAttribute<KernelEventAttribute>()
        ?? throw new InvalidOperationException($"{eventType.Name} must declare [KernelEvent(type, schemaVersion)].");
}
