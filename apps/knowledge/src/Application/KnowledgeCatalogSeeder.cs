using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Infrastructure.Persistence;
using Cadence.Database;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Cadence.Apps.Knowledge.Application;

/// <summary>
/// Ambient actor override used strictly when bootstrapping controlled baseline SOPs so the shared
/// <c>GxPAuditInterceptor</c> attributes system-seeded records to <c>svc:knowledge-sop-catalog</c> rather than
/// an interactive reader (including read-only auditors).
/// </summary>
public static class KnowledgeAuditActorScope
{
    public static string? CurrentUserId => AmbientAuditActorScope.Current?.Actor;

    public static IDisposable Begin(
        string actorUserId,
        string changeReason = "Initial controlled SOP baseline publication") =>
        AmbientAuditActorScope.BeginScope(actorUserId, changeReason);
}

/// <summary>
/// Idempotently seeds controlled baseline SOP categories, published articles, locked snapshot versions,
/// and contextual help route mappings (including query-aware Clinical Canvas section and zoom mappings)
/// for <c>/studies</c> (<c>/studies/:studyCode</c>), <c>/ecrf</c>, <c>/ctms</c>, <c>/ssu</c>, <c>/mdr</c>,
/// <c>/audit</c>, and workspace hubs across all clinical staff personas (PRD-KNB-001, PRD-KNB-002).
/// @req:PRD-KNB-001
/// @req:PRD-KNB-002
/// </summary>
public static partial class KnowledgeCatalogSeeder
{
    private const string CatalogServiceAccount = "svc:knowledge-sop-catalog";
    private const string SeedReason = "Initial controlled SOP baseline publication";
    private const string UpgradeSeedReason = "Synchronized controlled SOP HTML procedures and section anchor IDs";

    private static readonly SemaphoreSlim SeedLock = new(1, 1);

    private static readonly ConditionalWeakTable<DbConnection, ConcurrentDictionary<string, byte>> SeededTenantsByConnection = new();

    private static readonly ConcurrentDictionary<string, byte> SeededTenantsByConnectionKey = new(StringComparer.Ordinal);

    private static readonly string AllStaffVisibilityJson = JsonSerializer.Serialize(new[]
    {
        "super_admin",
        "sponsor_designer",
        "site_crc",
        "site_investigator",
        "cra_monitor",
        "data_manager",
        "safety_officer",
        "auditor",
    });

    private static readonly string[] AllStaffPersonas =
    [
        "super_admin",
        "sponsor_designer",
        "site_crc",
        "site_investigator",
        "cra_monitor",
        "data_manager",
        "safety_officer",
        "auditor",
    ];

    private static readonly Guid DefaultTestTenantGuid =
        DeterministicTenantCodeResolver.ComputeDeterministicGuid("tenant-test");

    private const int ExpectedSeededSopCount = 33;

    public static async Task EnsureSeededAsync(KnowledgeDbContext db, IClock clock, CancellationToken ct = default)
    {
        var ext = db.GetService<IDbContextOptions>()?.FindExtension<StandaloneTenantOptionsExtension>();
        Guid? resolvedTenantId = ext?.TenantAccessor is { } accessor
            ? await accessor.GetCurrentTenantIdAsync(ct).ConfigureAwait(false)
            : null;
        string tenantSuffix = FormatSeedTenantSuffix(resolvedTenantId);
        if (IsTenantSeeded(db, tenantSuffix))
        {
            return;
        }

        string latestMappingSentinelId = $"m-stc-q-observation{tenantSuffix}";

        // Fast path: once complete HTML snapshots, Canvas section SOPs, and zoom mappings exist for this tenant, skip locking and writes.
        if (await HasCompleteCatalogBaselineAsync(db, latestMappingSentinelId, ct).ConfigureAwait(false))
        {
            MarkTenantSeeded(db, tenantSuffix);
            return;
        }

        await SeedLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsTenantSeeded(db, tenantSuffix)
                || await HasCompleteCatalogBaselineAsync(db, latestMappingSentinelId, ct).ConfigureAwait(false))
            {
                MarkTenantSeeded(db, tenantSuffix);
                return;
            }

            IDisposable? boundSeedTenantScope = resolvedTenantId is { } activeTenantId
                && activeTenantId != Guid.Empty
                && ext?.TenantAccessor is ITenantScope tenantScope
                    ? tenantScope.Bind(activeTenantId)
                    : null;
            using var _boundScope = boundSeedTenantScope;
            using var _ = KnowledgeAuditActorScope.Begin(CatalogServiceAccount);
            DateTimeOffset seededAt = clock.UtcNow;

