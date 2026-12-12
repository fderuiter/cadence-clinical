using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Unit tests for <see cref="VersionOverlapEnvelopeValidator"/> covering compatible version overlap and rollback
/// readability invariants (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
public sealed class VersionOverlapEnvelopeValidatorTests
{
    private readonly VersionOverlapEnvelopeValidator _validator = new();

    [Fact]
    public void ValidateOverlap_WhenPredecessorAndCandidateAreWithinEnvelopeAndStateFormatMatches_ReturnsCompatible()
    {
        var envelope = new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v2");
        var result = _validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: "2.4.1",
            CandidateVersion: "2.5.0",
            Envelope: envelope,
            ActiveStateFormat: "kernel-v2"));

        result.IsCompatible.Should().BeTrue();
        result.Code.Should().Be("K.Release.OverlapCompatible");
    }

    [Fact]
    public void ValidateOverlap_WhenPredecessorIsBelowMinCompatibleReader_BlocksOverlap()
    {
        var envelope = new VersionCompatibilityEnvelope("2.5.0", "2.6.0", "kernel-v2");
        var result = _validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: "2.4.9",
            CandidateVersion: "2.5.1",
            Envelope: envelope,
            ActiveStateFormat: "kernel-v2"));

        result.IsCompatible.Should().BeFalse();
        result.Code.Should().Be("K.Release.PredecessorBelowReaderFloor");
    }

    [Fact]
    public void ValidateOverlap_WhenCandidateExceedsMaxWriterVersion_BlocksOverlap()
    {
        var envelope = new VersionCompatibilityEnvelope("2.4.0", "2.5.0", "kernel-v2");
        var result = _validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: "2.4.0",
            CandidateVersion: "2.5.1",
            Envelope: envelope,
            ActiveStateFormat: "kernel-v2"));

        result.IsCompatible.Should().BeFalse();
        result.Code.Should().Be("K.Release.CandidateAboveWriterCeiling");
    }

    [Fact]
    public void ValidateOverlap_WhenStateFormatDiffers_BlocksOverlap()
    {
        var envelope = new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v3");
        var result = _validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: "2.4.0",
            CandidateVersion: "2.5.0",
            Envelope: envelope,
            ActiveStateFormat: "kernel-v2"));

        result.IsCompatible.Should().BeFalse();
        result.Code.Should().Be("K.Release.StateFormatMismatch");
    }

    [Fact]
    public void ValidateOverlap_WhenEnvelopeRangeIsInverted_BlocksOverlap()
    {
        var envelope = new VersionCompatibilityEnvelope("2.6.0", "2.5.0", "kernel-v2");
        var result = _validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: "2.6.0",
            CandidateVersion: "2.6.0",
            Envelope: envelope,
            ActiveStateFormat: "kernel-v2"));

        result.IsCompatible.Should().BeFalse();
        result.Code.Should().Be("K.Release.InvalidEnvelopeRange");
    }

    [Fact]
    public void ValidateRollbackReadability_WhenPredecessorCanReadAcceptedState_ReturnsCompatible()
    {
        var envelope = new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v2");
        var result = _validator.ValidateRollbackReadability(new RollbackReadabilityRequest(
            TargetRollbackVersion: "2.4.2",
            CurrentAcceptedStateFormat: "kernel-v2",
            ActiveEnvelope: envelope));

        result.IsCompatible.Should().BeTrue();
        result.Code.Should().Be("K.Release.RollbackReadable");
    }

    [Fact]
    public void ValidateRollbackReadability_WhenPredecessorCannotReadAcceptedState_BlocksRollback()
    {
        var envelope = new VersionCompatibilityEnvelope("2.5.0", "2.6.0", "kernel-v2");
        var result = _validator.ValidateRollbackReadability(new RollbackReadabilityRequest(
            TargetRollbackVersion: "2.4.9",
            CurrentAcceptedStateFormat: "kernel-v2",
            ActiveEnvelope: envelope));

        result.IsCompatible.Should().BeFalse();
        result.Code.Should().Be("K.Release.RollbackReaderIncompatible");
    }

    [Fact]
    public void ValidateRollbackReadability_WhenWrittenStateFormatDiffers_BlocksRollback()
    {
        var envelope = new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v2");
        var result = _validator.ValidateRollbackReadability(new RollbackReadabilityRequest(
            TargetRollbackVersion: "2.4.5",
            CurrentAcceptedStateFormat: "kernel-v3",
            ActiveEnvelope: envelope));

        result.IsCompatible.Should().BeFalse();
        result.Code.Should().Be("K.Release.RollbackStateFormatIncompatible");
    }
}
