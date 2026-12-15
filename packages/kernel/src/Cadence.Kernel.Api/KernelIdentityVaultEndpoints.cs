using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Core <c>IdentityVault</c> erasure, cross-study linkage, GDPR/HIPAA personal-field inventory, and DSAR disposition
/// endpoints (<c>CORE-NFR-714</c>). Every mutation and link reveal runs through <see cref="IKernelCommandSender"/>
/// (or <see cref="IIdentityVault"/>) so 21 CFR Part 11 audit records commit in the same transaction.
/// </summary>
public static class KernelIdentityVaultEndpoints
{
    /// <summary>The header carrying the command's idempotency key (K-TX-3).</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>Maps core IdentityVault and privacy governance routes on the kernel route group.</summary>
    public static RouteGroupBuilder MapKernelIdentityVault(this RouteGroupBuilder kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var vaultGroup = kernel.MapGroup("/identity-vault")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("Kernel identity vault");

        vaultGroup.MapGet("/residency", GetIdentityResidencyAsync)
            .AllowBaselineProductFamily()
            .WithName("KernelGetIdentityResidency")
            .WithSummary("Evaluates whether the caller's tenant data residency matches this deployment's active IdentityVault region.")
            .Produces<KernelIdentityResidencyResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        vaultGroup.MapPost("/persons/{personId:guid}/erase", ErasePersonIdentityAsync)
            .WithName("KernelErasePersonIdentity")
            .WithSummary("Crypto-shreds a person's direct identifiers after verifying fail-closed legal-hold clearance (identity.erase.person).")
            .Produces<KernelEraseIdentityResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<ErasePersonIdentity>();

        vaultGroup.MapPost("/participants/{participantId:guid}/erase", EraseSiteLocalIdentityAsync)
            .WithName("KernelEraseSiteLocalIdentity")
            .WithSummary("Crypto-shreds a participant's site-local identifier after verifying fail-closed legal-hold clearance (identity.erase.site_local).")
            .Produces<KernelEraseIdentityResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<EraseSiteLocalIdentity>();

        vaultGroup.MapPost("/links", LinkParticipantToPersonAsync)
            .WithName("KernelLinkParticipantToPerson")
            .WithSummary("Links a study participant to a person across studies within approved jurisdictional residency (identity.link.cross_study).")
            .Produces<KernelLinkParticipantResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<LinkParticipantToPerson>();

        vaultGroup.MapPost("/persons/{personId:guid}/links/reveal", RevealPersonLinksAsync)
            .WithName("KernelRevealPersonLinks")
            .WithSummary("Audits and reveals a person's cross-study linked participants, rejecting replayed idempotency keys (identity.reveal.links).")
            .Produces<KernelRevealedPersonLinksResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<RevealPersonLinks>();

        var privacyGroup = kernel.MapGroup("/privacy")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("Kernel privacy governance");

        privacyGroup.MapPost("/inventory", RegisterPersonalFieldInventoryAsync)
            .WithName("KernelRegisterPersonalFieldInventory")
            .WithSummary("Registers or updates a tenant-scoped GDPR/HIPAA personal-field inventory entry (privacy.inventory.manage).")
            .Produces<PersonalFieldInventoryEntry>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<RegisterPersonalFieldInventory>();

        privacyGroup.MapGet("/inventory", ListPersonalFieldInventoryAsync)
            .WithName("KernelListPersonalFieldInventory")
            .WithSummary("Lists tenant-scoped GDPR/HIPAA personal-field inventory entries.")
            .Produces<KernelPersonalFieldInventoryListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        privacyGroup.MapPost("/dispositions", CreatePrivacyDispositionAsync)
            .WithName("KernelCreatePrivacyDisposition")
            .WithSummary("Creates a tenant-scoped DSAR privacy disposition workflow record (privacy.disposition.manage).")
            .Produces<PrivacyDispositionRecord>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<CreatePrivacyDisposition>();

        privacyGroup.MapPost("/dispositions/{dispositionId:guid}/complete", CompletePrivacyDispositionAsync)
            .WithName("KernelCompletePrivacyDisposition")
            .WithSummary("Completes or refuses a DSAR privacy disposition with fail-closed legal-hold enforcement and a SHA-256 verification receipt (privacy.disposition.approve).")
            .Produces<PrivacyDispositionRecord>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<CompletePrivacyDisposition>();

        privacyGroup.MapGet("/dispositions/{dispositionId:guid}", GetPrivacyDispositionAsync)
            .WithName("KernelGetPrivacyDisposition")
            .WithSummary("Retrieves a tenant-scoped DSAR privacy disposition record and its immutable verification receipt.")
            .Produces<PrivacyDispositionRecord>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return kernel;
    }

