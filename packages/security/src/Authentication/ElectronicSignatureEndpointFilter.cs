using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cadence.Security.Authentication;

/// <summary>
/// Requires a fresh e-signature step-up token (<c>X-Sig-Token</c>) on a signature-gated endpoint. The token
/// must have been issued to the authenticated caller for this exact action and semantic action, and is
/// consumed on use. Anything else is answered with 401 <c>REAUTHENTICATION_REQUIRED</c> before the handler
/// runs, so no write happens.
/// @req:SRS-SYS-005
/// </summary>
public sealed class ElectronicSignatureEndpointFilter(
    Func<EndpointFilterInvocationContext, SigTokenBinding?> resolveBinding,
    Func<EndpointFilterInvocationContext, bool>? requiresSignature = null) : IEndpointFilter
{
    /// <summary>A filter binding the token to <paramref name="semanticAction"/> on the action the request names.</summary>
    public ElectronicSignatureEndpointFilter(string semanticAction, Func<HttpContext, string> resolveAction)
        : this(context => new SigTokenBinding(resolveAction(context.HttpContext), semanticAction))
    {
    }

    /// <summary>The <see cref="HttpContext.Items"/> key holding the verified, consumed token.</summary>
    public const string VerifiedTokenItemKey = "Cadence.VerifiedSigToken";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (requiresSignature is not null && !requiresSignature(context))
        {
            return await next(context).ConfigureAwait(false);
        }

        var httpContext = context.HttpContext;
        string? userId = httpContext.User.FindFirst(CadenceClaimTypes.Subject)?.Value;
        byte[] secretBytes = httpContext.RequestServices
            .GetRequiredService<IOptionsMonitor<GatewayAuthenticationOptions>>()
            .Get(GatewayAuthenticationHandler.SchemeName)
            .GetGatewaySecretBytes();
        // A binding the request cannot produce (for example a batch body that does not parse) signs nothing.
        var binding = resolveBinding(context);
        if (string.IsNullOrWhiteSpace(userId) || secretBytes.Length == 0 || binding is null)
        {
            return ReauthenticationRequired();
        }

        var verifier = httpContext.RequestServices.GetRequiredService<SigTokenVerifier>();
        System.IdentityModel.Tokens.Jwt.JwtSecurityToken token;
        try
        {
            token = verifier.ValidateBound(
                httpContext.Request.Headers[GatewayHeaders.SigToken].ToString(),
                userId,
                binding,
                secretBytes);
        }
        catch (UnauthorizedAccessException)
        {
            return ReauthenticationRequired();
        }

        var prechecks = httpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<ISignaturePreConsumeCheck>();
        if (prechecks is { Count: > 0 })
        {
            foreach (var precheck in prechecks)
            {
                if (await precheck.ValidateBeforeConsumeAsync(context).ConfigureAwait(false) is { } rejection)
                {
                    return rejection;
                }
            }
        }

        try
        {
            await verifier.ConsumeAsync(token, httpContext.RequestAborted).ConfigureAwait(false);
            httpContext.Items[VerifiedTokenItemKey] = token;
        }
        catch (UnauthorizedAccessException)
        {
            return ReauthenticationRequired();
        }

        return await next(context).ConfigureAwait(false);
    }

    /// <summary>The contract's 401 body (§3.1), as ProblemDetails.</summary>
    public static IResult ReauthenticationRequired() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Re-authentication required",
            detail: SigTokenVerifier.ReauthenticationRequired,
            extensions: new Dictionary<string, object?>
            {
                ["error"] = SigTokenVerifier.ReauthenticationRequired,
                ["message"] = "21 CFR Part 11 mandate: Re-authentication is required.",
            });
}

/// <summary>
/// Endpoint metadata evaluated by <see cref="ElectronicSignatureEndpointFilter"/> after non-consuming
/// <see cref="SigTokenVerifier.ValidateBound"/> succeeds and before durable <see cref="SigTokenVerifier.ConsumeAsync"/>
/// records the token's <c>jti</c>, so recoverable request validation failures do not burn a rate-limited step-up token.
/// </summary>
public interface ISignaturePreConsumeCheck
{
    /// <summary>Returns a rejection <see cref="IResult"/> to short-circuit before consuming the token, or null to proceed.</summary>
    ValueTask<IResult?> ValidateBeforeConsumeAsync(EndpointFilterInvocationContext context);
}

internal sealed class DelegateSignaturePreConsumeCheck(
    Func<EndpointFilterInvocationContext, ValueTask<IResult?>> check) : ISignaturePreConsumeCheck
{
    public ValueTask<IResult?> ValidateBeforeConsumeAsync(EndpointFilterInvocationContext context) => check(context);
}

