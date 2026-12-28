using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Standards;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Audited rule-pack drafting endpoint (<c>CAD-3362</c>, spec §6.3, K-RULE-1). Validates JSON rule packs through the
/// registered <see cref="ILibraryContentValidator"/> (<c>RulePackJson</c>), verifies the required SHA-256 digest before
/// writing anything, and dispatches <see cref="DraftLibraryItem"/> in one audited transaction under
/// <c>library_item.draft</c>.
/// </summary>
public static partial class KernelValidationRulePackEndpoints
{
    /// <summary>Maximum accepted JSON request payload size (4 MiB) for rule-pack drafts.</summary>
    public const long MaxRulePackPayloadBytes = 4L * 1024L * 1024L;

    /// <summary>Maximum caller-supplied change reason length so the recorded SHA-256 tag fits within audit columns.</summary>
    private const int MaxCallerReasonLength = 900;

    private static readonly Capability DraftLibraryItemCapability = new("library_item.draft", VerbClass.Propose);

    /// <summary>Maps the tenant-scoped rule-pack draft route on the kernel validation group.</summary>
    public static RouteGroupBuilder MapKernelValidationRulePacks(this RouteGroupBuilder kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        var group = kernel.MapGroup(string.Empty).AddEndpointFilter<KernelTenantFilter>().WithTags("Kernel validation");

        group.MapPost("/rule-packs", DraftRulePackAsync)
            .WithName("KernelDraftRulePack")
            .WithSummary("Drafts a versioned RulePack library item from a JSON pack with required SHA-256 verification (library_item.draft).")
            .WithDescription(
                "Validates the JSON rule pack with the rule-pack reader, verifies 'expected_sha256' against the UTF-8 content bytes before writing anything, "
                + "records the SHA-256 digest, actor, and reason in the audit trail in one transaction, replays content identical to the newest version idempotently, "
                + "and otherwise creates a new Draft version, also when the content matches an older version, without altering earlier versions.")
            .WithMetadata(new RulePackRequestSizeLimitMetadata(MaxRulePackPayloadBytes))
            .Produces<KernelDraftRulePackResponse>(StatusCodes.Status200OK)
            .Produces<KernelDraftRulePackResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesKernelErrors(
            [
                .. KernelErrors.CommandPipeline,
                KernelErrors.AlreadyExists,
                StandardsErrors.ContentHashMismatch,
                StandardsErrors.LibraryItemInvalid,
                StandardsErrors.StandardVersionUnknown,
            ]);

        return kernel;
    }

    internal static async Task<Results<Created<KernelDraftRulePackResponse>, Ok<KernelDraftRulePackResponse>, ProblemHttpResult>> DraftRulePackAsync(
        KernelDraftRulePackRequest? request,
        HttpContext context,
        IStandardsRegistry registry,
        IKernelCommandSender sender,
        IAuthorizationProbe authorizationProbe,
        IKernelChangeReason changeReason,
        IEnumerable<ILibraryContentValidator> validators,
        IAuditEvidenceReader auditEvidence,
        CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength is > MaxRulePackPayloadBytes)
        {
            return TypedResults.Problem(
                title: "Payload too large",
                detail: $"Rule-pack draft payloads may not exceed {MaxRulePackPayloadBytes} bytes.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        if (request is null)
        {
            return KernelProblems.BadRequest(
                "Rule-pack draft request required",
                "Provide a JSON object with 'key', 'content', and 'expected_sha256'.");
        }

        var key = request.Key ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key) || key.Length > LibraryItem.MaxKeyLength || key.Trim().Length != key.Length)
        {
            return KernelProblems.BadRequest(
                "Invalid rule-pack key",
                $"Provide 'key' with 1 to {LibraryItem.MaxKeyLength} characters and no surrounding whitespace.");
        }

        if (string.IsNullOrWhiteSpace(request.Content))
        {
            return KernelProblems.BadRequest(
                "Rule-pack content required",
                "Provide the raw JSON rule-pack document in 'content'.");
        }

