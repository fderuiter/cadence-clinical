using System;

using Cadence.Core.GxP.Persistence;
using Cadence.Database.Signatures;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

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

    /// <summary>Uses the specified product context for durable, host-wide token consumption.</summary>
    public static IServiceCollection AddGxPProductSignatureTokens<TContext>(this IServiceCollection services)
        where TContext : GxPModuleDbContext =>
        services.AddCadenceDurableSigTokenStore<TContext>();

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
}
