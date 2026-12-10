using System;

using Cadence.Core.GxP.Signatures;
using Cadence.Database.Signatures;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Core.GxP.Persistence;

/// <summary>
/// Core-owned EF Core <see cref="DbContext"/> holding the single platform-wide durable single-use signature token
/// store (<c>core.consumed_signature_tokens</c>) and durable electronic signature receipts
/// (<c>core.electronic_signature_receipts</c>) shared across every product module in <c>Cadence.Platform.Host</c>
/// (21 CFR 11.200(a), ADR-2515).
/// </summary>
/// <param name="options">EF Core database context options.</param>
public sealed class CoreSignatureTokenDbContext(DbContextOptions<CoreSignatureTokenDbContext> options) : DbContext(options)
{
    /// <summary>Dedicated PostgreSQL schema owning Core platform signature replay and receipt records.</summary>
    public const string CoreSchemaName = "core";

    /// <summary>Durable single-use consumed step-up signature tokens.</summary>
    public DbSet<ConsumedSignatureToken> ConsumedSignatureTokens => Set<ConsumedSignatureToken>();

    /// <summary>Durable 21 CFR Part 11 keyed HMAC-SHA256 electronic signature receipts.</summary>
    public DbSet<ElectronicSignatureReceiptRecord> ElectronicSignatureReceipts => Set<ElectronicSignatureReceiptRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema(CoreSchemaName);
        modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());
        modelBuilder.ApplyConfiguration(new ElectronicSignatureReceiptConfiguration());
    }
}
