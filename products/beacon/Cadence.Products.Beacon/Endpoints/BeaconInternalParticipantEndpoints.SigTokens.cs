using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Security;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Cadence.Products.Beacon.Endpoints;

public static partial class BeaconInternalParticipantEndpoints
{
    private const int MaxSigTokenBatchSize = 16;
    private const int MaxSigTokenIdLength = 96;
    private const string ParticipantSigTokenPrefix = "participant-sig:";
    private const string ParticipantSigAppliedPrefix = "participant-sig-applied:";

    private static bool IsValidSigTokenId(string? tokenId, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(tokenId))
        {
            normalized = string.Empty;
            return false;
        }

        string trimmed = tokenId.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxSigTokenIdLength)
        {
            normalized = string.Empty;
            return false;
        }

        foreach (char c in trimmed)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c > 0x7E)
            {
                normalized = string.Empty;
                return false;
            }
        }

        normalized = trimmed;
        return true;
    }

    private static async Task<(bool Accepted, string TokenId, IResult? FailureResult)> TryConsumeAppliedSigTokenAsync(
        HttpContext httpContext,
        ClinicalTenantId tenantId,
        IGxPSingleUseTokenStore sigTokenUseStore,
        IClock clock,
        string missingDetail,
        CancellationToken cancellationToken)
    {
        string? rawTokenId = BeaconInternalEdgeContext.ResolveVerifiedSigTokenId(httpContext);
        if (!IsValidSigTokenId(rawTokenId, out string tokenId))
        {
            return (false, string.Empty, TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: missingDetail));
        }

        string appliedKey = $"{ParticipantSigAppliedPrefix}{tenantId.Value:D}:{tokenId}";
        DateTimeOffset retainUntil = clock.UtcNow + BeaconInternalEdgeProtocol.SigTokenMaxRetention;
        bool firstUse = await sigTokenUseStore
            .TryRecordFirstUseAsync(appliedKey, retainUntil, cancellationToken)
            .ConfigureAwait(false);
        if (!firstUse)
        {
            return (false, string.Empty, TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "Step-up signature token has already been applied to a host mutation.",
                extensions: new Dictionary<string, object?> { ["error"] = "REAUTHENTICATION_REQUIRED" }));
        }

        return (true, tokenId, null);
    }

    private static async Task<IResult> ConsumeSigTokensAsync(
        [FromBody] EdgeSigTokenConsumeRequest request,
        [FromServices] IGxPSingleUseTokenStore sigTokenUseStore,
        [FromServices] IClock clock,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out _, out _))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        if (request.Uses is null || request.Uses.Count == 0 || request.Uses.Count > MaxSigTokenBatchSize)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "INVALID_SIG_TOKEN_BATCH",
                detail: $"Signature token consumption requires between 1 and {MaxSigTokenBatchSize} token entries.");
        }

        DateTimeOffset now = clock.UtcNow;
        DateTimeOffset minRetainUntil = now - BeaconInternalEdgeProtocol.MaxClockSkew;
        DateTimeOffset maxRetainUntil = now + BeaconInternalEdgeProtocol.SigTokenMaxRetention;
        var prefixedUses = new List<(string TokenId, DateTimeOffset RetainUntil)>(request.Uses.Count);
        foreach (EdgeSigTokenConsumeItem item in request.Uses)
        {
            if (string.IsNullOrWhiteSpace(item.TokenId))
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "INVALID_SIG_TOKEN_ID",
                    detail: "Signature token identifier must be non-empty.");
            }

            string trimmedTokenId = item.TokenId.Trim();
            if (trimmedTokenId.Length > MaxSigTokenIdLength)
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "INVALID_SIG_TOKEN_ID",
                    detail: $"Signature token identifier must not exceed {MaxSigTokenIdLength} characters.");
            }

            if (item.RetainUntil < minRetainUntil || item.RetainUntil > maxRetainUntil)
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "INVALID_SIG_TOKEN_RETENTION",
                    detail: $"Signature token retain_until must be within clock skew and no more than {(int)BeaconInternalEdgeProtocol.SigTokenMaxRetention.TotalSeconds} seconds ahead.");
            }

            DateTimeOffset effectiveRetainUntil = item.RetainUntil <= now
                ? now + TimeSpan.FromSeconds(5)
                : item.RetainUntil;

            prefixedUses.Add((ParticipantSigTokenPrefix + trimmedTokenId, effectiveRetainUntil));
        }

        bool recorded = await sigTokenUseStore
            .TryRecordFirstUseBatchAsync(prefixedUses, cancellationToken)
            .ConfigureAwait(false);
        if (!recorded)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "SIG_TOKEN_REPLAYED",
                detail: "Signature token has already been consumed.");
        }

        return TypedResults.Ok(new { consumed = prefixedUses.Count });
    }
}
