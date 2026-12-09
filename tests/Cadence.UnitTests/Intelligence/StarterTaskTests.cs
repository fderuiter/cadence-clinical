using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Host.Intelligence;
using Cadence.Kernel.References;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Endpoints;
using Cadence.Modules.Intelligence.Tasks.Starter;
using Cadence.Modules.Intelligence.Tools;
using Cadence.Security.Authentication;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Intelligence;

/// <summary>
/// The governed starter tasks (ADR-2630 §4.3, ADR-2631), the auditor's ledger view and the host's proposal gateway.
/// </summary>
public sealed class StarterTaskTests
{
    private static readonly string StudyRef = new NodeRef(NodeKinds.Study, IntelligenceWorld.Study.Id).ToString();

    /// <summary>Every starter task is complete enough to be qualified and never runs above Draft.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public void EveryStarterTask_IsCompleteAndProposesOnly()
    {
        StarterTasks.All.Should().HaveCountGreaterThanOrEqualTo(2);
        foreach (var task in StarterTasks.All)
        {
            task.Problems().Should().BeEmpty($"{task.Key} must be qualifiable");
            task.Level.Should().Be(AutonomyLevel.Draft);
            task.ApproverRole.Should().NotBeNullOrWhiteSpace();
            task.Tools.Should().NotBeEmpty().And.NotContain(KernelToolNames.Simulate);
            StarterTasks.Profiles.Should().ContainSingle(p => p.TaskKey == task.Key);
        }
    }

    /// <summary>Each pinned evaluation set ships embedded in the module and matches its pinned id, version and hash.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public void EveryPinnedEvaluationSet_IsEmbeddedAndHashVerified()
    {
        StarterTasks.EvaluationSetResources.Should().HaveCount(StarterTasks.All.Count)
            .And.OnlyContain(n => n.EndsWith(StarterTasks.EvaluationSetResourceSuffix, StringComparison.Ordinal));
        foreach (var task in StarterTasks.All)
        {
            var loaded = StarterTasks.LoadEvaluationSet(task);
            loaded.Errors.Should().BeEmpty($"{task.Key}'s set must load and match its pin");
            loaded.Set!.Cases.Should().NotBeEmpty();
        }
    }

    /// <summary>A starter task may only propose an Execute capability a person carries out; never Approve.</summary>
    [Fact]
    [KernelRule("K-AI-1")]
    [GxPRequirement("PRD-SYS-051")]
    public void StarterTaskProfiles_RequestOnlyOneExecuteCapability()
    {
        foreach (var profile in StarterTasks.Profiles)
        {
            profile.ProposableCapabilities.Should().ContainSingle()
                .Which.Should().BeOneOf("observation.query", "validation_finding.classify");
        }
    }

    /// <summary>The tenant-wide ledger view is refused to anyone without an auditor role.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public async Task TheAuditView_IsRefusedToNonAuditors()
    {
        var audit = new RecordingAudit();

        var result = await AgentRunEndpoints.ListAuditRunsCoreAsync(
            IntelligenceWorld.Tenant, null, null, null, Caller("crc"), audit, TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        audit.Queries.Should().BeEmpty();
    }

    /// <summary>An auditor reads the tenant's runs, narrowed by task and study.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public async Task TheAuditView_AnswersAuditors()
    {
        var audit = new RecordingAudit();

        var result = await AgentRunEndpoints.ListAuditRunsCoreAsync(
            IntelligenceWorld.Tenant, StarterTasks.QueryDraft, StudyRef, 10, Caller("auditor"), audit,
            TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<Ok<IReadOnlyList<AgentRunAuditResponse>>>();
        audit.Queries.Should().ContainSingle().Which.Should().Be(
            new AgentRunAuditQuery(StarterTasks.QueryDraft, StudyRef, 10));
    }

    /// <summary>The host gateway refuses a proposal for another tenant or without a model id (a non-agent principal cannot be constructed).</summary>
    [Fact]
    [KernelRule("K-AI-6")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task TheHostGateway_RefusesProposalsOutsideTheRun()
    {
        var gateway = new KernelAgentProposalGateway(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
        var principal = IntelligenceWorld.Principal();
        var command = new Propose(
            principal.Tenant,
            new ProposalId(Guid.NewGuid()),
            new StudyId(IntelligenceWorld.Study.Id),
            "Ask the site to confirm potassium.",
            new ArtifactVersionId(Guid.NewGuid()),
            [],
            null,
            ["observation.query"],
            IntelligenceWorld.Now.AddDays(7),
            "fake-balanced",
            "key",
            "reason");

        var otherTenant = await gateway.ProposeAsync(principal, command with { TenantId = new TenantId(Guid.NewGuid()) }, TestContext.Current.CancellationToken);
        var noModel = await gateway.ProposeAsync(principal, command with { ModelId = null }, TestContext.Current.CancellationToken);
        otherTenant.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        noModel.Error!.Code.Should().Be(KernelErrors.CommandInvalid.Code);
    }

    private static DefaultHttpContext Caller(string role) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(CadenceClaimTypes.Subject, "reviewer@cadence.test"), new Claim(ClaimTypes.Role, role)], "test")),
    };

    private sealed class RecordingAudit : IAgentRunAudit
    {
        public List<AgentRunAuditQuery> Queries { get; } = [];

        public Task<IReadOnlyList<AgentRun>> RunsAsync(TenantId tenant, AgentRunAuditQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            return Task.FromResult<IReadOnlyList<AgentRun>>([]);
        }
    }
}
