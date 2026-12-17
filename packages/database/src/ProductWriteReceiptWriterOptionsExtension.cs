using System;
using System.Collections.Generic;
using System.Threading;

using Cadence.Kernel.Recovery;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Database;

/// <summary>
/// Ambient scope allowing tests or non-DI callers to attach an <see cref="IProductWriteReceiptWriter"/> to
/// <see cref="GxPProductWriteTransaction.PersistAuditedChangesAsync{TResult}"/> without modifying DbContext DI setup.
/// </summary>
public static class ProductWriteReceiptWriterAmbient
{
    private static readonly AsyncLocal<IProductWriteReceiptWriter?> CurrentWriter = new();

    /// <summary>Gets the ambient <see cref="IProductWriteReceiptWriter"/> for the current async flow, if any.</summary>
    public static IProductWriteReceiptWriter? Current => CurrentWriter.Value;

    /// <summary>Pushes <paramref name="writer"/> onto the current async flow until the returned lease is disposed.</summary>
    public static IDisposable Push(IProductWriteReceiptWriter? writer)
    {
        IProductWriteReceiptWriter? previous = CurrentWriter.Value;
        CurrentWriter.Value = writer;
        return new Lease(previous);
    }

    private sealed class Lease(IProductWriteReceiptWriter? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CurrentWriter.Value = previous;
        }
    }
}

/// <summary>
/// EF Core options extension carrying the host's <see cref="IProductWriteReceiptWriter"/> so
/// <see cref="GxPProductWriteTransaction"/> can atomically persist durable <see cref="ProductWriteReceipt"/> rows
/// inside every product write transaction without introducing a service-locator dependency or touching host startup.
/// </summary>
internal sealed class ProductWriteReceiptWriterOptionsExtension(IProductWriteReceiptWriter? writer)
    : IDbContextOptionsExtension
{
    private DbContextOptionsExtensionInfo? _info;

    public IProductWriteReceiptWriter? Writer { get; } = writer;

    public DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services)
    {
    }

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "CadenceProductWriteReceiptWriter";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) =>
            other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) =>
            debugInfo["Cadence:ProductWriteReceiptWriter"] = "1";
    }
}

/// <summary>Helpers to attach and resolve <see cref="IProductWriteReceiptWriter"/> on EF Core <see cref="DbContext"/> instances.</summary>
public static class ProductWriteReceiptWriterDbContextExtensions
{
    /// <summary>Attaches an optional <see cref="IProductWriteReceiptWriter"/> to <paramref name="optionsBuilder"/>.</summary>
    public static DbContextOptionsBuilder UseCadenceProductWriteReceiptWriter(
        this DbContextOptionsBuilder optionsBuilder,
        IProductWriteReceiptWriter? writer)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder)
            .AddOrUpdateExtension(new ProductWriteReceiptWriterOptionsExtension(writer));
        return optionsBuilder;
    }

    /// <summary>Resolves the <see cref="IProductWriteReceiptWriter"/> attached to <paramref name="db"/>, if any.</summary>
    internal static IProductWriteReceiptWriter? TryGetProductWriteReceiptWriter(this DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        IDbContextOptions? options = db.GetInfrastructure().GetService<IDbContextOptions>();
        return options?.FindExtension<ProductWriteReceiptWriterOptionsExtension>()?.Writer;
    }
}
