using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Api;

/// <summary>
/// Authorized general change-evidence retrieval endpoint (<c>GET /api/v1/kernel/evidence/audit</c>) exposing readable
/// hash-chained <c>AuditEntryRecord</c> fields within a caller's permitted scope and closed <c>[from, to]</c> window
/// without shortening underlying retention (CORE-FEAT-743, CORE-AMB-708).
/// </summary>
internal static class KernelEvidenceAuditEndpoints
{
    internal static void Map(RouteGroupBuilder reads)
    {
        reads.MapGet("/evidence/audit", ReadAsync)
            .WithName("KernelAuditEvidence")
            .WithSummary("Reads hash-chained change evidence within an authorized scope and time window.")
            .WithDescription("Returns readable change evidence (actor, delegated client, event/recording times, aggregate version, changes, reason for change, outcome, and audit-chain hashes) within [from, to]. Out-of-scope or blinded objects reveal zero restricted identifiers, fields, or counts, and query windows never shorten retention.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        KernelAuditCheckpointEndpoints.Map(reads);
        KernelLegalHoldEndpoints.Map(reads);
    }

    internal static async Task<Results<Ok<KernelAuditEvidencePageResponse>, ProblemHttpResult>> ReadAsync(
        [FromQuery] string? scope,
        [FromQuery] string? actor,
        [FromQuery(Name = "delegated_client")] string? delegatedClient,
        [FromQuery] string? outcome,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery(Name = "after_sequence")] long? afterSequence,
        [FromQuery] int? limit,
        HttpContext context,
        IKernelNavigator navigator,
        INodeVisibility visibility,
        IAuditEvidenceReader reader,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        if (scope is not null && KernelStudyLookup.ValidateScopeOrStudyCodeSyntax(scope) is { } invalidScope)
        {
            return invalidScope;
        }

        if (from is not null && to is not null && from > to)
        {
            return KernelProblems.BadRequest("Invalid time window", "from must be earlier than or equal to to.");
        }

        var pageSize = limit ?? 50;
        if (pageSize is < 1 or > AuditEvidenceQuery.MaxLimit)
        {
            return KernelProblems.BadRequest("Invalid limit", $"limit must be between 1 and {AuditEvidenceQuery.MaxLimit}.");
        }

        if (afterSequence is < 0)
        {
            return KernelProblems.BadRequest("Invalid cursor", "after_sequence must be non-negative.");
        }

        if (currentActor.Actor is null)
        {
            return TypedResults.Problem(
                title: "No accountable reader",
                detail: "Audit evidence is read by a named reader, and your sign-in names no accountable person.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var tenant = KernelRequestTenant.Get(context);
        var (scopeRef, gate, scopeProblem) = await ResolveEvidenceGateAsync(tenant, scope, context, navigator, cancellationToken).ConfigureAwait(false);
        if (scopeProblem is not null)
        {
            return scopeProblem;
        }

        var masks = await KernelReadMasking
            .MaskAsync(visibility, currentActor, tenant, [gate, gate.Unversioned()], cancellationToken)
            .ConfigureAwait(false);
        if ((masks.For(gate) ?? masks.For(gate.Unversioned())) is not null)
        {
            // Zero-leak refusal: do not disclose whether the scope exists or why it is restricted.
            return KernelProblems.NotVisible("The requested evidence scope is not visible under your current authority.");
        }

        var page = await reader.ReadAsync(
            tenant,
            new AuditEvidenceQuery(scopeRef, actor, delegatedClient, outcome, from, to, afterSequence, pageSize),
            cancellationToken).ConfigureAwait(false);

        KernelAuditCheckpointResponse? latestCheckpoint = null;
        if (context.RequestServices.GetService<IAuditCheckpointReader>() is { } checkpointReader)
        {
            AuditCheckpointEnvelope? envelope = await checkpointReader
                .GetLatestAsync(tenant, cancellationToken)
                .ConfigureAwait(false);
            if (envelope is not null)
            {
                latestCheckpoint = KernelAuditCheckpointResponse.From(envelope);
            }
        }

        return TypedResults.Ok(KernelAuditEvidencePageResponse.From(page, latestCheckpoint));
    }

    private static async Task<(NodeRef? ScopeRef, NodeRef Gate, ProblemHttpResult? Problem)> ResolveEvidenceGateAsync(
        TenantId tenant,
        string? scope,
        HttpContext context,
        IKernelNavigator navigator,
        CancellationToken cancellationToken)
    {
        if (scope is null)
        {
            return (null, NodeRef.For(tenant), null);
        }

        var (resolvedScope, scopeProblem) = await KernelStudyLookup
            .ResolveScopeOrStudyCodeAsync(tenant, scope, context, navigator, cancellationToken)
            .ConfigureAwait(false);
        return scopeProblem is not null
            ? (null, NodeRef.For(tenant), scopeProblem)
            : (resolvedScope.ScopeRef, resolvedScope.PinnedRef, null);
    }
}

/// <summary>Page of readable hash-chained audit evidence with optional latest signed checkpoint summary.</summary>
public sealed record KernelAuditEvidencePageResponse(
    IReadOnlyList<KernelAuditEvidenceEntryResponse> Entries,
    long? NextSequence,
    KernelAuditCheckpointResponse? LatestCheckpoint = null)
{
    internal static KernelAuditEvidencePageResponse From(
        AuditEvidencePage page,
        KernelAuditCheckpointResponse? latestCheckpoint = null) =>
        new([.. page.Entries.Select(KernelAuditEvidenceEntryResponse.From)], page.NextSequence, latestCheckpoint);
}

/// <summary>One readable hash-chained audit evidence entry.</summary>
public sealed record KernelAuditEvidenceEntryResponse(
    Guid Id, long Sequence, DateTimeOffset RecordedAt, DateTimeOffset? OccurredValid,
    string ActorId, string? DelegatedClientId, string Action, string Outcome,
    string? AggregateType, string? AggregateId, long? AggregateVersion,
    string ReasonForChange, Guid ActivityId, string Changes,
    string PredecessorHash, string Hash, string HashVersion)
{
    internal static KernelAuditEvidenceEntryResponse From(AuditEvidenceEntry entry) =>
        new(
            entry.Id, entry.Sequence, entry.RecordedAt, entry.OccurredValid,
            entry.ActorId, entry.DelegatedClientId, entry.Action, entry.Outcome,
            entry.AggregateType, entry.AggregateId, entry.AggregateVersion,
            entry.ReasonForChange, entry.ActivityId, entry.Changes,
            entry.PredecessorHash, entry.Hash, entry.HashVersion);
}
