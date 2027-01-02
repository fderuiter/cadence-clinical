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
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Api;

/// <summary>Request body for <c>POST /api/v1/kernel/accounts</c> (<c>WORK-FEAT-768</c>).</summary>
public sealed record KernelCreateDelegatedAccountRequest(
    Guid? AccountId,
    string? RoleCode,
    string? Username = null,
    string? Email = null,
    bool TargetRoleIsPrivileged = false,
    string? ReasonForChange = null);

/// <summary>Request body for <c>POST /api/v1/kernel/accounts/{accountId}/lockout</c> (<c>WORK-FEAT-769</c>).</summary>
public sealed record KernelRecordAccountLockoutRequest(
    int FailedAttemptCount,
    int? LockoutWindowSeconds = null,
    string? ReasonForChange = null);

/// <summary>Request body for <c>POST /api/v1/kernel/accounts/{accountId}/unlock</c> (<c>WORK-FEAT-770</c>).</summary>
public sealed record KernelClearAccountLockoutRequest(
    string? RoleDescription = null,
    string? ReasonForChange = null);

/// <summary>Wire representation of a tenant-scoped account security record (<c>WORK-FEAT-768</c>, <c>WORK-FEAT-770</c>).</summary>
public sealed record KernelAccountSecurityResponse(
    Guid AccountId,
    string StoredRole,
    RoleId? RoleId,
    string? Username,
    string? Email,
    bool IsLocked,
    int FailedAttemptCount,
    DateTimeOffset? LockedUntilUtc,
    int LockoutWindowSeconds,
    long SecurityRevision)
{
    internal static KernelAccountSecurityResponse From(AccountSecurityRecord record, DateTimeOffset now) =>
        new(
            record.AccountId,
            record.StoredRole,
            record.RoleId,
            record.Username,
            record.Email,
            record.IsLockedAt(now),
            record.FailedAttemptCount,
            record.IsLockedAt(now) ? record.LockedUntilUtc : null,
            record.LockoutWindowSeconds,
            record.SecurityRevision);
}

/// <summary>Wire representation of deterministic timed lockout status (<c>WORK-FEAT-769</c>).</summary>
public sealed record KernelAccountLockoutStatusResponse(
    Guid AccountId,
    bool IsLocked,
    DateTimeOffset? LockedUntilUtc,
    int RemainingWindowSeconds,
    int LockoutWindowSeconds,
    int FailedAttemptCount,
    DateTimeOffset EvaluatedAtUtc)
{
    internal static KernelAccountLockoutStatusResponse From(AccountLockoutStatus status) =>
        new(
            status.AccountId,
            status.IsLocked,
            status.LockedUntilUtc,
            status.RemainingWindowSeconds,
            status.LockoutWindowSeconds,
            status.FailedAttemptCount,
            status.EvaluatedAtUtc);
}

/// <summary>
/// Tenant-scoped HTTP endpoints for delegated account creation, timed account lockout evaluation,
/// and delegated lockout clearance (<c>WORK-FEAT-768</c>, <c>WORK-FEAT-769</c>, <c>WORK-FEAT-770</c>).
/// Mapped inside <see cref="KernelTrustEndpoints.MapKernelTrust"/> under <c>/api/v1/kernel/accounts</c>.
/// </summary>
public static class KernelAccountStewardshipEndpoints
{
    /// <summary>Maps tenant-scoped account stewardship routes onto the kernel route group.</summary>
    public static RouteGroupBuilder MapKernelAccountStewardship(this RouteGroupBuilder kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        var group = kernel.MapGroup(string.Empty).AddEndpointFilter<KernelTenantFilter>().WithTags("Kernel trust");

        group.MapPost("/accounts", CreateDelegatedAccountAsync)
            .WithName("KernelCreateDelegatedAccount")
            .WithSummary("Atomically creates a delegated account with an initial role assignment within the administrator's privilege ceiling (account.create).")
            .Produces<KernelAccountSecurityResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/accounts/{accountId:guid}/lockout", GetAccountLockoutAsync)
            .WithName("KernelGetAccountLockout")
            .WithSummary("Evaluates an account's timed lockout status deterministically against IClock (account.lockout.read).")
            .Produces<KernelAccountLockoutStatusResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/accounts/{accountId:guid}/lockout", RecordAccountLockoutAsync)
            .WithName("KernelRecordAccountLockout")
            .WithSummary("Records a timed lockout window on an account (account.security_state.update).")
            .Produces<KernelAccountLockoutStatusResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/accounts/{accountId:guid}/unlock", ClearAccountLockoutAsync)
            .WithName("KernelClearAccountLockout")
            .WithSummary("Clears an account lockout and resets failed attempts when authorized for the stored role (account.lockout.clear).")
            .Produces<KernelAccountSecurityResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return kernel;
    }

