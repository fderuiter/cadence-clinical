using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

using Cadence.Kernel.References;
using Cadence.Modules.Intelligence.Evaluation.Checks;
using Cadence.Modules.Intelligence.Tools;

namespace Cadence.Modules.Intelligence.Grounding;

/// <summary>
/// Checks a run's output against what the run read (ADR-2633 §4.6, K-AI-4). A claim survives only when it cites at
/// least one object, every citation is an object the run was shown, every cited observation has a verified quoted value,
/// every value it quotes is exactly the value the run was shown for that object, and every number in its prose appears in
/// its verified quoted values. Affected objects survive only when the run read them. Everything else is dropped with its
/// reason, before a person sees it. It checks provenance, not meaning.
/// </summary>
public static partial class CitationVerifier
{
    /// <summary>Verifies <paramref name="output"/> against <paramref name="readSet"/>.</summary>
    public static GroundedOutput Verify(AgentRunOutput output, RunReadSet readSet)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(readSet);
        var dropped = new List<DroppedItem>();
        var kept = new List<GroundedClaim>();

        for (var index = 0; index < output.Claims.Count; index++)
        {
            var claim = output.Claims[index];
            if (CheckClaim(claim, readSet) is { } failure)
            {
                dropped.Add(new DroppedItem(DroppedItemKind.Claim, index, claim.Text, failure.Reason, failure.Detail));
                continue;
            }

            kept.Add(new GroundedClaim(
                claim.Text,
                [.. claim.Citations.Select(NodeRef.Parse).Distinct()],
                [.. (claim.Values ?? []).Select(v => new GroundedValue(NodeRef.Parse(v.Node), ValueFingerprint.Of(v.Value)!))]));
        }

        var affected = new List<NodeRef>();
        for (var index = 0; index < output.Affected.Count; index++)
        {
            var text = output.Affected[index];
            if (!NodeRef.TryParse(text, out var node))
            {
                dropped.Add(new DroppedItem(DroppedItemKind.Affected, index, text, DropReason.CitationInvalid, "Not a NodeRef."));
            }
            else if (!readSet.HasRead(node))
            {
                dropped.Add(new DroppedItem(DroppedItemKind.Affected, index, text, DropReason.AffectedNotRead, "The run never read this object."));
            }
            else if (!affected.Contains(node))
            {
                affected.Add(node);
            }
        }

        return new GroundedOutput(output.Intent, kept, affected, dropped);
    }

    private static (DropReason Reason, string Detail)? CheckClaim(AgentClaim claim, RunReadSet readSet)
    {
        if (string.IsNullOrWhiteSpace(claim.Text))
        {
            return (DropReason.Empty, "The claim has no text.");
        }

        if (claim.Citations is not { Count: > 0 })
        {
            return (DropReason.Uncited, "The claim cites nothing.");
        }

        var citedNodes = new List<NodeRef>(claim.Citations.Count);
        foreach (var citation in claim.Citations)
        {
            if (!NodeRef.TryParse(citation, out var node))
            {
                return (DropReason.CitationInvalid, $"'{citation}' is not a NodeRef.");
            }

            if (node.Version is null && readSet.HasMultipleVersions(node))
            {
                return (DropReason.CitationNotRead, $"Multiple versions of {citation} were read; pin an explicit @version.");
            }

            if (!readSet.HasRead(node))
            {
                return (DropReason.CitationNotRead, $"The run never read {citation}.");
            }

            citedNodes.Add(node);
        }

        var verifiedValueNodes = new List<NodeRef>();
        var verifiedNumbers = new List<decimal>();
        foreach (var value in claim.Values ?? [])
        {
            if (!NodeRef.TryParse(value.Node, out var valueNode))
            {
                return (DropReason.CitationInvalid, $"'{value.Node}' is not a NodeRef.");
            }

            if (valueNode.Version is null && readSet.HasMultipleVersions(valueNode))
            {
                return (DropReason.CitationNotRead, $"Multiple versions of {value.Node} were read; pin an explicit @version.");
            }

            var matchingCitation = citedNodes.FirstOrDefault(cited => MatchesNodeVersion(cited, valueNode));
            if (matchingCitation is null)
            {
                return (DropReason.ValueNotCited, $"The value of {value.Node} is quoted but the claim does not cite it.");
            }

            var lookupNode = valueNode.Version is not null ? valueNode : matchingCitation;
            if (readSet.ValueOf(lookupNode) is not { } shown || !readSet.HasRead(lookupNode))
            {
                return (DropReason.ValueNotRead, $"The run was never shown a value for {value.Node}.");
            }

            if (ValueFingerprint.Of(value.Value) is not { } quoted || !string.Equals(quoted, shown, StringComparison.Ordinal))
            {
                return (DropReason.ValueMismatch, $"The value quoted for {value.Node} is not the value the run was shown.");
            }

            verifiedValueNodes.Add(lookupNode);
            CollectNumbers(value.Value, verifiedNumbers);
        }

        foreach (var cited in citedNodes)
        {
            if (cited.Kind != NodeKinds.Observation)
            {
                continue;
            }

            if (readSet.ValueOf(cited) is null)
            {
                return (DropReason.ValueNotRead, $"The run was never shown a value for {cited}.");
            }

            if (!verifiedValueNodes.Exists(v => MatchesNodeVersion(cited, v)))
            {
                return (DropReason.ValueMismatch, $"The claim cites observation {cited} without quoting its value.");
            }
        }

        var proseWithoutRefs = StripCanonicalNodeRefs(claim.Text);
        var ungroundedNumbers = DeterministicChecks.NumbersIn(proseWithoutRefs)
            .Where(number => !verifiedNumbers.Exists(verified => verified == number))
            .Distinct()
            .Select(number => number.ToString(CultureInfo.InvariantCulture))
            .ToList();
        if (ungroundedNumbers.Count > 0)
        {
            return (DropReason.ValueMismatch, $"The claim prose states number(s) ({string.Join(", ", ungroundedNumbers)}) not backed by a verified quoted value.");
        }

        return null;
    }

    private static bool MatchesNodeVersion(NodeRef left, NodeRef right) =>
        string.Equals(left.Kind, right.Kind, StringComparison.Ordinal)
        && left.Id == right.Id
        && (left.Version is null || right.Version is null || left.Version == right.Version);

    private static string StripCanonicalNodeRefs(string text) =>
        CandidateNodeRefPattern().Replace(text, static match => NodeRef.TryParse(match.Value, out _) ? " " : match.Value);

    private static void CollectNumbers(JsonElement element, List<decimal> numbers)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                if (element.TryGetDecimal(out var dec))
                {
                    numbers.Add(dec);
                }
                else if (element.TryGetDouble(out var dbl) && double.IsFinite(dbl) && dbl >= (double)decimal.MinValue && dbl <= (double)decimal.MaxValue)
                {
                    numbers.Add((decimal)dbl);
                }

                break;
            case JsonValueKind.String:
                if (element.GetString() is { } text)
                {
                    numbers.AddRange(DeterministicChecks.NumbersIn(text));
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectNumbers(item, numbers);
                }

                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    CollectNumbers(property.Value, numbers);
                }

                break;
        }
    }

    [GeneratedRegex(@"(?<![a-zA-Z0-9_])[a-z][a-z0-9_]*:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(?:@[0-9]+)?(?![a-zA-Z0-9_])", RegexOptions.CultureInvariant)]
    private static partial Regex CandidateNodeRefPattern();
}

