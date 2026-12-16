using System;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;

using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Cadence.Core.GxP.Security;

/// <summary>Exposes the shared step-up signature and durable replay controls to product modules.</summary>
public static partial class GxPProductSignatures
{
    /// <summary>Requires an authenticated step-up token bound to the specified action and resource.</summary>
    /// <param name="builder">Route handler builder.</param>
    /// <param name="semanticAction">Canonical 21 CFR Part 11 semantic action token.</param>
    /// <param name="resolveAction">Resolves the canonical target action string from the HTTP context.</param>
    public static RouteHandlerBuilder RequireGxPProductSignature(
        this RouteHandlerBuilder builder,
        string semanticAction,
        Func<HttpContext, string> resolveAction) =>
        builder.RequireElectronicSignature(semanticAction, resolveAction);

    /// <summary>
    /// Requires an authenticated step-up token bound to the <see cref="SigTokenBinding"/> computed from the
    /// endpoint's bound arguments (e.g. request body fields), refusing null bindings with <c>401 Unauthorized</c>.
    /// </summary>
    /// <param name="builder">Route handler builder.</param>
    /// <param name="resolveBinding">Resolves the canonical <see cref="SigTokenBinding"/> from bound invocation arguments.</param>
    public static RouteHandlerBuilder RequireGxPProductSignature(
        this RouteHandlerBuilder builder,
        Func<EndpointFilterInvocationContext, SigTokenBinding?> resolveBinding) =>
        builder.RequireElectronicSignature(resolveBinding);

    /// <summary>
    /// Requires an authenticated step-up token bound to <paramref name="semanticAction"/> and the canonical target action
    /// computed from bound endpoint arguments without requiring product assemblies to reference <c>Cadence.Security</c>.
    /// </summary>
    /// <param name="builder">Route handler builder.</param>
    /// <param name="semanticAction">Canonical 21 CFR Part 11 semantic action token.</param>
    /// <param name="resolveBoundAction">Resolves the canonical target action string from bound invocation arguments; null fails closed.</param>
    public static RouteHandlerBuilder RequireGxPProductBoundSignature(
        this RouteHandlerBuilder builder,
        string semanticAction,
        Func<EndpointFilterInvocationContext, string?> resolveBoundAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(semanticAction);
        ArgumentNullException.ThrowIfNull(resolveBoundAction);

        return builder.RequireGxPProductSignature(context =>
        {
            string? action = resolveBoundAction(context);
            return string.IsNullOrWhiteSpace(action)
                ? null
                : new SigTokenBinding(action.Trim(), semanticAction);
        });
    }

    /// <summary>
    /// Derives the verified signer display name exclusively from the verified <c>X-Sig-Token</c> claims
    /// and authenticated <see cref="GxPCallerContext"/>, ignoring any untrusted request body fields.
    /// </summary>
    /// <param name="httpContext">Current HTTP request context after signature filter verification.</param>
    /// <param name="caller">Resolved authenticated GxP caller context.</param>
    public static string ResolveVerifiedSignerDisplayName(HttpContext httpContext, GxPCallerContext caller)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(caller);

        JwtSecurityToken? verifiedToken = httpContext.VerifiedSigToken();
        string? tokenUsername = verifiedToken?.Claims
            .FirstOrDefault(static c => string.Equals(c.Type, SigTokenClaims.Username, StringComparison.Ordinal))
            ?.Value;
        if (!string.IsNullOrWhiteSpace(tokenUsername))
        {
            return tokenUsername.Trim();
        }

        return caller.ActorId.Trim();
    }

    /// <summary>
    /// Extracts the verified single-use <c>jti</c> token identifier from <paramref name="httpContext"/>.
    /// </summary>
    /// <param name="httpContext">Current HTTP request context after signature filter verification.</param>
    public static string? ResolveVerifiedSignatureTokenId(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        string? jti = httpContext.VerifiedSigToken()?.Id;
        return string.IsNullOrWhiteSpace(jti) ? null : jti.Trim();
    }
}
