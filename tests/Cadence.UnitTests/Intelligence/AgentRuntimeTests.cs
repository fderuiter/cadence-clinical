using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Infrastructure.Models;
using Cadence.Modules.Intelligence.Infrastructure.Tasks;
using Cadence.Modules.Intelligence.Tasks.Starter;
using Cadence.Modules.Intelligence.Tools;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace Cadence.UnitTests.Intelligence;

/// <summary>
/// The governed interactive agent runtime (ADR-2630 §4.2, ADR-2633): a qualified starter task runs a bounded tool loop
/// as the agent for one person, governance is read again before every turn, and the only write is one kernel Proposal.
/// </summary>
public sealed class AgentRuntimeTests
{
    private static readonly TaskConfiguration QueryDraft = StarterTasks.All.Single(t => t.Key == StarterTasks.QueryDraft) with
    {
        Provider = FakeChatClient.ProviderName,
    };

    private readonly IntelligenceWorld _world = new();
    private readonly RuntimeLedger _ledger = new();
    private readonly LedgerSender _sender = new();
    private readonly FakePlanStore _plans = new();
    private readonly FakeProposalGateway _gateway = new();

    /// <summary>A grounded run writes exactly one Proposal, as the agent acting for the requester, and nothing else.</summary>
    [Fact]
    [KernelRule("K-AI-1")]
    [KernelRule("K-AI-5")]
    [KernelRule("K-AI-6")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AQualifiedStarterTask_ProposesOnce_AsTheAgentForTheRequester()
    {
        var model = new ScriptedModel(ReadPotassiumThenPropose);

        var result = await Runner(model).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.Outcome.Should().Be(AgentRunOutcome.Proposed, result.Value.Reason);
        result.Value.ProposalRef.Should().StartWith("proposal:");
        result.Value.Configuration.Should().Be(QueryDraft.Ref);
        result.Value.ToolCalls.Should().Be(1);
        var (principal, propose) = _gateway.Sent.Should().ContainSingle().Subject;
        principal.Requester.Should().Be(IntelligenceWorld.Requester);
        principal.Agent.Kind.Should().Be(ActorKind.AutomationAgent);
        propose.ModelId.Should().Be("fake-balanced");
        propose.RequestedCapabilities.Should().Equal("observation.query");
        _plans.Stored.Should().ContainSingle();
        _sender.Sent.Select(c => c.GetType()).Should().Equal(typeof(StartAgentRun), typeof(CompleteAgentRun));
        _sender.Sent.OfType<CompleteAgentRun>().Single().Succeeded.Should().BeTrue();
    }

    /// <summary>A kill switch that is off refuses the run before anything is recorded or any model is called.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AKillSwitch_RefusesTheRunBeforeTheModelIsCalled()
    {
        _ledger.Switch(AgentControl.AllTasks, enabled: false);
        var model = new ScriptedModel(ReadPotassiumThenPropose);

        var result = await Runner(model).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Error.Should().Be(IntelligenceErrors.AgentDisabled);
        model.Calls.Should().Be(0);
        _sender.Sent.Should().BeEmpty();
        _gateway.Sent.Should().BeEmpty();
    }

    /// <summary>A kill switch flipped while the run is in progress halts it at its next turn; nothing is proposed.</summary>
    [Fact]
    [KernelRule("K-AI-1")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AKillSwitchFlippedMidRun_HaltsAtTheNextTurn_AndProposesNothing()
    {
        var model = new ScriptedModel((call, messages) =>
        {
            _ledger.Switch(QueryDraft.Key, enabled: false);
            return ReadPotassiumThenPropose(call, messages);
        });

        var result = await Runner(model).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Value!.Outcome.Should().Be(AgentRunOutcome.Halted);
        result.Value.Status.Should().Be(AgentRunStatus.Failed);
        model.Calls.Should().Be(1, "the second turn is refused before the model is asked");
        _gateway.Sent.Should().BeEmpty();
        _plans.Stored.Should().BeEmpty();
        _sender.Sent.OfType<CompleteAgentRun>().Single().Succeeded.Should().BeFalse();
    }

    /// <summary>A monthly budget spent by the run itself halts it before the next turn.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public async Task ABudgetSpentDuringTheRun_HaltsItBeforeTheNextTurn()
    {
        var control = AgentControl.For(IntelligenceWorld.Tenant, AgentControl.AllTasks);
        control.Set(true, monthlyTokenLimit: 10);
        _ledger.Controls.Add(control);
        var model = new ScriptedModel(ReadPotassiumThenPropose);

        var result = await Runner(model).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Value!.Outcome.Should().Be(AgentRunOutcome.Halted);
        _gateway.Sent.Should().BeEmpty();
    }

    /// <summary>A study the requester may not see is refused: the agent reads no wider than the person it acts for.</summary>
    [Fact]
    [KernelRule("K-AI-3")]
    [KernelRule("K-AI-6")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AStudyHiddenFromTheRequester_IsRefused()
    {
        _world.Visibility.Hide(IntelligenceWorld.Requester, IntelligenceWorld.Study);
        var model = new ScriptedModel(ReadPotassiumThenPropose);

        var result = await Runner(model).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Error.Should().Be(AgentRuntimeErrors.StudyNotVisible);
        model.Calls.Should().Be(0);
        _sender.Sent.Should().BeEmpty();
    }

    /// <summary>
    /// An observation hidden from the requester comes back masked, so a claim citing it is dropped and the run proposes
    /// nothing: the agent's grants are bounded by the person's.
    /// </summary>
    [Fact]
    [KernelRule("K-AI-4")]
    [KernelRule("K-AI-6")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AnObjectHiddenFromTheRequester_CannotBeCitedIntoAProposal()
    {
        _world.Visibility.Hide(IntelligenceWorld.Requester, IntelligenceWorld.Potassium);
        var model = new ScriptedModel((call, _) => call == 1
            ? ToolCall(KernelToolNames.GetNode, IntelligenceWorld.Potassium)
            : Final(Proposal("""{ "type": "quantity", "value": 6.2, "unit": "mmol/L" }""")));

        var result = await Runner(model).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Value!.Outcome.Should().Be(AgentRunOutcome.NotGrounded);
        _gateway.Sent.Should().BeEmpty();
        _plans.Stored.Should().BeEmpty();
    }

    /// <summary>A task the tenant has not qualified does not run (ADR-2631).</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AnUnqualifiedTask_IsRefused()
    {
        var model = new ScriptedModel(ReadPotassiumThenPropose);

        var result = await Runner(model, qualify: false).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Error!.Code.Should().Be(IntelligenceErrors.ConfigurationUnqualified.Code);
        model.Calls.Should().Be(0);
    }

    /// <summary>A proposal asking for a capability outside the task's profile is not written.</summary>
    [Fact]
    [KernelRule("K-AI-1")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task ACapabilityOutsideTheTaskProfile_IsNotProposed()
    {
        var model = new ScriptedModel((call, messages) => call == 1
            ? ToolCall(KernelToolNames.GetNode, IntelligenceWorld.Potassium)
            : Final(Proposal(ShownValue(messages), capability: "observation.correct")));

        var result = await Runner(model).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Value!.Outcome.Should().Be(AgentRunOutcome.InvalidOutput);
        result.Value.Reason.Should().Contain("observation.correct");
        _gateway.Sent.Should().BeEmpty();
    }

    /// <summary>An abstention succeeds as a run and proposes nothing.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AnAbstention_SucceedsWithoutAProposal()
    {
        var model = new ScriptedModel((_, _) => Final("""{ "abstain": "No range rule applies to this value." }"""));

        var result = await Runner(model).RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Value!.Outcome.Should().Be(AgentRunOutcome.Abstained);
        result.Value.Status.Should().Be(AgentRunStatus.Succeeded);
        _gateway.Sent.Should().BeEmpty();
    }

    /// <summary>A model that never ends is stopped at the turn limit.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AModelThatNeverAnswers_StopsAtTheTurnLimit()
    {
        var model = new ScriptedModel((_, _) => ToolCall(KernelToolNames.GetNode, IntelligenceWorld.Potassium));

        var result = await Runner(model, options: InteractiveAgentOptions.Default with { MaxTurns = 3 })
            .RunAsync(Request(), TestContext.Current.CancellationToken);

        result.Value!.Outcome.Should().Be(AgentRunOutcome.LimitReached);
        model.Calls.Should().Be(3);
        _gateway.Sent.Should().BeEmpty();
    }

    private static InteractiveAgentRequest Request() => new(
        IntelligenceWorld.Tenant,
        IntelligenceWorld.Requester,
        QueryDraft.Key,
        new StudyId(IntelligenceWorld.Study.Id),
        "Draft a query for the potassium result if it needs one.",
        "run-key-1",
        "Draft a data query");

    private static ChatResponse ReadPotassiumThenPropose(int call, IList<ChatMessage> messages) => call == 1
        ? ToolCall(KernelToolNames.GetNode, IntelligenceWorld.Potassium)
        : Final(Proposal(ShownValue(messages)));

    private static string Proposal(string shownValue, string capability = "observation.query") => $$"""
        {
          "intent": "Ask the site to confirm the potassium result: it is outside the expected range.",
          "claims": [
            { "text": "Potassium is 6.2 mmol/L.", "citations": ["{{IntelligenceWorld.Potassium}}"], "values": [{ "node": "{{IntelligenceWorld.Potassium}}", "value": {{shownValue}} }] }
          ],
          "affected": ["{{IntelligenceWorld.Potassium}}"],
          "requestedCapabilities": ["{{capability}}"]
        }
        """;

    /// <summary>The observation value exactly as the get_node tool returned it to the model.</summary>
    private static string ShownValue(IList<ChatMessage> messages)
    {
        var result = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Last().Result;
        var element = result is JsonElement json ? json : JsonSerializer.SerializeToElement(result);
        return element.GetProperty("data").GetProperty("observation").GetProperty("value").GetRawText();
    }

    private static ChatResponse ToolCall(string tool, NodeRef node) =>
        new(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(Guid.NewGuid().ToString("N"), tool, new Dictionary<string, object?> { ["node"] = node.ToString() })]))
        {
            Usage = new UsageDetails { InputTokenCount = 40, OutputTokenCount = 10 },
        };

    private static ChatResponse Final(string text) =>
        new(new ChatMessage(ChatRole.Assistant, text)) { Usage = new UsageDetails { InputTokenCount = 60, OutputTokenCount = 30 } };

    private InteractiveAgentRunner Runner(IChatClient model, bool qualify = true, InteractiveAgentOptions? options = null)
    {
        if (qualify)
        {
            _ledger.Qualifications.Add(TaskQualification.Qualify(
                IntelligenceWorld.Tenant,
                QueryDraft,
                new EvaluationEvidence("eval-run-1", "sha256:" + new string('b', 64), "sha256:" + new string('a', 64), "{}"),
                Guid.NewGuid(),
                "dm-lead",
                _world.Clock.UtcNow));
        }

        var scope = _world.Services().CreateScope().ServiceProvider;
        var provider = new ChatClientModelProvider(
            FakeChatClient.ProviderName, model, new Dictionary<string, string> { ["balanced"] = "fake-balanced" }, new Dictionary<string, ModelPrice>());
        return new InteractiveAgentRunner(
            new RegisteredTaskConfigurations([QueryDraft]),
            new ModelProviderRegistry([provider]),
            new ProviderRunChatClientFactory(),
            _ledger,
            _sender,
            _world.Clock,
            options ?? InteractiveAgentOptions.Default,
            StarterTasks.Profiles,
            NullLogger<InteractiveAgentRunner>.Instance,
            scope.GetRequiredService<AgentToolCatalog>(),
            scope.GetRequiredService<IAgentVisibility>(),
            _plans,
            _gateway);
    }

    /// <summary>A model that answers each call with the script's response for that call number (1-based).</summary>
    private sealed class ScriptedModel(Func<int, IList<ChatMessage>, ChatResponse> script) : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(script(++Calls, [.. messages]));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    /// <summary>Accepts only the ledger commands, so any other write the runtime tried would fail the test.</summary>
    private sealed class LedgerSender : IKernelCommandSender
    {
        public List<ICommand> Sent { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command, CommandMetadata? metadata = null, CancellationToken cancellationToken = default)
        {
            Sent.Add(command);
            object result = command switch
            {
                StartAgentRun start => CommandResult<Guid>.Success(start.RunId),
                CompleteAgentRun complete => CommandResult<AgentRunStatus>.Success(complete.Succeeded ? AgentRunStatus.Succeeded : AgentRunStatus.Failed),
                _ => throw new InvalidOperationException($"The runtime may not send {command.GetType().Name}."),
            };
            return Task.FromResult((CommandResult<TResult>)result);
        }
    }

    /// <summary>An in-memory ledger read fresh on every call, so a switch flipped mid-run is seen at the next turn.</summary>
    private sealed class RuntimeLedger : IAgentLedger
    {
        public List<AgentControl> Controls { get; } = [];

        public List<TaskQualification> Qualifications { get; } = [];

        public void Switch(string scope, bool enabled)
        {
            var control = Controls.FirstOrDefault(c => c.Scope == scope);
            if (control is null)
            {
                control = AgentControl.For(IntelligenceWorld.Tenant, scope);
                Controls.Add(control);
            }

            control.Set(enabled, control.MonthlyTokenLimit);
        }

        public Task<IReadOnlyList<TaskQualification>> QualificationsAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TaskQualification>>([.. Qualifications]);

        public Task<IReadOnlyList<AgentControl>> ControlsAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentControl>>([.. Controls]);

        public Task<long> TokensUsedAsync(TenantId tenant, string? taskKey, DateTimeOffset since, CancellationToken cancellationToken) =>
            Task.FromResult(0L);

        public Task<IReadOnlyList<AgentRun>> RunsAsync(TenantId tenant, string requestedBy, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentRun>>([]);

        public Task<AgentRun?> FindRunAsync(TenantId tenant, Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentRun?>(null);
    }
}
