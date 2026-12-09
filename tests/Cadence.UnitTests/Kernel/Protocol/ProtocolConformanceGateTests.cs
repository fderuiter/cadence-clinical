using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Protocol;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Trust;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel.Protocol;

/// <summary>
/// Acceptance verification for <c>CORE-FEAT-713</c> and <c>CORE-AMB-707</c>
/// (<c>ADR-KERNEL-20261209-context-bound-fail-closed-protocol-conformance-gate</c>):
/// <list type="number">
/// <item>Non-conforming protocol candidates are rejected with 422 and zero committed revision.</item>
/// <item>Changing the effective conformance context (ruleset, terminology, profile, or tenant policy) invalidates prior approvals with 409.</item>
/// <item>Evaluator outage or timeout fails closed with 503 indeterminate and zero committed revision.</item>
/// <item>All protocol write/import/submission/approval entry points share the same fail-closed gate, and candidate digests bind deterministically.</item>
/// </list>
/// </summary>
[Trait("Category", "Unit")]
public sealed class ProtocolConformanceGateTests
{
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly StudyId Study = StudyId.New();
    private const string ValidCandidate = """{"schemaVersion":"3.0","studyTitle":"Phase 3 Oncology","arms":[{"id":"arm-1"}]}""";
    private const string InvalidCandidate = """{"schemaVersion":"3.0","studyTitle":"Missing Arms"}""";

    /// <summary>CORE-FEAT-713 #1: Acceptable candidate passes and non-conforming candidate fails with 422.</summary>
    [Fact(DisplayName = "ProtocolConformanceGate_AcceptsConformingCandidate_AndRejectsNonConformingWith422")]
    public async Task AcceptsConformingCandidateAndRejectsNonConformingWith422()
    {
        var clock = new FakeClock();
        var contextProvider = new MutableContextProvider(ConformanceContext.Default);
        var evaluator = new StubConformanceEvaluator((content, digest, ctx) =>
            content.Contains("\"arms\"", StringComparison.Ordinal)
                ? new ConformanceVerdict(digest, ctx, ConformanceVerdictStatus.Acceptable, clock.UtcNow, null, [])
                : new ConformanceVerdict(
                    digest,
                    ctx,
                    ConformanceVerdictStatus.Rejected,
                    clock.UtcNow,
                    null,
                    [new ConformanceFinding("USDM-001", "Error", "Study design must declare at least one arm.")],
                    "Missing required study arms."));

        var gate = new ProtocolConformanceGate(contextProvider, evaluator, clock);

        var ok = await gate.EnforceAsync(Tenant, Study, ValidCandidate, suppliedVerdict: null, TestContext.Current.CancellationToken);
        ok.Should().BeNull();

        var rejected = await gate.EnforceAsync(Tenant, Study, InvalidCandidate, suppliedVerdict: null, TestContext.Current.CancellationToken);
        rejected.Should().NotBeNull();
        rejected!.Code.Should().Be(ProtocolErrors.ConformanceRejected.Code);
        rejected.HttpStatus.Should().Be(422);
        rejected.Explanation.Should().NotBeNull();
    }

    /// <summary>CORE-FEAT-713 #2: Changing ruleset/policy/terminology invalidates prior conformance approval and rejects stale reuse.</summary>
    [Fact(DisplayName = "ProtocolConformanceGate_ContextChange_InvalidatesCachedAndSuppliedVerdicts")]
    public async Task ContextChangeInvalidatesCachedAndSuppliedVerdicts()
    {
        var clock = new FakeClock();
        var ctxV1 = new ConformanceContext("usdm-v3.0", "ct-2026-01", "cdash-2.2", "policy-hash-v1");
        var ctxV2 = new ConformanceContext("usdm-v3.1", "ct-2026-06", "cdash-2.2", "policy-hash-v2");
        var contextProvider = new MutableContextProvider(ctxV1);
        var evaluations = 0;

        var evaluator = new StubConformanceEvaluator((_, digest, ctx) =>
        {
            evaluations++;
            var status = ctx == ctxV1 ? ConformanceVerdictStatus.Acceptable : ConformanceVerdictStatus.Rejected;
            return new ConformanceVerdict(
                digest,
                ctx,
                status,
                clock.UtcNow,
                null,
                status == ConformanceVerdictStatus.Rejected
                    ? [new ConformanceFinding("USDM-310", "Error", "New v3.1 ruleset requires epoch transitions.")]
                    : []);
        });

        var gate = new ProtocolConformanceGate(contextProvider, evaluator, clock);

        // First call under v1 succeeds and caches under ctxV1.Digest.
        var first = await gate.EnforceAsync(Tenant, Study, ValidCandidate, suppliedVerdict: null, TestContext.Current.CancellationToken);
        first.Should().BeNull();
        evaluations.Should().Be(1);

        // Repeat under identical context hits cache.
        var cached = await gate.EnforceAsync(Tenant, Study, ValidCandidate, suppliedVerdict: null, TestContext.Current.CancellationToken);
        cached.Should().BeNull();
        evaluations.Should().Be(1);

        // Ruleset + tenant policy change to v2 -> cache invalidated, re-evaluation rejects.
        contextProvider.Current = ctxV2;
        var afterChange = await gate.EnforceAsync(Tenant, Study, ValidCandidate, suppliedVerdict: null, TestContext.Current.CancellationToken);
        afterChange.Should().NotBeNull();
        afterChange!.Code.Should().Be(ProtocolErrors.ConformanceRejected.Code);
        evaluations.Should().Be(2);

        // Attempting to supply the old v1 verdict under v2 context is rejected with 409 ConformanceContextMismatch.
        var staleVerdict = new ConformanceVerdict(
            ContentHash.Compute(ValidCandidate),
            ctxV1,
            ConformanceVerdictStatus.Acceptable,
            clock.UtcNow,
            null,
            []);
        var staleReuse = await gate.EnforceAsync(Tenant, Study, ValidCandidate, staleVerdict, TestContext.Current.CancellationToken);
        staleReuse.Should().NotBeNull();
        staleReuse!.Code.Should().Be(ProtocolErrors.ConformanceContextMismatch.Code);
        staleReuse.HttpStatus.Should().Be(409);
    }

