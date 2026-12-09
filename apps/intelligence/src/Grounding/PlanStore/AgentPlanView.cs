using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Tools;
using Cadence.Modules.Intelligence.Tools.Kernel;

namespace Cadence.Modules.Intelligence.Grounding.PlanStore;

/// <summary>
/// Builds what a reviewer reads of a stored plan (ADR-2633 §4.7, K-AI-4): the bytes are hashed again as read, every
/// cited, quoted and affected object is masked and titled for the reader, and dropped items appear by reason and
/// position only. An object the reader may not see keeps its place with its mask and no title (ADR-2471). Nothing
/// names the run, the agent or the requester beyond the NodeRefs the plan cites.
/// </summary>
internal static class AgentPlanView
{
    /// <summary>The reviewer's view of <paramref name="plan"/>, masked and titled for <paramref name="reader"/>.</summary>
    public static async Task<AgentPlanResponse> BuildAsync(
        AgentPlan plan,
        Actor reader,
        INodeVisibility visibility,
        IKernelNavigator navigator,
        ITaskConfigurationCatalog catalog,
        CancellationToken cancellationToken)
    {
        var planRef = NodeRef.For(plan.ArtifactVersionId).ToString();
        var verified = plan.HashVerifies();
        if (Parse(plan.Content) is not { } document)
        {
            return new AgentPlanResponse(planRef, plan.ContentHash, verified, plan.MediaType, null, null, null, [], [], [], [], []);
        }

        var nodes = document.Claims.SelectMany(c => c.Citations.Concat(c.Values.Select(v => v.Node)))
            .Concat(document.Affected)
            .Select(text => NodeRef.TryParse(text, out var node) ? node : null)
            .OfType<NodeRef>()
            .Distinct()
            .ToList();
        var masks = nodes.Count == 0
            ? new Dictionary<NodeRef, MaskReason>()
            : await visibility.MaskAsync(plan.TenantId, reader, nodes, cancellationToken).ConfigureAwait(false);
        var visible = nodes.Where(n => !masks.ContainsKey(n)).ToList();
        var titles = visible.Count == 0
            ? new Dictionary<NodeRef, NodeSummary>()
            : await navigator.ResolveManyAsync(plan.TenantId, visible, cancellationToken).ConfigureAwait(false);

        AgentPlanNodeResponse Node(string text)
        {
            if (!NodeRef.TryParse(text, out var node))
            {
                return new AgentPlanNodeResponse(null, null, null, ToolNodes.MaskName(MaskReason.NotPermitted));
            }

            return masks.TryGetValue(node, out var mask)
                ? new AgentPlanNodeResponse(node.ToString(), node.Kind, null, ToolNodes.MaskName(mask))
                : new AgentPlanNodeResponse(node.ToString(), node.Kind, titles.GetValueOrDefault(node.Unversioned())?.Title, null);
        }

        AgentPlanValueResponse Value(PlanValue value)
        {
            var node = Node(value.Node);
            return new AgentPlanValueResponse(node.Ref, node.Mask is null ? Display(value.Value) : null, node.Mask);
        }

        var configuration = document.Configuration;
        var risk = catalog.Find(configuration.Id, configuration.Version)?.Credibility?.RiskClass;
        return new AgentPlanResponse(
            planRef,
            plan.ContentHash,
            verified,
            plan.MediaType,
            document.Schema,
            new AgentPlanHeaderResponse(
                configuration.Id,
                configuration.Version,
                configuration.ContentHash,
                risk?.ToString(),
                document.Model.Id,
                document.CreatedAt),
            document.Intent,
            [.. document.Claims.Select(c => new AgentPlanClaimResponse(c.Text, [.. c.Citations.Select(Node)], [.. c.Values.Select(Value)]))],
            [.. document.Affected.Select(Node)],
            document.RequestedCapabilities,
            [.. document.Dropped.Select(d => new AgentPlanDroppedResponse(Snake(d.Kind.ToString()), d.Index, Snake(d.Reason.ToString())))],
            [.. document.ToolCalls.Select(t => new AgentPlanToolCallResponse(t.Tool, t.ErrorCode, t.StartedAt, t.FinishedAt))]);
    }

