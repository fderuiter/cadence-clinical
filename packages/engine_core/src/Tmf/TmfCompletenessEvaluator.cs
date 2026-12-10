using System;
using System.Collections.Generic;
using System.Linq;

namespace Cadence.Core.Domain.Tmf;

/// <summary>
/// Expected document slot used by <see cref="TmfCompletenessEvaluator"/>.
/// </summary>
public sealed record TmfExpectedArtifactSpec(
    string ArtifactType,
    string? ArtifactCode = null,
    string? SiteCode = null);

/// <summary>
/// Snapshot of a filed essential document evaluated for completeness.
/// </summary>
public sealed record TmfFiledArtifactSnapshot(
    string DocumentId,
    string? SiteCode,
    string Status,
    string? ArtifactType,
    string? ArtifactCode,
    string Filename,
    long VersionIndex,
    bool IsSigned,
    DateTimeOffset EffectiveAtUtc);

/// <summary>
/// Per-artifact completeness breakdown entry.
/// </summary>
public sealed record TmfArtifactCompletenessDetail(
    string ArtifactType,
    string? ArtifactCode,
    string Scope,
    string Status,
    string? DocumentId,
    long? VersionIndex);

/// <summary>
/// Deterministic completeness evaluation result shared across Cadence Atlas and eTMF.
/// </summary>
public sealed record TmfCompletenessEvaluation(
    bool IsComplete,
    int ExpectedCount,
    int PresentCount,
    double CompletenessPercentage,
    IReadOnlyList<string> PresentArtifacts,
    IReadOnlyList<string> MissingArtifacts,
    IReadOnlyList<TmfArtifactCompletenessDetail> PerArtifactDetail);

/// <summary>
/// Pure, deterministic DIA TMF completeness evaluator implementing
/// <c>ADR-STANDARDS-20261209-atlas-tmf-classification-and-edl-completeness-semantics</c>:
/// only <c>APPROVED</c>, <c>FILED</c>, or <c>FINAL</c> artifacts effective on or before the optional UTC cutoff
/// satisfy expected slots; drafts, pending QC, rejected, superseded, and withdrawn versions never inflate counts.
/// </summary>
public static class TmfCompletenessEvaluator
{
    public static bool IsEligibleStatus(string? status) =>
        string.Equals(status, "APPROVED", StringComparison.OrdinalIgnoreCase)
        || string.Equals(status, "FILED", StringComparison.OrdinalIgnoreCase)
        || string.Equals(status, "FINAL", StringComparison.OrdinalIgnoreCase);