    internal static async Task<Results<Created<KernelAccountSecurityResponse>, ProblemHttpResult>> CreateDelegatedAccountAsync(
        KernelCreateDelegatedAccountRequest? request,
        HttpContext context,
        ICurrentActor currentActor,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.RoleCode))
        {
            return KernelProblems.BadRequest("Invalid account creation request", "Supply role_code.");
        }

        var tenant = KernelRequestTenant.Get(context);
        var service = context.RequestServices.GetService<AccountSecurityStewardshipService>();
        if (service is null)
        {
            return KernelErrorEndpoints.Problem(AccountSecurityErrors.Unauthorized);
        }

        var authority = await ResolveCallerAuthorityAsync(tenant, currentActor.Actor, context, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        if (authority is null)
        {
            return KernelErrorEndpoints.Problem(AccountSecurityErrors.Unauthorized);
        }

        Guid accountId = request.AccountId is { } given && given != Guid.Empty
            ? given
            : Guid.CreateVersion7();

        var result = await service.CreateDelegatedAccountAsync(
            tenant,
            new CreateDelegatedAccountRequest(
                accountId,
                request.RoleCode,
                request.Username,
                request.Email,
                TargetRoleIsPrivileged: request.TargetRoleIsPrivileged,
                ReasonForChange: request.ReasonForChange),
            authority,
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        var response = KernelAccountSecurityResponse.From(result.Value!, clock.UtcNow);
        return TypedResults.Created($"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/accounts/{response.AccountId:D}", response);
    }

    internal static async Task<Results<Ok<KernelAccountLockoutStatusResponse>, ProblemHttpResult>> GetAccountLockoutAsync(
        Guid accountId,
        HttpContext context,
        ICurrentActor currentActor,
        IClock clock,
        CancellationToken cancellationToken)
    {
        var tenant = KernelRequestTenant.Get(context);
        var service = context.RequestServices.GetService<AccountSecurityStewardshipService>();
        if (service is null)
        {
            return KernelErrorEndpoints.Problem(AccountSecurityErrors.Unauthorized);
        }

        var authority = await ResolveCallerAuthorityAsync(tenant, currentActor.Actor, context, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        if (authority is null)
        {
            return KernelErrorEndpoints.Problem(AccountSecurityErrors.Unauthorized);
        }

        var result = await service.EvaluateLockoutAsync(tenant, accountId, authority, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        return TypedResults.Ok(KernelAccountLockoutStatusResponse.From(result.Value!));
    }

    internal static async Task<Results<Ok<KernelAccountLockoutStatusResponse>, ProblemHttpResult>> RecordAccountLockoutAsync(
        Guid accountId,
        KernelRecordAccountLockoutRequest? request,
        HttpContext context,
        ICurrentActor currentActor,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return KernelProblems.BadRequest("Invalid lockout request", "Supply failed_attempt_count.");
        }

        var tenant = KernelRequestTenant.Get(context);
        var service = context.RequestServices.GetService<AccountSecurityStewardshipService>();
        if (service is null)
        {
            return KernelErrorEndpoints.Problem(AccountSecurityErrors.Unauthorized);
        }

        var authority = await ResolveCallerAuthorityAsync(tenant, currentActor.Actor, context, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        if (authority is null)
        {
            return KernelErrorEndpoints.Problem(AccountSecurityErrors.Unauthorized);
        }

        var result = await service.RecordLockoutAsync(
            tenant,
            accountId,
            request.FailedAttemptCount,
            request.LockoutWindowSeconds,
            authority,
            request.ReasonForChange,
            cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        return TypedResults.Ok(KernelAccountLockoutStatusResponse.From(result.Value!));
    }

    internal static async Task<Results<Ok<KernelAccountSecurityResponse>, ProblemHttpResult>> ClearAccountLockoutAsync(
        Guid accountId,
        KernelClearAccountLockoutRequest? request,
        HttpContext context,
        ICurrentActor currentActor,
        IClock clock,
        CancellationToken cancellationToken)
    {
        var tenant = KernelRequestTenant.Get(context);
        var service = context.RequestServices.GetService<AccountSecurityStewardshipService>();
        if (service is null)
        {
            return KernelErrorEndpoints.Problem(AccountSecurityErrors.Unauthorized);
        }

        var authority = await ResolveCallerAuthorityAsync(tenant, currentActor.Actor, context, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        if (authority is null)
        {
            return KernelErrorEndpoints.Problem(AccountSecurityErrors.Unauthorized);
        }

        var result = await service.ClearLockoutAsync(
            tenant,
            accountId,
            request?.RoleDescription,
            authority,
            request?.ReasonForChange,
            cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        return TypedResults.Ok(KernelAccountSecurityResponse.From(result.Value!, clock.UtcNow));
    }

    private static async Task<DelegatedSecurityAuthority?> ResolveCallerAuthorityAsync(
        TenantId tenant,
        Actor? actor,
        HttpContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (actor is null)
        {
            return null;
        }

        var evaluator = context.RequestServices.GetService<IAuthorizationEvaluator>();
        if (evaluator is null)
        {
            return null;
        }

        var tenantRef = NodeRef.For(tenant);
        var grants = new HashSet<string>(StringComparer.Ordinal);
        (string Token, VerbClass Verb)[] checks =
        [
            (AccountSecurityCapabilities.CreateAccount, VerbClass.Execute),
            (AccountSecurityCapabilities.AssignPrivilegedRole, VerbClass.Approve),
            (AccountSecurityCapabilities.ReadLockout, VerbClass.Read),
            (AccountSecurityCapabilities.UnlockAccount, VerbClass.Execute),
            (AccountSecurityCapabilities.UpdateSecurityState, VerbClass.Execute),
        ];

        foreach (var (token, verb) in checks)
        {
            var decision = await evaluator.EvaluateAsync(
                new AuthorizationRequest(actor, tenant, new Capability(token, verb), tenantRef, now, now),
                cancellationToken).ConfigureAwait(false);
            if (decision.Permitted)
            {
                grants.Add(token);
            }
        }

        var delegableCapabilities = new HashSet<string>(StringComparer.Ordinal);
        var manageableRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var authorityStore = context.RequestServices.GetService<IAuthorityStore>();
        if (authorityStore is not null)
        {
            IReadOnlyList<Grant> heldGrants = await authorityStore.GrantsHeldAsync(tenant, actor, cancellationToken).ConfigureAwait(false);
            var activeDelegable = heldGrants
                .Where(g => g.WithGrantOption && g.IsInEffect(now, now))
                .ToList();

            var roleIds = activeDelegable
                .Where(g => g.RoleId is not null)
                .Select(g => g.RoleId!.Value)
                .Distinct()
                .ToList();
            IReadOnlyList<Role> roles = roleIds.Count == 0
                ? []
                : await authorityStore.RolesAsync(tenant, roleIds, cancellationToken).ConfigureAwait(false);
            var rolesById = roles.ToDictionary(r => r.Id);

            foreach (var grant in activeDelegable)
            {
                if (!string.IsNullOrWhiteSpace(grant.Capability))
                {
                    delegableCapabilities.Add(grant.Capability);
                }

                if (grant.RoleId is { } rid && rolesById.TryGetValue(rid, out var role))
                {
                    manageableRoles.Add(role.Code);
                    foreach (var cap in role.Capabilities)
                    {
                        delegableCapabilities.Add(cap);
                    }
                }
            }
        }

        return new DelegatedSecurityAuthority(
            actor.Id,
            grants,
            manageableRoles,
            HasExplicitSecurityServiceAuthority: actor.Kind == ActorKind.ServiceAccount && grants.Contains(AccountSecurityCapabilities.UpdateSecurityState),
            DelegableCapabilities: delegableCapabilities,
            HasPrivilegedRoleAuthority: grants.Contains(AccountSecurityCapabilities.AssignPrivilegedRole));
    }
}
