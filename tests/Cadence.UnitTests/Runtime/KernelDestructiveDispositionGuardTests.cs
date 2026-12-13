using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.References;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Unit tests for <see cref="KernelDestructiveDispositionGuard"/> (<c>CORE-FEAT-752</c>) verifying Part 11 attestation
/// checks, required <c>disposition.approve</c> capability and scope enforcement, and caller-to-approver binding.
/// </summary>
public sealed class KernelDestructiveDispositionGuardTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private const string PrimaryApprover = "qa-director@cadence.test";
    private const string SecondaryApprover = "clinical-ops-vp@cadence.test";
    private const string ManifestHash = "sha256:9999999999999999999999999999999999999999999999999999999999999999";

    [Fact]
    public async Task EvaluateAsync_RefusesWellFormedUnsignedToken()
    {
        var ct = TestContext.Current.CancellationToken;
        TenantId tenantId = TenantId.New();
        StudyId studyId = StudyId.New();
        var attestations = new InMemoryAttestationVerifier();
        var authority = new InMemoryAuthorityStore();
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(PrimaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Tenant()));
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(SecondaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Tenant()));

        var guard = new KernelDestructiveDispositionGuard(new ClearLegalHoldGuard(), attestations, authority, new FixedClock(FixedNow));

        DestructiveDispositionDecision decision = await guard.EvaluateAsync(
            BuildRequest(tenantId, studyId, Guid.NewGuid(), Guid.NewGuid().ToString("D"), ManifestHash, PrimaryApprover),
            ct);

        decision.Permitted.Should().BeFalse();
        decision.Code.Should().Be("K.Disposition.SignatureUnverified");
    }

    [Fact]
    public async Task EvaluateAsync_RefusesTamperedManifestHash()
    {
        var ct = TestContext.Current.CancellationToken;
        TenantId tenantId = TenantId.New();
        StudyId studyId = StudyId.New();
        Guid authId = Guid.NewGuid();
        AttestationId attestationId = AttestationId.New();

        var attestations = new InMemoryAttestationVerifier();
        attestations.Add(SignAttestation(attestationId, tenantId, Actor.Person(PrimaryApprover), authId, ManifestHash));
        var authority = new InMemoryAuthorityStore();
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(PrimaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Tenant()));
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(SecondaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Tenant()));

        var guard = new KernelDestructiveDispositionGuard(new ClearLegalHoldGuard(), attestations, authority, new FixedClock(FixedNow));

        DestructiveDispositionDecision decision = await guard.EvaluateAsync(
            BuildRequest(
                tenantId,
                studyId,
                authId,
                attestationId.Value.ToString("D"),
                "sha256:0000000000000000000000000000000000000000000000000000000000000000",
                PrimaryApprover),
            ct);

        decision.Permitted.Should().BeFalse();
        decision.Code.Should().Be("K.Disposition.SignatureUnverified");
    }

    [Fact]
    public async Task EvaluateAsync_RefusesApproversHoldingUnrelatedCapabilityOrWrongScope()
    {
        var ct = TestContext.Current.CancellationToken;
        TenantId tenantId = TenantId.New();
        StudyId targetStudy = StudyId.New();
        StudyId otherStudy = StudyId.New();
        Guid authId = Guid.NewGuid();
        AttestationId attestationId = AttestationId.New();

        var attestations = new InMemoryAttestationVerifier();
        attestations.Add(SignAttestation(attestationId, tenantId, Actor.Person(PrimaryApprover), authId, ManifestHash));
        var authority = new InMemoryAuthorityStore();
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(PrimaryApprover), "core.operations.read", AuthorityScope.Tenant()));
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(SecondaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Study(otherStudy)));

        var guard = new KernelDestructiveDispositionGuard(new ClearLegalHoldGuard(), attestations, authority, new FixedClock(FixedNow));

        DestructiveDispositionDecision decision = await guard.EvaluateAsync(
            BuildRequest(tenantId, targetStudy, authId, attestationId.Value.ToString("D"), ManifestHash, PrimaryApprover),
            ct);

        decision.Permitted.Should().BeFalse();
        decision.Code.Should().Be("K.Disposition.ApproverUnauthorized");
    }

    [Fact]
    public async Task EvaluateAsync_RefusesCallerNotMatchingAuthenticatedApprovers()
    {
        var ct = TestContext.Current.CancellationToken;
        TenantId tenantId = TenantId.New();
        StudyId studyId = StudyId.New();
        Guid authId = Guid.NewGuid();
        AttestationId attestationId = AttestationId.New();

        var attestations = new InMemoryAttestationVerifier();
        attestations.Add(SignAttestation(attestationId, tenantId, Actor.Person(PrimaryApprover), authId, ManifestHash));
        var authority = new InMemoryAuthorityStore();
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(PrimaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Tenant()));
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(SecondaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Tenant()));

        var guard = new KernelDestructiveDispositionGuard(new ClearLegalHoldGuard(), attestations, authority, new FixedClock(FixedNow));

        DestructiveDispositionDecision decision = await guard.EvaluateAsync(
            BuildRequest(tenantId, studyId, authId, attestationId.Value.ToString("D"), ManifestHash, "third-party@cadence.test"),
            ct);

        decision.Permitted.Should().BeFalse();
        decision.Code.Should().Be("K.Disposition.CallerUnauthorized");
    }

    [Fact]
    public async Task EvaluateAsync_PermitsValidSignedManifest_WithRequiredCapabilityAndBoundCaller()
    {
        var ct = TestContext.Current.CancellationToken;
        TenantId tenantId = TenantId.New();
        StudyId studyId = StudyId.New();
        Guid authId = Guid.NewGuid();
        AttestationId attestationId = AttestationId.New();

        var attestations = new InMemoryAttestationVerifier();
        attestations.Add(SignAttestation(attestationId, tenantId, Actor.Person(PrimaryApprover), authId, ManifestHash));
        var authority = new InMemoryAuthorityStore();
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(PrimaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Study(studyId)));
        authority.AddGrant(IssueGrant(tenantId, Actor.Person(SecondaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability, AuthorityScope.Tenant()));

        var guard = new KernelDestructiveDispositionGuard(new ClearLegalHoldGuard(), attestations, authority, new FixedClock(FixedNow));

        DestructiveDispositionDecision decision = await guard.EvaluateAsync(
            BuildRequest(tenantId, studyId, authId, attestationId.Value.ToString("D"), ManifestHash, PrimaryApprover),
            ct);

        decision.Permitted.Should().BeTrue();
        decision.Code.Should().Be("K.Disposition.Approved");
    }

    private static DestructiveDispositionRequest BuildRequest(
        TenantId tenantId,
        StudyId studyId,
        Guid authId,
        string signatureTokenId,
        string manifestHash,
        string requestedBy) =>
        new(
            TenantId: tenantId,
            Context: DestructiveResetContext.IndependentDispositionWorkflow,
            TargetScope: $"study:{studyId.Value:D}",
            EntitySet: "kernel.release_promotions",
            RequestedBy: requestedBy,
            Authorization: new DestructiveDispositionAuthorization(
                AuthorizationId: authId,
                TenantId: tenantId,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                PrimaryApproverId: PrimaryApprover,
                SecondaryApproverId: SecondaryApprover,
                SignatureTokenId: signatureTokenId,
                SignatureManifestHash: manifestHash,
                ApprovedAtUtc: FixedNow,
                Reason: "Post-retention archival disposition."),
            StudyId: studyId);

    private static Attestation SignAttestation(
        AttestationId id,
        TenantId tenantId,
        Actor signer,
        Guid authId,
        string manifestHash)
    {
        CommandResult<Attestation> result = Attestation.Sign(
            id,
            tenantId,
            signer,
            AttestationMeaning.Approved,
            new AttestationTarget(KernelDestructiveDispositionGuard.DispositionAttestationTargetKind, authId, manifestHash),
            FixedNow,
            "mfa.totp",
            FixedNow,
            "Post-retention archival disposition.");
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    private static Grant IssueGrant(TenantId tenantId, Actor grantee, string capability, AuthorityScope scope)
    {
        CommandResult<Grant> result = Grant.Issue(
            GrantId.New(),
            tenantId,
            grantee,
            capability,
            roleId: null,
            scope,
            validFrom: FixedNow.AddMinutes(-5),
            validTo: null,
            withGrantOption: false,
            parentGrantId: null,
            issuedBy: Actor.ServiceAccount("platform-admin"),
            recordedAt: FixedNow.AddMinutes(-5));
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class ClearLegalHoldGuard : ILegalHoldGuard
    {
        public Task<LegalHoldEvaluation> EvaluateAsync(LegalHoldCheckRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(LegalHoldEvaluation.Clear("No active legal holds."));

        public Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(DispositionDecisionRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult(record);
    }

    private sealed class InMemoryAttestationVerifier : IAttestationVerifier
    {
        private readonly Dictionary<(TenantId Tenant, AttestationId Id), Attestation> _store = [];

        public void Add(Attestation attestation) => _store[(attestation.TenantId, attestation.Id)] = attestation;

        public ValueTask<AttestationVerification> VerifyAsync(AttestationRequirement requirement, CancellationToken cancellationToken)
        {
            if (!_store.TryGetValue((requirement.Tenant, requirement.AttestationId), out Attestation? attestation))
            {
                return ValueTask.FromResult(AttestationVerification.Unmet("The attestation does not exist."));
            }

            return ValueTask.FromResult(
                attestation.Mismatch(requirement.Meaning, requirement.Target, requirement.Signer) is { } reason
                    ? AttestationVerification.Unmet(reason)
                    : AttestationVerification.Met);
        }
    }

    private sealed class InMemoryAuthorityStore : IAuthorityStore
    {
        private readonly List<Grant> _grants = [];

        public void AddGrant(Grant grant) => _grants.Add(grant);

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>(_grants.Where(g => g.TenantId == tenant && g.Grantee == actor).ToList());

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(_grants.SingleOrDefault(g => g.TenantId == tenant && g.Id == grant));

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(ScopePath.TenantWide);

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);
    }
}
