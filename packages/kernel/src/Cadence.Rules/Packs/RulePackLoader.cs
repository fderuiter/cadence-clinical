using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Standards;

namespace Cadence.Rules.Packs;

/// <summary>Errors of the rules subsystem (K-ERR-1).</summary>
public static class RuleErrors
{
    /// <summary>No library item has this id in the tenant.</summary>
    public static readonly KernelError PackUnknown =
        new("K.Rules.PackUnknown", 404, "The rule pack does not exist.");

    /// <summary>The library item exists but is not of kind <c>RulePack</c>.</summary>
    public static readonly KernelError NotARulePack =
        new("K.Rules.NotARulePack", 422, "The library item is not a rule pack.");

    /// <summary>The pack is still a draft.</summary>
    public static readonly KernelError PackNotReleased =
        new("K.Rules.PackNotReleased", 422, "The rule pack has not been released; approve it with an attestation first.");

    /// <summary>The stored content does not read as a rule pack.</summary>
    public static readonly KernelError PackInvalid =
        new("K.Rules.PackInvalid", 422, "The rule pack content is not valid.");

    /// <summary>The study's standards profile pins no rule pack, so there is nothing to validate with.</summary>
    public static readonly KernelError NoRulePacks =
        new("K.Rules.NoRulePacks", 422, "The study pins no rule packs; pin released rule packs in its standards profile first.");
}

/// <summary>A loaded pack, or why it could not be loaded.</summary>
public sealed record RulePackLoadResult(LoadedRulePack? Pack, KernelError? Error)
{
    /// <summary>True when <see cref="Pack"/> was loaded.</summary>
    public bool IsSuccess => Error is null;
}

/// <summary>
/// Loads released rule packs from the Metadata Registry at runtime (K-RULE-1): a new or changed rule reaches the
/// platform by drafting and approving a new library item version, never by a release. A pack is released once its
/// library item is approved, which needs an attestation; a deprecated pack still loads, because studies that pinned
/// it keep validating against it (ADR-2460). A draft never loads.
/// </summary>
public sealed class RulePackLoader(IStandardsRegistry? registry = null, int maxCachedPacks = 256)
{
    private readonly int _maxCachedPacks = Math.Max(1, maxCachedPacks);
    private readonly object _cacheGate = new();
    private readonly Dictionary<RulePackCacheKey, LinkedListNode<CachedRulePackEntry>> _cacheByKey = [];
    private readonly LinkedList<CachedRulePackEntry> _cacheLru = new();

    /// <summary>Loads one released pack by its library item id.</summary>
    public async Task<RulePackLoadResult> LoadAsync(TenantId tenant, LibraryItemId id, CancellationToken cancellationToken = default)
    {
        if (registry is null)
        {
            return new(null, RuleErrors.PackUnknown);
        }

        var header = await registry.FindLibraryItemHeaderAsync(tenant, id, cancellationToken).ConfigureAwait(false);
        if (header is null)
        {
            var fallbackItem = await registry.FindLibraryItemAsync(tenant, id, cancellationToken).ConfigureAwait(false);
            if (fallbackItem is null)
            {
                return new(null, RuleErrors.PackUnknown);
            }

            header = LibraryItemHeader.FromView(fallbackItem);
        }

        if (header.Kind != LibraryItemKind.RulePack)
        {
            return new(null, RuleErrors.NotARulePack.WithMessage($"Library item {id} is a {header.Kind}, not a rule pack."));
        }

        if (header.Status == GovernanceStatus.Draft)
        {
            return new(null, RuleErrors.PackNotReleased.WithMessage($"Rule pack {header.Key} version {header.Version} is a draft."));
        }

        if (TryGetCachedPack(tenant, header.Id, header.ContentHash, out var cachedPack))
        {
            return new(new LoadedRulePack(header.Id, header.Key, header.Version, header.ContentHash, header.Status, cachedPack), null);
        }

        JsonElement content;
        if (header.PreloadedContent is { } preloaded)
        {
            content = preloaded;
        }
        else
        {
            var item = await registry.FindLibraryItemAsync(tenant, id, cancellationToken).ConfigureAwait(false);
            if (item is null)
            {
                return new(null, RuleErrors.PackUnknown);
            }

            content = item.Content;
        }

        return ParseAndCacheHeader(tenant, header, content);
    }