            var categories = BuildCategories(seededAt, tenantSuffix);
            var existingCategoriesById = await db.KnowledgeCategories
                .ToDictionaryAsync(c => c.Id, StringComparer.Ordinal, ct)
                .ConfigureAwait(false);

            foreach (var category in categories)
            {
                if (!existingCategoriesById.TryGetValue(category.Id, out var existingCategory))
                {
                    db.KnowledgeCategories.Add(category);
                }
                else if (!string.Equals(existingCategory.PersonaVisibility, AllStaffVisibilityJson, StringComparison.Ordinal))
                {
                    existingCategory.PersonaVisibility = AllStaffVisibilityJson;
                }
            }

            var seeds = BuildSopSeeds(seededAt, tenantSuffix);
            var existingArticlesById = await db.KnowledgeArticles
                .ToDictionaryAsync(a => a.Id, StringComparer.Ordinal, ct)
                .ConfigureAwait(false);

            // Read existing version metadata with AsNoTracking so locked 21 CFR Part 11 snapshots are never mutated.
            var existingVersions = await db.KnowledgeArticleVersions
                .AsNoTracking()
                .Select(v => new { v.Id, v.ArticleId, v.VersionIndex, v.BodyMarkdown, v.BodyHtml })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var existingVersionsById = existingVersions
                .ToDictionary(v => v.Id, StringComparer.Ordinal);

            var existingVersionIds = existingVersionsById.Keys
                .ToHashSet(StringComparer.Ordinal);

            var maxVersionIndexByArticleId = existingVersions
                .GroupBy(v => v.ArticleId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Max(v => v.VersionIndex), StringComparer.Ordinal);

            var existingMappingIds = await db.ContextualHelpMappings
                .AsNoTracking()
                .Select(m => m.Id)
                .ToHashSetAsync(StringComparer.Ordinal, ct)
                .ConfigureAwait(false);

            foreach (var seed in seeds)
            {
                if (!existingArticlesById.TryGetValue(seed.Article.Id, out var existingArticle))
                {
                    db.KnowledgeArticles.Add(seed.Article);
                    if (!existingVersionIds.Contains(seed.Version.Id))
                    {
                        db.KnowledgeArticleVersions.Add(seed.Version);
                        existingVersionIds.Add(seed.Version.Id);
                    }

                    AuditActions.Record(db, new AuditAction(
                        EntityName: nameof(KnowledgeArticle),
                        EntityId: seed.Article.Id,
                        Action: "SOP_PUBLISHED",
                        UserId: CatalogServiceAccount,
                        ReasonForChange: SeedReason,
                        ChangesJson: JsonSerializer.Serialize(new
                        {
                            slug = seed.Article.Slug,
                            version_label = seed.Article.VersionLabel,
                            version_id = seed.Version.Id,
                            status = seed.Article.Status,
                        })));
                }
                else
                {
                    bool missingSeedVersion = !existingVersionIds.Contains(seed.Version.Id);
                    bool currentPublishedIncomplete = existingArticle.CurrentPublishedVersionId is null
                        || !existingVersionsById.TryGetValue(existingArticle.CurrentPublishedVersionId, out var currentPublished)
                        || !SopHtmlCompiler.HasCompleteHeadingIdsAndSteps(currentPublished.BodyMarkdown, currentPublished.BodyHtml);

                    if (missingSeedVersion || currentPublishedIncomplete)
                    {
                        int nextVersionIndex = Math.Max(
                            existingArticle.VersionIndex,
                            maxVersionIndexByArticleId.GetValueOrDefault(existingArticle.Id, 0)) + 1;

                        string upgradedVersionId = missingSeedVersion
                            ? seed.Version.Id
                            : BuildNextSeedVersionId(seed.Version.Id, existingVersionIds, tenantSuffix, nextVersionIndex);
                        existingVersionIds.Add(upgradedVersionId);

                        var upgradedVersion = new KnowledgeArticleVersion
                        {
                            Id = upgradedVersionId,
                            ArticleId = existingArticle.Id,
                            VersionIndex = nextVersionIndex,
                            VersionLabel = seed.Article.VersionLabel,
                            BodyMarkdown = seed.Version.BodyMarkdown,
                            BodyHtml = seed.Version.BodyHtml,
                            StatusAtSnapshot = "PUBLISHED",
                            IsLocked = true,
                            CreatedAt = seededAt,
                            CreatedBy = CatalogServiceAccount,
                            ReasonForChange = UpgradeSeedReason,
                        };

                        db.KnowledgeArticleVersions.Add(upgradedVersion);

                        string? previousVersionId = existingArticle.CurrentPublishedVersionId;
                        string? previousVersionLabel = existingArticle.VersionLabel;

                        existingArticle.CurrentPublishedVersionId = upgradedVersion.Id;
                        existingArticle.VersionLabel = upgradedVersion.VersionLabel;
                        existingArticle.VersionIndex = nextVersionIndex;
                        existingArticle.LastEditedBy = CatalogServiceAccount;
                        existingArticle.ReasonForChange = UpgradeSeedReason;

                        AuditActions.Record(db, new AuditAction(
                            EntityName: nameof(KnowledgeArticle),
                            EntityId: existingArticle.Id,
                            Action: "SOP_PUBLISHED",
                            UserId: CatalogServiceAccount,
                            ReasonForChange: UpgradeSeedReason,
                            ChangesJson: JsonSerializer.Serialize(new
                            {
                                slug = existingArticle.Slug,
                                previous_version_id = previousVersionId,
                                previous_version_label = previousVersionLabel,
                                version_id = upgradedVersion.Id,
                                version_label = upgradedVersion.VersionLabel,
                                status = existingArticle.Status,
                            })));
                    }
                }

                foreach (var mapping in seed.Mappings.Where(m => !existingMappingIds.Contains(m.Id)))
                {
                    db.ContextualHelpMappings.Add(mapping);
                }
            }

