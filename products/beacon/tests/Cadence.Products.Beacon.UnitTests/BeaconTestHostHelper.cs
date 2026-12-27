using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Database;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Beacon.UnitTests;

/// <summary>
/// Shared lightweight <see cref="SingleProductTestHost"/> wiring helper for Cadence Beacon HTTP unit tests.
/// </summary>
internal static class BeaconTestHostHelper
{
    internal static async Task<SingleProductTestHost> StartSqliteBeaconHostAsync(
        SqliteConnection sqliteConnection,
        string auditActorId,
        RecordingMerkleAuditService auditCapture,
        bool includeReplayCacheAndInMemoryReceipts = false,
        bool includeInRegionResidencyPort = false,
        Action<IServiceCollection>? configureServices = null,
        CancellationToken cancellationToken = default)
    {
        SingleProductTestHost host = await SingleProductTestHost.StartAsync<BeaconModule>(
            builder =>
            {
                builder.Clock = SystemClock.Instance;
                builder.UseSetting("DemographicsEncryption:KeyBase64", TestSecurityContext.DemographicsKeyBase64);
                builder.UseSetting(BiometricLivenessOptions.ConfigurationKey, TestSecurityContext.BiometricLivenessKeyBase64);
                builder.UseSetting("BEACON_COMPREHENSION_TOKEN_KEY", TestSecurityContext.BeaconComprehensionKeyBase64);
                builder.UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey);

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<DbContextOptions<BeaconDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<BeaconDbContext>>();
                    services.AddDbContext<BeaconDbContext>(options =>
                    {
                        options.UseSqlite(sqliteConnection);
                        options.UseInternalServiceProvider(TestEfServiceProviders.Sqlite);
                        options.AddInterceptors(new GxPAuditInterceptor(() => auditActorId, SystemClock.Instance));
                    });

                    services.RemoveAll<IGxPMerkleAuditService>();
                    services.RemoveAll<IGxPMerkleAuditService<BeaconDbContext>>();
                    services.AddSingleton(auditCapture);
                    services.AddSingleton<IGxPMerkleAuditService>(auditCapture);
                    services.AddSingleton<IGxPMerkleAuditService<BeaconDbContext>>(auditCapture);

                    services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableClinicalLock>();

                    if (includeInRegionResidencyPort)
                    {
                        services.AddSingleton<IGxPIdentityResidencyPort, AlwaysInRegionResidencyPort>();
                    }

                    if (includeReplayCacheAndInMemoryReceipts)
                    {
                        services.RemoveAll<ISigTokenUseStore>();
                        services.AddSingleton<ISigTokenUseStore, ReplayCache>();
                        services.RemoveAll<IGxPSignatureReceiptStore>();
                        services.AddSingleton<IGxPSignatureReceiptStore, InMemoryGxPSignatureReceiptStore>();
                    }

                    configureServices?.Invoke(services);
                });
            },
            cancellationToken).ConfigureAwait(false);

        using (IServiceScope initScope = host.Services.CreateScope())
        {
            BeaconDbContext db = initScope.ServiceProvider.GetRequiredService<BeaconDbContext>();
            await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        }

        return host;
    }

    internal sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }

    internal sealed class AlwaysInRegionResidencyPort : IGxPIdentityResidencyPort
    {
        public Task<GxPResidencyCheckResult> EnsureResidencyAsync(
            ClinicalTenantId tenantId,
            CancellationToken cancellationToken) =>
            Task.FromResult(GxPResidencyCheckResult.Allowed("EU", "EU"));
    }

    internal sealed class RecordingMerkleAuditService : IGxPMerkleAuditService, IGxPMerkleAuditService<BeaconDbContext>
    {
        private readonly object _gate = new();
        private readonly List<GxPAuditEntryInput> _entries = [];

        public IReadOnlyList<GxPAuditEntryInput> Entries
        {
            get
            {
                lock (_gate)
                {
                    return [.. _entries];
                }
            }
        }

        public GxPAuditChainEntry Append(GxPAuditEntryInput input)
        {
            lock (_gate)
            {
                _entries.Add(input);
                return new GxPAuditChainEntry(
                    Guid.NewGuid(),
                    input.TenantId,
                    input.ActorId,
                    input.Action,
                    input.EntityName,
                    input.EntityKey,
                    input.ReasonForChange,
                    "GENESIS",
                    $"hash-{_entries.Count}",
                    input.OccurredAtUtc);
            }
        }

        public void AppendWithActiveWrite(GxPAuditEntryInput input) => Append(input);

        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default) =>
            Task.FromResult(Append(input));

        public Task<GxPAuditChainEntry> StageAppendAsync(
            BeaconDbContext db,
            GxPAuditEntryInput input,
            CancellationToken cancellationToken = default) =>
            AppendAsync(input, cancellationToken);

        public IReadOnlyList<GxPAuditChainEntry> GetChain(ClinicalTenantId tenantId, string? entityName = null) => [];

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(GetChain(tenantId, entityName));

        public GxPAuditVerificationResult VerifyChain(ClinicalTenantId tenantId, string? entityName = null) =>
            new(true, _entries.Count, null);

        public Task<GxPAuditVerificationResult> VerifyChainAsync(ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(VerifyChain(tenantId, entityName));
    }
}