    /// <summary>
    /// The rule packs a study pinned in its standards profile, ordered by key. A study with no profile has none.
    /// </summary>
    /// <exception cref="InvalidOperationException">A pinned pack can no longer be read, which the registry's guards prevent.</exception>
    public async Task<IReadOnlyList<LoadedRulePack>> LoadForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken = default)
    {
        if (registry is null)
        {
            return [];
        }

        var profile = await registry.FindStudyStandardsAsync(tenant, study, cancellationToken).ConfigureAwait(false);
        if (profile is null || profile.LibraryPins.Count == 0)
        {
            return [];
        }

        var headersById = await LoadHeadersWithProxyFallbackAsync(tenant, profile.LibraryPins, cancellationToken).ConfigureAwait(false);
        var resolvedByPin = new Dictionary<LibraryItemId, LoadedRulePack>(profile.LibraryPins.Count);
        List<LibraryItemId>? uncachedPins = null;

        foreach (var pin in profile.LibraryPins)
        {
            if (resolvedByPin.ContainsKey(pin))
            {
                continue;
            }

            if (!headersById.TryGetValue(pin, out var header))
            {
                throw new InvalidOperationException($"Pinned rule pack {pin} cannot be loaded: {RuleErrors.PackUnknown.Message}");
            }

            if (header.Kind != LibraryItemKind.RulePack)
            {
                continue;
            }

            if (header.Status == GovernanceStatus.Draft)
            {
                throw new InvalidOperationException(
                    $"Pinned rule pack {pin} cannot be loaded: {RuleErrors.PackNotReleased.WithMessage($"Rule pack {header.Key} version {header.Version} is a draft.").Message}");
            }

            if (TryGetCachedPack(tenant, header.Id, header.ContentHash, out var cachedPack))
            {
                resolvedByPin[pin] = new LoadedRulePack(header.Id, header.Key, header.Version, header.ContentHash, header.Status, cachedPack);
            }
            else if (header.PreloadedContent is { } preloaded)
            {
                var loaded = ParseAndCacheHeader(tenant, header, preloaded);
                resolvedByPin[pin] = loaded.Pack
                    ?? throw new InvalidOperationException($"Pinned rule pack {pin} cannot be loaded: {loaded.Error!.Message}");
            }
            else
            {
                uncachedPins ??= [];
                uncachedPins.Add(pin);
            }
        }

        if (uncachedPins is not null)
        {
            var itemsById = await registry.FindLibraryItemsAsync(tenant, uncachedPins, cancellationToken).ConfigureAwait(false);
            foreach (var pin in uncachedPins)
            {
                if (!itemsById.TryGetValue(pin, out var item))
                {
                    throw new InvalidOperationException($"Pinned rule pack {pin} cannot be loaded: {RuleErrors.PackUnknown.Message}");
                }

                var header = headersById[pin];
                var loaded = ParseAndCacheHeader(tenant, header, item.Content);
                resolvedByPin[pin] = loaded.Pack
                    ?? throw new InvalidOperationException($"Pinned rule pack {pin} cannot be loaded: {loaded.Error!.Message}");
            }
        }

        var packs = new List<LoadedRulePack>(profile.LibraryPins.Count);
        foreach (var pin in profile.LibraryPins)
        {
            if (resolvedByPin.TryGetValue(pin, out var loaded))
            {
                packs.Add(loaded);
            }
        }

        return [.. packs.OrderBy(p => p.Key, StringComparer.Ordinal)];
    }

    private async Task<IReadOnlyDictionary<LibraryItemId, LibraryItemHeader>> LoadHeadersWithProxyFallbackAsync(
        TenantId tenant,
        IReadOnlyList<LibraryItemId> pins,
        CancellationToken cancellationToken)
    {
        var headersById = await registry!.FindLibraryItemHeadersAsync(tenant, pins, cancellationToken).ConfigureAwait(false);
        if (headersById is { Count: > 0 })
        {
            return headersById;
        }

        // DynamicProxy-backed test doubles (e.g. NSubstitute) intercept default interface methods instead of
        // delegating FindLibraryItemHeadersAsync -> FindLibraryItemsAsync -> FindLibraryItemAsync.
        var fallbackHeaders = new Dictionary<LibraryItemId, LibraryItemHeader>(pins.Count);
        var batchItems = await registry.FindLibraryItemsAsync(tenant, pins, cancellationToken).ConfigureAwait(false);
        if (batchItems is { Count: > 0 })
        {
            foreach (var (id, item) in batchItems)
            {
                fallbackHeaders[id] = LibraryItemHeader.FromView(item);
            }

            return fallbackHeaders;
        }

        foreach (var pin in pins)
        {
            if (!fallbackHeaders.ContainsKey(pin)
                && await registry.FindLibraryItemAsync(tenant, pin, cancellationToken).ConfigureAwait(false) is { } single)
            {
                fallbackHeaders[pin] = LibraryItemHeader.FromView(single);
            }
        }

        return fallbackHeaders;
    }

    internal RulePack? GetOrParsePreviewPack(TenantId tenant, LibraryItemId id, string contentHash, JsonElement content)
    {
        if (TryGetCachedPack(tenant, id, contentHash, out var cached))
        {
            return cached;
        }

        var (pack, problems) = RulePackJson.Read(content);
        if (pack is null || problems.Count > 0)
        {
            return null;
        }

        StoreCachedPack(tenant, id, contentHash, pack);
        return pack;
    }

    private RulePackLoadResult ParseAndCacheHeader(TenantId tenant, LibraryItemHeader header, JsonElement content)
    {
        var (pack, problems) = RulePackJson.Read(content);
        if (pack is null)
        {
            return new(null, RuleErrors.PackInvalid.WithMessage(string.Join(" ", problems)));
        }

        StoreCachedPack(tenant, header.Id, header.ContentHash, pack);
        return new(new LoadedRulePack(header.Id, header.Key, header.Version, header.ContentHash, header.Status, pack), null);
    }

    private bool TryGetCachedPack(TenantId tenant, LibraryItemId id, string contentHash, out RulePack pack)
    {
        if (tenant.IsEmpty || id.IsEmpty || string.IsNullOrWhiteSpace(contentHash))
        {
            pack = null!;
            return false;
        }

        var key = new RulePackCacheKey(tenant, id, contentHash);
        lock (_cacheGate)
        {
            if (_cacheByKey.TryGetValue(key, out var node))
            {
                if (node != _cacheLru.First)
                {
                    _cacheLru.Remove(node);
                    _cacheLru.AddFirst(node);
                }

                pack = node.Value.Pack;
                return true;
            }
        }

        pack = null!;
        return false;
    }

    private void StoreCachedPack(TenantId tenant, LibraryItemId id, string contentHash, RulePack pack)
    {
        if (tenant.IsEmpty || id.IsEmpty || string.IsNullOrWhiteSpace(contentHash))
        {
            return;
        }

        var key = new RulePackCacheKey(tenant, id, contentHash);
        lock (_cacheGate)
        {
            if (_cacheByKey.TryGetValue(key, out var existing))
            {
                existing.Value = new CachedRulePackEntry(key, pack);
                if (existing != _cacheLru.First)
                {
                    _cacheLru.Remove(existing);
                    _cacheLru.AddFirst(existing);
                }

                return;
            }

            if (_cacheByKey.Count >= _maxCachedPacks && _cacheLru.Last is { } tail)
            {
                _cacheLru.RemoveLast();
                _cacheByKey.Remove(tail.Value.Key);
            }

            var added = _cacheLru.AddFirst(new CachedRulePackEntry(key, pack));
            _cacheByKey[key] = added;
        }
    }

    private readonly record struct RulePackCacheKey(
        TenantId TenantId,
        LibraryItemId ItemId,
        string ContentHash);

    private readonly record struct CachedRulePackEntry(
        RulePackCacheKey Key,
        RulePack Pack);
}

/// <summary>
/// Validates rule pack content when a <c>DraftLibraryItem</c> command drafts a pack, so an invalid pack is refused
/// before it can be approved.
/// </summary>
public sealed class RulePackContentValidator : ILibraryContentValidator
{
    /// <inheritdoc/>
    public LibraryItemKind Kind => LibraryItemKind.RulePack;

    /// <inheritdoc/>
    public IReadOnlyList<string> Validate(JsonElement content) => RulePackJson.Read(content).Problems;
}
