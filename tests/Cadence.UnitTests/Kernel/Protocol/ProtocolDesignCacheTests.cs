using System;
using System.Linq;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol.Design;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Protocol;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Kernel.Protocol;

/// <summary>
/// Unit tests for <see cref="ProtocolDesignCache"/>: frozen <c>(TenantId, ProtocolVersionId, ContentHash)</c> hits,
/// mutable <c>Draft</c> chunked UTF-8 SHA-256 invalidation, bounded LRU eviction, and tenant isolation (<c>K-ID-2</c>).
/// </summary>
public sealed class ProtocolDesignCacheTests
{
    [Fact(DisplayName = "ProtocolDesignCache_FrozenEntries_HitWithoutReparse_EnforceTenantIsolation_AndEvictLru")]
    [Trait("Category", "Unit")]
    [KernelRule("K-ID-2")]
    public void ProtocolDesignCacheFrozenEntriesHitWithoutReparseEnforceTenantIsolationAndEvictLru()
    {
        var cache = new ProtocolDesignCache(maxFrozenEntries: 2, maxDraftEntries: 2);
        var tenantA = TenantId.New();
        var tenantB = TenantId.New();
        var version1 = ProtocolVersionId.New();
        var version2 = ProtocolVersionId.New();
        var version3 = ProtocolVersionId.New();
        var design = ProtocolDesignSamples.MinimalDesign();
        var json = ProtocolDesignDocument.Write(design);
        const string hash1 = "sha256:1111111111111111111111111111111111111111111111111111111111111111";
        const string hash2 = "sha256:2222222222222222222222222222222222222222222222222222222222222222";
        const string hash3 = "sha256:3333333333333333333333333333333333333333333333333333333333333333";

        cache.TryGetFrozen(tenantA, version1, hash1, out _).Should().BeFalse();

        ProtocolDesign? parsed1;
        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            parsed1 = cache.GetOrParse(tenantA, version1, hash1, json);
            reads.Count.Should().Be(1);
        }

