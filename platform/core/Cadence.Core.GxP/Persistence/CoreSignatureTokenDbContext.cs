using System;

using Cadence.Database.Signatures;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Core.GxP.Persistence;

/// <summary>
/// Core-owned EF Core <see cref="DbContext"/> holding the single platform-wide durable single-use signature token
/// store (<c>core.consumed_signature_tokens</c>) shared across every product module in <c>Cadence.Platform.Host</c>
/// (21 CFR 11.200(a), ADR-2515).
/// </summary>
/// <param name="options">EF Core database context options.</param>
public sealed class CoreSignatureTokenDbContext(DbContextOptions<CoreSignatureTokenDbContext> options) : DbContext(options)
{
    /// <summary>Dedicated PostgreSQL schema owning Core platform signature replay records.</summary>
    public const string CoreSchemaName = "core";

    /// <summary>Durable single-use consumed step-up signature tokens.</summary>
    public DbSet<ConsumedSignatureToken> ConsumedSignatureTokens => Set<ConsumedSignatureToken>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema(CoreSchemaName);
        modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());
    }
}
