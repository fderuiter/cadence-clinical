using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;

namespace Cadence.Products.Assure.Kri;

/// <summary>
/// Pure deterministic Risk-Based Quality Management (RBQM) KRI scoring engine implementing
/// qualifying measures, grouped rates, comparison scoring, directional risk classification,
/// minimum accrual gating, weighted aggregation, and evidence cohort selection (<c>bc-01</c>..`bc-03`).
/// </summary>
public static class KriScoringEngine
{
    public sealed record EvaluationComputation(
        decimal StudyMeanRate,
        decimal CompositeRiskScore,
        int WarningGroupCount,
        int SevereGroupCount,
        int InsufficientAccrualGroupCount,
        IReadOnlyList<KriGroupSignalResult> GroupResults);

    public static EvaluationComputation Evaluate(
        AssureKriPolicy policy,
        IReadOnlyList<KriObservationInput> observations)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(observations);

        bool binaryParticipant = string.Equals(policy.MeasureType, "BinaryParticipant", StringComparison.OrdinalIgnoreCase);
        bool studyLevel = string.Equals(policy.GroupingLevel, "Study", StringComparison.OrdinalIgnoreCase);

        var grouped = observations
            .GroupBy(
                obs => studyLevel ? "STUDY" : obs.GroupCode.Trim(),
                StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var prelim = new List<(string GroupCode, int EligibleCount, decimal Numerator, decimal Denominator, decimal Rate, IReadOnlyList<string> Cohort)>(grouped.Count);
        foreach (IGrouping<string, KriObservationInput> group in grouped)
        {
            var distinctParticipants = group
                .Select(static o => o.ParticipantKey.Trim())
                .Where(static p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var qualifyingParticipants = group
                .Where(static o => o.Qualifies)
                .Select(static o => o.ParticipantKey.Trim())
                .Where(static p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            decimal numerator = binaryParticipant
                ? qualifyingParticipants.Length
                : group.Where(static o => o.Qualifies).Sum(static o => o.NumeratorContribution);

            decimal rawDenominator = group.Sum(static o => o.DenominatorContribution);
            decimal denominator = binaryParticipant && rawDenominator <= 0m
                ? distinctParticipants.Length
                : rawDenominator;

            decimal rate = denominator > 0m ? Math.Round(numerator / denominator, 6) : 0m;
            prelim.Add((group.Key, distinctParticipants.Length, numerator, denominator, rate, qualifyingParticipants));
        }

        decimal totalNumerator = prelim.Sum(static p => p.Numerator);
        decimal totalDenominator = prelim.Sum(static p => p.Denominator);
        decimal studyMeanRate = totalDenominator > 0m ? Math.Round(totalNumerator / totalDenominator, 6) : 0m;

        decimal stdDev = ComputeStandardDeviation(prelim.Select(static p => p.Rate).ToArray(), studyMeanRate);

        var results = new List<KriGroupSignalResult>(prelim.Count);
        int warningCount = 0;
        int severeCount = 0;
        int insufficientCount = 0;

        foreach (var item in prelim)
        {
            decimal score = ComputeComparisonScore(policy.ComparisonMethod, item.Numerator, item.Rate, studyMeanRate, stdDev);
            bool meetsAccrual = item.Denominator >= policy.MinimumAccrualSupport;
            string classification;
            if (!meetsAccrual)
            {
                classification = "InsufficientAccrual";
                insufficientCount++;
            }
            else if (score >= policy.SevereThreshold)
            {
                classification = "Severe";
                severeCount++;
            }
            else if (score >= policy.WarningThreshold)
            {
                classification = "Warning";
                warningCount++;
            }
            else
            {
                classification = "Normal";
            }

            decimal weighted = meetsAccrual ? Math.Round(score * policy.Weight, 4) : 0m;
            results.Add(new KriGroupSignalResult(
                item.GroupCode,
                item.EligibleCount,
                item.Numerator,
                item.Denominator,
                item.Rate,
                score,
                classification,
                meetsAccrual,
                weighted,
                item.Cohort));
        }

        decimal compositeScore = results.Count == 0
            ? 0m
            : Math.Round(results.Where(static r => r.MeetsMinimumAccrual).Select(static r => r.WeightedContribution).DefaultIfEmpty(0m).Max(), 4);

        return new EvaluationComputation(
            studyMeanRate,
            compositeScore,
            warningCount,
            severeCount,
            insufficientCount,
            results);
    }

    private static decimal ComputeStandardDeviation(decimal[] rates, decimal mean)
    {
        if (rates.Length <= 1)
        {
            return 0m;
        }

        double variance = rates.Average(r => Math.Pow((double)(r - mean), 2));
        return (decimal)Math.Sqrt(variance);
    }

    private static decimal ComputeComparisonScore(
        string comparisonMethod,
        decimal numerator,
        decimal rate,
        decimal studyMeanRate,
        decimal stdDev)
    {
        if (string.Equals(comparisonMethod, "CountIdentity", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Round(numerator, 4);
        }

        if (string.Equals(comparisonMethod, "ExactBinary", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Round(rate, 4);
        }

        if (string.Equals(comparisonMethod, "ExposureModel", StringComparison.OrdinalIgnoreCase))
        {
            return studyMeanRate > 0m ? Math.Round(rate / studyMeanRate, 4) : Math.Round(rate, 4);
        }

        // Default: Standardized z-score relative to study mean and spread.
        if (stdDev > 0m)
        {
            return Math.Round((rate - studyMeanRate) / stdDev, 4);
        }

        return Math.Round(rate - studyMeanRate, 4);
    }
}