/// <summary>Endpoint metadata marking a route gated by <c>RequireElectronicSignature</c>.</summary>
public sealed class ElectronicSignatureRequired
{
    /// <summary>The shared instance.</summary>
    public static ElectronicSignatureRequired Instance { get; } = new();

    private ElectronicSignatureRequired()
    {
    }
}

public static class ElectronicSignatureEndpointExtensions
{
    /// <summary>
    /// Gates the endpoint on an e-signature step-up token bound to <paramref name="semanticAction"/> and to the
    /// concrete action <paramref name="resolveAction"/> computes from the request (normally the canonical path
    /// of the target resource, so a token for record A cannot sign record B).
    /// </summary>
    public static RouteHandlerBuilder RequireElectronicSignature(
        this RouteHandlerBuilder builder,
        string semanticAction,
        Func<HttpContext, string> resolveAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(semanticAction);
        ArgumentNullException.ThrowIfNull(resolveAction);

        return builder
            .AddEndpointFilter(new ElectronicSignatureEndpointFilter(semanticAction, resolveAction))
            .WithMetadata(ElectronicSignatureRequired.Instance)
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    /// <summary>
    /// Gates the endpoint on an e-signature step-up token bound to the <see cref="SigTokenBinding"/>
    /// <paramref name="resolveBinding"/> computes from the bound arguments, for endpoints whose binding depends on the
    /// request body (a batch id over the signed targets). A null binding is refused.
    /// </summary>
    public static RouteHandlerBuilder RequireElectronicSignature(
        this RouteHandlerBuilder builder,
        Func<EndpointFilterInvocationContext, SigTokenBinding?> resolveBinding)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(resolveBinding);

        return builder
            .AddEndpointFilter(new ElectronicSignatureEndpointFilter(resolveBinding))
            .WithMetadata(ElectronicSignatureRequired.Instance)
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    /// <summary>
    /// Gates the endpoint on an e-signature step-up token whenever <paramref name="requiresSignature"/> returns
    /// <see langword="true"/> for the bound request (for example, irreversible <c>UNBLINDED</c> and <c>WITHDRAWN</c>
    /// participant transitions on a shared state-transition route), while allowing routine invocations through.
    /// </summary>
    public static RouteHandlerBuilder RequireElectronicSignatureWhen(
        this RouteHandlerBuilder builder,
        Func<EndpointFilterInvocationContext, bool> requiresSignature,
        Func<EndpointFilterInvocationContext, SigTokenBinding?> resolveBinding)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(requiresSignature);
        ArgumentNullException.ThrowIfNull(resolveBinding);

        return builder
            .AddEndpointFilter(new ElectronicSignatureEndpointFilter(resolveBinding, requiresSignature))
            .WithMetadata(ElectronicSignatureRequired.Instance)
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    /// <summary>
    /// Gates the endpoint on an e-signature step-up token whenever <paramref name="requiresSignature"/> returns
    /// <see langword="true"/>, binding the token to the semantic action and concrete resource path computed from
    /// <see cref="HttpContext"/>.
    /// </summary>
    public static RouteHandlerBuilder RequireElectronicSignatureWhen(
        this RouteHandlerBuilder builder,
        Func<EndpointFilterInvocationContext, bool> requiresSignature,
        Func<HttpContext, string> resolveSemanticAction,
        Func<HttpContext, string> resolveAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(requiresSignature);
        ArgumentNullException.ThrowIfNull(resolveSemanticAction);
        ArgumentNullException.ThrowIfNull(resolveAction);

        return builder.RequireElectronicSignatureWhen(
            requiresSignature,
            context => new SigTokenBinding(
                resolveAction(context.HttpContext),
                resolveSemanticAction(context.HttpContext)));
    }

    /// <summary>
    /// Registers a validation callback executed after <see cref="SigTokenVerifier.ValidateBound"/> succeeds and before
    /// <see cref="SigTokenVerifier.ConsumeAsync"/> records the step-up token's <c>jti</c>.
    /// </summary>
    public static RouteHandlerBuilder AddSignaturePreConsumeCheck(
        this RouteHandlerBuilder builder,
        Func<HttpContext, IResult?> check)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(check);

        return builder.WithMetadata(
            new DelegateSignaturePreConsumeCheck(context => ValueTask.FromResult(check(context.HttpContext))));
    }

    /// <summary>The token the filter verified and consumed for this request, or null when no filter ran.</summary>
    public static System.IdentityModel.Tokens.Jwt.JwtSecurityToken? VerifiedSigToken(this HttpContext httpContext) =>
        httpContext?.Items[ElectronicSignatureEndpointFilter.VerifiedTokenItemKey] as System.IdentityModel.Tokens.Jwt.JwtSecurityToken;
}
