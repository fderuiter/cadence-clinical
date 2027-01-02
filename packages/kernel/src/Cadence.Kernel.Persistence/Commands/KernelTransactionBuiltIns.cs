using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel.Persistence.Evidence;
using Cadence.Kernel.Persistence.Execution;
using Cadence.Kernel.Persistence.Governance;
using Cadence.Kernel.Persistence.IdentityVault;
using Cadence.Kernel.Persistence.Knowledge;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Persistence.Trust;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>
/// The transaction participants, K-TX-1 multi-aggregate rules and SQL error classifiers that every
/// <see cref="KernelCommandTransaction"/> must run. Before the participant refactor these steps were inline in
/// <see cref="KernelCommandTransaction.CommitAsync"/>; <see cref="KernelUnitOfWorkFactory"/> now always composes them, so a
/// factory built outside <c>AddKernelPersistence</c> cannot report a command as committed while silently skipping its
/// IdentityVault writes, legal holds, single-use signature token, lock certificate, export audit or protocol reopen.
/// </summary>
internal static class KernelTransactionBuiltIns
{
    /// <summary>Required commit participants, in the order <c>AddKernelPersistence</c> registers them.</summary>
    public static IReadOnlyList<IKernelTransactionCommitParticipant> CommitParticipants { get; } =
    [
        new SigTokenCommitParticipant(),
        new BiostatExportAuditParticipant(),
        new LockCertificateParticipant(),
        new ProtocolReopenCommitParticipant(),
        new IdentityVaultCommitParticipant(),
        new LegalHoldCommitParticipant(),
    ];

    /// <summary>Required K-TX-1 multi-aggregate rules.</summary>
    public static IReadOnlyList<IKernelMultiAggregateRule> MultiAggregateRules { get; } =
    [
        new SignedLockAssertionMultiAggregateRule(),
        new FormSaveMultiAggregateRule(),
        new ObservationGroupMultiAggregateRule(),
        new ModuleQueryAssertionMultiAggregateRule(),
        new AtomicStudyRegistrationMultiAggregateRule(),
        new CodeSystemVersionImportMultiAggregateRule(),
        new StudyLockedProtocolImportMultiAggregateRule(),
        new ProtocolApprovalSnapshotsMultiAggregateRule(),
    ];

    /// <summary>Required SQL error classifiers.</summary>
    public static IReadOnlyList<IKernelSqlErrorClassifier> SqlErrorClassifiers { get; } =
    [
        new IdentityVaultSqlErrorClassifier(),
    ];

    /// <summary>
    /// Returns <paramref name="supplied"/> followed by each built-in whose concrete type it does not already contain, so
    /// DI-registered instances keep precedence and extra registrations are kept, while no built-in step can go missing.
    /// </summary>
    public static IEnumerable<T> WithBuiltIns<T>(IEnumerable<T>? supplied, IReadOnlyList<T> builtIns)
        where T : class
    {
        var composed = (supplied ?? []).ToList();
        var present = composed.Select(static item => item.GetType()).ToHashSet();
        foreach (var builtIn in builtIns)
        {
            if (present.Add(builtIn.GetType()))
            {
                composed.Add(builtIn);
            }
        }

        return composed;
    }
}
