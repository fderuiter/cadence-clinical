using System;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Recovery;
using Cadence.Core.GxP.Signatures;
using Cadence.Database;
using Cadence.Database.Signatures;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Security;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Core.GxP.Security;

/// <summary>Exposes the shared step-up signature and durable replay controls to product modules.</summary>
public static class GxPProductSignatures
{
    /// <summary>Requires an authenticated step-up token bound to the specified action and resource.</summary>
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
    /// Registers the single Core-owned durable signature token store (<see cref="CoreSignatureTokenDbContext"/>)
    /// for <c>Cadence.Platform.Host</c>, replacing any process-local replay cache so every product module shares
    /// one global replay-prevention domain regardless of module registration order.
    /// </summary>
    /// <param name="services">Host service collection.</param>
    /// <param name="configuration">Host configuration providing the PostgreSQL connection string.</param>
    public static IServiceCollection AddCoreGxPDurableSignatureTokens(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.RegisterCadencePostgresDbContext<CoreSignatureTokenDbContext>(
            configuration,
            environment: null,
            schema: CoreSignatureTokenDbContext.CoreSchemaName,
            configureOptions: static (_, options) =>
                options.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning)));

        services.RemoveAll<IGxPSignatureReceiptStore>();
        services.AddSingleton<IGxPSignatureReceiptStore, PostgresGxPSignatureReceiptStore>();
        services.TryAddSingleton<ISigTokenRetentionGuard, CoreSignatureReceiptRetentionGuard>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRecoverySchemaParticipant, CoreSignatureRecoveryParticipant>());
        return services.AddCadenceDurableSigTokenStore<CoreSignatureTokenDbContext>();
    }

    /// <summary>
    /// Opt-in durable token store registration for standalone single-module hosts.
    /// When a durable <see cref="IDurableSigTokenUseStore"/> (such as Core's platform-wide store) is already
    /// registered, this method preserves it so module registration order never clobbers the host-wide store.
    /// </summary>
    public static IServiceCollection AddGxPProductSignatureTokens<TContext>(this IServiceCollection services)
        where TContext : GxPModuleDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        if (HasDurableSigTokenUseStore(services))
        {
            return services;
        }

        return services.AddCadenceDurableSigTokenStore<TContext>();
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

    /// <summary>Maps the persistent store for consumed step-up tokens.</summary>
    public static void ConfigureGxPProductSignatureTokens(this ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());

    /// <summary>Creates the single-use token store and its expiry index in a product migration.</summary>
    public static void CreateGxPProductSignatureTokens(this MigrationBuilder migrationBuilder, string schema)
    {
        migrationBuilder.CreateTable(
            name: "consumed_signature_tokens",
            schema: schema,
            columns: table => new
            {
                TokenId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RetainUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_consumed_signature_tokens", token => token.TokenId));

        migrationBuilder.CreateIndex(
            name: "IX_consumed_signature_tokens_RetainUntil",
            schema: schema,
            table: "consumed_signature_tokens",
            column: "RetainUntil");
    }

    private static bool HasDurableSigTokenUseStore(IServiceCollection services) =>
        services.Any(static descriptor =>
            descriptor.ServiceType == typeof(ISigTokenUseStore)
            && ((descriptor.ImplementationType is not null
                    && typeof(IDurableSigTokenUseStore).IsAssignableFrom(descriptor.ImplementationType))
                || descriptor.ImplementationInstance is IDurableSigTokenUseStore));
}
