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
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Products.Blueprint.Contracts;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Blueprint.Compiler;

internal sealed record BlueprintAmendmentEvaluation(
    string[] AffectedVisits,
    string[] AffectedForms,
    string[] AffectedEditChecks,
    string[] RegressedRuleIds,
    IReadOnlyList<string> EvidenceRiskReasons,
    Guid? SimulationReportArtifactId,
    Guid? SimulationReportArtifactVersionId,
    string? SimulationResultHash,
    int? MaskedDependentsCount,
    int? StructuralDiffCount,
    int? AffectedParticipantCount,
    int? ReconsentParticipantCount)
{
    /// <summary>True only when the comparison was complete and found nothing that threatens collected evidence.</summary>
    public bool PreservesPriorEvidence => EvidenceRiskReasons.Count == 0;
}

/// <summary>
/// Evaluates protocol amendment blast radius using Kernel's <see cref="ISimulationEngine"/>,
/// <see cref="IAmendmentImpact"/>, and <see cref="SaveSimulationReport"/> command pipeline,
/// computing <c>PreservesPriorEvidence</c> from real structural, schedule, and validation findings.
/// </summary>
/// <remarks>
/// Prior evidence is reported as preserved only when no <see cref="BlueprintEvidenceRisk"/> reason applies. A comparison
/// that was not made, or was made against other versions than the ones named, is itself a reason: a missing answer is
/// never read as a safe one (BLUE-FEAT-719, K-PROT-2).
/// </remarks>
internal static class BlueprintAmendmentSimulationPipeline
{
    public static async Task<BlueprintAmendmentEvaluation> EvaluateAsync(
        GxPCallerContext caller,
        AmendmentImpactRequest request,
        string baselineVersion,
        string targetVersion,
        BlueprintAmendmentScope scope,
        DateTimeOffset evaluatedAt,
        ISimulationEngine? simulationEngine,
        IAmendmentImpact? amendmentImpact,
        IProtocolVersionReader? protocolVersions,
        IKernelCommandSender? kernelCommands,
        CancellationToken cancellationToken)
    {
        HashSet<string> affectedVisits = ComputeSymmetricDifference(request.BaselineVisits, request.TargetVisits);
        HashSet<string> affectedForms = ComputeSymmetricDifference(request.BaselineForms, request.TargetForms);
        HashSet<string> affectedChecks = ComputeSymmetricDifference(request.BaselineEditChecks, request.TargetEditChecks);
        var regressedRules = new HashSet<string>(StringComparer.Ordinal);

        var risks = new SortedSet<string>(StringComparer.Ordinal);
        if (HasRemovedItems(request.BaselineVisits, request.TargetVisits))
        {
            risks.Add(BlueprintEvidenceRisk.VisitRemoved);
        }

        if (HasRemovedItems(request.BaselineForms, request.TargetForms))
        {
            risks.Add(BlueprintEvidenceRisk.FormRemoved);
        }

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
                    risks.Add(BlueprintEvidenceRisk.EditCheckRegressed);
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

        if (scope.KernelProtocolVersionId is not { } kernelVersionGuid)
        {
            risks.Add(BlueprintEvidenceRisk.NotAssessed);
        }
        else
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

            // The engine reads any version in the tenant. A version of another study is answered like an unknown one, so
            // the caller learns nothing about a study it was not authorized for.
            if (simulation.Scope != NodeRef.For(kernelStudy))
            {
                throw new BlueprintSimulationException(
                    SimulationErrors.VersionUnknown.Code,
                    SimulationErrors.VersionUnknown.HttpStatus,
                    SimulationErrors.VersionUnknown.Message);
            }

            Guid? comparedBaseline = scope.VerifyComparison(simulation, baselineVersion, targetVersion, risks);
            BlueprintDesignElementIndex elements = await BlueprintDesignElementIndex.LoadAsync(
                protocolVersions,
                kernelTenant,
                amendedVersionId,
                comparedBaseline is { } baselineId ? ProtocolVersionId.FromGuid(baselineId) : null,
                cancellationToken).ConfigureAwait(false);

            simulationResultHash = simulation.ResultHash;
            structuralDiffCount = simulation.StructuralDiff.Count;
            maskedDependentsCount = CountMaskedDependents(simulation.Dependents);
            affectedParticipantCount = simulation.OperationalImpact?.AffectedParticipantCount;
            reconsentParticipantCount = simulation.OperationalImpact?.ReconsentParticipantCount;

            if (simulation.Masked.Count > 0 || simulation.OperationalImpact is { Hidden.MoreExist: true })
            {
                risks.Add(BlueprintEvidenceRisk.EvidenceMasked);
            }

            if (request.ValidAt < evaluatedAt || request.KnownAt < evaluatedAt)
            {
                risks.Add(BlueprintEvidenceRisk.HistoricalView);
            }

            BlueprintEvidenceRisk.AddFrom(simulation, risks);
            ApplySimulationFindings(simulation, elements, affectedVisits, affectedForms, affectedChecks, regressedRules);

            // A first version amends nothing, and Kernel has no impact to compute for it.
            if (amendmentImpact is not null && comparedBaseline is not null)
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
                        risks.Add(BlueprintEvidenceRisk.EvidenceMasked);
                    }