        var rawExpectedSha256 = (request.ExpectedSha256 ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(rawExpectedSha256))
        {
            return KernelProblems.BadRequest(
                "Expected SHA-256 required",
                "Provide the expected 64-character hexadecimal SHA-256 digest of 'content' in 'expected_sha256'.");
        }

        var callerReason = (changeReason.Read(context) ?? string.Empty).Trim();
        if (callerReason.Length < KernelCommandPipeline.MinimumReasonLength)
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        if (callerReason.Length > MaxCallerReasonLength)
        {
            return KernelProblems.BadRequest(
                "Change reason too long",
                $"X-Change-Reason may not exceed {MaxCallerReasonLength} characters.");
        }

        var standardVersions = new List<StandardVersionId>();
        if (request.StandardVersionRefs is { Count: > 0 })
        {
            foreach (var rawRef in request.StandardVersionRefs)
            {
                if (!NodeRef.TryParse(rawRef, out var node) || !string.Equals(node.Kind, NodeKinds.StandardVersion, StringComparison.Ordinal))
                {
                    return KernelProblems.BadRequest(
                        "Invalid NodeRef",
                        $"'{rawRef}' is not a standard_version NodeRef (standard_version:<uuid>).");
                }

                standardVersions.Add(StandardVersionId.FromGuid(node.Id));
            }
        }

        var tenant = KernelRequestTenant.Get(context);
        var preAuth = await authorizationProbe.CanIAsync(
            tenant,
            DraftLibraryItemCapability,
            NodeRef.For(tenant),
            cancellationToken).ConfigureAwait(false);
        if (!preAuth.Permitted)
        {
            return KernelErrorEndpoints.Problem(
                string.IsNullOrWhiteSpace(preAuth.Reason)
                    ? KernelErrors.AuthorizationDenied
                    : KernelErrors.AuthorizationDenied.WithMessage(preAuth.Reason));
        }