    /// <summary>CORE-FEAT-713 #3: Evaluator outage or timeout fails closed with 503 ConformanceIndeterminate.</summary>
    [Fact(DisplayName = "ProtocolConformanceGate_TimeoutOrUnavailable_FailsClosedWithIndeterminate")]
    public async Task TimeoutOrUnavailableFailsClosedWithIndeterminate()
    {
        var clock = new FakeClock();
        var contextProvider = new MutableContextProvider(ConformanceContext.Default);

        var throwingEvaluator = new ThrowingConformanceEvaluator(new InvalidOperationException("Validation engine unreachable."));
        var outageGate = new ProtocolConformanceGate(contextProvider, throwingEvaluator, clock);

        var outageError = await outageGate.EnforceAsync(Tenant, Study, ValidCandidate, suppliedVerdict: null, TestContext.Current.CancellationToken);
        outageError.Should().NotBeNull();
        outageError!.Code.Should().Be(ProtocolErrors.ConformanceIndeterminate.Code);
        outageError.HttpStatus.Should().Be(503);

        var slowEvaluator = new SlowConformanceEvaluator(TimeSpan.FromSeconds(5));
        var timeoutGate = new ProtocolConformanceGate(contextProvider, slowEvaluator, clock, evaluationTimeout: TimeSpan.FromMilliseconds(25));

        var timeoutError = await timeoutGate.EnforceAsync(Tenant, Study, ValidCandidate, suppliedVerdict: null, TestContext.Current.CancellationToken);
        timeoutError.Should().NotBeNull();
        timeoutError!.Code.Should().Be(ProtocolErrors.ConformanceIndeterminate.Code);
        timeoutError.HttpStatus.Should().Be(503);
    }

    /// <summary>CORE-FEAT-713 #4: Supplied verdict for a different candidate digest is rejected, and DDF candidate digests are deterministic.</summary>
    [Fact(DisplayName = "ProtocolConformanceGate_DigestMismatchRejected_AndUsdmCandidateDigestIsDeterministic")]
    public async Task DigestMismatchRejectedAndUsdmCandidateDigestIsDeterministic()
    {
        var clock = new FakeClock();
        var contextProvider = new MutableContextProvider(ConformanceContext.Default);
        var evaluator = new DefaultProtocolConformanceEvaluator(clock);
        var gate = new ProtocolConformanceGate(contextProvider, evaluator, clock);

        var verdictForValid = new ConformanceVerdict(
            ContentHash.Compute(ValidCandidate),
            ConformanceContext.Default,
            ConformanceVerdictStatus.Acceptable,
            clock.UtcNow,
            null,
            []);

        var mismatched = await gate.EnforceAsync(Tenant, Study, InvalidCandidate, verdictForValid, TestContext.Current.CancellationToken);
        mismatched.Should().NotBeNull();
        mismatched!.Code.Should().Be(ProtocolErrors.ConformanceContextMismatch.Code);

        var designA = new ProtocolDesign();
        var digest1 = UsdmDesignImporter.ComputeCandidateDigest(designA);
        var digest2 = UsdmDesignImporter.ComputeCandidateDigest(designA);
        digest1.Should().Be(digest2);
        digest1.Should().StartWith("sha256:").And.HaveLength(71);
    }

    private sealed class MutableContextProvider(ConformanceContext initial) : IProtocolConformanceContextProvider
    {
        public ConformanceContext Current { get; set; } = initial;

        public Task<ConformanceContext> GetEffectiveContextAsync(TenantId tenantId, StudyId studyId, CancellationToken cancellationToken) =>
            Task.FromResult(Current);
    }

    private sealed class StubConformanceEvaluator(
        Func<string, string, ConformanceContext, ConformanceVerdict> evaluate) : IProtocolConformanceEvaluator
    {
        public Task<ConformanceVerdict> EvaluateAsync(
            TenantId tenantId,
            StudyId studyId,
            string candidateContent,
            string candidateDigest,
            ConformanceContext context,
            CancellationToken cancellationToken) =>
            Task.FromResult(evaluate(candidateContent, candidateDigest, context));
    }

    private sealed class ThrowingConformanceEvaluator(Exception exception) : IProtocolConformanceEvaluator
    {
        public Task<ConformanceVerdict> EvaluateAsync(
            TenantId tenantId,
            StudyId studyId,
            string candidateContent,
            string candidateDigest,
            ConformanceContext context,
            CancellationToken cancellationToken) =>
            Task.FromException<ConformanceVerdict>(exception);
    }

    private sealed class SlowConformanceEvaluator(TimeSpan delay) : IProtocolConformanceEvaluator
    {
        public async Task<ConformanceVerdict> EvaluateAsync(
            TenantId tenantId,
            StudyId studyId,
            string candidateContent,
            string candidateDigest,
            ConformanceContext context,
            CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            return new ConformanceVerdict(candidateDigest, context, ConformanceVerdictStatus.Acceptable, FakeClock.DefaultStart, null, []);
        }
    }
}
