using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Apps.Knowledge.Domain;

namespace Cadence.Apps.Knowledge.Application;

/// <summary>
/// Deterministic Hierarchical Specificity Scoring engine for contextual SOP resolution (CONTEXT.md, PRD-KNB-002).
/// Ranks active <see cref="ContextualHelpMapping"/> records by:
/// 1. Route pattern specificity: exact route match &gt; parameterized segment match &gt; longest prefix wildcard &gt; global wildcard,
///    plus query specificity bonuses for Clinical Canvas <c>stage</c>, <c>section</c>, and entity zoom parameters.
/// 2. Persona specificity: exact normalized persona match &gt; universal wildcard (<c>null</c> or <c>*</c>).
/// 3. Explicit <see cref="ContextualHelpMapping.Priority"/> weight (descending).
/// 4. Exact query value matches and recency tie-breaking via <see cref="ContextualHelpMapping.CreatedAt"/> (descending).
/// @req:PRD-KNB-002
/// </summary>
public static partial class ContextualHelpScorer
{
    public sealed record ScoredMapping(
        ContextualHelpMapping Mapping,
        KnowledgeArticle Article,
        int RouteSpecificityScore,
        int PersonaSpecificityScore,
        int ExactQueryMatchCount = 0);

    public sealed record ContextualResolution(
        ContextualHelpMapping? MatchedMapping,
        KnowledgeArticle? PrimaryArticle,
        KnowledgeArticleVersion? PrimaryVersion,
        string? SectionAnchor,
        IReadOnlyList<KnowledgeArticle> RelatedArticles);

