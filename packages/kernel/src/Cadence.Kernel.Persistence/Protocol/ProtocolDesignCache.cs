using System;
using System.Buffers;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

using Cadence.Kernel.Protocol.Design;

namespace Cadence.Kernel.Persistence.Protocol;

/// <summary>
/// Thread-safe bounded LRU cache of parsed <see cref="ProtocolDesign"/> documents shared across read ports.
/// Frozen protocol versions (<c>ContentHash is not null</c>) are keyed by <c>(TenantId, ProtocolVersionId, ContentHash)</c>
/// so warm callers skip both reading <c>Content</c> from PostgreSQL and parsing JSON (K-ID-2). Mutable <c>Draft</c>
/// versions (<c>ContentHash is null</c>) compute a chunked UTF-8 SHA-256 content digest and replace any prior draft
/// entry for that <c>(TenantId, ProtocolVersionId)</c> on revision.
/// </summary>
internal sealed class ProtocolDesignCache(int maxFrozenEntries = 256, int maxDraftEntries = 64)
{
    public static ProtocolDesignCache Shared { get; } = new();

    private const int CharChunkSize = 4096;

    private readonly int _maxFrozenEntries = Math.Max(1, maxFrozenEntries);
    private readonly int _maxDraftEntries = Math.Max(1, maxDraftEntries);
    private readonly object _gate = new();
    private readonly Dictionary<FrozenKey, LinkedListNode<FrozenEntry>> _frozenByKey = [];
    private readonly LinkedList<FrozenEntry> _frozenLru = new();
    private readonly Dictionary<DraftKey, LinkedListNode<DraftEntry>> _draftByKey = [];
    private readonly LinkedList<DraftEntry> _draftLru = new();

    public bool TryGetFrozen(
        TenantId tenant,
        ProtocolVersionId versionId,
        string? contentHash,
        out ProtocolDesign? design)
    {
        if (tenant.IsEmpty || versionId.IsEmpty || string.IsNullOrWhiteSpace(contentHash))
        {
            design = null;
            return false;
        }

        var key = new FrozenKey(tenant, versionId, contentHash);
        lock (_gate)
        {
            if (_frozenByKey.TryGetValue(key, out var node))
            {
                if (node != _frozenLru.First)
                {
                    _frozenLru.Remove(node);
                    _frozenLru.AddFirst(node);
                }

                design = node.Value.Design;
                return true;
            }
        }

        design = null;
        return false;
    }

    public ProtocolDesign? GetOrParse(
        TenantId tenant,
        ProtocolVersionId versionId,
        string? contentHash,
        string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (!string.IsNullOrWhiteSpace(contentHash))
        {
            if (TryGetFrozen(tenant, versionId, contentHash, out var frozenCached))
            {
                return frozenCached;
            }

            var parsedFrozen = ProtocolDesignDocument.Read(content).Design;
            if (!tenant.IsEmpty && !versionId.IsEmpty)
            {
                StoreFrozen(new FrozenKey(tenant, versionId, contentHash), parsedFrozen);
            }

            return parsedFrozen;
        }

        if (tenant.IsEmpty || versionId.IsEmpty)
        {
            return ProtocolDesignDocument.Read(content).Design;
        }

        var digest = ComputeUtf8Sha256Hex(content);
        var draftKey = new DraftKey(tenant, versionId);
        lock (_gate)
        {
            if (_draftByKey.TryGetValue(draftKey, out var node)
                && string.Equals(node.Value.ContentDigest, digest, StringComparison.Ordinal))
            {
                if (node != _draftLru.First)
                {
                    _draftLru.Remove(node);
                    _draftLru.AddFirst(node);
                }

                return node.Value.Design;
            }
        }

        var parsedDraft = ProtocolDesignDocument.Read(content).Design;
        StoreDraft(draftKey, digest, parsedDraft);
        return parsedDraft;
    }

    private void StoreFrozen(FrozenKey key, ProtocolDesign? design)
    {
        lock (_gate)
        {
            RemoveDraftCore(new DraftKey(key.TenantId, key.VersionId));

            if (_frozenByKey.TryGetValue(key, out var existing))
            {
                existing.Value = new FrozenEntry(key, design);
                if (existing != _frozenLru.First)
                {
                    _frozenLru.Remove(existing);
                    _frozenLru.AddFirst(existing);
                }

                return;
            }

            if (_frozenByKey.Count >= _maxFrozenEntries && _frozenLru.Last is { } tail)
            {
                _frozenLru.RemoveLast();
                _frozenByKey.Remove(tail.Value.Key);
            }

            var added = _frozenLru.AddFirst(new FrozenEntry(key, design));
            _frozenByKey[key] = added;
        }
    }

    private void StoreDraft(DraftKey key, string digest, ProtocolDesign? design)
    {
        lock (_gate)
        {
            if (_draftByKey.TryGetValue(key, out var existing))
            {
                existing.Value = new DraftEntry(key, digest, design);
                if (existing != _draftLru.First)
                {
                    _draftLru.Remove(existing);
                    _draftLru.AddFirst(existing);
                }

                return;
            }

            if (_draftByKey.Count >= _maxDraftEntries && _draftLru.Last is { } tail)
            {
                _draftLru.RemoveLast();
                _draftByKey.Remove(tail.Value.Key);
            }

            var added = _draftLru.AddFirst(new DraftEntry(key, digest, design));
            _draftByKey[key] = added;
        }
    }

    private void RemoveDraftCore(DraftKey key)
    {
        if (_draftByKey.Remove(key, out var draftNode))
        {
            _draftLru.Remove(draftNode);
        }
    }

    internal static string ComputeUtf8Sha256Hex(string content)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        if (content.Length <= CharChunkSize)
        {
            var maxBytes = Encoding.UTF8.GetMaxByteCount(content.Length);
            var rented = ArrayPool<byte>.Shared.Rent(maxBytes);
            try
            {
                var written = Encoding.UTF8.GetBytes(content.AsSpan(), rented);
                SHA256.HashData(rented.AsSpan(0, written), hash);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }

            return Convert.ToHexStringLower(hash);
        }

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var encoder = Encoding.UTF8.GetEncoder();
        var buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(CharChunkSize));
        try
        {
            var remaining = content.AsSpan();
            while (remaining.Length > 0)
            {
                var sliceLength = Math.Min(remaining.Length, CharChunkSize);
                var flush = sliceLength == remaining.Length;
                encoder.Convert(remaining[..sliceLength], buffer, flush, out var charsUsed, out var bytesUsed, out _);
                if (bytesUsed > 0)
                {
                    hasher.AppendData(buffer.AsSpan(0, bytesUsed));
                }

                remaining = remaining[charsUsed..];
            }

            hasher.GetHashAndReset(hash);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return Convert.ToHexStringLower(hash);
    }

    private readonly record struct FrozenKey(
        TenantId TenantId,
        ProtocolVersionId VersionId,
        string ContentHash);

    private readonly record struct FrozenEntry(
        FrozenKey Key,
        ProtocolDesign? Design);

    private readonly record struct DraftKey(
        TenantId TenantId,
        ProtocolVersionId VersionId);

    private readonly record struct DraftEntry(
        DraftKey Key,
        string ContentDigest,
        ProtocolDesign? Design);
}
