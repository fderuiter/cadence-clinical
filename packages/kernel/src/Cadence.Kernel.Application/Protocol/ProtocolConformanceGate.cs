using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

namespace Cadence.Kernel.Application.Protocol;

/// <summary>Default <see cref="IProtocolConformanceContextProvider"/> returning <see cref="ConformanceContext.Default"/>.</summary>
public sealed class DefaultProtocolConformanceContextProvider : IProtocolConformanceContextProvider
{
    /// <inheritdoc />
    public Task<ConformanceContext> GetEffectiveContextAsync(
        TenantId tenantId,
        StudyId studyId,
        CancellationToken cancellationToken) =>
        Task.FromResult(ConformanceContext.Default);
}

/// <summary>
/// Default built-in <see cref="IProtocolConformanceEvaluator"/> that verifies canonical JSON object structure and
/// produces a context-bound <see cref="ConformanceVerdict"/> stamped via <see cref="IClock"/>.
/// </summary>
public sealed class DefaultProtocolConformanceEvaluator(IClock clock) : IProtocolConformanceEvaluator
{
    /// <inheritdoc />
    public Task<ConformanceVerdict> EvaluateAsync(
        TenantId tenantId,
        StudyId studyId,
        string candidateContent,
        string candidateDigest,
        ConformanceContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var now = clock.UtcNow;
        if (string.IsNullOrWhiteSpace(candidateContent))
        {
            return Task.FromResult(new ConformanceVerdict(
                candidateDigest,
                context,
                ConformanceVerdictStatus.Rejected,
                now,
                ExpiresAt: null,
                [new ConformanceFinding("CORE-CONF-001", "Error", "Protocol content must not be empty.")],
                "Empty protocol content."));
        }

        try
        {
            using var doc = JsonDocument.Parse(candidateContent);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Task.FromResult(new ConformanceVerdict(
                    candidateDigest,
                    context,
                    ConformanceVerdictStatus.Rejected,
                    now,
                    ExpiresAt: null,
                    [new ConformanceFinding("CORE-CONF-002", "Error", "Protocol content must be a JSON object.")],
                    "Protocol root is not a JSON object."));
            }
        }
        catch (JsonException ex)
        {
            return Task.FromResult(new ConformanceVerdict(
                candidateDigest,
                context,
                ConformanceVerdictStatus.Rejected,
                now,
                ExpiresAt: null,
                [new ConformanceFinding("CORE-CONF-003", "Error", $"Protocol content is not valid JSON: {ex.Message}")],
                ex.Message));
        }

        return Task.FromResult(new ConformanceVerdict(
            candidateDigest,
            context,
            ConformanceVerdictStatus.Acceptable,
            now,
            ExpiresAt: null,
            []));
    }
}