    private static readonly Dictionary<string, int> ZoomQuerySpecificityBonuses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["participant"] = 700,
        ["form"] = 750,
        ["observation"] = 800,
        ["proposal"] = 850,
    };

    private static readonly Dictionary<string, string> PersonaAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["super_admin"] = "super_admin",
        ["sponsor_admin"] = "super_admin",
        ["sysadmin"] = "super_admin",
        ["system_admin"] = "super_admin",
        ["admin"] = "super_admin",

        ["sponsor_designer"] = "sponsor_designer",
        ["study_designer"] = "sponsor_designer",
        ["designer"] = "sponsor_designer",
        ["protocol_reviewer"] = "sponsor_designer",
        ["reviewer"] = "sponsor_designer",

        ["data_manager"] = "data_manager",
        ["sponsor_dm"] = "data_manager",
        ["dm"] = "data_manager",
        ["sponsor_statistician"] = "data_manager",
        ["unblinded_statistician"] = "data_manager",
        ["idmc"] = "data_manager",
        ["terminology_manager"] = "data_manager",

        ["safety_officer"] = "safety_officer",
        ["safety_reviewer"] = "safety_officer",
        ["safety_physician"] = "safety_officer",
        ["medical_monitor"] = "safety_officer",
        ["sponsor_mm"] = "safety_officer",
        ["mm"] = "safety_officer",

        ["site_crc"] = "site_crc",
        ["crc"] = "site_crc",
        ["site_coordinator"] = "site_crc",
        ["study_coordinator"] = "site_crc",
        ["trial_coordinator"] = "site_crc",
        ["pharmacist"] = "site_crc",

        ["site_investigator"] = "site_investigator",
        ["investigator"] = "site_investigator",
        ["principal_investigator"] = "site_investigator",
        ["pi"] = "site_investigator",
        ["sub_investigator"] = "site_investigator",
        ["authorized_er_physician"] = "site_investigator",
        ["lead_investigator"] = "site_investigator",
        ["investigator_user"] = "site_investigator",

        ["cra_monitor"] = "cra_monitor",
        ["cra"] = "cra_monitor",
        ["monitor"] = "cra_monitor",
        ["external_monitor"] = "cra_monitor",
        ["finance_officer"] = "cra_monitor",

        ["auditor"] = "auditor",
        ["tmf_auditor"] = "auditor",
        ["inspector"] = "auditor",
        ["regulatory_inspector"] = "auditor",
    };

    /// <summary>
    /// Normalizes a UI route path by stripping hash fragments, trailing slashes, and non-routing query parameters
    /// while preserving canonical Clinical Canvas <c>stage</c> and <c>section</c> query parameters.
    /// </summary>
    public static string NormalizeRoute(string? route)
    {
        var (path, stage, section) = ParseCanonicalRoute(route);
        return FormatCanonicalRoute(path, stage, section);
    }

    /// <summary>Normalizes a persona key or RBAC role into one of the canonical workspace persona identifiers.</summary>
    public static string NormalizePersona(string? persona)
    {
        if (string.IsNullOrWhiteSpace(persona))
        {
            return "super_admin";
        }

        string trimmed = persona.Trim();
        if (trimmed == "*")
        {
            return "*";
        }

        return PersonaAliases.TryGetValue(trimmed, out string? mapped)
            ? mapped
            : trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Computes persona specificity: <c>1</c> for an exact normalized persona match, <c>0</c> for universal wildcard,
    /// and <c>-1</c> when the mapping targets a different persona.
    /// </summary>
    public static int ScorePersona(string targetPersona, string? mappingPersona)
    {
        if (string.IsNullOrWhiteSpace(mappingPersona) || string.Equals(mappingPersona.Trim(), "*", StringComparison.Ordinal))
        {
            return 0;
        }

        string normalizedTarget = NormalizePersona(targetPersona);
        string normalizedMapping = NormalizePersona(mappingPersona);
        return string.Equals(normalizedTarget, normalizedMapping, StringComparison.OrdinalIgnoreCase) ? 1 : -1;
    }

    /// <summary>
    /// Resolves the highest-specificity SOP article, locked snapshot version, section anchor, and up to 3 related
    /// published articles for the given <paramref name="route"/> and <paramref name="persona"/>.
    /// </summary>
    public static ContextualResolution Resolve(
        string? route,
        string? persona,
        IEnumerable<ContextualHelpMapping> mappings,
        IReadOnlyDictionary<string, KnowledgeArticle> publishedArticlesById,
        IReadOnlyDictionary<string, KnowledgeArticleVersion>? versionsById = null)
    {
        string rawRoute = string.IsNullOrWhiteSpace(route) ? "/" : route.Trim();
        string normalizedPersona = NormalizePersona(persona);

        var scored = new List<ScoredMapping>();
        foreach (var mapping in mappings)
        {
            if (!mapping.IsActive)
            {
                continue;
            }

            if (!publishedArticlesById.TryGetValue(mapping.ArticleId, out var article)
                || article.IsDeleted
                || !string.Equals(article.Status, "PUBLISHED", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            (int routeScore, int exactQueryMatches) = ScoreRoutePatternDetailed(rawRoute, mapping.RoutePattern);
            if (routeScore < 0)
            {
                continue;
            }

            int personaScore = ScorePersona(normalizedPersona, mapping.Persona);
            if (personaScore < 0)
            {
                continue;
            }

            scored.Add(new ScoredMapping(mapping, article, routeScore, personaScore, exactQueryMatches));
        }

        if (scored.Count == 0)
        {
            return new ContextualResolution(null, null, null, null, []);
        }

        var ordered = scored
            .OrderByDescending(s => s.RouteSpecificityScore)
            .ThenByDescending(s => s.PersonaSpecificityScore)
            .ThenByDescending(s => s.Mapping.Priority)
            .ThenByDescending(s => s.ExactQueryMatchCount)
            .ThenByDescending(s => s.Mapping.CreatedAt)
            .ThenByDescending(s => s.Mapping.Id, StringComparer.Ordinal)
            .ToList();

        ScoredMapping winner = ordered[0];
        KnowledgeArticle primaryArticle = winner.Article;
        KnowledgeArticleVersion? primaryVersion = null;
        if (versionsById is not null && !string.IsNullOrWhiteSpace(primaryArticle.CurrentPublishedVersionId))
        {
            versionsById.TryGetValue(primaryArticle.CurrentPublishedVersionId, out primaryVersion);
        }

        var related = new List<KnowledgeArticle>(capacity: 3);
        var seenArticleIds = new HashSet<string>(StringComparer.Ordinal) { primaryArticle.Id };

        foreach (var candidate in ordered.Skip(1).Where(candidate => seenArticleIds.Add(candidate.Article.Id)))
        {
            related.Add(candidate.Article);
            if (related.Count == 3)
            {
                break;
            }
        }

        if (related.Count < 3)
        {
            foreach (var sibling in publishedArticlesById.Values
                         .Where(a => !a.IsDeleted
                                     && string.Equals(a.Status, "PUBLISHED", StringComparison.OrdinalIgnoreCase)
                                     && string.Equals(a.CategoryId, primaryArticle.CategoryId, StringComparison.Ordinal))
                         .OrderByDescending(a => a.CreatedAt)
                         .ThenBy(a => a.Title, StringComparer.Ordinal)
                         .Where(sibling => seenArticleIds.Add(sibling.Id)))
            {
                related.Add(sibling);
                if (related.Count == 3)
                {
                    break;
                }
            }
        }

        return new ContextualResolution(
            winner.Mapping,
            primaryArticle,
            primaryVersion,
            winner.Mapping.SectionAnchor,
            related);
    }
}
