using System;

using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>What the revision guard and the inline signature mean for replaying a protocol command (K-TX-3).</summary>
[Trait("Category", "Unit")]
public sealed class ProtocolCommandDigestTests
{
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly ProtocolVersionId Version = ProtocolVersionId.New();
    private static readonly DateTimeOffset At = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    [KernelRule("K-TX-3")]
    public void SigningInAgain_IsTheSameRequest()
    {
        var approve = new ApproveProtocolVersion(Tenant, Version, AttestationId.New(), "k", "Approve version 1", ExpectedRevision: 2);

        Digest(approve with { Signature = new ProtocolDecisionSignature(At, "pwd+otp") })
            .Should().Be(Digest(approve with { Signature = new ProtocolDecisionSignature(At.AddMinutes(3), "pwd+otp") }));
        Digest(approve with { ExpectedRevision = 3 }).Should().NotBe(Digest(approve), "a decision on another revision is another request");
    }

    [Fact]
    [KernelRule("K-TX-3")]
    public void CommandsThatNameNoRevision_KeepTheDigestTheyHad()
    {
        var submit = new SubmitProtocolVersionForReview(Tenant, Version, "k", "Ready for review");
        var approve = new ApproveProtocolVersion(Tenant, Version, AttestationId.New(), "k", "Approve version 1");

        SemanticPayloadCanonicalizer.Instance.Canonicalize(submit, typeof(SubmitProtocolVersionForReview))
            .Should().NotContain("expectedRevision", "receipts stored before the guard must still replay");
        SemanticPayloadCanonicalizer.Instance.Canonicalize(approve, typeof(ApproveProtocolVersion))
            .Should().NotContainAny("expectedRevision", "expectedContentHash", "captureRequirements", "signature");
    }

    private static string Digest(ICommand command) => SemanticPayloadCanonicalizer.Instance.ComputeDigest(command, command.GetType());
}