    /// <summary>The plan document in <paramref name="utf8"/>, or null when the bytes are not one.</summary>
    internal static PlanDocument? Parse(byte[] utf8)
    {
        try
        {
            return JsonSerializer.Deserialize(utf8, IntelligenceToolsJsonContext.Default.PlanDocument);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A quoted value as a reviewer reads it: text as is, a value with its unit, anything else as JSON.</summary>
    internal static string? Display(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        JsonValueKind.Object when value.TryGetProperty("value", out var inner) && inner.ValueKind is not JsonValueKind.Object and not JsonValueKind.Array =>
            value.TryGetProperty("unit", out var unit) && unit.ValueKind == JsonValueKind.String
                ? string.Create(CultureInfo.InvariantCulture, $"{Display(inner)} {unit.GetString()}")
                : Display(inner),
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        _ => value.GetRawText(),
    };

    private static string Snake(string pascal)
    {
        var text = new StringBuilder(pascal.Length + 4);
        for (var i = 0; i < pascal.Length; i++)
        {
            if (char.IsUpper(pascal[i]) && i > 0)
            {
                text.Append('_');
            }

            text.Append(char.ToLowerInvariant(pascal[i]));
        }

        return text.ToString();
    }
}

/// <summary>A stored agent plan as a reviewer reads it (<c>GET /api/v1/ai/plans/{planRef}</c>).</summary>
/// <param name="PlanRef">The plan's artifact version, as a NodeRef.</param>
/// <param name="ContentHash">The hash the plan was stored and registered with; an approval signs the proposal over it.</param>
/// <param name="HashVerified">True when the stored bytes, read now, still hash to <paramref name="ContentHash"/>.</param>
/// <param name="MediaType">The plan's media type.</param>
/// <param name="Schema">The plan document schema, or null when the bytes are not a plan document.</param>
/// <param name="Header">The task configuration version and model that produced it (K-AI-5).</param>
/// <param name="Intent">What the plan would achieve.</param>
/// <param name="Claims">The verified claims with their citations and quoted values.</param>
/// <param name="Affected">The objects the plan would change or depends on.</param>
/// <param name="RequestedCapabilities">The capabilities a person would use to execute it.</param>
/// <param name="Dropped">The items the citation verifier dropped, by kind, position and reason only.</param>
/// <param name="ToolCalls">The tool calls the run made.</param>
public sealed record AgentPlanResponse(
    string PlanRef,
    string ContentHash,
    bool HashVerified,
    string MediaType,
    string? Schema,
    AgentPlanHeaderResponse? Header,
    string? Intent,
    IReadOnlyList<AgentPlanClaimResponse> Claims,
    IReadOnlyList<AgentPlanNodeResponse> Affected,
    IReadOnlyList<string> RequestedCapabilities,
    IReadOnlyList<AgentPlanDroppedResponse> Dropped,
    IReadOnlyList<AgentPlanToolCallResponse> ToolCalls);

/// <summary>What produced a plan.</summary>
/// <param name="TaskKey">The task configuration's key.</param>
/// <param name="TaskVersion">The task configuration version.</param>
/// <param name="ConfigurationHash">The task configuration version's content hash.</param>
/// <param name="RiskClass">The configuration's model risk class (Low, Medium or High), or null when it is unknown here.</param>
/// <param name="ModelId">The model that produced the output.</param>
/// <param name="CreatedAt">When the plan was written.</param>
public sealed record AgentPlanHeaderResponse(
    string TaskKey, int TaskVersion, string ConfigurationHash, string? RiskClass, string ModelId, DateTimeOffset CreatedAt);

/// <summary>A verified claim.</summary>
/// <param name="Text">The claim.</param>
/// <param name="Citations">The objects it cites, titled or masked for the reader.</param>
/// <param name="Values">The values it quotes.</param>
public sealed record AgentPlanClaimResponse(string Text, IReadOnlyList<AgentPlanNodeResponse> Citations, IReadOnlyList<AgentPlanValueResponse> Values);

/// <summary>An object a plan names. When the reader may not see it, it keeps its place with its mask and no title.</summary>
/// <param name="Ref">The object, as a NodeRef.</param>
/// <param name="Kind">The object's kind.</param>
/// <param name="Title">The object's title, or null when masked or unknown.</param>
/// <param name="Mask">Why the reader may not see it (<c>not_permitted</c>, <c>blinded</c> or <c>identity_vault</c>), or null.</param>
public sealed record AgentPlanNodeResponse(string? Ref, string? Kind, string? Title, string? Mask);

/// <summary>A quoted value.</summary>
/// <param name="Ref">The object it was read from, as a NodeRef.</param>
/// <param name="Display">The value as the run was shown it, or null when the reader may not see the object.</param>
/// <param name="Mask">Why the reader may not see the object, or null.</param>
public sealed record AgentPlanValueResponse(string? Ref, string? Display, string? Mask);

/// <summary>An item the verifier dropped, without its text.</summary>
/// <param name="Kind">claim or affected.</param>
/// <param name="Index">Its position in the agent's output.</param>
/// <param name="Reason">Why it was dropped, in snake_case.</param>
public sealed record AgentPlanDroppedResponse(string Kind, int Index, string Reason);

/// <summary>A tool call the run made.</summary>
/// <param name="Tool">The tool's name.</param>
/// <param name="ErrorCode">The error code it returned, or null.</param>
/// <param name="StartedAt">When it started.</param>
/// <param name="FinishedAt">When it finished.</param>
public sealed record AgentPlanToolCallResponse(string Tool, string? ErrorCode, DateTimeOffset StartedAt, DateTimeOffset FinishedAt);
