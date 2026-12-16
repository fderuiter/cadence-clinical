using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Platform.Host;

/// <summary>
/// Authorized, tenant-scoped Core HTTP read and tamper-verification endpoints over
/// <c>core.electronic_signature_receipts</c> (<c>WORK-NFR-710</c>).
/// </summary>
internal static class CoreSignatureReceiptEndpoints
{
    public static IEndpointRouteBuilder MapCoreSignatureReceiptEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/core/signatures")
            .WithTags("Core Signatures");

        group.MapGet("/receipts", ListReceiptsAsync)
            .WithName("ListCoreSignatureReceipts")
            .WithSummary("Lists tenant-scoped 21 CFR Part 11 electronic signature receipts with bounded filtering.")
            .Produces<CoreSignatureReceiptsPageResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .RequireGxPCapability("core.audit.verify");

        group.MapGet("/receipts/{signatureId:guid}/verify", VerifyReceiptAsync)
            .WithName("VerifyCoreSignatureReceipt")
            .WithSummary("Verifies keyed HMAC-SHA256 integrity of a persisted 21 CFR Part 11 signature receipt.")
            .Produces<CoreSignatureReceiptVerificationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireGxPCapability("core.audit.verify");

        return endpoints;
    }

    private static async Task<IResult> ListReceiptsAsync(
        HttpContext httpContext,
        IGxPScopeGuard scopeGuard,
        IGxPSignatureReceiptStore receiptStore,
        IGxPESignatureService signatureService,
        [FromQuery(Name = "target_entity")] string? targetEntity,
        [FromQuery(Name = "target_entity_key")] string? targetEntityKey,
        [FromQuery(Name = "signer_id")] string? signerId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        if (from is not null && to is not null && from > to)
        {
            return TypedResults.Problem(
                title: "Invalid time window",
                detail: "Query parameter 'from' must be earlier than or equal to 'to'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        int requestedLimit = limit ?? GxPSignatureReceiptQuery.DefaultLimit;
        if (requestedLimit is < 1 or > GxPSignatureReceiptQuery.MaxLimit)
        {
            return TypedResults.Problem(
                title: "Invalid limit",
                detail: $"Query parameter 'limit' must be between 1 and {GxPSignatureReceiptQuery.MaxLimit}.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        var query = new GxPSignatureReceiptQuery(
            TargetEntity: targetEntity,
            TargetEntityKey: targetEntityKey,
            SignerId: signerId,
            FromUtc: from,
            ToUtc: to,
            Limit: requestedLimit);

        IReadOnlyList<GxPSignatureReceipt> receipts = await receiptStore
            .ListAsync(caller.TenantId, query, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<CoreSignatureReceiptDto> items = receipts
            .Where(static r => !IsBlindedAllocationEntity(r.TargetEntity))
            .Select(r => ToDto(r, signatureService.Verify(r, r.RecordDigest, r.TargetRevision)))
            .ToList();

        return TypedResults.Ok(new CoreSignatureReceiptsPageResponse(
            Items: items,
            TotalCount: items.Count,
            Limit: requestedLimit));
    }

    private static async Task<IResult> VerifyReceiptAsync(
        Guid signatureId,
        HttpContext httpContext,
        IGxPScopeGuard scopeGuard,
        IGxPSignatureReceiptStore receiptStore,
        IGxPESignatureService signatureService,
        IGxPClock clock,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        GxPSignatureReceipt? receipt = await receiptStore
            .GetAsync(signatureId, cancellationToken)
            .ConfigureAwait(false);

        if (receipt is null
            || receipt.TenantId != caller.TenantId
            || IsBlindedAllocationEntity(receipt.TargetEntity))
        {
            return TypedResults.Problem(
                title: "Signature receipt not found",
                detail: "No electronic signature receipt matching the requested identifier was found in the caller's tenant.",
                statusCode: StatusCodes.Status404NotFound);
        }

        bool verified = signatureService.Verify(receipt, receipt.RecordDigest, receipt.TargetRevision);
        string status = verified ? "verified" : "tampered";
        string? failureReason = verified
            ? null
            : "Keyed HMAC-SHA256 signature receipt verification failed; persisted receipt fields do not match the bound signature hash.";

        return TypedResults.Ok(new CoreSignatureReceiptVerificationResponse(
            SignatureId: receipt.SignatureId,
            Verified: verified,
            Status: status,
            SignerId: receipt.SignerId,
            SignerDisplayName: receipt.SignerDisplayName,
            Intent: receipt.Intent,
            TargetEntity: receipt.TargetEntity,
            TargetEntityKey: receipt.TargetEntityKey,
            TargetRevision: receipt.TargetRevision,
            RecordDigest: receipt.RecordDigest,
            SignatureHash: receipt.SignatureHash,
            KeyId: receipt.KeyId,
            SignedAtUtc: receipt.SignedAtUtc,
            VerifiedAtUtc: clock.UtcNow,
            FailureReason: failureReason));
    }

    private static bool IsBlindedAllocationEntity(string targetEntity) =>
        targetEntity.StartsWith("allocate", StringComparison.OrdinalIgnoreCase)
        || targetEntity.Contains("TreatmentArm", StringComparison.OrdinalIgnoreCase)
        || targetEntity.Contains("RandomizationScheme", StringComparison.OrdinalIgnoreCase);

    private static CoreSignatureReceiptDto ToDto(GxPSignatureReceipt receipt, bool verified) =>
        new(
            SignatureId: receipt.SignatureId,
            SignerId: receipt.SignerId,
            SignerDisplayName: receipt.SignerDisplayName,
            Intent: receipt.Intent,
            TargetEntity: receipt.TargetEntity,
            TargetEntityKey: receipt.TargetEntityKey,
            TargetRevision: receipt.TargetRevision,
            RecordDigest: receipt.RecordDigest,
            ReasonForChange: receipt.ReasonForChange,
            KeyId: receipt.KeyId,
            SignatureHash: receipt.SignatureHash,
            SignedAtUtc: receipt.SignedAtUtc,
            Verified: verified);

    private sealed record CoreSignatureReceiptDto(
        Guid SignatureId,
        string SignerId,
        string SignerDisplayName,
        string Intent,
        string TargetEntity,
        string TargetEntityKey,
        int TargetRevision,
        string RecordDigest,
        string ReasonForChange,
        string KeyId,
        string SignatureHash,
        DateTimeOffset SignedAtUtc,
        bool Verified);

    private sealed record CoreSignatureReceiptsPageResponse(
        IReadOnlyList<CoreSignatureReceiptDto> Items,
        int TotalCount,
        int Limit);

    private sealed record CoreSignatureReceiptVerificationResponse(
        Guid SignatureId,
        bool Verified,
        string Status,
        string SignerId,
        string SignerDisplayName,
        string Intent,
        string TargetEntity,
        string TargetEntityKey,
        int TargetRevision,
        string RecordDigest,
        string SignatureHash,
        string KeyId,
        DateTimeOffset SignedAtUtc,
        DateTimeOffset VerifiedAtUtc,
        string? FailureReason);
}
