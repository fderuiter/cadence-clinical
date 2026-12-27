using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Evidence;
using Cadence.Kernel.Persistence.Execution;
using Cadence.Kernel.Persistence.Governance;
using Cadence.Kernel.Persistence.IdentityVault;
using Cadence.Kernel.Persistence.Knowledge;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Persistence.Trust;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// A <see cref="KernelUnitOfWorkFactory"/> composed without <c>AddKernelPersistence</c> (as a test harness or a future host
/// might) must still run every commit step that used to be inline in <c>KernelCommandTransaction.CommitAsync</c>, so a
/// command can never report Committed while its IdentityVault writes, legal holds, signature token, lock certificate,
/// export audit or protocol reopen were silently skipped.
/// </summary>
public sealed class KernelUnitOfWorkFactoryBuiltInsTests
{
    private static readonly Type[] RequiredParticipants =
    [
        typeof(SigTokenCommitParticipant),
        typeof(BiostatExportAuditParticipant),
        typeof(LockCertificateParticipant),
        typeof(ProtocolReopenCommitParticipant),
        typeof(IdentityVaultCommitParticipant),
        typeof(LegalHoldCommitParticipant),
    ];

    private static readonly Type[] RequiredRules =
    [
        typeof(AtomicStudyRegistrationMultiAggregateRule),
        typeof(CodeSystemVersionImportMultiAggregateRule),
        typeof(StudyLockedProtocolImportMultiAggregateRule),
        typeof(FormSaveMultiAggregateRule),
        typeof(SignedLockAssertionMultiAggregateRule),
        typeof(ModuleQueryAssertionMultiAggregateRule),
        typeof(ProtocolApprovalSnapshotsMultiAggregateRule),
    ];

    [Fact]
    [Trait("Category", "Unit")]
    public void FactoryWithoutRegisteredParticipants_StillRunsEveryRequiredCommitStep()
    {
        var factory = new KernelUnitOfWorkFactory(contextFactory: null!, moduleStores: Array.Empty<IModuleCommandStore>());

        Names(factory.CommitParticipants.Select(p => p.GetType())).Should().Equal(Names(RequiredParticipants));
        factory.CommitParticipants.Select(p => p.Order).Should().BeInAscendingOrder();
        factory.MultiAggregateRules.Select(r => r.GetType()).Should().Equal(RequiredRules);
        factory.SqlErrorClassifiers.Select(c => c.GetType()).Should().Equal(typeof(IdentityVaultSqlErrorClassifier));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FactoryWithEmptyRegistrations_StillRunsEveryRequiredCommitStep()
    {
        var factory = new KernelUnitOfWorkFactory(
            contextFactory: null!,
            moduleStores: Array.Empty<IModuleCommandStore>(),
            commitParticipants: Array.Empty<IKernelTransactionCommitParticipant>(),
            multiAggregateRules: Array.Empty<IKernelMultiAggregateRule>(),
            sqlErrorClassifiers: Array.Empty<IKernelSqlErrorClassifier>());

        Names(factory.CommitParticipants.Select(p => p.GetType())).Should().Equal(Names(RequiredParticipants));
        factory.MultiAggregateRules.Select(r => r.GetType()).Should().Equal(RequiredRules);
        factory.SqlErrorClassifiers.Select(c => c.GetType()).Should().Equal(typeof(IdentityVaultSqlErrorClassifier));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FactoryKeepsRegisteredInstancesAndExtras_WithoutDuplicatingBuiltIns()
    {
        var registeredSigToken = new SigTokenCommitParticipant();
        var extra = new ExtraParticipant();

        var factory = new KernelUnitOfWorkFactory(
            contextFactory: null!,
            moduleStores: Array.Empty<IModuleCommandStore>(),
            commitParticipants: [registeredSigToken, extra]);

        factory.CommitParticipants.Should().Contain(registeredSigToken);
        factory.CommitParticipants.Should().Contain(extra);
        factory.CommitParticipants.OfType<SigTokenCommitParticipant>().Should().ContainSingle();
        Names(factory.CommitParticipants.Select(p => p.GetType()))
            .Should().Equal(Names(RequiredParticipants.Append(typeof(ExtraParticipant))));
    }

    private static string[] Names(IEnumerable<Type> types) =>
        [.. types.Select(t => t.FullName!).Order(StringComparer.Ordinal)];

    private sealed class ExtraParticipant : IKernelTransactionCommitParticipant
    {
        public int Order => 99;

        public Task AfterSaveBeforeVaultFenceAsync(KernelTransactionCommitContext context, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
