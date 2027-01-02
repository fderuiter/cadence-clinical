using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Cohesive 21 CFR Part 11-governed promotion bridge that verifies SHA-256 artifact integrity,
/// dispatches <see cref="ImportProtocolDraft"/> or <see cref="CreateProtocolDraft"/> via
/// <see cref="IKernelCommandSender"/>, and persists Core Kernel linkage and Merkle audit provenance
/// on <see cref="BlueprintProtocolBuild"/> with optimistic concurrency.
/// </summary>
/// <remarks>
/// The Kernel command commits in its own transaction before the Blueprint linkage is written. To keep a failure
/// between the two recoverable, the Kernel target version id is derived deterministically from the tenant, build and
/// mode when the caller does not supply one, so a retry under the same idempotency key sends an identical command and
/// Kernel replays the stored outcome. The <c>PROMOTE_TO_KERNEL</c> audit entry and the build linkage are then written
/// in one product transaction, so neither can exist without the other.
/// </remarks>
public sealed class BlueprintPromotionService(
    BlueprintDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<BlueprintDbContext> auditService,
    IGxPClinicalWriteLock writeLock,
    IKernelCommandSender? kernelCommands = null,
    IProtocolVersionReader? protocolVersions = null,
    IConceptRegistry? conceptRegistry = null) : IBlueprintPromotionService
{
    /// <summary>Kernel status reported on a replayed receipt when the current Kernel status cannot be read.</summary>
    public const string UnknownKernelStatus = "Unknown";

    private readonly BlueprintDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<BlueprintDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
    private readonly IKernelCommandSender? _kernelCommands = kernelCommands;
    private readonly IProtocolVersionReader? _protocolVersions = protocolVersions;
    private readonly IConceptRegistry? _conceptRegistry = conceptRegistry;

    /// <inheritdoc />
    public async Task<BlueprintPromotionResult> PromoteBuildAsync(
        GxPCallerContext caller,
        Guid buildId,
        BlueprintPromotionRequest request,
        string verifiedSigner,
        string? signatureTokenId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateInputs(caller, buildId, request, verifiedSigner);

        string reason = request.ReasonForChange.Trim();
        string signer = verifiedSigner.Trim();
        string? normalizedTokenId = string.IsNullOrWhiteSpace(signatureTokenId) ? null : signatureTokenId.Trim();

        BlueprintProtocolBuild? build = await _db.ProtocolBuilds
            .FirstOrDefaultAsync(b => b.TenantId == caller.TenantId && b.Id == buildId, cancellationToken)
            .ConfigureAwait(false);
        if (build is null)
        {
            throw new BlueprintPromotionException(
                "BLUEPRINT.BUILD_NOT_FOUND",
                StatusCodes.Status404NotFound,
                $"Blueprint compilation build '{buildId:D}' was not found in the caller's tenant scope.");
        }

        BlueprintCompilationArtifactRecord? artifact = await _db.CompilationArtifacts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == caller.TenantId && a.BuildId == buildId, cancellationToken)
            .ConfigureAwait(false);
        if (artifact is null || string.IsNullOrWhiteSpace(artifact.CanonicalUsdmJson))
        {
            throw new BlueprintPromotionException(
                "BLUEPRINT.ARTIFACT_NOT_FOUND",
                StatusCodes.Status404NotFound,
                $"Persisted compilation artifacts for build '{buildId:D}' were not found.");
        }

        string recomputedSha256 = BlueprintDesignCompilationPipeline.ComputeSha256Hex(artifact.CanonicalUsdmJson);
        if (string.IsNullOrWhiteSpace(build.CanonicalUsdmSha256)
            || !string.Equals(recomputedSha256, build.CanonicalUsdmSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new BlueprintPromotionException(
                "BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH",
                StatusCodes.Status422UnprocessableEntity,
                "Persisted canonical USDM payload SHA-256 digest does not match the recorded compilation checksum.");
        }

        string recomputedStagedTerminologySha256 = BlueprintDesignCompilationPipeline.ComputeSha256Hex(artifact.StagedTerminologyJson);
        if (string.IsNullOrWhiteSpace(build.StagedTerminologySha256)
            || !string.Equals(recomputedStagedTerminologySha256, build.StagedTerminologySha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new BlueprintPromotionException(
                "BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH",
                StatusCodes.Status422UnprocessableEntity,
                "Persisted staged terminology payload SHA-256 digest does not match the recorded compilation checksum.");
        }

        if (build.KernelProtocolVersionId is { } existingKernelVersionId)
        {
            return await ResolveAlreadyPromotedAsync(build, existingKernelVersionId, request, recomputedSha256, cancellationToken)
                .ConfigureAwait(false);
        }

        if (_kernelCommands is null)
        {
            throw new BlueprintPromotionException(
                "BLUEPRINT.KERNEL_UNAVAILABLE",
                StatusCodes.Status503ServiceUnavailable,
                "Core Kernel command pipeline (IKernelCommandSender) is not available in this host.");
        }

        if (!await _writeLock.IsWritableAsync(build.StudyKey.ToString(), null, null, cancellationToken).ConfigureAwait(false))
        {
            throw new BlueprintPromotionException(
                BlueprintStudyWriteLock.ErrorCode,
                StatusCodes.Status423Locked,
                BlueprintStudyWriteLock.Message);
        }

        IReadOnlyList<StagedProtocolConcept> stagedConcepts = DeserializeStagedConcepts(artifact.StagedConceptsJson);
        IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> stagedTerminology =
            BlueprintPromotionTerminologyRegistrar.DeserializeStagedTerminology(artifact.StagedTerminologyJson);
        TenantId kernelTenant = TenantId.FromGuid(build.TenantId.Value);
        StudyId kernelStudy = StudyId.FromGuid(build.StudyKey.Value);
        ProtocolVersionId targetVersionId = ResolveTargetVersionId(request, build);
        ProtocolVersionId? parentVersionId = request.ParentKernelProtocolVersionId is { } parentGuid && parentGuid != Guid.Empty
            ? ProtocolVersionId.FromGuid(parentGuid)
            : null;
        ProtocolAmendment? kernelAmendment = MapAmendment(request.Amendment);
        string idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"blueprint-promote-{build.StudyKey.Value:N}-{build.Id:N}-{request.Mode}"
            : request.IdempotencyKey.Trim();

        IReadOnlyList<Guid> registeredCodeSystemVersionIds = await BlueprintPromotionTerminologyRegistrar
            .RegisterAsync(
                kernelTenant,
                stagedTerminology,
                DateOnly.FromDateTime(build.CompiledAtUtc.UtcDateTime),
                idempotencyKey,
                reason,
                _kernelCommands,
                _conceptRegistry,
                MapKernelError,
                cancellationToken)
            .ConfigureAwait(false);

        CommandResult<ProtocolVersionState> kernelOutcome;
        if (request.Mode == BlueprintPromotionMode.CreateDraft && stagedConcepts.Count == 0)
        {
            kernelOutcome = await _kernelCommands.SendAsync(
                new CreateProtocolDraft(
                    kernelTenant,
                    kernelStudy,
                    targetVersionId,
                    artifact.CanonicalUsdmJson,
                    idempotencyKey,
                    reason),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        else
        {
            kernelOutcome = await _kernelCommands.SendAsync(
                new ImportProtocolDraft(
                    kernelTenant,
                    kernelStudy,
                    MapPromotionMode(request.Mode),
                    targetVersionId,
                    parentVersionId,
                    artifact.CanonicalUsdmJson,
                    kernelAmendment,
                    stagedConcepts,
                    idempotencyKey,
                    reason),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!kernelOutcome.IsSuccess || kernelOutcome.Value is not { } versionState)
        {
            throw MapKernelError(kernelOutcome.Error);
        }

        DateTimeOffset nowUtc = _clock.UtcNow;
        string auditPayloadJson = JsonSerializer.Serialize(new
        {
            build_id = build.Id,
            study_key = build.StudyKey.Value,
            protocol_version = build.ProtocolVersion,
            mode = request.Mode.ToString(),
            kernel_protocol_version_id = versionState.ProtocolVersionId.Value,
            kernel_protocol_version_number = versionState.Number,
            kernel_status = versionState.Status.ToString(),
            canonical_usdm_sha256 = recomputedSha256,
            verified_signer = signer,
            signature_token_id = normalizedTokenId,
            staged_concept_count = stagedConcepts.Count,
            staged_terminology_count = stagedTerminology.Count,
            registered_code_system_version_ids = registeredCodeSystemVersionIds,
        });

        var auditInput = new GxPAuditEntryInput(
            build.TenantId,
            caller.ActorId.Trim(),
            "PROMOTE_TO_KERNEL",
            "BlueprintProtocolBuild",
            $"{build.StudyKey.Value:D}:{build.ProtocolVersion}:{build.Id:D}",
            reason,
            auditPayloadJson,
            nowUtc);

        string auditBlockHash;
        try
        {
            auditBlockHash = await _db.ExecuteGxPProductWriteAsync(
                async ct =>
                {
                    // Re-read inside the write: a retried transaction starts from a cleared change tracker.
                    BlueprintProtocolBuild tracked = await _db.ProtocolBuilds
                        .FirstAsync(b => b.TenantId == caller.TenantId && b.Id == buildId, ct)
                        .ConfigureAwait(false);
                    if (tracked.KernelProtocolVersionId is { } linkedId)
                    {
                        if (linkedId != versionState.ProtocolVersionId.Value)
                        {
                            throw new BlueprintPromotionException(
                                "BLUEPRINT.BUILD_ALREADY_PROMOTED",
                                StatusCodes.Status409Conflict,
                                $"Blueprint build '{build.Id:D}' was already promoted to Core Kernel protocol version '{linkedId:D}'.");
                        }

                        // A concurrent request linked the same Kernel version first; keep its audit entry.
                        return tracked.PromotionAuditBlockHash ?? tracked.AuditBlockHash;
                    }

                    GxPAuditChainEntry auditEntry = await _auditService
                        .StageAppendAsync(_db, auditInput, ct)
                        .ConfigureAwait(false);

                    tracked.KernelProtocolVersionId = versionState.ProtocolVersionId.Value;
                    tracked.KernelProtocolVersionNumber = versionState.Number;
                    tracked.PromotedAtUtc = nowUtc;
                    tracked.PromotedBy = signer;
                    tracked.PromotionSignatureTokenId = normalizedTokenId;
                    tracked.PromotionAuditBlockHash = auditEntry.BlockHash;
                    tracked.ReasonForChange = reason;
                    tracked.VersionIndex++;
                    return auditEntry.BlockHash;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Drop the staged audit entry and linkage so a retry on this context re-reads the persisted state.
            _db.ChangeTracker.Clear();
            throw;
        }

        return new BlueprintPromotionResult(
            BuildId: build.Id,
            TenantKey: build.TenantId,
            StudyKey: build.StudyKey,
            ProtocolVersion: build.ProtocolVersion,
            KernelProtocolVersionId: versionState.ProtocolVersionId.Value,
            KernelProtocolVersionNumber: versionState.Number,
            KernelStatus: versionState.Status.ToString(),
            CanonicalUsdmSha256: recomputedSha256,
            PromotedBy: signer,
            PromotionSignatureTokenId: normalizedTokenId,
            PromotionAuditBlockHash: auditBlockHash,
            PromotedAtUtc: nowUtc,
            AlreadyPromoted: false);
    }

    private async Task<BlueprintPromotionResult> ResolveAlreadyPromotedAsync(
        BlueprintProtocolBuild build,
        Guid existingKernelVersionId,
        BlueprintPromotionRequest request,
        string recomputedSha256,
        CancellationToken cancellationToken)
    {
        bool targetMatches = request.TargetKernelProtocolVersionId is null
            || request.TargetKernelProtocolVersionId == Guid.Empty
            || request.TargetKernelProtocolVersionId == existingKernelVersionId;
        bool parentConflicts = request.Mode == BlueprintPromotionMode.ForkApproved
            && request.ParentKernelProtocolVersionId is { } parentId
            && parentId == existingKernelVersionId;

        if (!targetMatches || parentConflicts)
        {
            throw new BlueprintPromotionException(
                "BLUEPRINT.BUILD_ALREADY_PROMOTED",
                StatusCodes.Status409Conflict,
                $"Blueprint build '{build.Id:D}' was already promoted to Core Kernel protocol version '{existingKernelVersionId:D}'.");
        }

        string kernelStatus = await ReadCurrentKernelStatusAsync(build, existingKernelVersionId, cancellationToken)
            .ConfigureAwait(false);

        return new BlueprintPromotionResult(
            BuildId: build.Id,
            TenantKey: build.TenantId,
            StudyKey: build.StudyKey,
            ProtocolVersion: build.ProtocolVersion,
            KernelProtocolVersionId: existingKernelVersionId,
            KernelProtocolVersionNumber: build.KernelProtocolVersionNumber ?? 0,
            KernelStatus: kernelStatus,
            CanonicalUsdmSha256: recomputedSha256,
            PromotedBy: build.PromotedBy ?? build.CreatedBy,
            PromotionSignatureTokenId: build.PromotionSignatureTokenId,
            PromotionAuditBlockHash: build.PromotionAuditBlockHash ?? build.AuditBlockHash,
            PromotedAtUtc: build.PromotedAtUtc ?? build.CompiledAtUtc,
            AlreadyPromoted: true);
    }

    /// <summary>
    /// Reads the linked version's current lifecycle status from Core Kernel. The version may have moved on since
    /// promotion (for example to Approved), so a replayed receipt never assumes Draft.
    /// </summary>
    private async Task<string> ReadCurrentKernelStatusAsync(
        BlueprintProtocolBuild build,
        Guid kernelVersionId,
        CancellationToken cancellationToken)
    {
        if (_protocolVersions is null)
        {
            return UnknownKernelStatus;
        }

        ProtocolVersionSummary? summary = await _protocolVersions
            .GetAsync(TenantId.FromGuid(build.TenantId.Value), ProtocolVersionId.FromGuid(kernelVersionId), cancellationToken)
            .ConfigureAwait(false);
        return summary?.Status.ToString() ?? UnknownKernelStatus;
    }

    private static void ValidateInputs(
        GxPCallerContext caller,
        Guid buildId,
        BlueprintPromotionRequest request,
        string verifiedSigner)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated ActorId and never 'system'.", nameof(caller));
        }

        if (buildId == Guid.Empty)
        {
            throw new ArgumentException("BuildId must be non-empty.", nameof(buildId));
        }

        if (request.TenantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey must be non-empty.", nameof(request));
        }

        if (caller.TenantId != request.TenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the requested Blueprint tenant.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedSigner);

        if (request.Mode is BlueprintPromotionMode.UpdateExisting or BlueprintPromotionMode.ReopenInReview
            && (request.TargetKernelProtocolVersionId is null || request.TargetKernelProtocolVersionId == Guid.Empty))
        {
            throw new ArgumentException(
                $"TargetKernelProtocolVersionId is required when Mode is {request.Mode}.",
                nameof(request));
        }

        if (request.Mode == BlueprintPromotionMode.ForkApproved)
        {
            if (request.ParentKernelProtocolVersionId is null || request.ParentKernelProtocolVersionId == Guid.Empty)
            {
                throw new ArgumentException(
                    "ParentKernelProtocolVersionId is required when Mode is ForkApproved.",
                    nameof(request));
            }

            if (request.Amendment is null)
            {
                throw new ArgumentException(
                    "Amendment metadata is required when Mode is ForkApproved.",
                    nameof(request));
            }
        }
    }

    private static ProtocolVersionId ResolveTargetVersionId(BlueprintPromotionRequest request, BlueprintProtocolBuild build) =>
        request.TargetKernelProtocolVersionId is { } explicitId && explicitId != Guid.Empty
            ? ProtocolVersionId.FromGuid(explicitId)
            : ProtocolVersionId.FromGuid(DeriveTargetVersionGuid(build.TenantId.Value, build.Id, request.Mode));

    /// <summary>
    /// Derives a stable RFC 4122 name-based (version 5 layout) identifier from the tenant, build and mode, so every
    /// retry of one build's promotion targets the same Kernel version and Kernel can replay the first outcome.
    /// </summary>
    private static Guid DeriveTargetVersionGuid(Guid tenantId, Guid buildId, BlueprintPromotionMode mode)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"cadence:blueprint:promote:{tenantId:D}:{buildId:D}:{mode}"));
        Span<byte> guidBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(guidBytes);
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes, bigEndian: true);
    }

    private static ProtocolDraftImportMode MapPromotionMode(BlueprintPromotionMode mode) => mode switch
    {
        BlueprintPromotionMode.CreateDraft => ProtocolDraftImportMode.CreateDraft,
        BlueprintPromotionMode.UpdateExisting => ProtocolDraftImportMode.UpdateExisting,
        BlueprintPromotionMode.ReopenInReview => ProtocolDraftImportMode.ReopenInReview,
        BlueprintPromotionMode.ForkApproved => ProtocolDraftImportMode.ForkApproved,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported Blueprint promotion mode."),
    };

    private static ProtocolAmendment? MapAmendment(BlueprintPromotionAmendment? amendment)
    {
        if (amendment is null)
        {
            return null;
        }

        AmendmentClassification classification = amendment.Classification switch
        {
            BlueprintAmendmentClassification.Substantial => AmendmentClassification.Substantial,
            BlueprintAmendmentClassification.NonSubstantial => AmendmentClassification.NonSubstantial,
            BlueprintAmendmentClassification.UrgentSafetyMeasure => AmendmentClassification.UrgentSafetyMeasure,
            _ => throw new ArgumentOutOfRangeException(nameof(amendment), amendment.Classification, "Unsupported amendment classification."),
        };

        TransitionPolicy transitionPolicy = amendment.TransitionPolicy switch
        {
            BlueprintTransitionPolicy.NewParticipantsOnly => TransitionPolicy.NewParticipantsOnly,
            BlueprintTransitionPolicy.RequiresReconsent => TransitionPolicy.RequiresReconsent,
            BlueprintTransitionPolicy.Automatic => TransitionPolicy.Automatic,
            BlueprintTransitionPolicy.ByCohort => TransitionPolicy.ByCohort,
            _ => throw new ArgumentOutOfRangeException(nameof(amendment), amendment.TransitionPolicy, "Unsupported transition policy."),
        };

        return new ProtocolAmendment(
            amendment.Intent,
            amendment.Rationale,
            classification,
            amendment.SummaryOfChanges,
            amendment.ImpactedElements ?? [],
            transitionPolicy);
    }

    private static IReadOnlyList<StagedProtocolConcept> DeserializeStagedConcepts(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        BlueprintStagedConceptDescriptor[]? descriptors = JsonSerializer.Deserialize<BlueprintStagedConceptDescriptor[]>(json);
        if (descriptors is null || descriptors.Length == 0)
        {
            return [];
        }

        var result = new List<StagedProtocolConcept>(descriptors.Length);
        foreach (BlueprintStagedConceptDescriptor d in descriptors)
        {
            if (d.ConceptId == Guid.Empty)
            {
                continue;
            }

            ConceptOrigin origin = Enum.TryParse(d.Origin, ignoreCase: true, out ConceptOrigin parsedOrigin)
                ? parsedOrigin
                : ConceptOrigin.Sponsor;
            ConceptKind kind = Enum.TryParse(d.Kind, ignoreCase: true, out ConceptKind parsedKind)
                ? parsedKind
                : ConceptKind.BiomedicalConcept;

            result.Add(new StagedProtocolConcept(
                ConceptId.FromGuid(d.ConceptId),
                origin,
                origin == ConceptOrigin.Sponsor ? null : d.ExternalCode,
                kind,
                string.IsNullOrWhiteSpace(d.PreferredLabel) ? d.ConceptId.ToString("D") : d.PreferredLabel,
                string.IsNullOrWhiteSpace(d.Definition) ? d.PreferredLabel : d.Definition));
        }

        return result;
    }

    private static BlueprintPromotionException MapKernelError(KernelError? error)
    {
        if (error is null)
        {
            return new BlueprintPromotionException(
                "BLUEPRINT.PROMOTION_FAILED",
                StatusCodes.Status422UnprocessableEntity,
                "Core Kernel rejected the protocol promotion request.");
        }

        if (string.Equals(error.Code, KernelErrors.IdempotencyConflict.Code, StringComparison.Ordinal))
        {
            return new BlueprintPromotionException(
                error.Code,
                StatusCodes.Status409Conflict,
                "An earlier promotion attempt for this build reached Core Kernel with a different reason for change or options. Retry with the same values to finish linking it.");
        }

        int statusCode = error.Code switch
        {
            "K.Protocol.StudyUnknown" or "K.NotFound" => StatusCodes.Status404NotFound,
            "K.Protocol.FirstVersionExists"
                or "K.Protocol.InvalidTransition"
                or "K.AlreadyExists"
                or "K.ConcurrencyConflict"
                or "K.Protocol.ConformanceContextMismatch" => StatusCodes.Status409Conflict,
            "K.Protocol.ContentRequired"
                or "K.Protocol.ContentInvalid"
                or "K.Protocol.ReferenceUnknown"
                or "K.Protocol.ConformanceRejected"
                or "K.Protocol.AmendmentInvalid"
                or "K.Protocol.AmendmentNotAllowed"
                or "K.Protocol.UndeclaredImpactedElements" => StatusCodes.Status422UnprocessableEntity,
            "K.Protocol.ConformanceIndeterminate" => StatusCodes.Status503ServiceUnavailable,
            _ => error.HttpStatus is >= 400 and <= 599 ? error.HttpStatus : StatusCodes.Status422UnprocessableEntity,
        };

        return new BlueprintPromotionException(error.Code, statusCode, error.Message);
    }
}
