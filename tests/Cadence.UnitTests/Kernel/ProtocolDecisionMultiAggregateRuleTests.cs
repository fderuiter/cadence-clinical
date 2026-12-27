using System;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// The K-TX-1 exception that lets an approval or withdrawal commit with its own signature and consequences
/// (ADR-KERNEL-20261227-protocol-decisions-commit-as-one), and everything it refuses.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ProtocolDecisionMultiAggregateRuleTests
{
    private const string Reason = "Reviewed by the sponsor";

    private static readonly DateTimeOffset At = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly StudyId Study = StudyId.New();
    private static readonly Actor Approver = Actor.Person("approver");
    private static readonly ProtocolApprovalSnapshotsMultiAggregateRule Rule = new();

    [Fact]
    [KernelRule("K-TX-1")]
    public void TryClaim_PermitsOnlyWhatEachDecisionProduces()
    {
        var version = (typeof(ProtocolVersion), "v");

        Claims<Attestation>(Approve(), version).Should().BeTrue();
        Claims<QualificationRequirement>(Approve(), version, (typeof(Attestation), "a")).Should().BeTrue();
        Claims<FormVersionSnapshot>(Approve(), version, (typeof(Attestation), "a")).Should().BeTrue();
        Claims<Effectivity>(Approve(), version).Should().BeFalse("an approval puts nothing in force");
        Claims<Attestation>(Withdraw(), version).Should().BeTrue();
        Claims<Effectivity>(Withdraw(), version, (typeof(Attestation), "a"), (typeof(Effectivity), "e")).Should().BeTrue();
        Claims<QualificationRequirement>(Withdraw(), version).Should().BeFalse();
        Claims<Attestation>(Withdraw()).Should().BeFalse("the version is the command's own aggregate and comes first");
        Claims<ProtocolVersion>(Withdraw(), version).Should().BeFalse("a decision is about one version");
        Claims<Attestation>(Submit(), version).Should().BeFalse("no other command signs along with a version");
        Claims<Observation>(Approve(), version).Should().BeFalse();

        static bool Claims<T>(ICommand command, params (Type Type, string Key)[] claimed) =>
            Rule.TryClaim(Context(command, claimed), typeof(T), "new");
    }

    [Fact]
    [KernelRule("K-TX-1")]
    public void TryOrder_PutsTheApprovedVersionFirst_AndRefusesWhatIsNotItsOwn()
    {
        using var db = TrackingContext();
        var signature = AttestationId.New();
        var version = InReview();
        var signed = Track(db, Signed(signature, version, AttestationMeaning.Approved));
        version.Approve(signature).Should().BeNull();
        var approved = Track(db, version, EntityState.Modified);
        var gate = Track(db, Requirement(version.Id));
        var otherSignature = Track(db, Signed(AttestationId.New(), version, AttestationMeaning.Approved));
        var otherGate = Track(db, Requirement(ProtocolVersionId.New()));
        var effectivity = Track(db, Declared(version.Id), EntityState.Modified);

        Order(gate, signed, approved).Should().Equal(approved, signed, gate);
        Order(approved).Should().BeNull("a decision over an earlier signature changes one aggregate and needs no exception");
        Order(signed, gate).Should().BeNull("nothing is signed without the decision");
        Order(approved, signed, otherSignature).Should().BeNull("a decision has one signature, the one it names");
        Order(approved, signed, otherGate).Should().BeNull("the requirement is for another version");
        Order(approved, signed, effectivity).Should().BeNull("an approval changes no effectivity");
    }

    [Fact]
    [KernelRule("K-TX-1")]
    public void TryOrder_LetsAWithdrawalEndItsOwnEffectivities_AndNoOther()
    {
        using var db = TrackingContext();
        var signature = AttestationId.New();
        var version = InReview();
        var signed = Track(db, Signed(signature, version, AttestationMeaning.Withdrawn));
        version.Withdraw(signature, Reason).Should().BeNull();
        var withdrawn = Track(db, version, EntityState.Modified);
        var ended = Track(db, Ended(version.Id), EntityState.Modified);
        var stillInForce = Track(db, Declared(version.Id), EntityState.Modified);
        var ofAnotherVersion = Track(db, Ended(ProtocolVersionId.New()), EntityState.Modified);

        Order(ended, signed, withdrawn).Should().Equal(withdrawn, signed, ended);
        Order(withdrawn, signed, stillInForce).Should().BeNull("a withdrawal only ends effectivities");
        Order(withdrawn, signed, ofAnotherVersion).Should().BeNull();
        Order(withdrawn, signed, Track(db, Requirement(version.Id))).Should().BeNull();
    }

    [Fact]
    public void SubjectOf_KeepsEachEventAboutItsOwnRecord()
    {
        var version = Changed(nameof(ProtocolVersion), NodeRef.For(ProtocolVersionId.New(), 4));
        var attestationId = AttestationId.New();
        var effectivityId = EffectivityId.New();
        var attestation = Changed(nameof(Attestation), NodeRef.For(attestationId, 1));
        var effectivity = Changed(nameof(Effectivity), NodeRef.For(effectivityId, 3));
        ChangedAggregate[] changed = [version, attestation, effectivity];
        var target = new AttestationTarget(AttestationTarget.ProtocolVersionKind, Guid.NewGuid(), ContentHash.Compute("{}"));

        Rule.SubjectOf(new AttestationRecorded(Tenant, attestationId, Approver.Id, AttestationMeaning.Withdrawn, target), changed).Should().BeSameAs(attestation);
        Rule.SubjectOf(
            new EffectivityStatusChanged(Tenant, effectivityId, ProtocolVersionId.New(), EffectivityStatus.Effective, EffectivityStatus.Withdrawn, At, []),
            changed).Should().BeSameAs(effectivity);
        Rule.SubjectOf(new object(), changed).Should().BeNull("every other event is about the version");

        static ChangedAggregate Changed(string type, NodeRef subject) => new(type, subject.Id.ToString(), subject.Version!.Value, "Updated", "{}", subject, Derived: false);
    }

    private static (EntityEntry<AggregateRootBase> Entry, string? Module)[]? Order(params (EntityEntry<AggregateRootBase> Entry, string? Module)[] changed) =>
        Rule.TryOrder(Context(Approve()), changed, out var ordered) ? [.. ordered] : null;

    private static ProtocolVersion InReview()
    {
        var version = ProtocolVersion.CreateFirst(ProtocolVersionId.New(), Tenant, Study, ProtocolDesignSamples.Minimal).Value!;
        version.SubmitForReview().Should().BeNull();
        return version;
    }

    private static Attestation Signed(AttestationId id, ProtocolVersion version, AttestationMeaning meaning) =>
        Attestation.Sign(id, Tenant, Approver, meaning, version.SignableTarget!, At.AddMinutes(-1), "pwd+otp", At, Reason).Value!;

    private static QualificationRequirement Requirement(ProtocolVersionId version) =>
        QualificationRequirement.Define(
            QualificationRequirementId.New(), Tenant, "collection.open", "protocol_training", version, AuthorityScope.Study(Study),
            DateTimeOffset.UnixEpoch, null, Approver, At).Value!;

    private static Effectivity Declared(ProtocolVersionId version) =>
        Effectivity.Declare(EffectivityId.New(), Tenant, Study, version, EffectivityScope.Study(), At.AddDays(-1), At.AddDays(-1)).Value!;

    private static Effectivity Ended(ProtocolVersionId version)
    {
        var effectivity = Declared(version);
        effectivity.ChangeStatus(EffectivityStatus.Withdrawn, [], At, At).Should().BeNull();
        return effectivity;
    }

    private static ApproveProtocolVersion Approve() => new(Tenant, ProtocolVersionId.New(), AttestationId.New(), "k", Reason);

    private static WithdrawProtocolVersion Withdraw() => new(Tenant, ProtocolVersionId.New(), AttestationId.New(), "k", Reason);

    private static SubmitProtocolVersionForReview Submit() => new(Tenant, ProtocolVersionId.New(), "k", Reason);

    private static KernelMultiAggregateContext Context(ICommand command, params (Type Type, string Key)[] claimed) =>
        new(
            new CommandExecution(command, "TestCommand", Approver, At, Guid.CreateVersion7(), new CommandMetadata(Guid.CreateVersion7()), "hash"),
            claimed.ToHashSet(),
            Collection: null,
            ScopeLocked: false,
            LockedScope: null);

    private static KernelDbContext TrackingContext()
    {
        var options = new DbContextOptionsBuilder<KernelDbContext>();
        KernelDatabase.UseKernelNpgsql(options, "Host=localhost;Database=never-opened");
        return new KernelDbContext(options.Options);
    }

    private static (EntityEntry<AggregateRootBase> Entry, string? Module) Track(
        KernelDbContext db, AggregateRootBase aggregate, EntityState state = EntityState.Added)
    {
        db.Entry(aggregate).State = state;
        return (db.ChangeTracker.Entries<AggregateRootBase>().Single(e => ReferenceEquals(e.Entity, aggregate)), null);
    }
}