        parsed1.Should().NotBeNull();

        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            cache.TryGetFrozen(tenantA, version1, hash1, out var hit).Should().BeTrue();
            ReferenceEquals(hit, parsed1).Should().BeTrue();
            ReferenceEquals(cache.GetOrParse(tenantA, version1, hash1, json), parsed1).Should().BeTrue();
            reads.Count.Should().Be(0, "warm frozen hits must skip ProtocolDesignDocument.Read");
        }

        // Tenant isolation (K-ID-2): tenantB cannot read tenantA's cached ProtocolDesign.
        cache.TryGetFrozen(tenantB, version1, hash1, out _).Should().BeFalse();

        // Populate second entry (version2), refresh version1 to MRU, then insert version3 -> version2 is evicted.
        cache.GetOrParse(tenantA, version2, hash2, json).Should().NotBeNull();
        cache.TryGetFrozen(tenantA, version1, hash1, out _).Should().BeTrue();
        cache.GetOrParse(tenantA, version3, hash3, json).Should().NotBeNull();

        cache.TryGetFrozen(tenantA, version1, hash1, out _).Should().BeTrue("recently accessed version1 stays in LRU");
        cache.TryGetFrozen(tenantA, version3, hash3, out _).Should().BeTrue("newly inserted version3 stays in LRU");
        cache.TryGetFrozen(tenantA, version2, hash2, out _).Should().BeFalse("least-recently-used version2 is evicted");
    }

    [Fact(DisplayName = "ProtocolDesignCache_MutableDraftEntries_ReuseChunkedSha256Digest_AndInvalidateOnEdit")]
    [Trait("Category", "Unit")]
    public void ProtocolDesignCacheMutableDraftEntriesReuseChunkedSha256DigestAndInvalidateOnEdit()
    {
        var cache = new ProtocolDesignCache(maxFrozenEntries: 4, maxDraftEntries: 2);
        var tenant = TenantId.New();
        var version = ProtocolVersionId.New();

        // Build a >20 KB draft protocol design so chunked UTF-8 SHA-256 hashing spans multiple 4 KB char chunks,
        // including surrogate pairs straddling chunk boundaries.
        var concept = new ConceptRef(ConceptId.New(), 1);
        var items = Enumerable.Range(1, 180)
            .Select(i => new CollectionItem($"item_{i}", concept, ValueKind: ObservationValueKind.Text))
            .ToArray();
        var baseDesign = ProtocolDesignSamples.MinimalDesign() with
        {
            CollectionSpecs =
            [
                new CollectionSpec("cs.large", $"Large Clinical Form {"🧪αβγ"[..]}", items),
            ],
        };
        var draftV1Json = ProtocolDesignDocument.Write(baseDesign);
        draftV1Json.Length.Should().BeGreaterThan(16_384);

        // Verify chunked UTF-8 SHA-256 matches one-shot SHA256 over UTF-8 bytes, including surrogate pairs on 4096 boundary.
        var straddling = new string('a', 4095) + "🧪" + new string('b', 5000);
        ProtocolDesignCache.ComputeUtf8Sha256Hex(straddling)
            .Should().Be(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(straddling))));

        ProtocolDesign? draft1;
        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            draft1 = cache.GetOrParse(tenant, version, contentHash: null, draftV1Json);
            reads.Count.Should().Be(1);
        }

        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            var warmDraft1 = cache.GetOrParse(tenant, version, contentHash: null, draftV1Json);
            reads.Count.Should().Be(0, "unchanged mutable Draft content must hit the SHA-256 digest cache");
            ReferenceEquals(warmDraft1, draft1).Should().BeTrue();
        }

        // Revising the mutable draft (ContentHash still null) invalidates immediately and parses the new design.
        var revisedDesign = baseDesign with
        {
            CollectionSpecs =
            [
                .. baseDesign.CollectionSpecs,
                new CollectionSpec("cs.added", "Added Draft Form", [new CollectionItem("item_added", concept)]),
            ],
        };
        var draftV2Json = ProtocolDesignDocument.Write(revisedDesign);

        ProtocolDesign? draft2;
        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            draft2 = cache.GetOrParse(tenant, version, contentHash: null, draftV2Json);
            reads.Count.Should().Be(1, "revised mutable Draft content must re-parse immediately");
        }

        draft2!.CollectionSpecs.Select(s => s.Id).Should().Contain("cs.added");
    }

    [Fact(DisplayName = "KernelProtocolVersionReader_GetDesignAsync_PairsContentWithCurrentHash_WhenRevisionChangesBetweenReads")]
    [Trait("Category", "Unit")]
    public async Task KernelProtocolVersionReaderGetDesignAsyncPairsContentWithCurrentHashWhenRevisionChangesBetweenReads()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var study = StudyId.New();
        var versionId = ProtocolVersionId.New();
        var designA = ProtocolDesignSamples.MinimalDesign() with { Title = "CARDIO-1A" };
        var designB = ProtocolDesignSamples.MinimalDesign() with { Title = "CARDIO-1B-DRAFT" };
        var designC = ProtocolDesignSamples.MinimalDesign() with { Title = "CARDIO-1C-RESUBMITTED" };
        var jsonA = ProtocolDesignDocument.Write(designA);
        var jsonB = ProtocolDesignDocument.Write(designB);
        var jsonC = ProtocolDesignDocument.Write(designC);

        // Scenario 1: InReview (hashA) -> ReturnToDraft + Revise(jsonB) between header read and cache-miss content read.
        var dbRoot1 = new InMemoryDatabaseRoot();
        var dbName1 = $"proto-reader-race-1-{Guid.NewGuid():N}";
        var seedOptions1 = new DbContextOptionsBuilder<KernelDbContext>()
            .UseInMemoryDatabase(dbName1, dbRoot1)
            .UseInternalServiceProvider(TestEfServiceProviders.InMemory)
            .Options;

        var initialHashA = await SeedInReviewVersionAsync(seedOptions1, tenant, study, versionId, jsonA, ct);
        var cache1 = new ProtocolDesignCache();
        var interceptor1 = new SecondQueryCompileHook(() => MutateProtocolVersion(seedOptions1, tenant, versionId, v =>
        {
            v.ReturnToDraft().Should().BeNull();
            v.Revise(jsonB, amendment: null).Should().BeNull();
        }));
        await using var readerProvider1 = new ServiceCollection()
            .AddEntityFrameworkInMemoryDatabase()
            .AddSingleton<IInterceptor>(interceptor1)
            .BuildServiceProvider();
        var readerOptions1 = new DbContextOptionsBuilder<KernelDbContext>()
            .UseInMemoryDatabase(dbName1, dbRoot1)
            .UseInternalServiceProvider(readerProvider1)
            .Options;
        var reader1 = new KernelProtocolVersionReader(new KernelTenantDbContextFactory(new FixedOptionsContextFactory(readerOptions1)), cache1);

        var resolvedDraft = await reader1.GetDesignAsync(tenant, versionId, ct);
        interceptor1.CompiledQueryCount.Should().Be(2);
        resolvedDraft.Should().NotBeNull();
        resolvedDraft!.Title.Should().Be("CARDIO-1B-DRAFT");
        cache1.TryGetFrozen(tenant, versionId, initialHashA, out _).Should().BeFalse(
            "an edited draft read on a cache miss must not be cached under the earlier frozen ContentHash");

        // Revising back to jsonA and resubmitting restores initialHashA and must return designA, not designB.
        MutateProtocolVersion(seedOptions1, tenant, versionId, v =>
        {
            v.Revise(jsonA, amendment: null).Should().BeNull();
            v.SubmitForReview().Should().BeNull();
            v.ContentHash.Should().Be(initialHashA);
        });
        var restoredA = await reader1.GetDesignAsync(tenant, versionId, ct);
        restoredA!.Title.Should().Be("CARDIO-1A");

        // Scenario 2: InReview (hashA) -> ReturnToDraft + Revise(jsonC) + SubmitForReview (hashC) between reads.
        var dbRoot2 = new InMemoryDatabaseRoot();
        var dbName2 = $"proto-reader-race-2-{Guid.NewGuid():N}";
        var seedOptions2 = new DbContextOptionsBuilder<KernelDbContext>()
            .UseInMemoryDatabase(dbName2, dbRoot2)
            .UseInternalServiceProvider(TestEfServiceProviders.InMemory)
            .Options;

        var startHashA = await SeedInReviewVersionAsync(seedOptions2, tenant, study, versionId, jsonA, ct);
        string? newFrozenHashC = null;
        var cache2 = new ProtocolDesignCache();
        var interceptor2 = new SecondQueryCompileHook(() => MutateProtocolVersion(seedOptions2, tenant, versionId, v =>
        {
            v.ReturnToDraft().Should().BeNull();
            v.Revise(jsonC, amendment: null).Should().BeNull();
            v.SubmitForReview().Should().BeNull();
            newFrozenHashC = v.ContentHash;
        }));
        await using var readerProvider2 = new ServiceCollection()
            .AddEntityFrameworkInMemoryDatabase()
            .AddSingleton<IInterceptor>(interceptor2)
            .BuildServiceProvider();
        var readerOptions2 = new DbContextOptionsBuilder<KernelDbContext>()
            .UseInMemoryDatabase(dbName2, dbRoot2)
            .UseInternalServiceProvider(readerProvider2)
            .Options;
        var reader2 = new KernelProtocolVersionReader(new KernelTenantDbContextFactory(new FixedOptionsContextFactory(readerOptions2)), cache2);

        var resolvedC = await reader2.GetDesignAsync(tenant, versionId, ct);
        interceptor2.CompiledQueryCount.Should().Be(2);
        resolvedC!.Title.Should().Be("CARDIO-1C-RESUBMITTED");
        cache2.TryGetFrozen(tenant, versionId, startHashA, out _).Should().BeFalse(
            "resubmitted content must not be associated with the superseded ContentHash");
        cache2.TryGetFrozen(tenant, versionId, newFrozenHashC, out var cachedC).Should().BeTrue();
        cachedC!.Title.Should().Be("CARDIO-1C-RESUBMITTED");
    }

    private static async Task<string> SeedInReviewVersionAsync(
        DbContextOptions<KernelDbContext> options,
        TenantId tenant,
        StudyId study,
        ProtocolVersionId versionId,
        string contentJson,
        CancellationToken ct)
    {
        await using var db = new KernelDbContext(options);
        db.BindTenant(tenant);
        var version = ProtocolVersion.CreateFirst(versionId, tenant, study, contentJson).Value!;
        version.SubmitForReview().Should().BeNull();
        db.ProtocolVersions.Add(version);
        using (db.PermitPipelineWrites())
        {
            await db.SaveChangesAsync(ct);
        }

        return version.ContentHash!;
    }

    private static void MutateProtocolVersion(
        DbContextOptions<KernelDbContext> options,
        TenantId tenant,
        ProtocolVersionId versionId,
        Action<ProtocolVersion> mutate)
    {
        using var db = new KernelDbContext(options);
        db.BindTenant(tenant);
        var entity = db.ProtocolVersions.Single(v => v.TenantId == tenant && v.Id == versionId);
        mutate(entity);
        using (db.PermitPipelineWrites())
        {
            db.SaveChanges();
        }
    }

    private sealed class FixedOptionsContextFactory(DbContextOptions<KernelDbContext> options) : IDbContextFactory<KernelDbContext>
    {
        public KernelDbContext CreateDbContext() => new(options);
    }

    private sealed class SecondQueryCompileHook(Action onSecondQuery) : IQueryExpressionInterceptor
    {
        private int _compiledCount;

        public int CompiledQueryCount => Volatile.Read(ref _compiledCount);

        public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
        {
            if (Interlocked.Increment(ref _compiledCount) == 2)
            {
                onSecondQuery();
            }

            return queryExpression;
        }
    }
}
