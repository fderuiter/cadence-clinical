using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Identity;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit tests for Kernel privacy governance contracts, command error declarations, and deterministic
/// SHA-256 verification receipt generation (<c>CORE-NFR-714</c>).
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelPrivacyGovernanceUnitTests
{
    [Fact(DisplayName = "LinkAndRevealCommands_DeclareResidencyMismatchError")]
    public void LinkAndRevealCommandsDeclareResidencyMismatchError()
    {
        RaisesKernelErrorsAttribute.Of(typeof(LinkParticipantToPerson))
            .Should().Contain(IdentityVaultErrors.ResidencyMismatch);
        RaisesKernelErrorsAttribute.Of(typeof(RevealPersonLinks))
            .Should().Contain(IdentityVaultErrors.ResidencyMismatch);
        RaisesKernelErrorsAttribute.Of(typeof(RevealPatientIdentity))
            .Should().Contain(IdentityVaultErrors.ResidencyMismatch);
    }

    [Fact(DisplayName = "PrivacyGovernanceCommands_DeclareBaselineAndErrors")]
    public void PrivacyGovernanceCommandsDeclareBaselineAndErrors()
    {
        BaselineKernelCommandAttribute.IsBaseline(typeof(RegisterPersonalFieldInventory)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(CreatePrivacyDisposition)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(CompletePrivacyDisposition)).Should().BeTrue();

        RaisesKernelErrorsAttribute.Of(typeof(RegisterPersonalFieldInventory))
            .Should().Contain(PrivacyGovernanceErrors.FieldInventoryInvalid);
        RaisesKernelErrorsAttribute.Of(typeof(CreatePrivacyDisposition))
            .Should().Contain(PrivacyGovernanceErrors.DispositionInvalid)
            .And.Contain(PrivacyGovernanceErrors.DispositionAlreadyExists)
            .And.Contain(IdentityVaultErrors.SubjectUnknown);
        RaisesKernelErrorsAttribute.Of(typeof(CompletePrivacyDisposition))
            .Should().Contain(PrivacyGovernanceErrors.DispositionNotFound)
            .And.Contain(PrivacyGovernanceErrors.DispositionAlreadyTerminal)
            .And.Contain(LegalHoldErrors.DispositionBlocked)
            .And.Contain(LegalHoldErrors.HoldStateUnconfirmed);
    }

    [Fact(DisplayName = "VerificationDigest_IsDeterministicSha256Hex")]
    public void VerificationDigestIsDeterministicSha256Hex()
    {
        var tenant = TenantId.New();
        var record = new PrivacyDispositionRecord(
            Guid.CreateVersion7(),
            tenant,
            DsarRequestType.Erasure,
            DsarSubjectKind.Person,
            Guid.CreateVersion7(),
            DsarJurisdictionalFramework.GDPR,
            DsarLegalHoldStatus.Pending,
            DsarDispositionStatus.Requested,
            "dpo@cadence.test",
            new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero),
            Receipt: null);
        var completedAt = new DateTimeOffset(2026, 12, 15, 9, 30, 0, TimeSpan.Zero);

        string digestA = CompletePrivacyDispositionHandler.ComputeVerificationDigest(
            tenant, record, DsarDispositionStatus.Completed, DsarLegalHoldStatus.Clear, DsarFulfillmentMode.AutomatedVaultErasure, "dpo@cadence.test", completedAt, "audit:1");
        string digestB = CompletePrivacyDispositionHandler.ComputeVerificationDigest(
            tenant, record, DsarDispositionStatus.Completed, DsarLegalHoldStatus.Clear, DsarFulfillmentMode.AutomatedVaultErasure, "dpo@cadence.test", completedAt, "audit:1");
        string digestDifferentMode = CompletePrivacyDispositionHandler.ComputeVerificationDigest(
            tenant, record, DsarDispositionStatus.Completed, DsarLegalHoldStatus.Clear, DsarFulfillmentMode.AttestedExternalFulfillment, "dpo@cadence.test", completedAt, "audit:1");
        string digestDifferentStatus = CompletePrivacyDispositionHandler.ComputeVerificationDigest(
            tenant, record, DsarDispositionStatus.RefusedLegalHold, DsarLegalHoldStatus.BlockedActive, DsarFulfillmentMode.Refused, "dpo@cadence.test", completedAt, "audit:1");

        digestA.Should().HaveLength(64).And.MatchRegex("^[0-9a-f]{64}$");
        digestA.Should().Be(digestB);
        digestA.Should().NotBe(digestDifferentMode);
        digestA.Should().NotBe(digestDifferentStatus);
    }

    [Fact(DisplayName = "IdentitySealer_ServesOnlyMatchingOrUnrestrictedResidency")]
    public void IdentitySealerServesOnlyMatchingOrUnrestrictedResidency()
    {
        var euSealer = new IdentitySealer(new StubKeyProvider("EU"));
        euSealer.Serves("EU").Should().BeTrue();
        euSealer.Serves(null).Should().BeTrue();
        euSealer.Serves("US").Should().BeFalse();
        euSealer.Serves("UK").Should().BeFalse();
    }

    private sealed class StubKeyProvider(string? region) : IVaultKeyProvider
    {
        private static readonly byte[] KeyBytes = RandomNumberGenerator.GetBytes(32);

        public string? Region => region;

        public VaultKey CurrentKey(TenantId tenant) => new("k1", [.. KeyBytes]);

        public VaultKey Key(TenantId tenant, string keyId) => new(keyId, [.. KeyBytes]);

        public byte[] BlindIndexKey(TenantId tenant) => [.. KeyBytes];
    }
}
