using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Kernel.Time;
using Cadence.Products.Atlas;
using Cadence.Products.Atlas.Persistence;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// Shared lightweight <see cref="SingleProductTestHost"/> wiring helper for Cadence Atlas HTTP unit tests.
/// </summary>
internal static class AtlasTestHostHelper
{
    internal static Task<SingleProductTestHost> StartAtlasHostAsync(
        string dbPrefix,
        IGxPClinicalWriteLock? writeLock = null,
        bool useInMemorySignatureReceipts = false,
        Action<IServiceCollection>? configureServices = null,
        CancellationToken cancellationToken = default,
        Action<SingleProductTestHostBuilder>? configureBuilder = null)
    {
        return SingleProductTestHost.StartAsync<AtlasModule>(
            builder =>
            {
                builder.Clock = SystemClock.Instance;
                configureBuilder?.Invoke(builder);
                builder.ConfigureServices(services =>
                {
                    ReplaceInMemoryDb<AtlasDbContext>(services, dbPrefix);
                    ReplaceInMemoryDb<CoreSignatureTokenDbContext>(services, $"{dbPrefix}-sig-tokens");
                    ReplaceInMemoryDb<CoreAuditDbContext>(services, $"{dbPrefix}-core-audit");

                    if (useInMemorySignatureReceipts)
                    {
                        services.RemoveAll<IGxPSignatureReceiptStore>();
                        services.AddSingleton<IGxPSignatureReceiptStore, InMemoryGxPSignatureReceiptStore>();
                    }

                    if (writeLock is not null)
                    {
                        services.RemoveAll<IGxPClinicalWriteLock>();
                        services.AddSingleton(writeLock);
                    }

                    configureServices?.Invoke(services);
                });
            },
            cancellationToken);
    }

    internal static void ReplaceInMemoryDb<TContext>(IServiceCollection services, string dbName)
        where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
            options.UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions);
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        });
    }

    internal sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }

    internal sealed class ToggleableClinicalWriteLock : IGxPClinicalWriteLock
    {
        public bool IsWritable { get; set; } = true;

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(IsWritable);
    }
}
