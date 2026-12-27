using System;
using System.Collections.Generic;

using Cadence.Kernel.Simulation;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Which Kernel versions an amendment assessment is about: the amended version to analyze, and the versions that
/// promoted builds of this study carry under the baseline and target labels in the request.
/// </summary>
/// <param name="KernelProtocolVersionId">The amended version, or null when the amended build was not promoted.</param>
/// <param name="BaselineKernelVersionIds">Kernel versions promoted under the baseline label; empty when there are none.</param>
/// <param name="TargetKernelVersionIds">Kernel versions promoted under the target label; empty when there are none.</param>
internal sealed record BlueprintAmendmentScope(
    Guid? KernelProtocolVersionId,
    IReadOnlySet<Guid> BaselineKernelVersionIds,
    IReadOnlySet<Guid> TargetKernelVersionIds)
{
    /// <summary>
    /// Checks that Kernel compared the versions the request names. A label that belongs to another version is refused,
    /// because the report would describe a comparison nobody made; a label no promoted build carries cannot be checked
    /// and is recorded as a risk.
    /// </summary>
    /// <returns>The version Kernel compared against, or null when there is none it can disclose.</returns>
    public Guid? VerifyComparison(SimulationResult simulation, string baselineVersion, string targetVersion, ISet<string> risks)
    {
        if (TargetKernelVersionIds.Count == 0)
        {
            risks.Add(BlueprintEvidenceRisk.TargetUnverified);
        }
        else if (KernelProtocolVersionId is not { } target || !TargetKernelVersionIds.Contains(target))
        {
            throw Mismatch("BLUEPRINT.AMENDMENT_TARGET_MISMATCH", $"Target version '{targetVersion}' was promoted to a different Kernel protocol version than the one requested.");
        }

        if (simulation.Candidate.BaseVersion?.Id is not { } comparedBaseline)
        {
            risks.Add(BlueprintEvidenceRisk.NoBaseline);
            return null;
        }

        if (BaselineKernelVersionIds.Count == 0)
        {
            risks.Add(BlueprintEvidenceRisk.BaselineUnverified);
        }
        else if (!BaselineKernelVersionIds.Contains(comparedBaseline))
        {
            throw Mismatch("BLUEPRINT.AMENDMENT_BASELINE_MISMATCH", $"Target version '{targetVersion}' does not amend baseline version '{baselineVersion}'. Name the version it was forked from.");
        }

        return comparedBaseline;
    }

    /// <summary>A refusal for a request whose labels and identifiers name different versions.</summary>
    public static BlueprintSimulationException Mismatch(string code, string message) =>
        new(code, StatusCodes.Status422UnprocessableEntity, message);
}