    internal static async Task<Results<Ok<KernelIdentityResidencyResponse>, ProblemHttpResult>> GetIdentityResidencyAsync(
        HttpContext context,
        ICurrentActor currentActor,
        ITenantResidencyReader residencyReader,
        IdentitySealer sealer,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is null)
        {
            return TypedResults.Problem(
                title: "No accountable reader",
                detail: "Residency verification requires a named signed-in caller.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        TenantResidency? residency = await residencyReader.FindAsync(tenant, cancellationToken).ConfigureAwait(false);
        if (residency is null)
        {
            return TypedResults.Ok(new KernelIdentityResidencyResponse(
                tenant.Value,
                TenantResidency: null,
                VaultRegion: sealer.Region,
                IsAllowed: false,
                Reason: "Tenant residency could not be verified in the Clinical Kernel."));
        }

        bool allowed = sealer.Serves(residency.Region);
        string? reason = allowed
            ? null
            : $"Tenant data residency '{residency.Region}' does not match this deployment's vault region '{sealer.Region ?? "unassigned"}'.";
        return TypedResults.Ok(new KernelIdentityResidencyResponse(
            tenant.Value,
            residency.Region,
            sealer.Region,
            allowed,
            reason));
    }

    internal static async Task<Results<Ok<KernelEraseIdentityResponse>, ProblemHttpResult>> ErasePersonIdentityAsync(
        Guid personId,
        KernelEraseIdentityRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (personId == Guid.Empty)
        {
            return KernelProblems.BadRequest("Invalid person", "Specify a non-empty personId.");
        }

        if (RequireCommandHeaders(context, changeReason, request?.Reason, out string key, out string reason) is { } headerProblem)
        {
            return headerProblem;
        }

        var tenant = KernelRequestTenant.Get(context);
        var result = await sender.SendAsync(
            new ErasePersonIdentity(tenant, PersonId.FromGuid(personId), key, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(new KernelEraseIdentityResponse(personId, "person", true))
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<KernelEraseIdentityResponse>, ProblemHttpResult>> EraseSiteLocalIdentityAsync(
        Guid participantId,
        KernelEraseIdentityRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (participantId == Guid.Empty)
        {
            return KernelProblems.BadRequest("Invalid participant", "Specify a non-empty participantId.");
        }

        if (RequireCommandHeaders(context, changeReason, request?.Reason, out string key, out string reason) is { } headerProblem)
        {
            return headerProblem;
        }

        var tenant = KernelRequestTenant.Get(context);
        var result = await sender.SendAsync(
            new EraseSiteLocalIdentity(tenant, ParticipantId.FromGuid(participantId), key, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(new KernelEraseIdentityResponse(participantId, "site_local", true))
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<KernelLinkParticipantResponse>, ProblemHttpResult>> LinkParticipantToPersonAsync(
        KernelLinkParticipantRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null || request.ParticipantId == Guid.Empty || request.PersonId == Guid.Empty)
        {
            return KernelProblems.BadRequest("Invalid link request", "Specify non-empty participantId and personId.");
        }

        if (RequireCommandHeaders(context, changeReason, request.Reason, out string key, out string reason) is { } headerProblem)
        {
            return headerProblem;
        }

        var tenant = KernelRequestTenant.Get(context);
        var result = await sender.SendAsync(
            new LinkParticipantToPerson(tenant, ParticipantId.FromGuid(request.ParticipantId), PersonId.FromGuid(request.PersonId), key, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(new KernelLinkParticipantResponse(request.ParticipantId, request.PersonId))
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<KernelRevealedPersonLinksResponse>, ProblemHttpResult>> RevealPersonLinksAsync(
        Guid personId,
        KernelRevealPersonLinksRequest? request,
        HttpContext context,
        IIdentityVault identityVault,
        IKernelChangeReason changeReason,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (personId == Guid.Empty)
        {
            return KernelProblems.BadRequest("Invalid person", "Specify a non-empty personId.");
        }

        if (RequireCommandHeaders(context, changeReason, request?.Reason, out string key, out string reason) is { } headerProblem)
        {
            return headerProblem;
        }

        var tenant = KernelRequestTenant.Get(context);
        var result = await identityVault.RevealLinksAsync(
            new RevealPersonLinks(tenant, PersonId.FromGuid(personId), key, reason),
            cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        return TypedResults.Ok(new KernelRevealedPersonLinksResponse(
            personId,
            [.. result.Value.Select(p => p.Value)],
            clock.UtcNow));
    }

    internal static async Task<Results<Created<PersonalFieldInventoryEntry>, ProblemHttpResult>> RegisterPersonalFieldInventoryAsync(
        KernelRegisterPersonalFieldInventoryRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return KernelProblems.BadRequest("Invalid inventory request", "Request body is required.");
        }

        if (RequireCommandHeaders(context, changeReason, request.Reason, out string key, out string reason) is { } headerProblem)
        {
            return headerProblem;
        }

        var tenant = KernelRequestTenant.Get(context);
        Guid entryId = request.EntryId is { } given && given != Guid.Empty ? given : Guid.CreateVersion7();
        var command = new RegisterPersonalFieldInventory(
            tenant,
            entryId,
            request.FieldKey,
            request.DataDomain,
            request.ProcessingPurpose,
            request.RegulatoryRegime,
            request.GdprLawfulBasis,
            request.HipaaAuthorizationRef,
            request.RetentionPeriod,
            request.RetentionTrigger,
            request.RequiredAccessCapability,
            request.DispositionMethod,
            key,
            reason);

        var result = await sender.SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        return TypedResults.Created(
            $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/privacy/inventory/{result.Value.Id:D}",
            result.Value);
    }

    internal static async Task<Results<Ok<KernelPersonalFieldInventoryListResponse>, ProblemHttpResult>> ListPersonalFieldInventoryAsync(
        [FromQuery(Name = "data_domain")] string? dataDomain,
        HttpContext context,
        INodeVisibility visibility,
        IPrivacyGovernanceStore store,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        if (await AuthorizeGovernanceReadAsync(context, visibility, currentActor, cancellationToken).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var tenant = KernelRequestTenant.Get(context);
        var entries = await store.ListPersonalFieldInventoryAsync(tenant, dataDomain, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new KernelPersonalFieldInventoryListResponse(entries));
    }

    internal static async Task<Results<Created<PrivacyDispositionRecord>, ProblemHttpResult>> CreatePrivacyDispositionAsync(
        KernelCreatePrivacyDispositionRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null
            || request.SubjectId == Guid.Empty
            || !Enum.TryParse<DsarRequestType>(request.RequestType, ignoreCase: true, out var requestType)
            || !Enum.TryParse<DsarSubjectKind>(request.SubjectKind, ignoreCase: true, out var subjectKind)
            || !Enum.TryParse<DsarJurisdictionalFramework>(request.JurisdictionalFramework, ignoreCase: true, out var framework))
        {
            return KernelProblems.BadRequest(
                "Invalid privacy disposition request",
                "Specify valid requestType, subjectKind, subjectId, and jurisdictionalFramework.");
        }

        if (RequireCommandHeaders(context, changeReason, request.Reason, out string key, out string reason) is { } headerProblem)
        {
            return headerProblem;
        }

        var tenant = KernelRequestTenant.Get(context);
        Guid dispositionId = request.DispositionId is { } given && given != Guid.Empty ? given : Guid.CreateVersion7();
        var result = await sender.SendAsync(
            new CreatePrivacyDisposition(tenant, dispositionId, requestType, subjectKind, request.SubjectId, framework, key, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        return TypedResults.Created(
            $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/privacy/dispositions/{result.Value.Id:D}",
            result.Value);
    }

    internal static async Task<Results<Ok<PrivacyDispositionRecord>, ProblemHttpResult>> CompletePrivacyDispositionAsync(
        Guid dispositionId,
        KernelCompletePrivacyDispositionRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (dispositionId == Guid.Empty
            || request is null
            || !Enum.TryParse<DsarDispositionStatus>(request.OutcomeStatus, ignoreCase: true, out var outcomeStatus))
        {
            return KernelProblems.BadRequest(
                "Invalid disposition completion request",
                "Specify a valid dispositionId and outcomeStatus (Completed, RefusedLegalHold, or RefusedJurisdiction).");
        }

        if (RequireCommandHeaders(context, changeReason, request.Reason, out string key, out string reason) is { } headerProblem)
        {
            return headerProblem;
        }

        var tenant = KernelRequestTenant.Get(context);
        var result = await sender.SendAsync(
            new CompletePrivacyDisposition(tenant, dispositionId, outcomeStatus, request.OutcomeNotes, key, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.IsSuccess && result.Value is not null
            ? TypedResults.Ok(result.Value)
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<PrivacyDispositionRecord>, ProblemHttpResult>> GetPrivacyDispositionAsync(
        Guid dispositionId,
        HttpContext context,
        INodeVisibility visibility,
        IPrivacyGovernanceStore store,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        if (await AuthorizeGovernanceReadAsync(context, visibility, currentActor, cancellationToken).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var tenant = KernelRequestTenant.Get(context);
        var record = await store.FindDispositionAsync(tenant, dispositionId, cancellationToken).ConfigureAwait(false);
        return record is not null
            ? TypedResults.Ok(record)
            : KernelErrorEndpoints.Problem(PrivacyGovernanceErrors.DispositionNotFound);
    }

    private static ProblemHttpResult? RequireCommandHeaders(
        HttpContext context,
        IKernelChangeReason changeReason,
        string? bodyReason,
        out string idempotencyKey,
        out string reason)
    {
        idempotencyKey = context.Request.Headers[IdempotencyKeyHeader].FirstOrDefault()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            reason = string.Empty;
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        reason = (changeReason.Read(context) ?? bodyReason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        return null;
    }

    private static async Task<ProblemHttpResult?> AuthorizeGovernanceReadAsync(
        HttpContext context,
        INodeVisibility visibility,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is null)
        {
            return TypedResults.Problem(
                title: "No accountable reader",
                detail: "Privacy governance inspection requires a named signed-in caller.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        NodeRef gate = NodeRef.For(tenant);
        var masks = await KernelReadMasking
            .MaskAsync(visibility, currentActor, tenant, [gate, gate.Unversioned()], cancellationToken)
            .ConfigureAwait(false);
        if ((masks.For(gate) ?? masks.For(gate.Unversioned())) is not null)
        {
            return KernelProblems.NotVisible("The requested privacy governance scope is not visible under your current authority.");
        }

        return null;
    }
}