            await db.PersistAuditedChangesAsync(_ => Task.FromResult(0), ct).ConfigureAwait(false);
            MarkTenantSeeded(db, tenantSuffix);
        }
        finally
        {
            SeedLock.Release();
        }
    }

    private static bool IsTenantSeeded(KnowledgeDbContext db, string tenantSuffix)
    {
        var (connectionInstance, connectionKey) = ResolveConnectionMemoKey(db, tenantSuffix);
        if (connectionInstance is not null)
        {
            return SeededTenantsByConnection.TryGetValue(connectionInstance, out var tenants)
                   && tenants.ContainsKey(tenantSuffix);
        }

        return connectionKey is not null && SeededTenantsByConnectionKey.ContainsKey(connectionKey);
    }

    private static void MarkTenantSeeded(KnowledgeDbContext db, string tenantSuffix)
    {
        var (connectionInstance, connectionKey) = ResolveConnectionMemoKey(db, tenantSuffix);
        if (connectionInstance is not null)
        {
            var tenants = SeededTenantsByConnection.GetOrCreateValue(connectionInstance);
            tenants.TryAdd(tenantSuffix, 0);
            return;
        }

        if (connectionKey is not null)
        {
            SeededTenantsByConnectionKey.TryAdd(connectionKey, 0);
        }
    }

    private static (DbConnection? ConnectionInstance, string? ConnectionKey) ResolveConnectionMemoKey(
        KnowledgeDbContext db,
        string tenantSuffix)
    {
        var relationalExt = db.GetService<IDbContextOptions>()?
            .Extensions
            .OfType<RelationalOptionsExtension>()
            .FirstOrDefault();

        if (relationalExt?.Connection is not null)
        {
            return (relationalExt.Connection, null);
        }

        string? configuredConnectionString = relationalExt?.ConnectionString;
        if (string.IsNullOrWhiteSpace(configuredConnectionString) && db.Database.IsRelational())
        {
            configuredConnectionString = db.Database.GetConnectionString();
        }

        if (!string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            bool isPrivateInMemory =
                (configuredConnectionString.Contains(":memory:", StringComparison.OrdinalIgnoreCase)
                 || configuredConnectionString.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase))
                && !configuredConnectionString.Contains("Cache=Shared", StringComparison.OrdinalIgnoreCase);

            if (isPrivateInMemory)
            {
                return (db.Database.GetDbConnection(), null);
            }

            string providerName = relationalExt?.GetType().FullName ?? "relational";
            return (null, $"{providerName}|{configuredConnectionString}|{tenantSuffix}");
        }

        if (db.Database.IsRelational())
        {
            return (db.Database.GetDbConnection(), null);
        }

        return (null, null);
    }

    private static string BuildNextSeedVersionId(
        string currentSeedVersionId,
        IReadOnlySet<string> existingVersionIds,
        string tenantSuffix,
        int startIndex)
    {
        string baseId = tenantSuffix.Length > 0 && currentSeedVersionId.EndsWith(tenantSuffix, StringComparison.Ordinal)
            ? currentSeedVersionId[..^tenantSuffix.Length]
            : currentSeedVersionId;

        int vPos = baseId.LastIndexOf("-v", StringComparison.Ordinal);
        string stem = vPos > 0 ? baseId[..vPos] : baseId;
        int idx = Math.Max(3, startIndex);
        while (true)
        {
            string candidateBase = $"{stem}-v{idx}";
            if (candidateBase.Length > 27)
            {
                candidateBase = $"{stem[..Math.Max(1, 27 - ($"-v{idx}").Length)]}-v{idx}";
            }

            string candidate = $"{candidateBase}{tenantSuffix}";
            if (!existingVersionIds.Contains(candidate))
            {
                return candidate;
            }

            idx++;
        }
    }

    private static async Task<bool> HasCompleteCatalogBaselineAsync(
        KnowledgeDbContext db,
        string latestMappingSentinelId,
        CancellationToken ct)
    {
        if (!await db.ContextualHelpMappings
                .AsNoTracking()
                .AnyAsync(m => m.Id == latestMappingSentinelId, ct)
                .ConfigureAwait(false))
        {
            return false;
        }

        var seededStates = await (
            from a in db.KnowledgeArticles.AsNoTracking()
            where a.CreatedBy == CatalogServiceAccount && !a.IsDeleted
            join v in db.KnowledgeArticleVersions.AsNoTracking()
                on a.CurrentPublishedVersionId equals v.Id into vj
            from v in vj.DefaultIfEmpty()
            select new
            {
                IsComplete = v != null
                    && v.BodyHtml != null
                    && v.BodyHtml.Contains("id=\"")
                    && (v.BodyMarkdown == null || !v.BodyMarkdown.Contains("1. ") || v.BodyHtml.Contains("<ol>"))
                    && !v.BodyHtml.Contains("<h2>")
                    && !v.BodyHtml.Contains("<h3>")
                    && !v.BodyHtml.Contains("<h4>"),
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return seededStates.Count >= ExpectedSeededSopCount && seededStates.All(s => s.IsComplete);
    }

    private static string FormatSeedTenantSuffix(Guid? tenantId)
    {
        if (tenantId is null || tenantId.Value == Guid.Empty || tenantId.Value == DefaultTestTenantGuid)
        {
            return string.Empty;
        }

        return $"-{tenantId.Value.ToString("N")[..8]}";
    }

    private sealed record SopSeed(
        KnowledgeArticle Article,
        KnowledgeArticleVersion Version,
        IReadOnlyList<ContextualHelpMapping> Mappings);


    private static List<SopSeed> BuildSopSeeds(DateTimeOffset baseTime, string tenantSuffix) =>
        BuildBaseSopSeeds(baseTime)
            .Select(seed => ApplyTenantSuffix(seed, tenantSuffix))
            .ToList();

    private static SopSeed ApplyTenantSuffix(SopSeed seed, string tenantSuffix)
    {
        if (tenantSuffix.Length == 0)
        {
            return seed;
        }

        seed.Article.Id = $"{seed.Article.Id}{tenantSuffix}";
        seed.Article.CategoryId = $"{seed.Article.CategoryId}{tenantSuffix}";
        seed.Article.CurrentPublishedVersionId = $"{seed.Article.CurrentPublishedVersionId}{tenantSuffix}";

        seed.Version.Id = $"{seed.Version.Id}{tenantSuffix}";
        seed.Version.ArticleId = seed.Article.Id;

        foreach (var mapping in seed.Mappings)
        {
            mapping.Id = $"{mapping.Id}{tenantSuffix}";
            mapping.ArticleId = seed.Article.Id;
        }

        return seed;
    }


    private static List<SopSeed> BuildBaseSopSeeds(DateTimeOffset baseTime) =>
    [
        .. BuildCoreWorkspaceSopSeeds(baseTime),
        .. BuildOperationsAndDesignSopSeeds(baseTime),
        .. BuildCanvasLifecycleSopSeeds(baseTime),
    ];
}
