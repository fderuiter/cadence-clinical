using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Persistence.Tenancy;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>Points in <see cref="KernelCommandTransaction.CommitAsync"/> where tests can inject a failure.</summary>
internal enum CommitStage
{
    StateStamped,
    ProvenanceStaged,
    LineageStaged,
    EventsStaged,
    AuditAppended,
    IdempotencyStaged,
    ModuleWritten,
    Saved,
    VaultWritten,
}

/// <summary>
/// Creates a <see cref="KernelCommandTransaction"/> with its own <see cref="KernelDbContext"/> per command, able to open
/// the registered module stores on the same connection (ADR-2600) and composing DI-registered transaction participants,
/// K-TX-1 multi-aggregate rules, and SQL error classifiers. The <see cref="KernelTransactionBuiltIns"/> are always
/// included, so a factory composed without <c>AddKernelPersistence</c> still runs every required commit step.
/// </summary>
internal sealed class KernelUnitOfWorkFactory(
    KernelTenantDbContextFactory contextFactory,
    IEnumerable<IModuleCommandStore> moduleStores,
    IEnumerable<IKernelTransactionCommitParticipant>? commitParticipants = null,
    IEnumerable<IKernelMultiAggregateRule>? multiAggregateRules = null,
    IEnumerable<IKernelSqlErrorClassifier>? sqlErrorClassifiers = null,
    KernelWriteAuthorityGuard? writeAuthorityGuard = null) : IKernelUnitOfWorkFactory
{
    private readonly IModuleCommandStore[] _moduleStores = [.. moduleStores];
    private readonly IKernelTransactionCommitParticipant[] _commitParticipants =
        [.. KernelTransactionBuiltIns.WithBuiltIns(commitParticipants, KernelTransactionBuiltIns.CommitParticipants).OrderBy(p => p.Order)];
    private readonly IKernelMultiAggregateRule[] _multiAggregateRules =
        [.. KernelTransactionBuiltIns.WithBuiltIns(multiAggregateRules, KernelTransactionBuiltIns.MultiAggregateRules).OrderBy(r => r.Order)];
    private readonly IKernelSqlErrorClassifier[] _sqlErrorClassifiers =
        [.. KernelTransactionBuiltIns.WithBuiltIns(sqlErrorClassifiers, KernelTransactionBuiltIns.SqlErrorClassifiers)];

    /// <summary>The commit participants every transaction from this factory runs, in execution order.</summary>
    internal IReadOnlyList<IKernelTransactionCommitParticipant> CommitParticipants => _commitParticipants;

    /// <summary>The K-TX-1 multi-aggregate rules every transaction from this factory applies, in evaluation order.</summary>
    internal IReadOnlyList<IKernelMultiAggregateRule> MultiAggregateRules => _multiAggregateRules;

    /// <summary>The SQL error classifiers every transaction from this factory consults.</summary>
    internal IReadOnlyList<IKernelSqlErrorClassifier> SqlErrorClassifiers => _sqlErrorClassifiers;

    /// <summary>Test hook: invoked at each <see cref="CommitStage"/>; throwing aborts the commit.</summary>
    internal Action<CommitStage>? FaultInjector { get; set; }

    public IKernelCommandTransaction Begin(CommandExecution execution) =>
        new KernelCommandTransaction(
            contextFactory.Create(execution.Command.TenantId),
            execution,
            FaultInjector,
            _moduleStores,
            _commitParticipants,
            _multiAggregateRules,
            _sqlErrorClassifiers,
            writeAuthorityGuard);
}

/// <summary>JSON options shared by kernel persistence for event payloads, envelopes and audit change sets.</summary>
internal static class KernelCommandPipelineJson
{
    // jsonb reorders object members, so a polymorphic value's "type" member may come back after its other members.
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { AllowOutOfOrderMetadataProperties = true };
}
