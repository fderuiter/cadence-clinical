using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;
using Cadence.Testing.Time;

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

    [Fact]
    public async Task ReadinessEvaluator_CachesDependencyProbeWithinTtl_AndInvalidatesOnRequalify()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock();
        var cachedDep = new CountingCachedDependency(clock, TimeSpan.FromSeconds(5));
        var evaluator = new KernelOperationFamilyReadinessEvaluator(
            [cachedDep],
            clock,
            new RuntimeHostIdentity("unit-test-host"));

        // Two requests within 5-second TTL coalesce to a single underlying probe.
        (await evaluator.EvaluateAdmissionAsync(OperationFamily.ClinicalWrite, ct)).IsAdmissible.Should().BeTrue();
        clock.Advance(TimeSpan.FromSeconds(2));
        (await evaluator.EvaluateAdmissionAsync(OperationFamily.ClinicalWrite, ct)).IsAdmissible.Should().BeTrue();
        cachedDep.ProbeExecutions.Should().Be(1);

        // After TTL elapses, a fresh probe runs and latches failure.
        cachedDep.Healthy = false;
        clock.Advance(TimeSpan.FromSeconds(4));
        (await evaluator.EvaluateAdmissionAsync(OperationFamily.ClinicalWrite, ct)).IsAdmissible.Should().BeFalse();
        cachedDep.ProbeExecutions.Should().Be(2);

        // Recovering and calling RequalifyAsync invalidates the cache immediately even within TTL.
        cachedDep.Healthy = true;
        OperationFamilyReadiness requalified = await evaluator.RequalifyAsync(OperationFamily.ClinicalWrite, ct);
        requalified.Status.Should().Be(OperationFamilyStatus.Ready);
        cachedDep.ProbeExecutions.Should().Be(3);
    }

    private sealed class CountingCachedDependency(FakeClock clock, TimeSpan ttl)
        : IOperationFamilyReadinessDependency, ICachedReadinessDependency
    {
        private DependencyProbeResult? _cached;
        private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

        public string Name => "counting-cached-dep";
        public IReadOnlySet<OperationFamily> AffectedFamilies { get; } = new HashSet<OperationFamily> { OperationFamily.ClinicalWrite };
        public bool Healthy { get; set; } = true;
        public int ProbeExecutions { get; private set; }

        public void InvalidateCache()
        {
            _cached = null;
            _expiresAt = DateTimeOffset.MinValue;
        }

        public Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
        {
            DateTimeOffset now = clock.UtcNow;
            if (_cached is not null && now < _expiresAt)
            {
                return Task.FromResult(_cached);
            }

            ProbeExecutions++;
            _cached = new DependencyProbeResult(
                Name,
                Healthy,
                Healthy ? "Healthy" : "Degraded",
                now,
                Healthy ? "K.Runtime.Healthy" : "K.Runtime.DependencyDegraded");
            _expiresAt = now.Add(ttl);
            return Task.FromResult(_cached);
        }
    }
}
