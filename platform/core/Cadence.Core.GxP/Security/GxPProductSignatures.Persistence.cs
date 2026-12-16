using System;
using System.Linq;

using Cadence.Core.GxP.Persistence;
using Cadence.Database.Signatures;
using Cadence.Security.Authentication;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Security;

public static partial class GxPProductSignatures
{
    /// <summary>
    /// Opt-in durable token store registration for standalone single-module hosts.
    /// When a durable <see cref="IDurableSigTokenUseStore"/> (such as Core's platform-wide store) is already
    /// registered, this method preserves it so module registration order never clobbers the host-wide store.
    /// </summary>
    /// <typeparam name="TContext">Product module database context type.</typeparam>
    /// <param name="services">Host service collection.</param>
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

    /// <summary>Maps the persistent store for consumed step-up tokens.</summary>
    /// <param name="modelBuilder">Entity Framework Core model builder.</param>
    public static void ConfigureGxPProductSignatureTokens(this ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());

    /// <summary>Creates the single-use token store and its expiry index in a product migration.</summary>
    /// <param name="migrationBuilder">Entity Framework Core migration builder.</param>
    /// <param name="schema">Target PostgreSQL schema name.</param>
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
