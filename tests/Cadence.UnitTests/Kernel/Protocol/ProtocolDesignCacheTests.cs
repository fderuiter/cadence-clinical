using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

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
}