/// <summary>Why the verifier dropped an item.</summary>
public enum DropReason
{
    /// <summary>The claim has no text.</summary>
    Empty,

    /// <summary>The claim cites nothing.</summary>
    Uncited,

    /// <summary>A citation or affected object is not a well-formed NodeRef.</summary>
    CitationInvalid,

    /// <summary>The claim cites an object the run did not read (or read at a different version).</summary>
    CitationNotRead,

    /// <summary>A quoted value belongs to an object the claim does not cite.</summary>
    ValueNotCited,

    /// <summary>A quoted value belongs to an object whose value the run was never shown.</summary>
    ValueNotRead,

    /// <summary>A quoted value differs from the value the run was shown: a fabricated or altered value.</summary>
    ValueMismatch,

    /// <summary>An affected object the run did not read.</summary>
    AffectedNotRead,
}

/// <summary>Whether a dropped item was a claim or an affected object.</summary>
public enum DroppedItemKind
{
    /// <summary>A claim, with its citations and values.</summary>
    Claim,

    /// <summary>An object the output named as affected.</summary>
    Affected,
}

/// <summary>An item the verifier dropped, kept for the reviewer and the ledger.</summary>
/// <param name="Kind">Whether it was a claim or an affected object.</param>
/// <param name="Index">Its position in the model's output.</param>
/// <param name="Text">The claim text or the affected reference, as the model wrote it.</param>
/// <param name="Reason">Why it was dropped.</param>
/// <param name="Detail">The reason, in a sentence.</param>
public sealed record DroppedItem(DroppedItemKind Kind, int Index, string Text, DropReason Reason, string Detail);

/// <summary>A value that survived: the object and the fingerprint (<see cref="ValueFingerprint"/>) of the value the run was shown.</summary>
public sealed record GroundedValue(NodeRef Node, string Fingerprint);

/// <summary>A claim that survived verification.</summary>
public sealed record GroundedClaim(string Text, IReadOnlyList<NodeRef> Citations, IReadOnlyList<GroundedValue> Values);

/// <summary>A run's output after verification: what survived and what was dropped.</summary>
public sealed record GroundedOutput(string Intent, IReadOnlyList<GroundedClaim> Claims, IReadOnlyList<NodeRef> Affected, IReadOnlyList<DroppedItem> Dropped)
{
    /// <summary>True when at least one claim survived.</summary>
    public bool IsGrounded => Claims.Count > 0;
}
