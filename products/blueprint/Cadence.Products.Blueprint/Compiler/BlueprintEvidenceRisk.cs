using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel.Lineage;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Validation;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Why an amendment cannot be reported as preserving the evidence already collected. The reasons are recorded in the
/// assessment's Merkle audit entry; an assessment with none of them is the only one that reports preservation.
/// </summary>
internal static class BlueprintEvidenceRisk
{
    /// <summary>No Kernel version of the amended protocol was compared, so nothing collected was examined.</summary>
    public const string NotAssessed = "not_assessed";

    /// <summary>The assessment was saved before these reasons were recorded, so its verdict followed a weaker rule.</summary>
    public const string EarlierRule = "earlier_rule";

    /// <summary>The amended version is a first version, or its parent may not be disclosed.</summary>
    public const string NoBaseline = "no_baseline";

    /// <summary>No promoted build carries the baseline label, so the version compared may not be the one named.</summary>
    public const string BaselineUnverified = "baseline_unverified";

    /// <summary>No promoted build carries the target label, so the version compared may not be the one named.</summary>
    public const string TargetUnverified = "target_unverified";

    /// <summary>The comparison was asked for as of an earlier time, so later evidence was left out.</summary>
    public const string HistoricalView = "historical_view";

    /// <summary>The comparison came back without a section that would show affected evidence.</summary>
    public const string AssessmentIncomplete = "assessment_incomplete";

    /// <summary>The caller may not see part of what the amendment affects.</summary>
    public const string EvidenceMasked = "evidence_masked";

    /// <summary>The request drops a visit the baseline had.</summary>
    public const string VisitRemoved = "visit_removed";

    /// <summary>The request drops a form the baseline had.</summary>
    public const string FormRemoved = "form_removed";

    /// <summary>The amended design drops an element or a scheduled activity.</summary>
    public const string ElementRemoved = "element_removed";

    /// <summary>A form or value already collected depends on an element the amendment changes or removes.</summary>
    public const string CollectedEvidenceAffected = "collected_evidence_affected";

    /// <summary>The amended design has a structural gap that Kernel reports as an error.</summary>
    public const string DesignGap = "design_gap";

    /// <summary>Dataset records built from collected data are changed or removed.</summary>
    public const string ProjectionAffected = "projection_affected";

    /// <summary>Collected data that passed now fails a validation rule with error severity.</summary>
    public const string ValidationErrorOpened = "validation_error_opened";

    /// <summary>An edit check no longer behaves as expected.</summary>
    public const string EditCheckRegressed = "edit_check_regressed";

    /// <summary>Adds the reasons a Kernel simulation gives.</summary>
    public static void AddFrom(SimulationResult simulation, ISet<string> risks)
    {
        if (simulation.ScheduleChanges.Any(static c => c.Change == ElementChangeKind.Removed))
        {
            risks.Add(ElementRemoved);
        }

        AddFrom(simulation.StructuralDiff, risks);
        AddFrom(simulation.Dependents, risks);

        // Dependents are absent, by design, when the two versions are identical.
        if (simulation.OperationalImpact is null
            || simulation.ProjectionChanges is null
            || simulation.ValidationDelta is null
            || (simulation.Dependents is null && simulation.StructuralDiff.Count > 0))
        {
            risks.Add(AssessmentIncomplete);
        }

        if (simulation.MatrixGaps is { } gaps && gaps.Any(static g => g.Severity == MatrixGapSeverity.Error))
        {
            risks.Add(DesignGap);
        }

        if (simulation.ProjectionChanges is { } projected && projected.Any(static c => c.RemovedCount > 0 || c.ChangedCount > 0))
        {
            risks.Add(ProjectionAffected);
        }

        if (simulation.ValidationDelta is { } delta && delta.Opening.Any(static f => f.Severity == ValidationSeverity.Error))
        {
            risks.Add(ValidationErrorOpened);
        }
    }

    /// <summary>Adds the reasons Kernel's lineage impact gives.</summary>
    public static void AddFrom(AmendmentImpact impact, ISet<string> risks)
    {
        AddFrom(impact.ChangedElements, risks);
        AddFrom(impact.Dependents, risks);
    }

    private static void AddFrom(IReadOnlyList<ElementChange> changes, ISet<string> risks)
    {
        if (changes.Any(static c => c.Change == ElementChangeKind.Removed))
        {
            risks.Add(ElementRemoved);
        }
    }

    /// <summary>
    /// Kernel walks from the baseline only into the elements the amendment changes or removes, so a collected form or
    /// value in the walk is one whose definition the amendment touches (K-PROT-2).
    /// </summary>
    private static void AddFrom(DependentsReport? dependents, ISet<string> risks)
    {
        if (dependents is null)
        {
            return;
        }

        if (dependents.Truncated)
        {
            risks.Add(AssessmentIncomplete);
        }

        if (dependents.Groups.Any(static g => g.Count > 0
            && (string.Equals(g.Kind, NodeKinds.Observation, StringComparison.Ordinal)
                || string.Equals(g.Kind, NodeKinds.CollectionInstance, StringComparison.Ordinal))))
        {
            risks.Add(CollectedEvidenceAffected);
        }
    }
}
