using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Validation;
using Cadence.Products.Blueprint.Contracts;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Blueprint.Compiler;

internal sealed record BlueprintAmendmentEvaluation(
    string[] AffectedVisits,
    string[] AffectedForms,
    string[] AffectedEditChecks,
    string[] RegressedRuleIds,
    bool PreservesPriorEvidence,
    Guid? SimulationReportArtifactId,
    Guid? SimulationReportArtifactVersionId,
    string? SimulationResultHash,
    int? MaskedDependentsCount,
    int? StructuralDiffCount,
    int? AffectedParticipantCount,
    int? ReconsentParticipantCount);

/// <summary>
/// Evaluates protocol amendment blast radius using Kernel's <see cref="ISimulationEngine"/>,
/// <see cref="IAmendmentImpact"/>, and <see cref="SaveSimulationReport"/> command pipeline,
/// computing <c>PreservesPriorEvidence</c> from real structural, schedule, and validation findings.
/// </summary>
internal static class BlueprintAmendmentSimulationPipeline
{
    public static async Task<BlueprintAmendmentEvaluation> EvaluateAsync(
        GxPCallerContext caller,
        AmendmentImpactRequest request,
        string baselineVersion,
        string targetVersion,
        ISimulationEngine? simulationEngine,
        IAmendmentImpact? amendmentImpact,
        IKernelCommandSender? kernelCommands,
        CancellationToken cancellationToken)
    {
        HashSet<string> affectedVisits = ComputeSymmetricDifference(request.BaselineVisits, request.TargetVisits);
        HashSet<string> affectedForms = ComputeSymmetricDifference(request.BaselineForms, request.TargetForms);
        HashSet<string> affectedChecks = ComputeSymmetricDifference(request.BaselineEditChecks, request.TargetEditChecks);
        var regressedRules = new HashSet<string>(StringComparer.Ordinal);

        bool removesBaselineVisits = HasRemovedItems(request.BaselineVisits, request.TargetVisits);
        bool removesBaselineForms = HasRemovedItems(request.BaselineForms, request.TargetForms);
        bool destructiveKernelChange = false;
        bool hasOpeningErrorFindings = false;
        bool hasMaskedOrHiddenEvidence = false;

        if (request.RegressionCases is not null)
        {
            foreach (EditCheckRegressionCase testCase in request.RegressionCases)
            {
                if (testCase is null || string.IsNullOrWhiteSpace(testCase.RuleId))
                {
                    continue;
                }

                if (testCase.ExpectedTriggered != testCase.ObservedTriggered)
                {
                    string ruleId = testCase.RuleId.Trim();
                    regressedRules.Add(ruleId);
                    affectedChecks.Add(ruleId);
                    if (!string.IsNullOrWhiteSpace(testCase.TargetFormCode))
                    {
                        affectedForms.Add(testCase.TargetFormCode.Trim());
                    }
                }
            }
        }

        Guid? reportArtifactId = null;
        Guid? reportArtifactVersionId = null;
        string? simulationResultHash = null;
        int? maskedDependentsCount = null;
        int? structuralDiffCount = null;
        int? affectedParticipantCount = null;
        int? reconsentParticipantCount = null;

        if (request.KernelProtocolVersionId is { } kernelVersionGuid && kernelVersionGuid != Guid.Empty)
        {
            if (simulationEngine is null)
            {
                throw new InvalidOperationException(
                    "ISimulationEngine is required when KernelProtocolVersionId is specified.");
            }

            TenantId kernelTenant = TenantId.FromGuid(request.TenantKey.Value);
            StudyId kernelStudy = StudyId.FromGuid(request.StudyKey.Value);
            ProtocolVersionId amendedVersionId = ProtocolVersionId.FromGuid(kernelVersionGuid);

            CommandResult<SimulationResult> simOutcome = await simulationEngine.SimulateAsync(
                kernelTenant,
                new SimulationRequest(
                    SimulationCandidate.StoredProtocolVersion(amendedVersionId),
                    request.ValidAt,
                    request.KnownAt),
                cancellationToken).ConfigureAwait(false);

            if (!simOutcome.IsSuccess || simOutcome.Value is not { } simulation)
            {
                KernelError error = simOutcome.Error ?? new KernelError("K.Simulation.Failed", StatusCodes.Status422UnprocessableEntity, "Protocol amendment simulation failed.");
                throw new BlueprintSimulationException(error.Code, error.HttpStatus, error.Message);
            }

            simulationResultHash = simulation.ResultHash;
            structuralDiffCount = simulation.StructuralDiff.Count;
            maskedDependentsCount = CountMaskedDependents(simulation.Dependents);
            affectedParticipantCount = simulation.OperationalImpact?.AffectedParticipantCount;
            reconsentParticipantCount = simulation.OperationalImpact?.ReconsentParticipantCount;

            if (simulation.Masked.Count > 0 || simulation.OperationalImpact is { Hidden.MoreExist: true })
            {
                hasMaskedOrHiddenEvidence = true;
            }

            ApplySimulationFindings(
                simulation,
                affectedVisits,
                affectedForms,
                affectedChecks,
                regressedRules,
                ref destructiveKernelChange,
                ref hasOpeningErrorFindings);

            if (amendmentImpact is not null)
            {
                AmendmentImpact? lineageImpact = await amendmentImpact.ComputeAsync(
                    kernelTenant,
                    Actor.Person(caller.ActorId.Trim()),
                    amendedVersionId,
                    validAt: request.ValidAt,
                    knownAt: request.KnownAt,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                if (lineageImpact is not null)
                {
                    int impactMasked = CountMaskedDependents(lineageImpact.Dependents);
                    maskedDependentsCount = Math.Max(maskedDependentsCount ?? 0, impactMasked);
                    if (lineageImpact.Hidden is { MoreExist: true })
                    {
                        hasMaskedOrHiddenEvidence = true;
                    }

                    ApplyAmendmentImpactFindings(lineageImpact, affectedVisits, affectedForms, ref destructiveKernelChange);
                }
            }

            if (request.SaveSimulationReport)
            {
                if (hasMaskedOrHiddenEvidence)
                {
                    throw new BlueprintSimulationException(
                        "K.Evidence.SimulationReportInvalid",
                        StatusCodes.Status422UnprocessableEntity,
                        "A masked simulation result cannot be saved as an attestable SimulationReport artifact (K-SIM-5).");
                }

                if (kernelCommands is null)
                {
                    throw new InvalidOperationException(
                        "IKernelCommandSender is required to persist an attestable SimulationReport in Kernel.");
                }

                ArtifactId artifactId = ArtifactId.New();
                ArtifactVersionId artifactVersionId = ArtifactVersionId.New();
                string idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
                    ? $"blueprint-sim-{request.StudyKey.Value:N}-{amendedVersionId.Value:N}-{Guid.CreateVersion7():N}"
                    : request.IdempotencyKey.Trim();

                CommandResult<ArtifactState> savedOutcome = await kernelCommands.SendAsync(
                    new SaveSimulationReport(
                        kernelTenant,
                        kernelStudy,
                        artifactId,
                        artifactVersionId,
                        $"Blueprint amendment simulation ({baselineVersion} -> {targetVersion})",
                        simulation,
                        idempotencyKey,
                        request.ReasonForChange.Trim()),
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                if (!savedOutcome.IsSuccess || savedOutcome.Value is not { } savedReport)
                {
                    KernelError error = savedOutcome.Error ?? EvidenceErrors.SimulationReportInvalid;
                    throw new BlueprintSimulationException(error.Code, error.HttpStatus, error.Message);
                }

                reportArtifactId = savedReport.ArtifactId.Value;
                reportArtifactVersionId = savedReport.LatestVersionId.Value;
            }
        }

        bool preservesPriorEvidence = !removesBaselineVisits
            && !removesBaselineForms
            && !destructiveKernelChange
            && !hasOpeningErrorFindings
            && !hasMaskedOrHiddenEvidence;

        return new BlueprintAmendmentEvaluation(
            AffectedVisits: [.. affectedVisits.OrderBy(static v => v, StringComparer.Ordinal)],
            AffectedForms: [.. affectedForms.OrderBy(static f => f, StringComparer.Ordinal)],
            AffectedEditChecks: [.. affectedChecks.OrderBy(static r => r, StringComparer.Ordinal)],
            RegressedRuleIds: [.. regressedRules.OrderBy(static r => r, StringComparer.Ordinal)],
            PreservesPriorEvidence: preservesPriorEvidence,
            SimulationReportArtifactId: reportArtifactId,
            SimulationReportArtifactVersionId: reportArtifactVersionId,
            SimulationResultHash: simulationResultHash,
            MaskedDependentsCount: maskedDependentsCount,
            StructuralDiffCount: structuralDiffCount,
            AffectedParticipantCount: affectedParticipantCount,
            ReconsentParticipantCount: reconsentParticipantCount);
    }

    private static void ApplySimulationFindings(
        SimulationResult simulation,
        HashSet<string> affectedVisits,
        HashSet<string> affectedForms,
        HashSet<string> affectedChecks,
        HashSet<string> regressedRules,
        ref bool destructiveKernelChange,
        ref bool hasOpeningErrorFindings)
    {
        foreach (ScheduleChange scheduleChange in simulation.ScheduleChanges)
        {
            affectedVisits.Add(scheduleChange.ActivityId);
            if (scheduleChange.Change == ElementChangeKind.Removed)
            {
                destructiveKernelChange = true;
            }
        }

        foreach (ElementChange elementChange in simulation.StructuralDiff)
        {
            if (elementChange.Change == ElementChangeKind.Removed)
            {
                destructiveKernelChange = true;
            }

            if (string.Equals(elementChange.InstanceType, "CollectionSpec", StringComparison.OrdinalIgnoreCase)
                || string.Equals(elementChange.InstanceType, "CollectionItem", StringComparison.OrdinalIgnoreCase))
            {
                affectedForms.Add(elementChange.ElementId);
            }
            else if (string.Equals(elementChange.InstanceType, "PlannedActivity", StringComparison.OrdinalIgnoreCase)
                || string.Equals(elementChange.InstanceType, "Epoch", StringComparison.OrdinalIgnoreCase))
            {
                affectedVisits.Add(elementChange.ElementId);
            }
        }

        if (simulation.MatrixGaps is not null)
        {
            foreach (MatrixGapFinding gap in simulation.MatrixGaps)
            {
                if (gap.Severity == MatrixGapSeverity.Error)
                {
                    destructiveKernelChange = true;
                }
            }
        }

        if (simulation.ValidationDelta is not null)
        {
            foreach (SimulatedValidationFinding opening in simulation.ValidationDelta.Opening)
            {
                affectedChecks.Add(opening.RuleId);
                regressedRules.Add(opening.RuleId);
                if (!string.IsNullOrWhiteSpace(opening.Dataset))
                {
                    affectedForms.Add(opening.Dataset);
                }

                if (opening.Severity == ValidationSeverity.Error)
                {
                    hasOpeningErrorFindings = true;
                }
            }

            foreach (SimulatedValidationFinding resolving in simulation.ValidationDelta.Resolving)
            {
                affectedChecks.Add(resolving.RuleId);
            }
        }
    }

    private static void ApplyAmendmentImpactFindings(
        AmendmentImpact impact,
        HashSet<string> affectedVisits,
        HashSet<string> affectedForms,
        ref bool destructiveKernelChange)
    {
        if (impact.Schedule is not null)
        {
            foreach (string elementId in impact.Schedule.ImpactedElements)
            {
                affectedVisits.Add(elementId);
            }
        }

        foreach (ElementChange change in impact.ChangedElements)
        {
            if (change.Change == ElementChangeKind.Removed)
            {
                destructiveKernelChange = true;
            }

            if (string.Equals(change.InstanceType, "CollectionSpec", StringComparison.OrdinalIgnoreCase))
            {
                affectedForms.Add(change.ElementId);
            }
        }
    }

    private static int CountMaskedDependents(DependentsReport? report)
    {
        if (report is null)
        {
            return 0;
        }

        int count = 0;
        foreach (DependentGroup group in report.Groups)
        {
            count += group.Objects.Count(static o => o.Mask is not null);
        }

        return count;
    }

    private static HashSet<string> ComputeSymmetricDifference(
        IReadOnlyList<string>? baseline,
        IReadOnlyList<string>? target)
    {
        var baseSet = new HashSet<string>(BlueprintDesignCompilationPipeline.NormalizeDistinctSorted(baseline), StringComparer.Ordinal);
        var targetSet = new HashSet<string>(BlueprintDesignCompilationPipeline.NormalizeDistinctSorted(target), StringComparer.Ordinal);
        baseSet.SymmetricExceptWith(targetSet);
        return baseSet;
    }

    private static bool HasRemovedItems(
        IReadOnlyList<string>? baseline,
        IReadOnlyList<string>? target)
    {
        string[] baseItems = BlueprintDesignCompilationPipeline.NormalizeDistinctSorted(baseline);
        if (baseItems.Length == 0)
        {
            return false;
        }

        var targetSet = new HashSet<string>(BlueprintDesignCompilationPipeline.NormalizeDistinctSorted(target), StringComparer.Ordinal);
        return baseItems.Any(item => !targetSet.Contains(item));
    }
}
