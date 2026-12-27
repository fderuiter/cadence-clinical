using System;
using System.Collections.Generic;

using Cadence.Kernel;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Validation;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.Products.Blueprint.UnitTests;

/// <summary>
/// Each finding, and each missing finding, that must keep an amendment from being reported as preserving evidence.
/// </summary>
public sealed class BlueprintEvidenceRiskTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Named changes to a complete simulation whose only finding is an added element.</summary>
    public static TheoryData<string, string> Findings => new()
    {
        { "operational impact missing", BlueprintEvidenceRisk.AssessmentIncomplete },
        { "projection changes missing", BlueprintEvidenceRisk.AssessmentIncomplete },
        { "validation delta missing", BlueprintEvidenceRisk.AssessmentIncomplete },
        { "dependents missing", BlueprintEvidenceRisk.AssessmentIncomplete },
        { "dependents truncated", BlueprintEvidenceRisk.AssessmentIncomplete },
        { "observation depends", BlueprintEvidenceRisk.CollectedEvidenceAffected },
        { "collected form depends", BlueprintEvidenceRisk.CollectedEvidenceAffected },
        { "element removed", BlueprintEvidenceRisk.ElementRemoved },
        { "activity unscheduled", BlueprintEvidenceRisk.ElementRemoved },
        { "design gap", BlueprintEvidenceRisk.DesignGap },
        { "projected record changed", BlueprintEvidenceRisk.ProjectionAffected },
        { "projected record removed", BlueprintEvidenceRisk.ProjectionAffected },
        { "validation error opened", BlueprintEvidenceRisk.ValidationErrorOpened },
    };

    [Theory]
    [MemberData(nameof(Findings))]
    [KernelRule("K-PROT-2")]
    public void AddFrom_NamesTheReasonEvidenceIsNotPreserved(string finding, string expected)
    {
        var risks = new SortedSet<string>(StringComparer.Ordinal);

        BlueprintEvidenceRisk.AddFrom(Apply(finding, CompleteAndHarmless()), risks);

        risks.Should().Equal(expected);
    }

    [Fact]
    [KernelRule("K-PROT-2")]
    public void AddFrom_CompleteComparisonThatOnlyAdds_GivesNoReason()
    {
        SimulationResult harmless = CompleteAndHarmless() with
        {
            ProjectionChanges = [new ProjectionDatasetChange("VS", AddedCount: 2, RemovedCount: 0, ChangedCount: 0, [])],
            ValidationDelta = new ValidationDeltaSummary([Finding(ValidationSeverity.Warning)], [Finding(ValidationSeverity.Error)], 3),
            Dependents = Dependents("effectivity"),
        };
        var risks = new SortedSet<string>(StringComparer.Ordinal);

        BlueprintEvidenceRisk.AddFrom(harmless, risks);

        risks.Should().BeEmpty();
    }

    private static SimulationResult Apply(string finding, SimulationResult result) => finding switch
    {
        "operational impact missing" => result with { OperationalImpact = null },
        "projection changes missing" => result with { ProjectionChanges = null },
        "validation delta missing" => result with { ValidationDelta = null },
        "dependents missing" => result with { Dependents = null },
        "dependents truncated" => result with { Dependents = Dependents(kind: null) with { Truncated = true } },
        "observation depends" => result with { Dependents = Dependents(NodeKinds.Observation) },
        "collected form depends" => result with { Dependents = Dependents(NodeKinds.CollectionInstance) },
        "element removed" => result with { StructuralDiff = [new ElementChange("ACT_VITALS", null, ElementChangeKind.Removed, [])] },
        "activity unscheduled" => result with { ScheduleChanges = [new ScheduleChange("SAI_1", ElementChangeKind.Removed, null, null)] },
        "design gap" => result with
        {
            MatrixGaps = [new MatrixGapFinding("design", MatrixGapKind.IchM11Violation, MatrixGapSeverity.Error, "/arms", "No arm.", "Add one.")],
        },
        "projected record changed" => result with { ProjectionChanges = [new ProjectionDatasetChange("VS", 0, 0, 1, [])] },
        "projected record removed" => result with { ProjectionChanges = [new ProjectionDatasetChange("VS", 0, 1, 0, [])] },
        "validation error opened" => result with { ValidationDelta = new ValidationDeltaSummary([Finding(ValidationSeverity.Error)], [], 0) },
        _ => throw new ArgumentOutOfRangeException(nameof(finding), finding, "Unknown finding."),
    };

    private static SimulationResult CompleteAndHarmless()
    {
        NodeRef version = NodeRef.For(ProtocolVersionId.New(), 1);
        return new SimulationResult(
            Scope: NodeRef.For(StudyId.New()),
            AsOf: new SimulationAsOf(Now, Now),
            Candidate: new CandidateSummary(CandidateKind.ProtocolVersion, version, NodeRef.For(ProtocolVersionId.New(), 3), "sha256:a", "sha256:b"),
            EngineVersions: [],
            InputHash: "sha256:in",
            ResultHash: "sha256:out",
            StructuralDiff: [new ElementChange("ACT_TEMP", null, ElementChangeKind.Added, [])],
            ScheduleChanges: [],
            Masked: [],
            Dependents: Dependents(kind: null),
            MatrixGaps: [new MatrixGapFinding("SAI_1", MatrixGapKind.UnlinkedEndpoint, MatrixGapSeverity.Warning, "/purpose", "No purpose.", "Add one.")],
            OperationalImpact: new OperationalImpactSummary(1, 0, 1, 0, 0, [], HiddenObjects.None),
            ProjectionChanges: [],
            ValidationDelta: new ValidationDeltaSummary([], [], 0));
    }

    private static DependentsReport Dependents(string? kind) => new(
        "protocol_version:base",
        Depth: 10,
        ValidAt: Now,
        KnownAt: Now,
        Groups: kind is null ? [] : [new DependentGroup(kind, 1, [])],
        Total: kind is null ? 0 : 1,
        Truncated: false);

    private static SimulatedValidationFinding Finding(ValidationSeverity severity) =>
        new("EC-1", 1, severity, default, "VS", "AMD-001", "Out of range.");
}