/// <summary>
/// Kernel-wide fail-closed conformance gate (CORE-FEAT-713, ADR-KERNEL-20261209-context-bound-fail-closed-protocol-conformance-gate).
/// Verifies an acceptable <see cref="ConformanceVerdict"/> bound to the exact candidate digest and effective
/// <see cref="ConformanceContext"/> before allowing any protocol write or state transition.
/// </summary>
public sealed class ProtocolConformanceGate(
    IProtocolConformanceContextProvider contextProvider,
    IProtocolConformanceEvaluator evaluator,
    IClock clock,
    TimeSpan? evaluationTimeout = null) : IProtocolConformanceGate
{
    private readonly TimeSpan _timeout = evaluationTimeout ?? TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<string, ConformanceVerdict> _cache = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<KernelError?> EnforceAsync(
        TenantId tenantId,
        StudyId studyId,
        string candidateContent,
        ConformanceVerdict? suppliedVerdict,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(candidateContent))
        {
            return ProtocolErrors.ContentRequired;
        }

        var candidateDigest = ContentHash.Compute(candidateContent);
        ConformanceContext activeContext;
        try
        {
            activeContext = await contextProvider.GetEffectiveContextAsync(tenantId, studyId, cancellationToken).ConfigureAwait(false);
            if (activeContext is null)
            {
                return Indeterminate(studyId, "Active conformance context provider returned null.");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Indeterminate(studyId, $"Active conformance context could not be resolved: {ex.Message}");
        }

        var now = clock.UtcNow;

        // If the caller supplied a pre-computed verdict, it MUST bind to the exact candidate digest and active context.
        if (suppliedVerdict is not null)
        {
            if (!string.Equals(suppliedVerdict.CandidateDigest, candidateDigest, StringComparison.Ordinal)
                || !string.Equals(suppliedVerdict.Context.Digest, activeContext.Digest, StringComparison.Ordinal))
            {
                return ContextMismatch(studyId, activeContext, suppliedVerdict.Context);
            }

            if (suppliedVerdict.ExpiresAt is { } suppliedExpiry && now >= suppliedExpiry)
            {
                return ContextMismatch(studyId, activeContext, suppliedVerdict.Context, "Supplied conformance verdict has expired.");
            }

            return MapVerdictToError(studyId, candidateDigest, activeContext, suppliedVerdict, now);
        }

        // Reuse cached verdict ONLY when bound to exact (tenant, study, candidateDigest, activeContext.Digest) and fresh.
        var cacheKey = $"{tenantId.Value:D}:{studyId.Value:D}:{candidateDigest}:{activeContext.Digest}";
        if (_cache.TryGetValue(cacheKey, out var cached) && cached.IsAcceptableFor(candidateDigest, activeContext, now))
        {
            return null;
        }

        ConformanceVerdict? evaluated;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);
        try
        {
            evaluated = await evaluator.EvaluateAsync(
                tenantId,
                studyId,
                candidateContent,
                candidateDigest,
                activeContext,
                timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Indeterminate(studyId, "Mandatory conformance validation timed out.");
        }
        catch (TimeoutException ex)
        {
            return Indeterminate(studyId, $"Mandatory conformance validation timed out: {ex.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Indeterminate(studyId, $"Mandatory conformance validation was unavailable: {ex.Message}");
        }

        if (evaluated is null)
        {
            return Indeterminate(studyId, "Mandatory conformance validator returned an empty report.");
        }

        var error = MapVerdictToError(studyId, candidateDigest, activeContext, evaluated, now);
        if (error is null)
        {
            _cache[cacheKey] = evaluated;
        }

        return error;
    }

    private static KernelError? MapVerdictToError(
        StudyId studyId,
        string candidateDigest,
        ConformanceContext activeContext,
        ConformanceVerdict verdict,
        DateTimeOffset now)
    {
        if (!string.Equals(verdict.CandidateDigest, candidateDigest, StringComparison.Ordinal)
            || !string.Equals(verdict.Context.Digest, activeContext.Digest, StringComparison.Ordinal))
        {
            return Indeterminate(studyId, "Validator report was not bound to the exact candidate digest and effective context.");
        }

        return verdict.Status switch
        {
            ConformanceVerdictStatus.Acceptable when verdict.IsAcceptableFor(candidateDigest, activeContext, now) => null,
            ConformanceVerdictStatus.Acceptable => Indeterminate(studyId, "Validator verdict expired before commit."),
            ConformanceVerdictStatus.Rejected => Rejected(studyId, verdict),
            ConformanceVerdictStatus.IndeterminateTimeout => Indeterminate(studyId, verdict.DiagnosticSummary ?? "Mandatory conformance validation timed out."),
            ConformanceVerdictStatus.IndeterminateUnavailable => Indeterminate(studyId, verdict.DiagnosticSummary ?? "Mandatory conformance validator is unavailable."),
            _ => Indeterminate(studyId, verdict.DiagnosticSummary ?? "Mandatory conformance validator produced an unusable report."),
        };
    }

    private static KernelError Rejected(StudyId studyId, ConformanceVerdict verdict)
    {
        var messages = verdict.Findings.Count > 0
            ? verdict.Findings.Select(f => $"[{f.RuleId}] {f.Message}").ToArray()
            : [verdict.DiagnosticSummary ?? "Candidate protocol failed mandatory conformance rules."];
        var studyRef = NodeRef.For(studyId);
        return ProtocolErrors.ConformanceRejected.WithMessage(
            $"{ProtocolErrors.ConformanceRejected.Message} {string.Join(" ", messages)}") with
        {
            Errors = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["conformance"] = messages,
            },
            Explanation = new Explanation(
                studyRef,
                "Protocol write refused because mandatory conformance validation reported blocking findings.",
                "kernel.protocol.conformance_gate",
                [new ExplanationStep($"Evaluated under context {verdict.Context.ModelRelease}/{verdict.Context.RuleRelease}/{verdict.Context.VocabularyRelease}/{verdict.Context.ImplementationGuideProfile}.", [studyRef])],
                [EvaluatedCondition.Unsatisfied("protocol.conformance.acceptable", messages[0], studyRef)],
                [new NextAction("Resolve the conformance findings and retry the protocol write.")]),
        };
    }

    private static KernelError ContextMismatch(StudyId studyId, ConformanceContext expected, ConformanceContext actual, string? detail = null)
    {
        var studyRef = NodeRef.For(studyId);
        var reason = detail
            ?? $"Expected context ({expected.ModelRelease}, {expected.RuleRelease}, {expected.VocabularyRelease}, {expected.ImplementationGuideProfile}) but verdict was bound to ({actual.ModelRelease}, {actual.RuleRelease}, {actual.VocabularyRelease}, {actual.ImplementationGuideProfile}).";
        return ProtocolErrors.ConformanceContextMismatch.WithMessage($"{ProtocolErrors.ConformanceContextMismatch.Message} {reason}") with
        {
            Explanation = new Explanation(
                studyRef,
                "Supplied conformance verdict cannot be reused because the candidate or active context changed.",
                "kernel.protocol.conformance_gate",
                [new ExplanationStep(reason, [studyRef])],
                [EvaluatedCondition.Unsatisfied("protocol.conformance.context_bound", reason, studyRef)],
                [new NextAction("Re-run conformance validation against the current candidate and effective context.")]),
        };
    }

    private static KernelError Indeterminate(StudyId studyId, string diagnostic)
    {
        var studyRef = NodeRef.For(studyId);
        return ProtocolErrors.ConformanceIndeterminate.WithMessage($"{ProtocolErrors.ConformanceIndeterminate.Message} {diagnostic}") with
        {
            Explanation = new Explanation(
                studyRef,
                "Protocol write failed closed because mandatory conformance validation produced an indeterminate outcome.",
                "kernel.protocol.conformance_gate",
                [new ExplanationStep(diagnostic, [studyRef])],
                [EvaluatedCondition.Unsatisfied("protocol.conformance.available", diagnostic, studyRef)],
                [new NextAction("Retry the protocol write once mandatory conformance validation is available.")]),
        };
    }
}
