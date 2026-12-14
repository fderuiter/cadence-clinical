using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Vault-backed patient identity stewardship endpoints (<c>WORK-FEAT-739..745</c>, <c>WORK-AMB-716</c>).
/// Every mutation and identity reveal runs through <see cref="IKernelCommandSender"/> so 21 CFR Part 11 audit
/// records are committed in the same transaction; search requires <c>patient.search</c>, applies
/// <see cref="INodeVisibility"/> before counting/pagination, and returns strictly pseudonymous candidates.
/// </summary>
public static class KernelPatientIdentityEndpoints
{
    /// <summary>The header carrying the command's idempotency key (K-TX-3).</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    private const int DefaultSearchLimit = 25;
    private const int MaxSearchLimit = 100;
    private const int VisibilityFetchCap = 1000;
    private const int DefaultMinSearchLength = 2;

    private static readonly Capability PatientSearchCapability = new("patient.search", VerbClass.Read);

    /// <summary>Maps patient identity stewardship routes on the kernel route group.</summary>
    public static RouteGroupBuilder MapKernelPatientIdentity(this RouteGroupBuilder kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var typesGroup = kernel.MapGroup("/identifier-types")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("Kernel patient identity");

        typesGroup.MapPost(string.Empty, ConfigureIdentifierTypeAsync)
            .WithName("KernelConfigureIdentifierType")
            .WithSummary("Configures or updates a tenant-scoped patient identifier type validation and uniqueness policy (identifier_type.configure).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<ConfigureIdentifierType>();

        typesGroup.MapGet(string.Empty, ListIdentifierTypesAsync)
            .WithName("KernelListIdentifierTypes")
            .WithSummary("Lists active configurable patient identifier types for the caller's tenant.")
            .Produces<KernelIdentifierTypeListResponse>(StatusCodes.Status200OK);

        var patientsGroup = kernel.MapGroup("/patients")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("Kernel patient identity");

        patientsGroup.MapPost(string.Empty, RegisterPatientAsync)
            .WithName("KernelRegisterPatient")
            .WithSummary("Registers a new patient with vault-sealed direct identifiers and blind-indexed search tokens (patient.register).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<RegisterPatient>();

        patientsGroup.MapPut("/{participantId:guid}/preferred-identifier", SetPreferredIdentifierAsync)
            .WithName("KernelSetPreferredPatientIdentifier")
            .WithSummary("Promotes one active patient identifier to preferred while demoting any prior preferred identifier (patient.identifier.manage).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<SetPreferredPatientIdentifier>();

        patientsGroup.MapPost("/{participantId:guid}/identifiers/{identifierId:guid}/withdraw", WithdrawIdentifierAsync)
            .WithName("KernelWithdrawPatientIdentifier")
            .WithSummary("Withdraws (voids) an active patient identifier with an audited reason, releasing its uniqueness slot (patient.identifier.withdraw).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<WithdrawPatientIdentifier>();

        patientsGroup.MapPost("/consolidate", ConsolidatePatientsAsync)
            .WithName("KernelConsolidateDuplicatePatients")
            .WithSummary("Consolidates a duplicate patient record into a surviving patient record while preserving moved-record provenance (patient.consolidate).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<ConsolidateDuplicatePatients>();

        patientsGroup.MapPost("/{participantId:guid}/reveal", RevealPatientIdentityAsync)
            .WithName("KernelRevealPatientIdentity")
            .WithSummary("Audits and reveals a single patient's direct display name and active identifier values (identity.person.reveal).")
            .Produces<KernelRevealedPatientIdentityResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<RevealPatientIdentity>();

        patientsGroup.MapGet("/search", SearchPatientsAsync)
            .WithName("KernelSearchPatients")
            .WithSummary("Searches active patients by blind-indexed name tokens or identifier values with INodeVisibility filtering before counting/pagination and returns pseudonymous candidates (patient.search).")
            .Produces<KernelPatientSearchResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return kernel;
    }

    internal static async Task<Results<Created<IdentifierTypePolicyView>, ProblemHttpResult>> ConfigureIdentifierTypeAsync(
        KernelConfigureIdentifierTypeRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.Code)
            || string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return KernelProblems.BadRequest(
                "Invalid identifier type request",
                "Specify both code and displayName.");
        }

        var checkDigit = ParseCheckDigit(request.CheckDigitAlgorithm);
        if (checkDigit is null)
        {
            return KernelProblems.BadRequest(
                "Invalid check-digit algorithm",
                "Allowed values are None, Luhn, Mod10, or Verhoeff.");
        }

        var uniqueness = ParseUniqueness(request.UniquenessScope);
        if (uniqueness is null)
        {
            return KernelProblems.BadRequest(
                "Invalid uniqueness scope",
                "Allowed values are Global, Location, or None.");
        }

        var tenant = KernelRequestTenant.Get(context);
        var key = ReadIdempotencyKey(context);
        var reason = ReadReason(context, changeReason, request.Reason);
        var typeId = request.IdentifierTypeId is { } given && given != Guid.Empty ? given : Guid.CreateVersion7();

        var command = new ConfigureIdentifierType(
            tenant,
            typeId,
            request.Code,
            request.DisplayName,
            request.RegexPattern,
            checkDigit.Value,
            uniqueness.Value,
            request.MinSearchLength ?? 3,
            request.IsRequiredForRegistration ?? false,
            request.IsActive ?? true,
            key,
            reason);

        var result = await sender.SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        return TypedResults.Created(
            $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/identifier-types/{result.Value.Id}",
            result.Value);
    }

    internal static async Task<Ok<KernelIdentifierTypeListResponse>> ListIdentifierTypesAsync(
        HttpContext context,
        IPatientIdentityReadStore readStore,
        CancellationToken cancellationToken)
    {
        var tenant = KernelRequestTenant.Get(context);
        var types = await readStore.ListIdentifierTypesAsync(tenant, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new KernelIdentifierTypeListResponse(types));
    }

    internal static async Task<Results<Created<RegisteredPatientIdentity>, ProblemHttpResult>> RegisterPatientAsync(
        KernelRegisterPatientRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.GivenName)
            || string.IsNullOrWhiteSpace(request.FamilyName)
            || request.Identifiers is null
            || request.Identifiers.Count == 0)
        {
            return KernelProblems.BadRequest(
                "Invalid patient registration request",
                "Provide givenName, familyName, and at least one identifier.");
        }

        var key = ReadIdempotencyKey(context);
        if (string.IsNullOrWhiteSpace(key))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        var reason = ReadReason(context, changeReason, request.Reason);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        var tenant = KernelRequestTenant.Get(context);
        var participantId = request.ParticipantId is { } given && given != Guid.Empty
            ? ParticipantId.FromGuid(given)
            : ParticipantId.New();

        var demographics = new IdentityDetails
        {
            GivenName = request.GivenName.Trim(),
            FamilyName = request.FamilyName.Trim(),
            BirthDate = request.BirthDate,
            Email = request.Email?.Trim(),
            Phone = request.Phone?.Trim(),
        };

        var identifiers = request.Identifiers
            .Select(i => new PatientIdentifierInput(
                i.IdentifierTypeId,
                i.Value ?? string.Empty,
                i.LocationId,
                i.IsPreferred))
            .ToArray();

        var command = new RegisterPatient(
            tenant,
            participantId,
            demographics,
            identifiers,
            key,
            reason);

        var result = await sender.SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        return TypedResults.Created(
            $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/patients/{result.Value.ParticipantId.Value}",
            result.Value);
    }

    internal static async Task<Results<Ok<RegisteredPatientIdentifier>, ProblemHttpResult>> SetPreferredIdentifierAsync(
        Guid participantId,
        KernelSetPreferredIdentifierRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null || request.IdentifierId == Guid.Empty)
        {
            return KernelProblems.BadRequest("Invalid request", "Provide identifierId.");
        }

        var tenant = KernelRequestTenant.Get(context);
        var command = new SetPreferredPatientIdentifier(
            tenant,
            ParticipantId.FromGuid(participantId),
            request.IdentifierId,
            ReadIdempotencyKey(context),
            ReadReason(context, changeReason, request.Reason));

        var result = await sender.SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.IsSuccess && result.Value is not null
            ? TypedResults.Ok(result.Value)
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<RegisteredPatientIdentifier>, ProblemHttpResult>> WithdrawIdentifierAsync(
        Guid participantId,
        Guid identifierId,
        KernelWithdrawIdentifierRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        var tenant = KernelRequestTenant.Get(context);
        var reason = ReadReason(context, changeReason, request?.Reason);
        var command = new WithdrawPatientIdentifier(
            tenant,
            ParticipantId.FromGuid(participantId),
            identifierId,
            ReadIdempotencyKey(context),
            reason);

        var result = await sender.SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.IsSuccess && result.Value is not null
            ? TypedResults.Ok(result.Value)
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<PatientConsolidationResult>, ProblemHttpResult>> ConsolidatePatientsAsync(
        KernelConsolidatePatientsRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null
            || request.SurvivingParticipantId == Guid.Empty
            || request.DuplicateParticipantId == Guid.Empty)
        {
            return KernelProblems.BadRequest(
                "Invalid consolidation request",
                "Provide both survivingParticipantId and duplicateParticipantId.");
        }

        var tenant = KernelRequestTenant.Get(context);
        var command = new ConsolidateDuplicatePatients(
            tenant,
            ParticipantId.FromGuid(request.SurvivingParticipantId),
            ParticipantId.FromGuid(request.DuplicateParticipantId),
            ReadIdempotencyKey(context),
            ReadReason(context, changeReason, request.Reason));

        var result = await sender.SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.IsSuccess && result.Value is not null
            ? TypedResults.Ok(result.Value)
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<KernelRevealedPatientIdentityResponse>, ProblemHttpResult>> RevealPatientIdentityAsync(
        Guid participantId,
        KernelRevealPatientIdentityRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        IPatientIdentityReadStore readStore,
        IIdentityVaultStore vaultStore,
        IdentitySealer sealer,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (participantId == Guid.Empty)
        {
            return KernelProblems.BadRequest("Invalid participant", "Specify a non-empty participantId.");
        }

        var key = ReadIdempotencyKey(context);
        if (string.IsNullOrWhiteSpace(key))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        var reason = ReadReason(context, changeReason, request?.Reason);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        var tenant = KernelRequestTenant.Get(context);
        var pid = ParticipantId.FromGuid(participantId);
        var receipt = await sender.SendAsync(
            new RevealPatientIdentity(tenant, pid, key, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!receipt.IsSuccess || receipt.Value is null)
        {
            return KernelErrorEndpoints.Problem(receipt.Error!);
        }

        if (receipt.Replayed)
        {
            return KernelErrorEndpoints.Problem(IdentityVaultErrors.RevealReplayed);
        }

        var displayName = await TryRevealDisplayNameAsync(tenant, pid, vaultStore, sealer, cancellationToken)
            .ConfigureAwait(false);
        var activeTypes = await readStore.ListIdentifierTypesAsync(tenant, cancellationToken).ConfigureAwait(false);
        var typeById = activeTypes.ToDictionary(t => t.Id);
        var storedIdentifiers = await readStore.ListIdentifiersForPatientAsync(tenant, pid, cancellationToken).ConfigureAwait(false);

        var revealedIdentifiers = new List<KernelPatientIdentifierSummary>();
        foreach (var stored in storedIdentifiers.Where(i => !i.IsVoided && i.ErasedAt is null))
        {
            typeById.TryGetValue(stored.IdentifierTypeId, out var policy);
            string? unsealedValue = stored.KeyId is not null
                && stored.WrappedDataKey is not null
                && stored.Ciphertext is not null
                ? sealer.UnsealPatientIdentifier(
                    tenant,
                    stored.IdentifierId,
                    stored.KeyId,
                    stored.WrappedDataKey,
                    stored.Ciphertext)
                : null;
            revealedIdentifiers.Add(new KernelPatientIdentifierSummary(
                stored.IdentifierId,
                stored.IdentifierTypeId,
                policy?.Code ?? "UNKNOWN",
                policy?.DisplayName ?? "Identifier",
                stored.LocationId,
                stored.IsPreferred,
                unsealedValue));
        }

        return TypedResults.Ok(new KernelRevealedPatientIdentityResponse(
            pid.Value,
            NodeRef.For(pid).ToString(),
            displayName,
            revealedIdentifiers,
            clock.UtcNow));
    }

    internal static async Task<Results<Ok<KernelPatientSearchResponse>, ProblemHttpResult>> SearchPatientsAsync(
        string? q,
        string? identifierType,
        Guid? locationId,
        int? limit,
        HttpContext context,
        IAuthorizationProbe probe,
        INodeVisibility visibility,
        ICurrentActor actor,
        IPatientIdentityReadStore readStore,
        IdentitySealer sealer,
        CancellationToken cancellationToken)
    {
        var tenant = KernelRequestTenant.Get(context);

        var canSearch = await probe
            .CanIAsync(tenant, PatientSearchCapability, NodeRef.For(tenant), cancellationToken)
            .ConfigureAwait(false);
        if (!canSearch.Permitted)
        {
            return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
        }

        var trimmedQuery = (q ?? string.Empty).Trim();
        var activeTypes = await readStore.ListIdentifierTypesAsync(tenant, cancellationToken).ConfigureAwait(false);
        var typeById = activeTypes.ToDictionary(t => t.Id);

        IdentifierTypePolicyView? resolvedType = null;
        if (!string.IsNullOrWhiteSpace(identifierType))
        {
            resolvedType = ResolveIdentifierType(activeTypes, identifierType.Trim());
            if (resolvedType is null)
            {
                return KernelProblems.BadRequest(
                    "Unknown identifier type",
                    $"Identifier type '{identifierType.Trim()}' is not active in this tenant.");
            }
        }

        var minLength = resolvedType?.MinSearchLength ?? DefaultMinSearchLength;
        if (trimmedQuery.Length < minLength)
        {
            return KernelProblems.BadRequest(
                "Search query too short",
                $"Enter at least {minLength} characters to search.");
        }

        var effectiveLimit = Math.Clamp(limit ?? DefaultSearchLimit, 1, MaxSearchLimit);

        var normalizedIdentifierQuery = trimmedQuery.ToUpperInvariant();
        IReadOnlyList<byte[]> nameHashes = resolvedType is null
            ? ComputeNameQueryHashes(sealer, tenant, trimmedQuery)
            : [];
        IReadOnlyList<byte[]> identifierHashes = resolvedType is not null
            ? [sealer.IdentifierBlindIndex(tenant, resolvedType.Id, normalizedIdentifierQuery)]
            : activeTypes.Select(t => sealer.IdentifierBlindIndex(tenant, t.Id, normalizedIdentifierQuery)).ToArray();

        var matchedIds = await readStore.SearchActivePatientsAsync(
            tenant,
            nameHashes,
            identifierHashes,
            resolvedType?.Id,
            locationId,
            VisibilityFetchCap,
            cancellationToken).ConfigureAwait(false);

        if (matchedIds.Count == 0)
        {
            return TypedResults.Ok(new KernelPatientSearchResponse([], 0, effectiveLimit, false));
        }

        var participantNodes = matchedIds.Select(pid => NodeRef.For(pid)).ToArray();
        var masks = await KernelReadMasking.MaskAsync(
            visibility,
            actor,
            tenant,
            participantNodes,
            cancellationToken).ConfigureAwait(false);

        var visibleIds = matchedIds
            .Where(pid => masks.For(NodeRef.For(pid)) is null)
            .ToList();

        var totalDistinctPatients = visibleIds.Count;
        var pagedIds = visibleIds.Take(effectiveLimit).ToList();

        var items = new List<KernelPatientSearchCandidate>(pagedIds.Count);

        foreach (var pid in pagedIds)
        {
            var storedIdentifiers = await readStore
                .ListIdentifiersForPatientAsync(tenant, pid, cancellationToken)
                .ConfigureAwait(false);

            var activeIdentifiers = storedIdentifiers.Where(i => !i.IsVoided).ToList();
            var preferred = activeIdentifiers.FirstOrDefault(i => i.IsPreferred)
                ?? activeIdentifiers.FirstOrDefault();

            KernelPatientIdentifierSummary? preferredSummary = null;
            if (preferred is not null)
            {
                typeById.TryGetValue(preferred.IdentifierTypeId, out var policy);
                preferredSummary = new KernelPatientIdentifierSummary(
                    preferred.IdentifierId,
                    preferred.IdentifierTypeId,
                    policy?.Code ?? "UNKNOWN",
                    policy?.DisplayName ?? "Identifier",
                    preferred.LocationId,
                    preferred.IsPreferred,
                    Value: null);
            }

            items.Add(new KernelPatientSearchCandidate(
                pid.Value,
                NodeRef.For(pid).ToString(),
                DisplayName: null,
                preferredSummary,
                activeIdentifiers.Count));
        }

        return TypedResults.Ok(new KernelPatientSearchResponse(
            items,
            totalDistinctPatients,
            effectiveLimit,
            IdentityRevealed: false));
    }

    private static IReadOnlyList<byte[]> ComputeNameQueryHashes(IdentitySealer sealer, TenantId tenant, string query)
    {
        var parts = query.Split([' ', '\t', '-'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return [];
        }

        var hashes = new List<byte[]>(parts.Length);
        foreach (var part in parts)
        {
            if (part.Length >= DefaultMinSearchLength)
            {
                hashes.Add(sealer.NameTokenBlindIndex(tenant, part));
            }
        }

        return hashes;
    }

    private static async Task<string?> TryRevealDisplayNameAsync(
        TenantId tenant,
        ParticipantId participantId,
        IIdentityVaultStore vaultStore,
        IdentitySealer sealer,
        CancellationToken cancellationToken)
    {
        var stored = await vaultStore
            .FindAsync(tenant, IdentityLayer.Person, participantId.Value, cancellationToken)
            .ConfigureAwait(false);
        if (stored?.Sealed is null || stored.ErasedAt is not null)
        {
            return null;
        }

        var details = sealer.Unseal(tenant, IdentityLayer.Person, participantId.Value, stored.Sealed);
        var fullName = $"{details.GivenName} {details.FamilyName}".Trim();
        return string.IsNullOrWhiteSpace(fullName) ? null : fullName;
    }

    private static IdentifierTypePolicyView? ResolveIdentifierType(
        IReadOnlyList<IdentifierTypePolicyView> activeTypes,
        string token)
    {
        if (Guid.TryParse(token, out var id))
        {
            return activeTypes.FirstOrDefault(t => t.Id == id);
        }

        return activeTypes.FirstOrDefault(t => string.Equals(t.Code, token, StringComparison.OrdinalIgnoreCase));
    }

    private static CheckDigitAlgorithm? ParseCheckDigit(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return CheckDigitAlgorithm.None;
        }

        return Enum.TryParse<CheckDigitAlgorithm>(value.Trim(), ignoreCase: true, out var parsed)
            ? parsed
            : null;
    }

    private static IdentifierUniquenessScope? ParseUniqueness(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return IdentifierUniquenessScope.Global;
        }

        return Enum.TryParse<IdentifierUniquenessScope>(value.Trim(), ignoreCase: true, out var parsed)
            ? parsed
            : null;
    }

    private static string ReadIdempotencyKey(HttpContext context) =>
        context.Request.Headers[IdempotencyKeyHeader].FirstOrDefault()?.Trim() ?? string.Empty;

    private static string ReadReason(HttpContext context, IKernelChangeReason changeReason, string? bodyReason)
    {
        var headerReason = (changeReason.Read(context) ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(headerReason) ? (bodyReason ?? string.Empty).Trim() : headerReason;
    }
}