    public static TmfCompletenessEvaluation Evaluate(
        IReadOnlyList<TmfExpectedArtifactSpec> expectedSpecs,
        IReadOnlyList<TmfFiledArtifactSnapshot> filedDocuments,
        DateTimeOffset? cutoffUtc = null)
    {
        ArgumentNullException.ThrowIfNull(expectedSpecs);
        ArgumentNullException.ThrowIfNull(filedDocuments);

        IReadOnlyList<TmfFiledArtifactSnapshot> effectiveDocs = cutoffUtc.HasValue
            ? filedDocuments.Where(d => d.EffectiveAtUtc <= cutoffUtc.Value).ToArray()
            : filedDocuments;

        var present = new List<string>();
        var missing = new List<string>();
        var seenPresent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var details = new List<TmfArtifactCompletenessDetail>(expectedSpecs.Count);

        foreach (TmfExpectedArtifactSpec expected in expectedSpecs)
        {
            bool expectSiteSpecific = !string.IsNullOrWhiteSpace(expected.SiteCode);
            string scope = expectSiteSpecific ? "site" : "study";

            TmfFiledArtifactSnapshot? eligibleMatch = FindBestMatch(
                effectiveDocs,
                expected,
                expectSiteSpecific,
                eligibleOnly: true);

            if (eligibleMatch is not null)
            {
                if (seenPresent.Add(expected.ArtifactType))
                {
                    present.Add(expected.ArtifactType);
                }

                string itemStatus = eligibleMatch.IsSigned ? "SIGNED" : "PRESENT";
                details.Add(new TmfArtifactCompletenessDetail(
                    expected.ArtifactType,
                    expected.ArtifactCode ?? eligibleMatch.ArtifactCode,
                    scope,
                    itemStatus,
                    eligibleMatch.DocumentId,
                    eligibleMatch.VersionIndex));
                continue;
            }

            if (seenMissing.Add(expected.ArtifactType))
            {
                missing.Add(expected.ArtifactType);
            }

            TmfFiledArtifactSnapshot? pendingMatch = FindBestMatch(
                effectiveDocs,
                expected,
                expectSiteSpecific,
                eligibleOnly: false);

            details.Add(new TmfArtifactCompletenessDetail(
                expected.ArtifactType,
                expected.ArtifactCode ?? pendingMatch?.ArtifactCode,
                scope,
                pendingMatch is not null ? "PENDING" : "ABSENT",
                pendingMatch?.DocumentId,
                pendingMatch?.VersionIndex));
        }

        int expectedCount = expectedSpecs.Count;
        int presentCount = details.Count(static d => d.Status is "SIGNED" or "PRESENT");
        double percentage = expectedCount == 0
            ? 0.0
            : Math.Round((double)presentCount / expectedCount * 100.0, 2, MidpointRounding.AwayFromZero);

        bool isComplete = expectedCount > 0 && missing.Count == 0;
        return new TmfCompletenessEvaluation(
            isComplete,
            expectedCount,
            presentCount,
            percentage,
            present,
            missing,
            details);
    }

    private static TmfFiledArtifactSnapshot? FindBestMatch(
        IReadOnlyList<TmfFiledArtifactSnapshot> docs,
        TmfExpectedArtifactSpec expected,
        bool expectSiteSpecific,
        bool eligibleOnly)
    {
        TmfFiledArtifactSnapshot? best = null;
        for (int i = 0; i < docs.Count; i++)
        {
            TmfFiledArtifactSnapshot doc = docs[i];
            if (eligibleOnly && !IsEligibleStatus(doc.Status))
            {
                continue;
            }

            if (expectSiteSpecific
                && !string.Equals(doc.SiteCode, expected.SiteCode, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!MatchesExpected(doc, expected))
            {
                continue;
            }

            if (best is null
                || (doc.IsSigned && !best.IsSigned)
                || doc.VersionIndex > best.VersionIndex
                || (doc.VersionIndex == best.VersionIndex && doc.EffectiveAtUtc > best.EffectiveAtUtc))
            {
                best = doc;
            }
        }

        return best;
    }

    private static bool MatchesExpected(TmfFiledArtifactSnapshot doc, TmfExpectedArtifactSpec expected)
    {
        if (!string.IsNullOrWhiteSpace(expected.ArtifactCode)
            && !string.IsNullOrWhiteSpace(doc.ArtifactCode)
            && string.Equals(doc.ArtifactCode.Trim(), expected.ArtifactCode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(expected.ArtifactType))
        {
            string target = expected.ArtifactType.Trim();
            if (!string.IsNullOrWhiteSpace(doc.ArtifactType)
                && string.Equals(doc.ArtifactType.Trim(), target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(doc.ArtifactCode)
                && string.Equals(doc.ArtifactCode.Trim(), target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (DiaTmfTaxonomy.TryResolveByCode(target, out DiaTmfArtifactDefinition? byCode)
                && byCode is not null
                && !string.IsNullOrWhiteSpace(doc.ArtifactType)
                && string.Equals(doc.ArtifactType.Trim(), byCode.ArtifactName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (DiaTmfTaxonomy.TryResolveByName(target, out DiaTmfArtifactDefinition? byName)
                && byName is not null
                && !string.IsNullOrWhiteSpace(doc.ArtifactCode)
                && string.Equals(doc.ArtifactCode.Trim(), byName.ArtifactCode, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