        var normalizedExpectedSha256 = NormalizeExpectedSha256Hex(rawExpectedSha256);
        var contentBytes = Encoding.UTF8.GetBytes(request.Content);
        var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(contentBytes));
        if (normalizedExpectedSha256 is null || !string.Equals(actualSha256, normalizedExpectedSha256, StringComparison.Ordinal))
        {
            return KernelErrorEndpoints.Problem(
                StandardsErrors.ContentHashMismatch.WithMessage(
                    $"Rule pack '{key}' has SHA-256 {actualSha256}, not the expected {rawExpectedSha256}."));
        }

        JsonDocument parsedDocument;
        try
        {
            parsedDocument = JsonDocument.Parse(contentBytes);
        }
        catch (JsonException ex)
        {
            return InvalidRulePackProblem([$"Malformed JSON: {ex.Message}"]);
        }

        using (parsedDocument)
        {
            var root = parsedDocument.RootElement;
            var rulePackValidators = validators.Where(static v => v.Kind == LibraryItemKind.RulePack).ToList();
            if (rulePackValidators.Count == 0)
            {
                return InvalidRulePackProblem(["No RulePack content validator is registered in this host."]);
            }

            var problems = rulePackValidators.SelectMany(v => v.Validate(root)).ToList();
            if (problems.Count > 0)
            {
                return InvalidRulePackProblem(problems);
            }

            string title;
            if (!string.IsNullOrWhiteSpace(request.Title))
            {
                title = request.Title.Trim();
            }
            else if (root.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String)
            {
                title = titleProp.GetString()!.Trim();
            }
            else
            {
                title = string.Empty;
            }
            if (string.IsNullOrWhiteSpace(title) || title.Length > LibraryItem.MaxTitleLength)
            {
                return InvalidRulePackProblem([$"A title of 1 to {LibraryItem.MaxTitleLength} characters is required."]);
            }

            // Only the newest version answers a repeat. Content that matches an older version is a return to it, which
            // is a new version (CAD-3365).
            var canonicalHash = CanonicalJson.Hash(root);
            var newest = (await registry.ListLibraryItemVersionsAsync(tenant, LibraryItemKind.RulePack, key, cancellationToken).ConfigureAwait(false))
                .MaxBy(v => v.Version);
            if (newest is not null && string.Equals(newest.ContentHash, canonicalHash, StringComparison.Ordinal))
            {
                return TypedResults.Ok(await ReplayedAsync(auditEvidence, tenant, newest, cancellationToken).ConfigureAwait(false));
            }

            // Named by the content and the version it follows, so identical requests that arrive together draft one
            // version while a later return to the same content drafts another.
            var itemId = LibraryItemId.FromGuid(DeriveGuid(tenant, "rule-pack", $"{key}:{canonicalHash}:after-{newest?.Version ?? 0}"));

            var auditedReason = FormatAuditedReason(callerReason, actualSha256);
            var idempotencyKey = $"rule-pack:{itemId}";
            var draftResult = await sender.SendAsync(
                new DraftLibraryItem(
                    tenant,
                    itemId,
                    LibraryItemKind.RulePack,
                    key,
                    title,
                    root.Clone(),
                    standardVersions,
                    idempotencyKey,
                    auditedReason),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (draftResult.IsSuccess)
            {
                var drafted = await registry.FindLibraryItemAsync(tenant, draftResult.Value!.Id, cancellationToken).ConfigureAwait(false);
                if (drafted is null)
                {
                    return KernelErrorEndpoints.Problem(StandardsErrors.LibraryItemUnknown);
                }

                if (draftResult.Replayed)
                {
                    return TypedResults.Ok(await ReplayedAsync(auditEvidence, tenant, drafted, cancellationToken).ConfigureAwait(false));
                }

                var response = KernelDraftRulePackResponse.From(drafted, actualSha256, replayed: false);
                var location = $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/library-items/{Uri.EscapeDataString(response.Ref)}";
                return TypedResults.Created(location, response);
            }

            if (string.Equals(draftResult.Error?.Code, KernelErrors.AlreadyExists.Code, StringComparison.Ordinal)
                || string.Equals(draftResult.Error?.Code, KernelErrors.IdempotencyConflict.Code, StringComparison.Ordinal))
            {
                var concurrent = await registry.FindLibraryItemAsync(tenant, itemId, cancellationToken).ConfigureAwait(false);
                if (concurrent is not null)
                {
                    return TypedResults.Ok(await ReplayedAsync(auditEvidence, tenant, concurrent, cancellationToken).ConfigureAwait(false));
                }
            }

            return KernelErrorEndpoints.Problem(draftResult.Error!);
        }
    }

    private static ProblemHttpResult InvalidRulePackProblem(IReadOnlyList<string> problems) =>
        TypedResults.Problem(
            title: StandardsErrors.LibraryItemInvalid.Code,
            detail: string.Join(" ", problems.Take(20)),
            statusCode: StatusCodes.Status422UnprocessableEntity,
            extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["errorCode"] = StandardsErrors.LibraryItemInvalid.Code,
                ["problems"] = problems,
            });

    private static string? NormalizeExpectedSha256Hex(string raw)
    {
        var hex = raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? raw["sha256:".Length..]
            : raw;
        return hex.Length == 64 && hex.All(Uri.IsHexDigit)
            ? hex.ToLowerInvariant()
            : null;
    }

    /// <summary>The caller's reason followed by the verified digest, always last so <see cref="RecordedSha256"/> can read it back.</summary>
    private static string FormatAuditedReason(string callerReason, string sha256) => $"{callerReason} [sha256:{sha256}]";

    /// <summary>
    /// The response for an already-drafted version. The digest is the one the audit trail holds for that version: this
    /// request may carry the same rules in other bytes.
    /// </summary>
    private static async Task<KernelDraftRulePackResponse> ReplayedAsync(
        IAuditEvidenceReader auditEvidence, TenantId tenant, LibraryItemView item, CancellationToken cancellationToken)
    {
        // An item's first audit entry is the one that created it.
        var evidence = await auditEvidence.ReadAsync(
            tenant, new AuditEvidenceQuery(NodeRef.For(item.Id), Limit: 1), cancellationToken).ConfigureAwait(false);
        return KernelDraftRulePackResponse.From(item, RecordedSha256(evidence.Entries.FirstOrDefault()?.ReasonForChange), replayed: true);
    }

    /// <summary>The digest a draft's audited reason ends with, or null when the version was drafted without one.</summary>
    private static string? RecordedSha256(string? auditedReason) =>
        auditedReason is not null && Sha256Hex().Matches(auditedReason).LastOrDefault() is { } match
            ? match.Value.ToLowerInvariant()
            : null;

    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Hex();

    private static Guid DeriveGuid(TenantId tenant, string kind, string seed)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"cadence-kernel-rule-pack:{tenant.Value:D}:{kind}:{seed}"), hash);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16]);
    }

    private sealed class RulePackRequestSizeLimitMetadata(long maxRequestBodySize) : IRequestSizeLimitMetadata
    {
        public long? MaxRequestBodySize => maxRequestBodySize;
    }
}