                    BlueprintEvidenceRisk.AddFrom(lineageImpact, risks);
                    ApplyAmendmentImpactFindings(lineageImpact, elements, affectedVisits, affectedForms);
                }
            }

            if (maskedDependentsCount > 0)
            {
                risks.Add(BlueprintEvidenceRisk.EvidenceMasked);
            }

            if (request.SaveSimulationReport)
            {
                if (risks.Contains(BlueprintEvidenceRisk.EvidenceMasked))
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

        return new BlueprintAmendmentEvaluation(
            AffectedVisits: [.. affectedVisits.OrderBy(static v => v, StringComparer.Ordinal)],
            AffectedForms: [.. affectedForms.OrderBy(static f => f, StringComparer.Ordinal)],
            AffectedEditChecks: [.. affectedChecks.OrderBy(static r => r, StringComparer.Ordinal)],
            RegressedRuleIds: [.. regressedRules.OrderBy(static r => r, StringComparer.Ordinal)],
            EvidenceRiskReasons: [.. risks],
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
        BlueprintDesignElementIndex elements,
        HashSet<string> affectedVisits,
        HashSet<string> affectedForms,
        HashSet<string> affectedChecks,
        HashSet<string> regressedRules)
    {
        foreach (ScheduleChange scheduleChange in simulation.ScheduleChanges)
        {
            affectedVisits.Add(scheduleChange.ActivityId);
        }

        foreach (ElementChange elementChange in simulation.StructuralDiff)
        {
            AddAffectedElement(elementChange.ElementId, elementChange.InstanceType, elements, affectedVisits, affectedForms);
        }

        if (simulation.ValidationDelta is null)
        {
            return;
        }

        foreach (SimulatedValidationFinding opening in simulation.ValidationDelta.Opening)
        {
            affectedChecks.Add(opening.RuleId);
            regressedRules.Add(opening.RuleId);
            if (!string.IsNullOrWhiteSpace(opening.Dataset))
            {
                affectedForms.Add(opening.Dataset);
            }
        }

        foreach (SimulatedValidationFinding resolving in simulation.ValidationDelta.Resolving)
        {
            affectedChecks.Add(resolving.RuleId);
        }
    }

    private static void ApplyAmendmentImpactFindings(
        AmendmentImpact impact,
        BlueprintDesignElementIndex elements,
        HashSet<string> affectedVisits,
        HashSet<string> affectedForms)
    {
        foreach (string elementId in impact.Schedule?.ImpactedElements ?? [])
        {
            if (!AddAffectedElement(elementId, null, elements, affectedVisits, affectedForms))
            {
                // A schedule directive names an element the designs do not type; keep it visible with the visits.
                affectedVisits.Add(elementId);
            }
        }

        foreach (ElementChange change in impact.ChangedElements)
        {
            AddAffectedElement(change.ElementId, change.InstanceType, elements, affectedVisits, affectedForms);
        }
    }

    /// <summary>Lists one changed element with the visits or the forms, and says whether it was either.</summary>
    private static bool AddAffectedElement(
        string elementId,
        string? instanceType,
        BlueprintDesignElementIndex elements,
        HashSet<string> affectedVisits,
        HashSet<string> affectedForms)
    {
        if (elements.IsForm(elementId)
            || string.Equals(instanceType, "CollectionSpec", StringComparison.OrdinalIgnoreCase)
            || string.Equals(instanceType, "CollectionItem", StringComparison.OrdinalIgnoreCase))
        {
            affectedForms.Add(elementId);
            return true;
        }

        if (elements.IsVisit(elementId)
            || string.Equals(instanceType, "PlannedActivity", StringComparison.OrdinalIgnoreCase)
            || string.Equals(instanceType, "Epoch", StringComparison.OrdinalIgnoreCase))
        {
            affectedVisits.Add(elementId);
            return true;
        }

        return false;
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
