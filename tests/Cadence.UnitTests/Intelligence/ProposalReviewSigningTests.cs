using System;
using System.Text;
using System.Text.Json;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Host.Intelligence;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Grounding.PlanStore;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

using Xunit;

namespace Cadence.UnitTests.Intelligence;

/// <summary>
/// The pieces a reviewer signs over (ADR-2633 §4.7, ADR-2489 §4.2): a proposal approval names its meaning and the hash
/// the signer reviewed and is bound to one canonical route; the host stores only plan bytes that hash to the plan's
/// hash, under ids derived from the run; and quoted values read as a person would read them.
/// </summary>
public sealed class ProposalReviewSigningTests
{
    private static readonly ProposalId Proposal = ProposalId.FromGuid(Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b"));

    /// <summary>A step-up token is bound to the canonical approval route, whatever spelling of the NodeRef the caller used.</summary>
    [Fact(DisplayName = "ProposalApproval_ActionPath_IsCanonical")]
    public void ProposalApprovalActionPathIsCanonical()
    {
        var canonical = NodeRef.For(Proposal).ToString();

        KernelProposalApprovalEndpoints.ApproveProposalAction(canonical)
            .Should().Be($"/api/v1/kernel/proposals/{canonical}/approval");
        KernelProposalApprovalEndpoints.ApproveProposalAction("not-a-ref")
            .Should().Be("/api/v1/kernel/proposals/not-a-ref/approval");
        KernelProposalApprovalEndpoints.ApproveProposalSemanticAction.Should().Be("kernel.proposal.approve");
    }

    /// <summary>
    /// The signer states the meaning Approved and the hash they reviewed: a missing or other meaning, or a missing hash,
    /// is refused before anything is signed (21 CFR 11.50).
    /// </summary>
    [Theory(DisplayName = "ProposalApproval_Request_NeedsMeaningApprovedAndTheReviewedHash")]
    [InlineData(null, "sha256:abc", "Signature meaning required")]
    [InlineData("Reviewed", "sha256:abc", "Signature meaning required")]
    [InlineData("Approved", null, "Content hash required")]
    [InlineData("approved", " ", "Content hash required")]
    [InlineData("approved", "sha256:abc", null)]
    [GxPRequirement("PRD-SYS-051")]
    public void ProposalApprovalRequestNeedsMeaningApprovedAndTheReviewedHash(string? meaning, string? hash, string? refusal)
    {
        var problem = KernelProposalApprovalEndpoints.RequestProblem(new KernelApproveProposalRequest(meaning, hash));

        if (refusal is null)
        {
            problem.Should().BeNull();
            return;
        }

        problem.Should().BeOfType<ProblemHttpResult>().Which.ProblemDetails.Should().BeEquivalentTo(
            new { Title = refusal, Status = StatusCodes.Status400BadRequest });
        KernelProposalApprovalEndpoints.RequestProblem(null).Should().NotBeNull();
    }

    /// <summary>
    /// The host stores only agent plans whose bytes hash to the plan's hash, in the plan media type and within the size
    /// limit; ids derived from one run are stable and differ between runs and tenants.
    /// </summary>
    [Fact(DisplayName = "PlanStore_AcceptsOnlyHashedAgentPlans_UnderStableRunIds")]
    [GxPRequirement("PRD-SYS-051")]
    public void PlanStoreAcceptsOnlyHashedAgentPlansUnderStableRunIds()
    {
        var bytes = Encoding.UTF8.GetBytes("{\"schema\":\"cadence.agent-plan/1\"}");
        var hash = ContentHash.OfBytes(bytes);

        KernelPlanArtifactStore.Problem(new PlanContent(bytes, hash, PlanDocument.MediaType)).Should().BeNull();
        KernelPlanArtifactStore.Problem(new PlanContent(bytes, ContentHash.OfBytes([1, 2, 3]), PlanDocument.MediaType))
            .Should().Contain("do not hash");
        KernelPlanArtifactStore.Problem(new PlanContent(bytes, hash, "application/json")).Should().Contain("Only");
        KernelPlanArtifactStore.Problem(new PlanContent([], ContentHash.OfBytes([]), PlanDocument.MediaType)).Should().Contain("bytes");
        var tooLarge = new byte[AgentPlan.MaxBytes + 1];
        KernelPlanArtifactStore.Problem(new PlanContent(tooLarge, ContentHash.OfBytes(tooLarge), PlanDocument.MediaType)).Should().Contain("bytes");

        var tenant = TenantId.New();
        var run = Guid.NewGuid();
        KernelPlanArtifactStore.Derive(tenant, run, "version").Should().Be(KernelPlanArtifactStore.Derive(tenant, run, "version"));
        KernelPlanArtifactStore.Derive(tenant, run, "version").Should().NotBe(KernelPlanArtifactStore.Derive(tenant, run, "artifact"));
        KernelPlanArtifactStore.Derive(tenant, run, "version").Should().NotBe(KernelPlanArtifactStore.Derive(TenantId.New(), run, "version"));
        KernelPlanArtifactStore.Derive(tenant, run, "version").Should().NotBe(KernelPlanArtifactStore.Derive(tenant, Guid.NewGuid(), "version"));
        AgentPlan.StorageRefFor(ArtifactVersionId.FromGuid(run)).Should().Be($"intelligence-plan:{run:D}");
    }

    /// <summary>A quoted value reads as text, as a number, or as a value with its unit; anything else stays JSON.</summary>
    [Theory(DisplayName = "PlanView_DisplaysQuotedValuesAsAPersonReadsThem")]
    [InlineData("\"Hemolysed sample\"", "Hemolysed sample")]
    [InlineData("5.9", "5.9")]
    [InlineData("true", "true")]
    [InlineData("{\"value\":5.9,\"unit\":\"mmol/L\"}", "5.9 mmol/L")]
    [InlineData("{\"value\":\"positive\"}", "positive")]
    [InlineData("[1,2]", "[1,2]")]
    [InlineData("null", null)]
    public void PlanViewDisplaysQuotedValuesAsAPersonReadsThem(string json, string? expected)
    {
        using var document = JsonDocument.Parse(json);
        AgentPlanView.Display(document.RootElement).Should().Be(expected);
    }
}