/// <summary>Request body for <c>POST /api/v1/kernel/rule-packs</c> (<c>CAD-3362</c>).</summary>
/// <param name="Key">Stable rule-pack key across versions (1 to 128 characters, no surrounding spaces).</param>
/// <param name="Content">Raw UTF-8 JSON document of the rule pack.</param>
/// <param name="ExpectedSha256">Required 64-character hexadecimal SHA-256 digest of <paramref name="Content"/> (optionally prefixed with <c>sha256:</c>).</param>
/// <param name="Title">Optional display title override; defaults to the <c>title</c> property inside <paramref name="Content"/>.</param>
/// <param name="StandardVersionRefs">Optional <c>standard_version:&lt;uuid&gt;</c> NodeRefs the rule pack is written against.</param>
public sealed record KernelDraftRulePackRequest(
    string Key,
    string Content,
    string ExpectedSha256,
    string? Title = null,
    IReadOnlyList<string>? StandardVersionRefs = null);

/// <summary>Response DTO returned after drafting or idempotently replaying a <see cref="LibraryItemKind.RulePack"/> library item.</summary>
/// <param name="Ref">Library item <c>NodeRef</c> (<c>library_item:&lt;uuid&gt;</c>).</param>
/// <param name="Key">Stable rule-pack key across versions.</param>
/// <param name="Version">Monotonic rule-pack version number.</param>
/// <param name="Title">Display title of the rule pack.</param>
/// <param name="Description">Optional description from the rule-pack JSON payload.</param>
/// <param name="Status">Governance status (<c>Draft</c>, <c>Approved</c>, <c>Deprecated</c>).</param>
/// <param name="ContentHash">Canonical SHA-256 content hash attested on approval.</param>
/// <param name="SourceSha256">
/// SHA-256 digest (64 lowercase hexadecimal characters) of the JSON pack this version was drafted from, as recorded in the
/// audit trail. On a replay it can differ from the request's digest, when the same rules arrive in other bytes. Null when
/// the version was drafted without a recorded digest.
/// </param>
/// <param name="RuleCount">Total number of rules in the pack.</param>
/// <param name="Rules">Summaries of the rules defined in the pack.</param>
/// <param name="Replayed">True when the request matched the newest version and returned it without writing a duplicate.</param>
public sealed record KernelDraftRulePackResponse(
    string Ref,
    string Key,
    int Version,
    string Title,
    string? Description,
    string Status,
    string ContentHash,
    string? SourceSha256,
    int RuleCount,
    IReadOnlyList<KernelRuleSummaryResponse> Rules,
    bool Replayed)
{
    internal static KernelDraftRulePackResponse From(LibraryItemView item, string? sourceSha256, bool replayed)
    {
        var summary = KernelRulePackResponse.From(item, pinned: false);
        return new(
            summary.Ref,
            summary.Key,
            summary.Version,
            summary.Title,
            summary.Description,
            summary.Status,
            summary.ContentHash,
            sourceSha256,
            summary.RuleCount,
            summary.Rules,
            replayed);
    }
}
