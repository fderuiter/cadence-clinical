using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Domain.Knowledge;
using Cadence.Kernel.Domain.Validation;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Validation;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Cadence.Kernel.Persistence.Authorization;

/// <summary>
/// Reads grants, roles and scope paths for the authority evaluator through a context bound to the request's tenant
/// (ADR-2250). Read-only: no tracking. Bulk reads hold one connection lease across per-kind set queries so
/// <see cref="KernelTenantConnectionInterceptor"/> sets and clears the tenant once per bulk call (K-ID-2).
/// </summary>
internal sealed class KernelAuthorityStore(
    KernelTenantDbContextFactory contexts,
    IBlindedTreatmentClassifier? blindingClassifier = null) : IAuthorityStore
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly IBlindedTreatmentClassifier _blinding = blindingClassifier ?? BlindedTreatmentClassifier.Instance;
    private static readonly FrozenSet<string> PathBearingKinds = FrozenSet.Create(
        StringComparer.Ordinal,
        NodeKinds.Organization,
        NodeKinds.Site,
        NodeKinds.Study,
        NodeKinds.StudySite,
        NodeKinds.Enrollment,
        NodeKinds.ProtocolVersion,
        NodeKinds.ProtocolElement,
        NodeKinds.FormVersionSnapshot,
        NodeKinds.StudyStandardsProfile,
        NodeKinds.FormQuery,
        NodeKinds.Artifact,
        NodeKinds.ArtifactVersion,
        NodeKinds.Grant,
        NodeKinds.QualificationRequirement,
        NodeKinds.Effectivity,
        NodeKinds.Proposal,
        NodeKinds.CollectionInstance,
        NodeKinds.Observation,
        NodeKinds.Assertion,
        NodeKinds.Attestation,
        NodeKinds.ValidationRun,
        NodeKinds.ValidationFinding);

    private const string BlindedMarkerRegexSql =
        "(treatment[_ ]assignment|treatment[_ ]group|treatment[_ ]allocation|treatment[_ ]arm|rand_arm|randomi[sz]ation|randomized_to|assigned[_ ]intervention|investigational[_ ]product|kit[_ ]number|dispensation|unblind|blinded[_ ]treatment|study[_ ]drug)";

    private static string StudyMayHaveBlindedEvidenceSql(string studyIdExpr) => $"""
        (
            EXISTS (
                SELECT 1
                FROM kernel.protocol_versions AS pv_blind
                WHERE pv_blind.tenant_id = @tenant
                  AND pv_blind.study_id = {studyIdExpr}
                  AND (
                      CASE
                          WHEN LEFT(LTRIM(pv_blind.content), 1) = chr(123) THEN
                              COALESCE((pv_blind.content::jsonb -> 'collectionSpecs')::text, '') ~* '{BlindedMarkerRegexSql}'
                              OR jsonb_path_exists(pv_blind.content::jsonb, '$.interventions[*] ? (@.product != null)')
                          ELSE pv_blind.content ~* '{BlindedMarkerRegexSql}'
                      END
                  )
            )
            OR EXISTS (
                SELECT 1
                FROM kernel.concepts AS c_blind
                WHERE c_blind.tenant_id = @tenant
                  AND (COALESCE(c_blind.external_code, '') || ' ' || c_blind.preferred_label || ' ' || c_blind.definition) ~* '{BlindedMarkerRegexSql}'
            )
            OR EXISTS (
                SELECT 1
                FROM kernel.observations AS o_blind
                WHERE o_blind.tenant_id = @tenant
                  AND o_blind.study_id = {studyIdExpr}
                  AND o_blind.value::text ILIKE '%Masked%'
            )
            OR EXISTS (
                SELECT 1
                FROM kernel.collection_instances AS ci_blind
                WHERE ci_blind.tenant_id = @tenant
                  AND ci_blind.study_id = {studyIdExpr}
                  AND (
                      ci_blind.collection_spec_id ~* '{BlindedMarkerRegexSql}'
                      OR EXISTS (
                          SELECT 1
                          FROM kernel.collection_instance_members AS cim_blind
                          WHERE cim_blind.tenant_id = ci_blind.tenant_id
                            AND cim_blind.collection_instance_id = ci_blind.id
                            AND cim_blind.item_id ~* '{BlindedMarkerRegexSql}'
                      )
                  )
            )
        )
        """;

    private const string ProtocolElementPathsSql = """
        SELECT DISTINCT ON (le.to_id)
            le.to_id AS "Id",
            s.sponsor_id AS "OrganizationId",
            pv.study_id AS "StudyId",
            NULL::text AS "Country",
            NULL::uuid AS "StudySiteId",
            FALSE AS "MayBeBlinded"
        FROM kernel.lineage_edges AS le
        JOIN kernel.protocol_versions AS pv
            ON pv.tenant_id = le.tenant_id AND pv.id = le.from_id
        JOIN kernel.studies AS s
            ON s.tenant_id = pv.tenant_id AND s.id = pv.study_id
        WHERE le.tenant_id = @tenant
          AND le.to_kind = 'protocol_element'
          AND le.to_id = ANY(@ids)
          AND le.from_kind = 'protocol_version'
          AND le.kind = 'GovernedBy'
        ORDER BY le.to_id, le.recorded_at DESC, le.id DESC
        """;

    private static readonly string FormQueryPathsSql = $"""
        WITH latest_edges AS MATERIALIZED (
            SELECT DISTINCT ON (le.to_id)
                le.to_id,
                le.tenant_id,
                le.from_id
            FROM kernel.lineage_edges AS le
            WHERE le.tenant_id = @tenant
              AND le.to_kind = 'form_query'
              AND le.to_id = ANY(@ids)
              AND le.from_kind = 'enrollment'
              AND le.kind = 'GovernedBy'
            ORDER BY le.to_id, le.recorded_at DESC, le.id DESC
        ),
        scoped AS MATERIALIZED (
            SELECT
                le.to_id,
                study.sponsor_id,
                ss.study_id,
                site.country,
                ss.id AS study_site_id
            FROM latest_edges AS le
            JOIN kernel.enrollments AS e
                ON e.tenant_id = le.tenant_id AND e.id = le.from_id
            JOIN kernel.study_sites AS ss
                ON ss.tenant_id = e.tenant_id AND ss.id = e.study_site_id
            JOIN kernel.studies AS study
                ON study.tenant_id = ss.tenant_id AND study.id = ss.study_id
            JOIN kernel.sites AS site
                ON site.tenant_id = ss.tenant_id AND site.id = ss.site_id
        ),
        study_blinding AS MATERIALIZED (
            SELECT
                ds.study_id,
                {StudyMayHaveBlindedEvidenceSql("ds.study_id")} AS may_be_blinded
            FROM (SELECT DISTINCT study_id FROM scoped WHERE study_id IS NOT NULL) AS ds
        )
        SELECT
            sc.to_id AS "Id",
            sc.sponsor_id AS "OrganizationId",
            sc.study_id AS "StudyId",
            sc.country AS "Country",
            sc.study_site_id AS "StudySiteId",
            COALESCE(sb.may_be_blinded, FALSE) AS "MayBeBlinded"
        FROM scoped AS sc
        LEFT JOIN study_blinding AS sb
            ON sb.study_id = sc.study_id
        """;

    private const string GrantPathsSql = """
        SELECT
            g.id AS "Id",
            CASE
                WHEN g.scope_level = 'Organization' THEN o.id
                WHEN g.scope_level IN ('Study', 'StudyCountry') THEN s.sponsor_id
                WHEN g.scope_level = 'StudySite' AND ss_scope.site_id IS NOT NULL THEN ss_scope.sponsor_id
            END AS "OrganizationId",
            CASE
                WHEN g.scope_level IN ('Study', 'StudyCountry') AND s.id IS NOT NULL THEN s.id
                WHEN g.scope_level = 'StudySite' AND ss_scope.study_row_id IS NOT NULL AND ss_scope.site_id IS NOT NULL THEN ss_scope.study_id
            END AS "StudyId",
            CASE
                WHEN g.scope_level = 'StudyCountry' AND s.id IS NOT NULL THEN g.scope_country
                WHEN g.scope_level = 'StudySite' AND ss_scope.study_row_id IS NOT NULL THEN ss_scope.country
            END AS "Country",
            CASE
                WHEN g.scope_level = 'StudySite' AND ss_scope.study_row_id IS NOT NULL AND ss_scope.site_id IS NOT NULL THEN ss_scope.id
            END AS "StudySiteId",
            FALSE AS "MayBeBlinded"
        FROM kernel.grants AS g
        LEFT JOIN LATERAL (
            SELECT o.id
            FROM kernel.organizations AS o
            WHERE g.scope_level = 'Organization' AND o.tenant_id = g.tenant_id AND o.id = g.scope_target_id
            LIMIT 1
        ) AS o ON TRUE
        LEFT JOIN LATERAL (
            SELECT s.id, s.sponsor_id
            FROM kernel.studies AS s
            WHERE g.scope_level IN ('Study', 'StudyCountry') AND s.tenant_id = g.tenant_id AND s.id = g.scope_target_id
            LIMIT 1
        ) AS s ON TRUE
        LEFT JOIN LATERAL (
            SELECT ss.id, ss.study_id, ss_study.id AS study_row_id, ss_study.sponsor_id, ss_site.id AS site_id, ss_site.country
            FROM kernel.study_sites AS ss
            LEFT JOIN kernel.studies AS ss_study
                ON ss_study.tenant_id = ss.tenant_id AND ss_study.id = ss.study_id
            LEFT JOIN kernel.sites AS ss_site
                ON ss_site.tenant_id = ss.tenant_id AND ss_site.id = ss.site_id
            WHERE g.scope_level = 'StudySite' AND ss.tenant_id = g.tenant_id AND ss.id = g.scope_target_id
            LIMIT 1
        ) AS ss_scope ON TRUE
        WHERE g.tenant_id = @tenant AND g.id = ANY(@ids)
        """;

    private const string QualificationRequirementPathsSql = """
        SELECT
            r.id AS "Id",
            CASE
                WHEN r.scope_level = 'Organization' THEN o.id
                WHEN r.scope_level IN ('Study', 'StudyCountry') THEN s.sponsor_id
                WHEN r.scope_level = 'StudySite' AND ss_scope.site_id IS NOT NULL THEN ss_scope.sponsor_id
            END AS "OrganizationId",
            CASE
                WHEN r.scope_level IN ('Study', 'StudyCountry') AND s.id IS NOT NULL THEN s.id
                WHEN r.scope_level = 'StudySite' AND ss_scope.study_row_id IS NOT NULL AND ss_scope.site_id IS NOT NULL THEN ss_scope.study_id
            END AS "StudyId",
            CASE
                WHEN r.scope_level = 'StudyCountry' AND s.id IS NOT NULL THEN r.scope_country
                WHEN r.scope_level = 'StudySite' AND ss_scope.study_row_id IS NOT NULL THEN ss_scope.country
            END AS "Country",
            CASE
                WHEN r.scope_level = 'StudySite' AND ss_scope.study_row_id IS NOT NULL AND ss_scope.site_id IS NOT NULL THEN ss_scope.id
            END AS "StudySiteId",
            FALSE AS "MayBeBlinded"
        FROM kernel.qualification_requirements AS r
        LEFT JOIN LATERAL (
            SELECT o.id
            FROM kernel.organizations AS o
            WHERE r.scope_level = 'Organization' AND o.tenant_id = r.tenant_id AND o.id = r.scope_target_id
            LIMIT 1
        ) AS o ON TRUE
        LEFT JOIN LATERAL (
            SELECT s.id, s.sponsor_id
            FROM kernel.studies AS s
            WHERE r.scope_level IN ('Study', 'StudyCountry') AND s.tenant_id = r.tenant_id AND s.id = r.scope_target_id
            LIMIT 1
        ) AS s ON TRUE
        LEFT JOIN LATERAL (
            SELECT ss.id, ss.study_id, ss_study.id AS study_row_id, ss_study.sponsor_id, ss_site.id AS site_id, ss_site.country
            FROM kernel.study_sites AS ss
            LEFT JOIN kernel.studies AS ss_study
                ON ss_study.tenant_id = ss.tenant_id AND ss_study.id = ss.study_id
            LEFT JOIN kernel.sites AS ss_site
                ON ss_site.tenant_id = ss.tenant_id AND ss_site.id = ss.site_id
            WHERE r.scope_level = 'StudySite' AND ss.tenant_id = r.tenant_id AND ss.id = r.scope_target_id
            LIMIT 1
        ) AS ss_scope ON TRUE
        WHERE r.tenant_id = @tenant AND r.id = ANY(@ids)
        """;

    private const string EffectivityPathsSql = """
        SELECT
            e.id AS "Id",
            CASE
                WHEN e.scope_study_site_id IS NOT NULL THEN
                    CASE WHEN ss_scope.site_id IS NOT NULL THEN ss_scope.sponsor_id END
                ELSE s.sponsor_id
            END AS "OrganizationId",
            CASE
                WHEN e.scope_study_site_id IS NOT NULL THEN
                    CASE WHEN ss_scope.study_row_id IS NOT NULL AND ss_scope.site_id IS NOT NULL THEN ss_scope.study_id END
                WHEN s.id IS NOT NULL THEN e.study_id
            END AS "StudyId",
            CASE
                WHEN e.scope_study_site_id IS NOT NULL THEN
                    CASE WHEN ss_scope.study_row_id IS NOT NULL THEN ss_scope.country END
                WHEN s.id IS NOT NULL THEN e.scope_country
            END AS "Country",
            CASE
                WHEN e.scope_study_site_id IS NOT NULL AND ss_scope.study_row_id IS NOT NULL AND ss_scope.site_id IS NOT NULL THEN ss_scope.id
            END AS "StudySiteId",
            FALSE AS "MayBeBlinded"
        FROM kernel.effectivities AS e
        LEFT JOIN LATERAL (
            SELECT s.id, s.sponsor_id
            FROM kernel.studies AS s
            WHERE e.scope_study_site_id IS NULL AND s.tenant_id = e.tenant_id AND s.id = e.study_id
            LIMIT 1
        ) AS s ON TRUE
        LEFT JOIN LATERAL (
            SELECT ss.id, ss.study_id, ss_study.id AS study_row_id, ss_study.sponsor_id, ss_site.id AS site_id, ss_site.country
            FROM kernel.study_sites AS ss
            LEFT JOIN kernel.studies AS ss_study
                ON ss_study.tenant_id = ss.tenant_id AND ss_study.id = ss.study_id
            LEFT JOIN kernel.sites AS ss_site
                ON ss_site.tenant_id = ss.tenant_id AND ss_site.id = ss.site_id
            WHERE e.scope_study_site_id IS NOT NULL AND ss.tenant_id = e.tenant_id AND ss.id = e.scope_study_site_id
            LIMIT 1
        ) AS ss_scope ON TRUE
        WHERE e.tenant_id = @tenant AND e.id = ANY(@ids)
        """;

    private const string CollectionInstancePathsSql = """
        WITH requested_ci AS MATERIALIZED (
            SELECT
                c.id,
                c.study_id,
                c.study_site_id
            FROM kernel.collection_instances AS c
            WHERE c.tenant_id = @tenant AND c.id = ANY(@ids)
        ),
        study_rows AS MATERIALIZED (
            SELECT
                st.id AS study_id,
                st.sponsor_id
            FROM kernel.studies AS st
            WHERE st.tenant_id = @tenant
              AND st.id = ANY(ARRAY(SELECT DISTINCT rci.study_id FROM requested_ci AS rci))
        ),
        study_site_rows AS MATERIALIZED (
            SELECT
                ss.id AS study_site_id,
                ss.site_id
            FROM kernel.study_sites AS ss
            WHERE ss.tenant_id = @tenant
              AND ss.id = ANY(ARRAY(SELECT DISTINCT rci.study_site_id FROM requested_ci AS rci))
        ),
        site_rows AS MATERIALIZED (
            SELECT
                site.id AS site_id,
                site.country
            FROM kernel.sites AS site
            WHERE site.tenant_id = @tenant
              AND site.id = ANY(ARRAY(SELECT DISTINCT ssr.site_id FROM study_site_rows AS ssr))
        ),
        study_site_scopes AS (
            SELECT
                ssr.study_site_id,
                sr.site_id AS matched_site_id,
                sr.country
            FROM study_site_rows AS ssr
            FULL JOIN site_rows AS sr
                ON sr.site_id = ssr.site_id
            OFFSET 0
        ),
        ci_with_study AS (
            SELECT
                ci.id,
                s.sponsor_id,
                s.study_id,
                ci.study_site_id
            FROM requested_ci AS ci
            FULL JOIN study_rows AS s
                ON s.study_id = ci.study_id
            OFFSET 0
        ),
        ci_full AS (
            SELECT
                cws.id,
                cws.sponsor_id,
                cws.study_id,
                sss.country,
                sss.study_site_id,
                sss.matched_site_id
            FROM ci_with_study AS cws
            FULL JOIN study_site_scopes AS sss
                ON sss.study_site_id = cws.study_site_id
            OFFSET 0
        )
        SELECT
            f.id AS "Id",
            f.sponsor_id AS "OrganizationId",
            f.study_id AS "StudyId",
            f.country AS "Country",
            f.study_site_id AS "StudySiteId",
            FALSE AS "MayBeBlinded"
        FROM ci_full AS f
        WHERE f.id IS NOT NULL
          AND f.study_id IS NOT NULL
          AND f.study_site_id IS NOT NULL
          AND f.matched_site_id IS NOT NULL
        """;

    private static readonly string ObservationPathsSql = $"""
        WITH requested_obs AS MATERIALIZED (
            SELECT
                obs.id,
                obs.study_id,
                obs.enrollment_id
            FROM kernel.observations AS obs
            WHERE obs.tenant_id = @tenant AND obs.id = ANY(@ids)
        ),
        study_scopes AS MATERIALIZED (
            SELECT
                st.id AS study_id,
                st.sponsor_id,
                {StudyMayHaveBlindedEvidenceSql("st.id")} AS may_be_blinded
            FROM kernel.studies AS st
            WHERE st.tenant_id = @tenant
              AND st.id = ANY(ARRAY(SELECT DISTINCT ro.study_id FROM requested_obs AS ro WHERE ro.study_id IS NOT NULL))
        ),
        enrollment_rows AS MATERIALIZED (
            SELECT
                e.id AS enrollment_id,
                e.study_site_id
            FROM kernel.enrollments AS e
            WHERE e.tenant_id = @tenant
              AND e.id = ANY(ARRAY(SELECT DISTINCT ro.enrollment_id FROM requested_obs AS ro WHERE ro.enrollment_id IS NOT NULL))
        ),
        study_site_rows AS MATERIALIZED (
            SELECT
                ss.id AS study_site_id,
                ss.site_id
            FROM kernel.study_sites AS ss
            WHERE ss.tenant_id = @tenant
              AND ss.id = ANY(ARRAY(SELECT DISTINCT er.study_site_id FROM enrollment_rows AS er WHERE er.study_site_id IS NOT NULL))
        ),
        site_rows AS MATERIALIZED (
            SELECT
                site.id AS site_id,
                site.country
            FROM kernel.sites AS site
            WHERE site.tenant_id = @tenant
              AND site.id = ANY(ARRAY(SELECT DISTINCT ssr.site_id FROM study_site_rows AS ssr WHERE ssr.site_id IS NOT NULL))
        ),
        enrollment_with_site AS (
            SELECT
                er.enrollment_id,
                ssr.study_site_id,
                ssr.site_id
            FROM enrollment_rows AS er
            FULL JOIN study_site_rows AS ssr
                ON ssr.study_site_id = er.study_site_id
            OFFSET 0
        ),
        enrollment_scopes AS (
            SELECT
                ews.enrollment_id,
                ews.study_site_id,
                sr.site_id AS matched_site_id,
                sr.country
            FROM enrollment_with_site AS ews
            FULL JOIN site_rows AS sr
                ON sr.site_id = ews.site_id
            OFFSET 0
        ),
        obs_with_study AS (
            SELECT
                o.id,
                s.sponsor_id,
                s.study_id,
                s.may_be_blinded,
                o.enrollment_id
            FROM requested_obs AS o
            FULL JOIN study_scopes AS s
                ON s.study_id = o.study_id
            OFFSET 0
        ),
        obs_full AS (
            SELECT
                ows.id,
                ows.sponsor_id,
                ows.study_id,
                enr.country,
                enr.study_site_id,
                enr.matched_site_id,
                ows.may_be_blinded
            FROM obs_with_study AS ows
            FULL JOIN enrollment_scopes AS enr
                ON enr.enrollment_id = ows.enrollment_id
            OFFSET 0
        )
        SELECT
            f.id AS "Id",
            f.sponsor_id AS "OrganizationId",
            f.study_id AS "StudyId",
            f.country AS "Country",
            f.study_site_id AS "StudySiteId",
            COALESCE(f.may_be_blinded, FALSE) AS "MayBeBlinded"
        FROM obs_full AS f
        WHERE f.id IS NOT NULL
          AND f.study_id IS NOT NULL
          AND f.study_site_id IS NOT NULL
          AND f.matched_site_id IS NOT NULL
        """;

    private static readonly string AssertionPathsSql = $"""
        WITH req AS MATERIALIZED (
            SELECT
                a.id,
                a.tenant_id,
                a.study_id,
                a.enrollment_id,
                a.target_kind,
                a.target_id,
                a.retracts_id
            FROM kernel.assertions AS a
            WHERE a.tenant_id = @tenant AND a.id = ANY(@ids)
        ),
        study_blinding AS MATERIALIZED (
            SELECT
                ds.study_id,
                {StudyMayHaveBlindedEvidenceSql("ds.study_id")} AS may_be_blinded
            FROM (SELECT DISTINCT study_id FROM req WHERE study_id IS NOT NULL) AS ds
        )
        SELECT
            a.id AS "Id",
            s.sponsor_id AS "OrganizationId",
            s.id AS "StudyId",
            ss_scope.country AS "Country",
            ss_scope.id AS "StudySiteId",
            COALESCE(sb.may_be_blinded, FALSE) AS "MayBeBlinded"
        FROM req AS a
        JOIN kernel.studies AS s
            ON s.tenant_id = a.tenant_id AND s.id = a.study_id
        LEFT JOIN LATERAL (
            SELECT pa.enrollment_id, pa.target_kind, pa.target_id
            FROM kernel.assertions AS pa
            WHERE a.enrollment_id IS NULL
              AND (a.target_kind = 'assertion' OR a.retracts_id IS NOT NULL)
              AND pa.tenant_id = a.tenant_id
              AND pa.id = COALESCE(a.retracts_id, CASE WHEN a.target_kind = 'assertion' THEN a.target_id END)
            LIMIT 1
        ) AS pa ON TRUE
        LEFT JOIN LATERAL (
            SELECT e.study_site_id
            FROM kernel.enrollments AS e
            WHERE COALESCE(a.enrollment_id, pa.enrollment_id) IS NOT NULL
              AND e.tenant_id = a.tenant_id
              AND e.id = COALESCE(a.enrollment_id, pa.enrollment_id)
            LIMIT 1
        ) AS e ON TRUE
        LEFT JOIN LATERAL (
            SELECT ss.id, ss_site.country
            FROM kernel.study_sites AS ss
            JOIN kernel.sites AS ss_site
                ON ss_site.tenant_id = ss.tenant_id AND ss_site.id = ss.site_id
            WHERE ss.tenant_id = a.tenant_id
              AND ss.study_id = a.study_id
              AND ss.id = COALESCE(
                  e.study_site_id,
                  CASE WHEN a.target_kind = 'study_site' THEN a.target_id END,
                  CASE WHEN pa.target_kind = 'study_site' THEN pa.target_id END)
            LIMIT 1
        ) AS ss_scope ON TRUE
        LEFT JOIN study_blinding AS sb
            ON sb.study_id = s.id
        """;

    // SqlQueryRaw passes SQL through string.Format, so regex quantifiers double their braces ({{n}} -> {n} in SQL).
    private const string UuidPatternSql = "[0-9a-f]{{8}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{12}}";

    private const string FindingTargetParseColumnsSql = $"""
            CASE
                WHEN d.target_kind = 'DatasetRecord'
                 AND d.target_key ~* '^{UuidPatternSql}$'
                    THEN d.target_key::uuid
                WHEN d.target_key ~* '^collection_instance:{UuidPatternSql}(@[0-9]+)?$'
                    THEN split_part(split_part(d.target_key, ':', 2), '@', 1)::uuid
            END AS collection_instance_id,
            CASE
                WHEN d.target_key ~* '^observation:{UuidPatternSql}(@[0-9]+)?$'
                    THEN split_part(split_part(d.target_key, ':', 2), '@', 1)::uuid
                WHEN d.target_kind = 'Observation'
                 AND d.target_key ~* '^{UuidPatternSql}$'
                    THEN d.target_key::uuid
            END AS observation_id,
            CASE
                WHEN d.target_key ~* '^enrollment:{UuidPatternSql}(@[0-9]+)?$'
                    THEN split_part(split_part(d.target_key, ':', 2), '@', 1)::uuid
                WHEN d.target_kind = 'DatasetRecord'
                 AND d.target_key ~* '^{UuidPatternSql}$'
                    THEN d.target_key::uuid
            END AS enrollment_id,
            CASE
                WHEN d.target_key ~* '^study_site:{UuidPatternSql}(@[0-9]+)?$'
                    THEN split_part(split_part(d.target_key, ':', 2), '@', 1)::uuid
            END AS direct_study_site_id,
            CASE
                WHEN d.target_kind = 'DatasetRecord' AND d.target_key IS NOT NULL
                    THEN split_part(d.target_key, ':', 1)
            END AS subject_code_candidate
        """;

    private const string ObservationClassificationSql = """
        WITH requested_obs AS MATERIALIZED (
            SELECT
                obs.id,
                obs.study_id,
                obs.enrollment_id,
                obs.concept_id,
                CASE WHEN @includeAllValues OR obs.value ->> 'type' = 'missing' THEN obs.value::text END AS value_json
            FROM kernel.observations AS obs
            WHERE obs.tenant_id = @tenant AND obs.id = ANY(@ids)
        ),
        obs_members AS MATERIALIZED (
            SELECT
                m.observation_id,
                m.collection_instance_id,
                m.item_id
            FROM kernel.collection_instance_members AS m
            WHERE m.tenant_id = @tenant AND m.observation_id = ANY(@ids)
        ),
        form_specs AS MATERIALIZED (
            SELECT
                inst.id AS collection_instance_id,
                inst.collection_spec_id
            FROM kernel.collection_instances AS inst
            WHERE inst.tenant_id = @tenant
              AND inst.id = ANY(ARRAY(SELECT DISTINCT om.collection_instance_id FROM obs_members AS om))
        ),
        study_scopes AS MATERIALIZED (
            SELECT
                st.id AS study_id,
                st.sponsor_id
            FROM kernel.studies AS st
            WHERE st.tenant_id = @tenant
              AND st.id = ANY(ARRAY(SELECT DISTINCT ro.study_id FROM requested_obs AS ro))
        ),
        enrollment_rows AS MATERIALIZED (
            SELECT
                e.id AS enrollment_id,
                e.study_site_id
            FROM kernel.enrollments AS e
            WHERE e.tenant_id = @tenant
              AND e.id = ANY(ARRAY(SELECT DISTINCT ro.enrollment_id FROM requested_obs AS ro WHERE ro.enrollment_id IS NOT NULL))
        ),
        study_site_rows AS MATERIALIZED (
            SELECT
                ss.id AS study_site_id,
                ss.site_id
            FROM kernel.study_sites AS ss
            WHERE ss.tenant_id = @tenant
              AND ss.id = ANY(ARRAY(SELECT DISTINCT er.study_site_id FROM enrollment_rows AS er WHERE er.study_site_id IS NOT NULL))
        ),
        site_rows AS MATERIALIZED (
            SELECT
                site.id AS site_id,
                site.country
            FROM kernel.sites AS site
            WHERE site.tenant_id = @tenant
              AND site.id = ANY(ARRAY(SELECT DISTINCT ssr.site_id FROM study_site_rows AS ssr WHERE ssr.site_id IS NOT NULL))
        ),
        concept_meta AS MATERIALIZED (
            SELECT
                con.id AS concept_id,
                con.external_code,
                con.preferred_label,
                con.definition
            FROM kernel.concepts AS con
            WHERE con.tenant_id = @tenant
              AND con.id = ANY(ARRAY(SELECT DISTINCT ro.concept_id FROM requested_obs AS ro))
        ),
        enrollment_with_site AS (
            SELECT
                er.enrollment_id,
                ssr.study_site_id,
                ssr.site_id
            FROM enrollment_rows AS er
            FULL JOIN study_site_rows AS ssr
                ON ssr.study_site_id = er.study_site_id
            OFFSET 0
        ),
        enrollment_scopes AS (
            SELECT
                ews.enrollment_id,
                ews.study_site_id,
                sr.country
            FROM enrollment_with_site AS ews
            FULL JOIN site_rows AS sr
                ON sr.site_id = ews.site_id
            OFFSET 0
        ),
        obs_with_member AS (
            SELECT
                ro.id,
                ro.study_id,
                ro.enrollment_id,
                ro.concept_id,
                ro.value_json,
                om.collection_instance_id,
                om.item_id
            FROM requested_obs AS ro
            FULL JOIN obs_members AS om
                ON om.observation_id = ro.id
            OFFSET 0
        ),
        obs_with_form AS (
            SELECT
                owm.id,
                owm.study_id,
                owm.enrollment_id,
                owm.concept_id,
                owm.value_json,
                fs.collection_spec_id,
                owm.item_id
            FROM obs_with_member AS owm
            FULL JOIN form_specs AS fs
                ON fs.collection_instance_id = owm.collection_instance_id
            OFFSET 0
        ),
        obs_with_study AS (
            SELECT
                owf.id,
                s.sponsor_id,
                s.study_id,
                owf.enrollment_id,
                owf.concept_id,
                owf.value_json,
                owf.collection_spec_id,
                owf.item_id
            FROM obs_with_form AS owf
            FULL JOIN study_scopes AS s
                ON s.study_id = owf.study_id
            OFFSET 0
        ),
        obs_with_enr AS (
            SELECT
                ows.id,
                ows.sponsor_id,
                ows.study_id,
                enr.country,
                enr.study_site_id,
                ows.concept_id,
                ows.value_json,
                ows.collection_spec_id,
                ows.item_id
            FROM obs_with_study AS ows
            FULL JOIN enrollment_scopes AS enr
                ON enr.enrollment_id = ows.enrollment_id
            OFFSET 0
        ),
        obs_full AS (
            SELECT
                owe.id,
                owe.sponsor_id,
                owe.study_id,
                owe.country,
                owe.study_site_id,
                owe.concept_id,
                owe.value_json,
                c.external_code,
                c.preferred_label,
                c.definition,
                owe.collection_spec_id,
                owe.item_id
            FROM obs_with_enr AS owe
            FULL JOIN concept_meta AS c
                ON c.concept_id = owe.concept_id
            OFFSET 0
        )
        SELECT
            f.id AS "Id",
            f.sponsor_id AS "OrganizationId",
            f.study_id AS "StudyId",
            f.country AS "Country",
            f.study_site_id AS "StudySiteId",
            f.concept_id AS "ConceptId",
            f.value_json AS "ValueJson",
            f.external_code AS "ConceptExternalCode",
            f.preferred_label AS "ConceptPreferredLabel",
            f.definition AS "ConceptDefinition",
            f.collection_spec_id AS "CollectionSpecId",
            f.item_id AS "ItemId"
        FROM obs_full AS f
        WHERE f.id IS NOT NULL
          AND f.study_id IS NOT NULL
        """;

    private const string FindingTargetSiteJoinsSql = """
        LEFT JOIN LATERAL (
            SELECT
                ci.id,
                ci.study_site_id,
                ci.collection_spec_id,
                ci.enrollment_id
            FROM kernel.collection_instances AS ci
            WHERE ci.tenant_id = d.tenant_id AND ci.id = d.collection_instance_id AND ci.study_id = d.study_id
            LIMIT 1
        ) AS vf_ci ON d.collection_instance_id IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT
                o.id,
                o.tenant_id,
                o.enrollment_id,
                o.concept_id,
                o.value
            FROM kernel.observations AS o
            WHERE o.tenant_id = d.tenant_id AND o.id = d.observation_id AND o.study_id = d.study_id
            LIMIT 1
        ) AS vf_obs ON d.observation_id IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT
                e.id,
                e.study_site_id
            FROM kernel.enrollments AS e
            WHERE e.tenant_id = d.tenant_id
              AND e.id = COALESCE(vf_obs.enrollment_id, d.enrollment_id)
              AND e.study_id = d.study_id
            LIMIT 1
        ) AS vf_enr ON vf_ci.id IS NULL AND COALESCE(vf_obs.enrollment_id, d.enrollment_id) IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT e.study_site_id
            FROM kernel.enrollments AS e
            WHERE e.tenant_id = d.tenant_id
              AND e.study_id = d.study_id
              AND e.subject_code = d.subject_code_candidate
            LIMIT 1
        ) AS vf_subj_enr ON vf_ci.id IS NULL AND vf_enr.id IS NULL AND d.subject_code_candidate IS NOT NULL
        """;

    private static readonly string ValidationFindingPathsSql = $"""
        WITH detected AS MATERIALIZED (
            SELECT DISTINCT ON (d.finding_id)
                d.tenant_id,
                d.finding_id,
                d.study_id,
        {FindingTargetParseColumnsSql}
            FROM kernel.validation_detections AS d
            WHERE d.tenant_id = @tenant AND d.finding_id = ANY(@ids)
            ORDER BY d.finding_id, d.run_id DESC
        ),
        finding_base AS MATERIALIZED (
            SELECT * FROM detected
            UNION ALL
            SELECT
                vf.tenant_id,
                vf.id AS finding_id,
                vf.study_id,
                NULL::uuid AS collection_instance_id,
                NULL::uuid AS observation_id,
                NULL::uuid AS enrollment_id,
                NULL::uuid AS direct_study_site_id,
                NULL::text AS subject_code_candidate
            FROM kernel.validation_findings AS vf
            WHERE vf.tenant_id = @tenant
              AND vf.id = ANY(@ids)
              AND NOT EXISTS (SELECT 1 FROM detected AS d WHERE d.finding_id = vf.id)
        ),
        study_scopes AS MATERIALIZED (
            SELECT
                ds.study_id AS id,
                s.sponsor_id,
                {StudyMayHaveBlindedEvidenceSql("ds.study_id")} AS study_may_be_blinded
            FROM (SELECT DISTINCT study_id FROM finding_base WHERE study_id IS NOT NULL) AS ds
            CROSS JOIN LATERAL (
                SELECT st.sponsor_id
                FROM kernel.studies AS st
                WHERE st.tenant_id = @tenant AND st.id = ds.study_id
                LIMIT 1
            ) AS s
        )
        SELECT
            d.finding_id AS "Id",
            s.sponsor_id AS "OrganizationId",
            s.id AS "StudyId",
            ss_scope.country AS "Country",
            ss_scope.id AS "StudySiteId",
            (
                COALESCE(s.study_may_be_blinded, FALSE)
                OR EXISTS (
                    SELECT 1
                    FROM kernel.validation_detections AS vd_blind
                    WHERE vd_blind.tenant_id = @tenant
                      AND vd_blind.finding_id = d.finding_id
                      AND (
                          vd_blind.dataset ~* '{BlindedMarkerRegexSql}'
                          OR COALESCE(vd_blind.variable, '') ~* '{BlindedMarkerRegexSql}'
                          OR vd_blind.observed::text ~* '{BlindedMarkerRegexSql}'
                      )
                )
            ) AS "MayBeBlinded"
        FROM finding_base AS d
        JOIN study_scopes AS s
            ON s.id = d.study_id
        {FindingTargetSiteJoinsSql}
        LEFT JOIN LATERAL (
            SELECT
                st_site.id,
                st_site.site_id
            FROM kernel.study_sites AS st_site
            WHERE st_site.tenant_id = d.tenant_id
              AND st_site.study_id = d.study_id
              AND st_site.id = COALESCE(vf_ci.study_site_id, vf_enr.study_site_id, vf_subj_enr.study_site_id, d.direct_study_site_id)
            LIMIT 1
        ) AS ss ON COALESCE(vf_ci.study_site_id, vf_enr.study_site_id, vf_subj_enr.study_site_id, d.direct_study_site_id) IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT
                ss.id,
                site.country
            FROM kernel.sites AS site
            WHERE site.tenant_id = d.tenant_id AND site.id = ss.site_id
            LIMIT 1
        ) AS ss_scope ON ss.site_id IS NOT NULL
        """;

    private const string ValidationFindingClassificationSql = $"""
        WITH detected AS MATERIALIZED (
            SELECT DISTINCT ON (d.finding_id)
                d.tenant_id,
                d.finding_id,
                d.study_id,
                d.target_kind,
                d.dataset,
                d.target_key,
                d.variable,
                d.observed::text AS observed_json,
        {FindingTargetParseColumnsSql}
            FROM unnest(@ids) AS req(id)
            CROSS JOIN LATERAL (
                SELECT
                    det.tenant_id,
                    det.finding_id,
                    det.study_id,
                    det.run_id,
                    det.target_kind,
                    det.dataset,
                    det.target_key,
                    det.variable,
                    det.observed
                FROM kernel.validation_detections AS det
                WHERE det.tenant_id = @tenant AND det.finding_id = req.id
                OFFSET 0
            ) AS d
            CROSS JOIN LATERAL (
                SELECT
                    vr.id,
                    vr.completed_at,
                    vr.created_at
                FROM kernel.validation_runs AS vr
                WHERE vr.tenant_id = d.tenant_id AND vr.id = d.run_id
                LIMIT 1
            ) AS r
            ORDER BY d.finding_id, r.completed_at DESC, r.created_at DESC, r.id DESC
        )
        SELECT
            d.finding_id AS "Id",
            s.sponsor_id AS "OrganizationId",
            s.id AS "StudyId",
            ss_scope.country AS "Country",
            ss_scope.id AS "StudySiteId",
            d.target_kind AS "TargetKind",
            d.dataset AS "Dataset",
            d.target_key AS "TargetKey",
            d.variable AS "Variable",
            d.observed_json AS "ObservedJson",
            vf_ci.id AS "TargetFormId",
            vf_ci.collection_spec_id AS "TargetFormSpecId",
            vf_ci.enrollment_id AS "TargetFormEnrollmentId",
            vf_obs.id AS "TargetObservationId",
            vf_obs.concept_id AS "TargetObsConceptId",
            vf_obs.value::text AS "TargetObsValueJson",
            vf_obs_c.external_code AS "TargetObsConceptExternalCode",
            vf_obs_c.preferred_label AS "TargetObsConceptPreferredLabel",
            vf_obs_c.definition AS "TargetObsConceptDefinition",
            vf_obs_ms.collection_spec_id AS "TargetObsSpecId",
            vf_obs_ms.item_id AS "TargetObsItemId"
        FROM detected AS d
        CROSS JOIN LATERAL (
            SELECT
                st.id,
                st.sponsor_id
            FROM kernel.studies AS st
            WHERE st.tenant_id = d.tenant_id AND st.id = d.study_id
            LIMIT 1
        ) AS s
        {FindingTargetSiteJoinsSql}
        LEFT JOIN LATERAL (
            SELECT
                st_site.id,
                st_site.site_id
            FROM kernel.study_sites AS st_site
            WHERE st_site.tenant_id = d.tenant_id
              AND st_site.study_id = d.study_id
              AND st_site.id = COALESCE(vf_ci.study_site_id, vf_enr.study_site_id, vf_subj_enr.study_site_id, d.direct_study_site_id)
            LIMIT 1
        ) AS ss ON COALESCE(vf_ci.study_site_id, vf_enr.study_site_id, vf_subj_enr.study_site_id, d.direct_study_site_id) IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT
                ss.id,
                site.country
            FROM kernel.sites AS site
            WHERE site.tenant_id = d.tenant_id AND site.id = ss.site_id
            LIMIT 1
        ) AS ss_scope ON ss.site_id IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT
                con.external_code,
                con.preferred_label,
                con.definition
            FROM kernel.concepts AS con
            WHERE con.tenant_id = d.tenant_id AND con.id = vf_obs.concept_id
            LIMIT 1
        ) AS vf_obs_c ON vf_obs.id IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT
                m.collection_instance_id,
                m.item_id
            FROM kernel.collection_instance_members AS m
            WHERE m.tenant_id = d.tenant_id AND m.observation_id = vf_obs.id
            LIMIT 1
        ) AS vf_obs_cim ON vf_obs.id IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT
                inst.collection_spec_id,
                vf_obs_cim.item_id
            FROM kernel.collection_instances AS inst
            WHERE inst.tenant_id = d.tenant_id AND inst.id = vf_obs_cim.collection_instance_id
            LIMIT 1
        ) AS vf_obs_ms ON vf_obs_cim.collection_instance_id IS NOT NULL
        """;

    private const string EnrollmentSiblingMembersSql = """
        WITH sib_forms AS MATERIALIZED (
            SELECT
                ci.id AS form_id,
                ci.enrollment_id,
                ci.study_id,
                ci.collection_spec_id
            FROM kernel.collection_instances AS ci
            WHERE ci.tenant_id = @tenant AND ci.enrollment_id = ANY(@enrollmentIds)
        ),
        sib_members AS MATERIALIZED (
            SELECT
                m.collection_instance_id AS form_id,
                m.item_id,
                m.observation_id
            FROM kernel.collection_instance_members AS m
            WHERE m.tenant_id = @tenant
              AND m.collection_instance_id = ANY(ARRAY(SELECT sf.form_id FROM sib_forms AS sf))
        ),
        sib_obs AS MATERIALIZED (
            SELECT
                o.id AS observation_id,
                o.concept_id,
                CASE WHEN @includeAllValues OR o.value ->> 'type' = 'missing' THEN o.value::text END AS value_json
            FROM kernel.observations AS o
            WHERE o.tenant_id = @tenant
              AND o.id = ANY(ARRAY(SELECT DISTINCT sm.observation_id FROM sib_members AS sm))
        ),
        sib_concepts AS MATERIALIZED (
            SELECT
                con.id AS concept_id,
                con.external_code,
                con.preferred_label,
                con.definition
            FROM kernel.concepts AS con
            WHERE con.tenant_id = @tenant
              AND con.id = ANY(ARRAY(SELECT DISTINCT so.concept_id FROM sib_obs AS so))
        ),
        forms_with_members AS (
            SELECT
                sf.enrollment_id,
                sf.study_id,
                sf.form_id,
                sf.collection_spec_id,
                sm.item_id,
                sm.observation_id
            FROM sib_forms AS sf
            FULL JOIN sib_members AS sm
                ON sm.form_id = sf.form_id
            OFFSET 0
        ),
        members_with_obs AS (
            SELECT
                fwm.enrollment_id,
                fwm.study_id,
                fwm.form_id,
                fwm.collection_spec_id,
                fwm.item_id,
                so.observation_id,
                so.concept_id,
                so.value_json
            FROM forms_with_members AS fwm
            FULL JOIN sib_obs AS so
                ON so.observation_id = fwm.observation_id
            OFFSET 0
        ),
        sib_full AS (
            SELECT
                mwo.enrollment_id,
                mwo.study_id,
                mwo.form_id,
                mwo.collection_spec_id,
                mwo.item_id,
                mwo.observation_id,
                mwo.concept_id,
                mwo.value_json,
                sc.external_code,
                sc.preferred_label,
                sc.definition
            FROM members_with_obs AS mwo
            FULL JOIN sib_concepts AS sc
                ON sc.concept_id = mwo.concept_id
            OFFSET 0
        )
        SELECT
            f.enrollment_id AS "EnrollmentId",
            f.study_id AS "StudyId",
            f.form_id AS "FormId",
            f.collection_spec_id AS "CollectionSpecId",
            f.item_id AS "ItemId",
            f.observation_id AS "ObservationId",
            f.concept_id AS "ConceptId",
            f.value_json AS "ValueJson",
            f.external_code AS "ConceptExternalCode",
            f.preferred_label AS "ConceptPreferredLabel",
            f.definition AS "ConceptDefinition"
        FROM sib_full AS f
        WHERE f.form_id IS NOT NULL
          AND f.item_id IS NOT NULL
          AND f.observation_id IS NOT NULL
        """;

    private const string AttestationPathsSql = $"""
        WITH requested AS (
            SELECT
                att.id,
                att.tenant_id,
                att.target_kind,
                att.target_id
            FROM kernel.attestations AS att
            WHERE att.tenant_id = @tenant AND att.id = ANY(@ids)
        ),
        vf_detected AS (
            SELECT DISTINCT ON (d.finding_id)
                d.tenant_id,
                d.finding_id,
                d.study_id,
        {FindingTargetParseColumnsSql}
            FROM requested AS req
            JOIN kernel.validation_detections AS d
                ON req.target_kind = 'validation_finding'
               AND d.tenant_id = req.tenant_id AND d.finding_id = req.target_id
            ORDER BY d.finding_id, d.run_id DESC
        ),
        vf_scoped AS (
            SELECT
                d.tenant_id,
                d.finding_id,
                d.study_id,
                COALESCE(vf_ci.study_site_id, vf_enr.study_site_id, vf_subj_enr.study_site_id, d.direct_study_site_id) AS study_site_id
            FROM vf_detected AS d
        {FindingTargetSiteJoinsSql}
        ),
        resolved_targets AS (
            SELECT
                req.id,
                req.tenant_id,
                COALESCE(pv.study_id, enr.study_id, art.study_id, ci.study_id, asrt.study_id, prop.study_id, vf.study_id) AS study_id,
                COALESCE(
                    enr.study_site_id,
                    ci.study_site_id,
                    asrt_enr.study_site_id,
                    CASE WHEN asrt.id IS NOT NULL AND asrt.target_kind = 'study_site' THEN asrt.target_id END,
                    vf.study_site_id) AS study_site_id
            FROM requested AS req
            LEFT JOIN kernel.protocol_versions AS pv
                ON req.target_kind = 'protocol_version' AND pv.tenant_id = req.tenant_id AND pv.id = req.target_id
            LEFT JOIN kernel.enrollments AS enr
                ON req.target_kind = 'enrollment' AND enr.tenant_id = req.tenant_id AND enr.id = req.target_id
            LEFT JOIN kernel.artifact_versions AS av
                ON req.target_kind = 'artifact_version' AND av.tenant_id = req.tenant_id AND av.id = req.target_id
            LEFT JOIN kernel.artifacts AS art
                ON art.tenant_id = av.tenant_id AND art.id = av.artifact_id AND art.study_id IS NOT NULL
            LEFT JOIN kernel.collection_instances AS ci
                ON req.target_kind = 'collection_instance' AND ci.tenant_id = req.tenant_id AND ci.id = req.target_id
            LEFT JOIN kernel.assertions AS asrt
                ON req.target_kind = 'assertion' AND asrt.tenant_id = req.tenant_id AND asrt.id = req.target_id
            LEFT JOIN kernel.enrollments AS asrt_enr
                ON asrt.enrollment_id IS NOT NULL AND asrt_enr.tenant_id = asrt.tenant_id AND asrt_enr.id = asrt.enrollment_id
            LEFT JOIN kernel.proposals AS prop
                ON req.target_kind = 'proposal' AND prop.tenant_id = req.tenant_id AND prop.id = req.target_id
            LEFT JOIN vf_scoped AS vf
                ON req.target_kind = 'validation_finding' AND vf.tenant_id = req.tenant_id AND vf.finding_id = req.target_id
        )
        SELECT
            t.id AS "Id",
            s.sponsor_id AS "OrganizationId",
            s.id AS "StudyId",
            ss_site.country AS "Country",
            ss.id AS "StudySiteId",
            FALSE AS "MayBeBlinded"
        FROM resolved_targets AS t
        JOIN kernel.studies AS s
            ON t.study_id IS NOT NULL AND s.tenant_id = t.tenant_id AND s.id = t.study_id
        LEFT JOIN kernel.study_sites AS ss
            ON t.study_site_id IS NOT NULL AND ss.tenant_id = t.tenant_id AND ss.study_id = t.study_id AND ss.id = t.study_site_id
        LEFT JOIN kernel.sites AS ss_site
            ON ss_site.tenant_id = ss.tenant_id AND ss_site.id = ss.site_id
        """;

    public async Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        await using var db = contexts.Create(tenant);
        return await db.Grants.AsNoTracking()
            .Where(g => g.TenantId == tenant && g.GranteeKind == actor.Kind && g.GranteeId == actor.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await db.Grants.AsNoTracking()
            .SingleOrDefaultAsync(g => g.TenantId == tenant && g.Id == grant, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<GrantId, Grant>> FindGrantsAsync(
        TenantId tenant, IReadOnlyCollection<GrantId> grants, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grants);
        var ids = grants.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<GrantId, Grant>();
        }

        await using var db = contexts.Create(tenant);
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var rows = await db.Grants.AsNoTracking()
                .Where(g => g.TenantId == tenant && ids.Contains(g.Id))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.ToDictionary(g => g.Id);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var ids = roles.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        await using var db = contexts.Create(tenant);
        return await db.Roles.AsNoTracking()
            .Where(r => r.TenantId == tenant && ids.Contains(r.Id))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<ProtocolVersionId, int>> ProtocolVersionNumbersAsync(
        TenantId tenant, IReadOnlyCollection<ProtocolVersionId> versions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(versions);
        var ids = versions.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<ProtocolVersionId, int>();
        }

        await using var db = contexts.Create(tenant);
        var rows = await db.ProtocolVersions.AsNoTracking()
            .Where(v => v.TenantId == tenant && ids.Contains(v.Id))
            .Select(v => new { v.Id, v.Number })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(r => r.Id, r => r.Number);
    }

    public async Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        await using var db = contexts.Create(tenant);
        return await db.Qualifications.AsNoTracking()
            .Where(q => q.TenantId == tenant && q.HolderKind == actor.Kind && q.HolderId == actor.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await db.QualificationRequirements.AsNoTracking()
            .Where(r => r.TenantId == tenant && r.Capability == capability)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>> InspectEvidenceNodesAsync(
        TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        var distinct = nodes.Distinct().ToList();
        if (distinct.Count == 0)
        {
            return new Dictionary<NodeRef, EvidenceNodeClassification>();
        }

        var obsIds = distinct
            .Where(n => n.Kind == NodeKinds.Observation)
            .Select(n => n.Id)
            .Distinct()
            .ToArray();
        var findingIds = distinct
            .Where(n => n.Kind == NodeKinds.ValidationFinding)
            .Select(n => n.Id)
            .Distinct()
            .ToArray();
        var assertionIds = distinct
            .Where(n => n.Kind == NodeKinds.Assertion)
            .Select(n => AssertionId.FromGuid(n.Id))
            .Distinct()
            .ToList();
        var formQueryIds = distinct
            .Where(n => n.Kind == NodeKinds.FormQuery)
            .Select(n => n.Id)
            .Distinct()
            .ToList();
        if (obsIds.Length == 0
            && findingIds.Length == 0
            && assertionIds.Count == 0
            && formQueryIds.Count == 0)
        {
            return new Dictionary<NodeRef, EvidenceNodeClassification>();
        }

        var expectedEvidenceCount = obsIds.Length + findingIds.Length + assertionIds.Count + formQueryIds.Count;
        var resolvedPaths = new Dictionary<(string Kind, Guid Id), ScopePath>(expectedEvidenceCount);
        var resolvedEvidence = new Dictionary<(string Kind, Guid Id), EvidenceNodeClassification>(expectedEvidenceCount);
        await using var db = contexts.Create(tenant);
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ClassifyEvidenceInOpenConnectionAsync(
                    db,
                    tenant,
                    obsIds,
                    findingIds,
                    assertionIds,
                    formQueryIds,
                    resolvedPaths,
                    resolvedEvidence,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        var result = new Dictionary<NodeRef, EvidenceNodeClassification>(distinct.Count);
        foreach (var node in distinct)
        {
            if (resolvedEvidence.TryGetValue((node.Kind, node.Id), out var info))
            {
                result[node] = info;
            }
        }

        return result;
    }

    public async Task<(IReadOnlyDictionary<NodeRef, ScopePath> Paths, IReadOnlyDictionary<NodeRef, EvidenceNodeClassification> Evidence)> ResolveVisibilityBatchAsync(
        TenantId tenant, IReadOnlyCollection<NodeRef> resources, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var distinct = resources.Distinct().ToList();
        if (distinct.Count == 0)
        {
            return (new Dictionary<NodeRef, ScopePath>(), new Dictionary<NodeRef, EvidenceNodeClassification>());
        }

        var byKind = distinct
            .Select(r => r.Unversioned())
            .Distinct()
            .Where(r => PathBearingKinds.Contains(r.Kind))
            .GroupBy(r => r.Kind, StringComparer.Ordinal)
            .ToList();

        var resolvedPaths = new Dictionary<(string Kind, Guid Id), ScopePath>(distinct.Count);
        var resolvedEvidence = new Dictionary<(string Kind, Guid Id), EvidenceNodeClassification>();
        var dummyPotentiallyBlinded = new HashSet<NodeRef>();
        if (byKind.Count > 0)
        {
            await using var db = contexts.Create(tenant);
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var obsIds = Array.Empty<Guid>();
                var findingIds = Array.Empty<Guid>();
                var assertionIds = new List<AssertionId>();
                var formQueryIds = new List<Guid>();

                foreach (var group in byKind)
                {
                    var ids = group.Select(r => r.Id).ToArray();
                    switch (group.Key)
                    {
                        case NodeKinds.Observation:
                            obsIds = ids;
                            break;
                        case NodeKinds.ValidationFinding:
                            findingIds = ids;
                            break;
                        case NodeKinds.Assertion:
                            assertionIds = [.. ids.Select(AssertionId.FromGuid)];
                            break;
                        case NodeKinds.FormQuery:
                            formQueryIds = [.. ids];
                            break;
                        default:
                            await LoadPathsForKindAsync(db, tenant, group.Key, ids, resolvedPaths, dummyPotentiallyBlinded, cancellationToken)
                                .ConfigureAwait(false);
                            break;
                    }
                }

                if (obsIds.Length > 0 || findingIds.Length > 0 || assertionIds.Count > 0 || formQueryIds.Count > 0)
                {
                    await ClassifyEvidenceInOpenConnectionAsync(
                            db,
                            tenant,
                            obsIds,
                            findingIds,
                            assertionIds,
                            formQueryIds,
                            resolvedPaths,
                            resolvedEvidence,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }

        var paths = new Dictionary<NodeRef, ScopePath>(distinct.Count);
        var evidence = new Dictionary<NodeRef, EvidenceNodeClassification>();
        foreach (var resource in distinct)
        {
            paths[resource] = resolvedPaths.GetValueOrDefault((resource.Kind, resource.Id), ScopePath.TenantWide);
            if (resolvedEvidence.TryGetValue((resource.Kind, resource.Id), out var info))
            {
                evidence[resource.Unversioned()] = info;
            }
        }

        return (paths, evidence);
    }

    private async Task ClassifyEvidenceInOpenConnectionAsync(
        KernelDbContext db,
        TenantId tenant,
        Guid[] requestedObsIds,
        Guid[] requestedFindingIds,
        List<AssertionId> requestedAssertionIds,
        List<Guid> requestedFormQueryIds,
        Dictionary<(string Kind, Guid Id), ScopePath> resolvedPaths,
        Dictionary<(string Kind, Guid Id), EvidenceNodeClassification> resolvedEvidence,
        CancellationToken cancellationToken)
    {
        var extraObsGuids = new HashSet<Guid>(requestedObsIds);
        var assertionTargetObs = new Dictionary<AssertionId, Guid>();
        var assertionScopeHints = new Dictionary<AssertionId, (StudyId StudyId, EnrollmentId? EnrollmentId, StudySiteId? DirectStudySiteId)>();
        var formQueryTargetObs = new Dictionary<Guid, Guid>();
        var formQueryEnrollments = new Dictionary<Guid, EnrollmentId>();

        if (requestedAssertionIds.Count > 0)
        {
            var assertions = await db.Assertions.AsNoTracking()
                .Where(a => a.TenantId == tenant && requestedAssertionIds.Contains(a.Id))
                .Select(a => new { a.Id, a.StudyId, a.EnrollmentId, a.TargetKind, a.TargetId, a.RetractsId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var parentAssertionIds = assertions
                .Select(a => a.RetractsId ?? (a.TargetKind == NodeKinds.Assertion ? AssertionId.FromGuid(a.TargetId) : (AssertionId?)null))
                .Where(id => id is not null)
                .Select(id => id!.Value)
                .Distinct()
                .ToList();

            var parentById = parentAssertionIds.Count == 0
                ? new Dictionary<AssertionId, (EnrollmentId? EnrollmentId, string TargetKind, Guid TargetId)>()
                : (await db.Assertions.AsNoTracking()
                        .Where(a => a.TenantId == tenant && parentAssertionIds.Contains(a.Id))
                        .Select(a => new { a.Id, a.EnrollmentId, a.TargetKind, a.TargetId })
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false))
                    .ToDictionary(a => a.Id, a => (a.EnrollmentId, a.TargetKind, a.TargetId));

            foreach (var a in assertions)
            {
                var parentId = a.RetractsId ?? (a.TargetKind == NodeKinds.Assertion ? AssertionId.FromGuid(a.TargetId) : (AssertionId?)null);
                var hasParent = parentId is { } pid && parentById.TryGetValue(pid, out _);
                var parent = hasParent ? parentById[parentId!.Value] : default;

                var enrollmentId = a.EnrollmentId ?? (hasParent ? parent.EnrollmentId : null);
                StudySiteId? directSite = null;
                if (a.TargetKind == NodeKinds.StudySite)
                {
                    directSite = StudySiteId.FromGuid(a.TargetId);
                }
                else if (hasParent && parent.TargetKind == NodeKinds.StudySite)
                {
                    directSite = StudySiteId.FromGuid(parent.TargetId);
                }

                assertionScopeHints[a.Id] = (a.StudyId, enrollmentId, directSite);

                if (a.TargetKind == NodeKinds.Observation)
                {
                    assertionTargetObs[a.Id] = a.TargetId;
                    extraObsGuids.Add(a.TargetId);
                }
                else if (hasParent && parent.TargetKind == NodeKinds.Observation)
                {
                    assertionTargetObs[a.Id] = parent.TargetId;
                    extraObsGuids.Add(parent.TargetId);
                }
            }
        }

        if (requestedFormQueryIds.Count > 0)
        {
            var queryEdges = await db.LineageEdges.AsNoTracking()
                .Where(e => e.TenantId == tenant
                    && e.ToKind == NodeKinds.FormQuery
                    && requestedFormQueryIds.Contains(e.ToId)
                    && ((e.FromKind == NodeKinds.Observation && e.Kind == LineageEdgeKind.DerivedFrom)
                        || (e.FromKind == NodeKinds.Enrollment && e.Kind == LineageEdgeKind.GovernedBy)))
                .Select(e => new { e.ToId, e.FromKind, e.FromId, e.Kind })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var edge in queryEdges)
            {
                if (edge.FromKind == NodeKinds.Observation && edge.Kind == LineageEdgeKind.DerivedFrom)
                {
                    formQueryTargetObs[edge.ToId] = edge.FromId;
                    extraObsGuids.Add(edge.FromId);
                }
                else if (edge.FromKind == NodeKinds.Enrollment && edge.Kind == LineageEdgeKind.GovernedBy)
                {
                    formQueryEnrollments[edge.ToId] = EnrollmentId.FromGuid(edge.FromId);
                }
            }
        }

        var obsRows = extraObsGuids.Count > 0
            ? await QueryObservationClassificationRowsAsync(db, tenant, [.. extraObsGuids], cancellationToken).ConfigureAwait(false)
            : [];
        var findingRows = requestedFindingIds.Length > 0
            ? await QueryValidationFindingClassificationRowsAsync(db, tenant, requestedFindingIds, cancellationToken).ConfigureAwait(false)
            : [];

        var distinctStudyIds = new HashSet<StudyId>();
        foreach (var row in obsRows)
        {
            if (row.StudyId is { } studyGuid)
            {
                distinctStudyIds.Add(StudyId.FromGuid(studyGuid));
            }
        }

        foreach (var row in findingRows)
        {
            if (row.StudyId is { } studyGuid)
            {
                distinctStudyIds.Add(StudyId.FromGuid(studyGuid));
            }
        }

        var designsByStudy = await LoadStudyDesignsAsync(db, tenant, distinctStudyIds, cancellationToken)
            .ConfigureAwait(false);

        if (obsRows.Count > 0)
        {
            ClassifyObservationRows(obsRows, designsByStudy, resolvedPaths, resolvedEvidence);
        }

        if (findingRows.Count > 0)
        {
            await LoadValidationFindingClassificationsAsync(
                    db,
                    tenant,
                    findingRows,
                    designsByStudy,
                    resolvedPaths,
                    resolvedEvidence,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (assertionScopeHints.Count == 0 && requestedFormQueryIds.Count == 0)
        {
            return;
        }

        var neededStudyIds = assertionScopeHints.Values.Select(h => h.StudyId).Distinct().ToList();
        var neededEnrollmentIds = assertionScopeHints.Values
            .Where(h => h.EnrollmentId is not null)
            .Select(h => h.EnrollmentId!.Value)
            .Concat(formQueryEnrollments.Values)
            .Distinct()
            .ToList();
        var neededStudySiteIds = assertionScopeHints.Values
            .Where(h => h.DirectStudySiteId is not null)
            .Select(h => h.DirectStudySiteId!.Value)
            .Distinct()
            .ToList();

        var studyScopes = new Dictionary<StudyId, ScopePath>();
        if (neededStudyIds.Count > 0)
        {
            var studyRows = await db.Studies.AsNoTracking()
                .Where(s => s.TenantId == tenant && neededStudyIds.Contains(s.Id))
                .Select(s => new { s.Id, s.SponsorId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in studyRows)
            {
                studyScopes[row.Id] = new ScopePath(row.SponsorId, row.Id);
            }
        }

        var enrollmentScopes = new Dictionary<EnrollmentId, ScopePath>();
        if (neededEnrollmentIds.Count > 0)
        {
            var enrollmentRows = await (
                    from e in db.Enrollments.AsNoTracking()
                    join ss in db.StudySites.AsNoTracking() on new { e.TenantId, Id = e.StudySiteId } equals new { ss.TenantId, ss.Id }
                    join study in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { study.TenantId, study.Id }
                    join site in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { site.TenantId, site.Id }
                    where e.TenantId == tenant && neededEnrollmentIds.Contains(e.Id)
                    select new { e.Id, study.SponsorId, ss.StudyId, site.Country, StudySiteId = ss.Id })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in enrollmentRows)
            {
                enrollmentScopes[row.Id] = new ScopePath(row.SponsorId, row.StudyId, row.Country, row.StudySiteId);
            }
        }

        var studySiteScopes = new Dictionary<StudySiteId, ScopePath>();
        if (neededStudySiteIds.Count > 0)
        {
            var siteRows = await (
                    from ss in db.StudySites.AsNoTracking()
                    join study in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { study.TenantId, study.Id }
                    join site in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { site.TenantId, site.Id }
                    where ss.TenantId == tenant && neededStudySiteIds.Contains(ss.Id)
                    select new { ss.Id, study.SponsorId, ss.StudyId, site.Country })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in siteRows)
            {
                studySiteScopes[row.Id] = new ScopePath(row.SponsorId, row.StudyId, row.Country, row.Id);
            }
        }

        foreach (var (assertionId, hint) in assertionScopeHints)
        {
            var scope = studyScopes.GetValueOrDefault(hint.StudyId, ScopePath.TenantWide);
            if (hint.EnrollmentId is { } eid && enrollmentScopes.TryGetValue(eid, out var enrScope))
            {
                scope = enrScope;
            }
            else if (hint.DirectStudySiteId is { } sid && studySiteScopes.TryGetValue(sid, out var siteScope))
            {
                scope = siteScope;
            }

            var isBlinded = false;
            if (assertionTargetObs.TryGetValue(assertionId, out var targetObsGuid)
                && resolvedEvidence.TryGetValue((NodeKinds.Observation, targetObsGuid), out var obsInfo))
            {
                scope = obsInfo.Scope;
                isBlinded = obsInfo.IsBlinded;
            }

            resolvedPaths[(NodeKinds.Assertion, assertionId.Value)] = scope;
            resolvedEvidence[(NodeKinds.Assertion, assertionId.Value)] = new EvidenceNodeClassification(scope, isBlinded);
        }

        foreach (var queryId in requestedFormQueryIds)
        {
            EvidenceNodeClassification? targetObsInfo = null;
            if (formQueryTargetObs.TryGetValue(queryId, out var targetObsGuid)
                && resolvedEvidence.TryGetValue((NodeKinds.Observation, targetObsGuid), out var foundObsInfo))
            {
                targetObsInfo = foundObsInfo;
            }

            ScopePath? scope = null;
            if (formQueryEnrollments.TryGetValue(queryId, out var enrId)
                && enrollmentScopes.TryGetValue(enrId, out var enrScope))
            {
                scope = enrScope;
            }
            else if (targetObsInfo is not null)
            {
                scope = targetObsInfo.Scope;
            }

            if (scope is null)
            {
                continue;
            }

            var isBlinded = targetObsInfo?.IsBlinded ?? false;
            resolvedPaths[(NodeKinds.FormQuery, queryId)] = scope;
            resolvedEvidence[(NodeKinds.FormQuery, queryId)] = new EvidenceNodeClassification(scope, isBlinded);
        }
    }

    private Task<List<ObservationClassificationRow>> QueryObservationClassificationRowsAsync(
        KernelDbContext db,
        TenantId tenant,
        Guid[] rawIds,
        CancellationToken ct)
    {
        var includeAllValues = !ReferenceEquals(_blinding, BlindedTreatmentClassifier.Instance);
        object[] parameters =
        [
            new NpgsqlParameter<Guid>("tenant", tenant.Value),
            new NpgsqlParameter<Guid[]>("ids", rawIds),
            new NpgsqlParameter<bool>("includeAllValues", includeAllValues),
        ];
        return db.Database
            .SqlQueryRaw<ObservationClassificationRow>(ObservationClassificationSql, parameters)
            .ToListAsync(ct);
    }

    private static Task<List<ValidationFindingClassificationRow>> QueryValidationFindingClassificationRowsAsync(
        KernelDbContext db,
        TenantId tenant,
        Guid[] rawIds,
        CancellationToken ct)
    {
        object[] parameters =
        [
            new NpgsqlParameter<Guid>("tenant", tenant.Value),
            new NpgsqlParameter<Guid[]>("ids", rawIds),
        ];
        return db.Database
            .SqlQueryRaw<ValidationFindingClassificationRow>(ValidationFindingClassificationSql, parameters)
            .ToListAsync(ct);
    }

    private static async Task<Dictionary<Guid, List<ProtocolDesign>>> LoadStudyDesignsAsync(
        KernelDbContext db,
        TenantId tenant,
        HashSet<StudyId> studyIds,
        CancellationToken ct)
    {
        if (studyIds.Count == 0)
        {
            return [];
        }

        var ids = studyIds.ToList();
        var rows = await db.ProtocolVersions.AsNoTracking()
            .Where(pv => pv.TenantId == tenant && ids.Contains(pv.StudyId))
            .OrderBy(pv => pv.Number)
            .Select(pv => new { pv.StudyId, pv.Content })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var designsByStudy = new Dictionary<Guid, List<ProtocolDesign>>(ids.Count);
        foreach (var row in rows)
        {
            if (!designsByStudy.TryGetValue(row.StudyId.Value, out var designs))
            {
                designs = [];
                designsByStudy[row.StudyId.Value] = designs;
            }

            if (ProtocolDesignDocument.Read(row.Content).Design is { } design)
            {
                designs.Add(design);
            }
        }

        return designsByStudy;
    }

    private static async Task<Dictionary<ConceptId, BlindedConceptMetadata>> LoadConceptMetadataAsync(
        KernelDbContext db,
        TenantId tenant,
        HashSet<ConceptId> conceptIds,
        CancellationToken ct)
    {
        if (conceptIds.Count == 0)
        {
            return [];
        }

        var ids = conceptIds.ToList();
        var rows = await db.Concepts.AsNoTracking()
            .Where(c => c.TenantId == tenant && ids.Contains(c.Id))
            .Select(c => new { c.Id, c.ExternalCode, c.PreferredLabel, c.Definition })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var map = new Dictionary<ConceptId, BlindedConceptMetadata>(rows.Count);
        foreach (var row in rows)
        {
            map[row.Id] = new BlindedConceptMetadata(row.ExternalCode, row.PreferredLabel, row.Definition);
        }

        return map;
    }

    private void ClassifyObservationRows(
        List<ObservationClassificationRow> rows,
        Dictionary<Guid, List<ProtocolDesign>> designsByStudy,
        Dictionary<(string Kind, Guid Id), ScopePath> resolvedPaths,
        Dictionary<(string Kind, Guid Id), EvidenceNodeClassification> resolvedEvidence)
    {
        var isDefaultClassifier = ReferenceEquals(_blinding, BlindedTreatmentClassifier.Instance);
        Dictionary<(Guid? StudyId, Guid ConceptId, string? SpecId, string? ItemId), bool>? batchMemo =
            isDefaultClassifier ? new() : null;

        foreach (var row in rows)
        {
            var scope = row.ToScopePath() ?? ScopePath.TenantWide;
            resolvedPaths[(NodeKinds.Observation, row.Id)] = scope;

            var value = DeserializeValueForClassifier(row.ValueJson);
            if (batchMemo is not null && value is null)
            {
                var key = (row.StudyId, row.ConceptId, row.CollectionSpecId, row.ItemId);
                if (!batchMemo.TryGetValue(key, out var cachedBlinded))
                {
                    cachedBlinded = ClassifyObservationRow(row, value, designsByStudy);
                    batchMemo[key] = cachedBlinded;
                }

                resolvedEvidence[(NodeKinds.Observation, row.Id)] = new EvidenceNodeClassification(scope, cachedBlinded);
                continue;
            }

            var isBlinded = ClassifyObservationRow(row, value, designsByStudy);
            resolvedEvidence[(NodeKinds.Observation, row.Id)] = new EvidenceNodeClassification(scope, isBlinded);
        }
    }

    private bool ClassifyObservationRow(
        ObservationClassificationRow row,
        ObservationValue? value,
        Dictionary<Guid, List<ProtocolDesign>> designsByStudy)
    {
        IReadOnlyList<ProtocolDesign> designs = row.StudyId is { } studyGuid
            && designsByStudy.TryGetValue(studyGuid, out var studyDesigns)
            ? studyDesigns
            : [];
        BlindedConceptMetadata? concept = row.ConceptPreferredLabel is not null
            ? new BlindedConceptMetadata(row.ConceptExternalCode, row.ConceptPreferredLabel, row.ConceptDefinition)
            : null;
        return _blinding.IsBlindedObservation(
            ConceptId.FromGuid(row.ConceptId),
            value,
            concept,
            row.CollectionSpecId,
            row.ItemId,
            designs);
    }

    private ObservationValue? DeserializeValueForClassifier(string? valueJson)
    {
        if (string.IsNullOrEmpty(valueJson))
        {
            return null;
        }

        if (ReferenceEquals(_blinding, BlindedTreatmentClassifier.Instance)
            && !valueJson.Contains("missing", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return JsonSerializer.Deserialize<ObservationValue>(valueJson, WebJsonOptions);
    }

    private async Task LoadValidationFindingClassificationsAsync(
        KernelDbContext db,
        TenantId tenant,
        List<ValidationFindingClassificationRow> rows,
        Dictionary<Guid, List<ProtocolDesign>> designsByStudy,
        Dictionary<(string Kind, Guid Id), ScopePath> resolvedPaths,
        Dictionary<(string Kind, Guid Id), EvidenceNodeClassification> resolvedEvidence,
        CancellationToken ct)
    {
        var conceptIdsByStudy = new Dictionary<Guid, HashSet<ConceptId>>();
        var distinctConceptIds = new HashSet<ConceptId>();
        foreach (var row in rows)
        {
            if (row.StudyId is not { } studyGuid || conceptIdsByStudy.ContainsKey(studyGuid))
            {
                continue;
            }

            var studyConceptIds = new HashSet<ConceptId>();
            if (designsByStudy.TryGetValue(studyGuid, out var studyDesigns))
            {
                foreach (var design in studyDesigns)
                {
                    foreach (var conceptRef in design.ExternalReferences().Concepts)
                    {
                        if (!conceptRef.ConceptId.IsEmpty)
                        {
                            studyConceptIds.Add(conceptRef.ConceptId);
                            distinctConceptIds.Add(conceptRef.ConceptId);
                        }
                    }
                }
            }

            conceptIdsByStudy[studyGuid] = studyConceptIds;
        }

        var conceptsById = await LoadConceptMetadataAsync(db, tenant, distinctConceptIds, ct).ConfigureAwait(false);
        var pendingSiblingFindings = new List<PendingSiblingFinding>();
        var pendingEnrollmentIds = new HashSet<Guid>();

        foreach (var row in rows)
        {
            var scope = row.ToScopePath() ?? ScopePath.TenantWide;
            resolvedPaths[(NodeKinds.ValidationFinding, row.Id)] = scope;

            IReadOnlyList<ProtocolDesign> designs = row.StudyId is { } studyGuid
                && designsByStudy.TryGetValue(studyGuid, out var studyDesigns)
                ? studyDesigns
                : [];
            var studyConcepts = row.StudyId is { } conceptStudyGuid
                && conceptIdsByStudy.TryGetValue(conceptStudyGuid, out var referencedIds)
                ? referencedIds
                : null;
            BlindedConceptMetadata? ResolveConcept(ConceptId id) =>
                studyConcepts is not null && studyConcepts.Contains(id) && conceptsById.TryGetValue(id, out var meta)
                    ? meta
                    : null;

            var targetKind = Enum.Parse<FindingTargetKind>(row.TargetKind, ignoreCase: true);
            var target = new FindingTarget(targetKind, row.Dataset, row.TargetKey, row.Variable);
            var rawObserved = JsonSerializer.Deserialize<string?[][]>(row.ObservedJson) ?? [];
            var observedValues = new List<ObservedVariable>(rawObserved.Length);
            foreach (var pair in rawObserved)
            {
                observedValues.Add(new ObservedVariable(pair[0]!, pair[1]));
            }

            var isBlinded = _blinding.IsBlindedFinding(target, observedValues, designs, ResolveConcept);
            if (!isBlinded && row.TargetObservationId is { } targetObsGuid && row.TargetObsConceptId is { } targetObsConceptGuid && row.TargetObsValueJson is not null)
            {
                if (resolvedEvidence.TryGetValue((NodeKinds.Observation, targetObsGuid), out var classifiedTargetObs))
                {
                    isBlinded = classifiedTargetObs.IsBlinded;
                }
                else
                {
                    var targetObsValue = DeserializeValueForClassifier(row.TargetObsValueJson);
                    BlindedConceptMetadata? targetObsConcept = row.TargetObsConceptPreferredLabel is not null
                        ? new BlindedConceptMetadata(row.TargetObsConceptExternalCode, row.TargetObsConceptPreferredLabel, row.TargetObsConceptDefinition)
                        : null;
                    isBlinded = _blinding.IsBlindedObservation(
                        ConceptId.FromGuid(targetObsConceptGuid),
                        targetObsValue,
                        targetObsConcept,
                        row.TargetObsSpecId,
                        row.TargetObsItemId,
                        designs);
                }
            }
            else if (!isBlinded
                && row.TargetFormId is { } targetFormId
                && row.TargetFormSpecId is not null
                && row.TargetFormEnrollmentId is { } targetEnrollmentId)
            {
                pendingSiblingFindings.Add(new PendingSiblingFinding(
                    row.Id,
                    scope,
                    row.TargetFormSpecId,
                    row.Variable,
                    observedValues,
                    targetFormId,
                    targetEnrollmentId));
                pendingEnrollmentIds.Add(targetEnrollmentId);
                continue;
            }

            resolvedEvidence[(NodeKinds.ValidationFinding, row.Id)] = new EvidenceNodeClassification(scope, isBlinded);
        }

        if (pendingSiblingFindings.Count == 0)
        {
            return;
        }

        var siblingsByEnrollment = await LoadClassifiedSiblingMembersByEnrollmentAsync(
                db,
                tenant,
                [.. pendingEnrollmentIds],
                designsByStudy,
                resolvedEvidence,
                ct)
            .ConfigureAwait(false);

        foreach (var pending in pendingSiblingFindings)
        {
            IReadOnlyList<ClassifiedSiblingMember> siblingMembers =
                siblingsByEnrollment.TryGetValue(pending.EnrollmentId, out var cachedSiblings)
                    ? cachedSiblings
                    : [];
            var isBlinded = ReferencesBlindedSiblingMember(
                pending.TargetFormSpecId,
                pending.Variable,
                pending.ObservedValues,
                pending.TargetFormId,
                siblingMembers);
            resolvedEvidence[(NodeKinds.ValidationFinding, pending.FindingId)] =
                new EvidenceNodeClassification(pending.Scope, isBlinded);
        }
    }

    private async Task<Dictionary<Guid, List<ClassifiedSiblingMember>>> LoadClassifiedSiblingMembersByEnrollmentAsync(
        KernelDbContext db,
        TenantId tenant,
        Guid[] enrollmentIds,
        Dictionary<Guid, List<ProtocolDesign>> designsByStudy,
        Dictionary<(string Kind, Guid Id), EvidenceNodeClassification> resolvedEvidence,
        CancellationToken ct)
    {
        var includeAllValues = !ReferenceEquals(_blinding, BlindedTreatmentClassifier.Instance);
        object[] parameters =
        [
            new NpgsqlParameter<Guid>("tenant", tenant.Value),
            new NpgsqlParameter<Guid[]>("enrollmentIds", enrollmentIds),
            new NpgsqlParameter<bool>("includeAllValues", includeAllValues),
        ];
        var rows = await db.Database
            .SqlQueryRaw<SiblingMemberRow>(EnrollmentSiblingMembersSql, parameters)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        Dictionary<(Guid StudyId, Guid ConceptId, string SpecId, string ItemId), bool>? batchMemo =
            includeAllValues ? null : new();
        var byEnrollment = new Dictionary<Guid, List<ClassifiedSiblingMember>>(enrollmentIds.Length);
        foreach (var m in rows)
        {
            if (!byEnrollment.TryGetValue(m.EnrollmentId, out var members))
            {
                members = [];
                byEnrollment[m.EnrollmentId] = members;
            }

            bool isBlinded;
            if (resolvedEvidence.TryGetValue((NodeKinds.Observation, m.ObservationId), out var classifiedObs))
            {
                isBlinded = classifiedObs.IsBlinded;
            }
            else
            {
                var value = DeserializeValueForClassifier(m.ValueJson);
                if (batchMemo is not null && value is null)
                {
                    var key = (m.StudyId, m.ConceptId, m.CollectionSpecId, m.ItemId);
                    if (!batchMemo.TryGetValue(key, out isBlinded))
                    {
                        IReadOnlyList<ProtocolDesign> memoDesigns = designsByStudy.TryGetValue(m.StudyId, out var memoStudyDesigns)
                            ? memoStudyDesigns
                            : [];
                        BlindedConceptMetadata? memoConcept = m.ConceptPreferredLabel is not null
                            ? new BlindedConceptMetadata(m.ConceptExternalCode, m.ConceptPreferredLabel, m.ConceptDefinition)
                            : null;
                        isBlinded = _blinding.IsBlindedObservation(
                            ConceptId.FromGuid(m.ConceptId),
                            value,
                            memoConcept,
                            m.CollectionSpecId,
                            m.ItemId,
                            memoDesigns);
                        batchMemo[key] = isBlinded;
                    }
                }
                else
                {
                    IReadOnlyList<ProtocolDesign> designs = designsByStudy.TryGetValue(m.StudyId, out var studyDesigns)
                        ? studyDesigns
                        : [];
                    BlindedConceptMetadata? concept = m.ConceptPreferredLabel is not null
                        ? new BlindedConceptMetadata(m.ConceptExternalCode, m.ConceptPreferredLabel, m.ConceptDefinition)
                        : null;
                    isBlinded = _blinding.IsBlindedObservation(
                        ConceptId.FromGuid(m.ConceptId),
                        value,
                        concept,
                        m.CollectionSpecId,
                        m.ItemId,
                        designs);
                }
            }

            members.Add(new ClassifiedSiblingMember(m.FormId, m.CollectionSpecId, m.ItemId, isBlinded));
        }

        return byEnrollment;
    }

    private static bool ReferencesBlindedSiblingMember(
        string defaultSpecId,
        string? targetVariable,
        IReadOnlyList<ObservedVariable> observedValues,
        Guid targetFormId,
        IReadOnlyList<ClassifiedSiblingMember> siblingMembers) =>
        MatchesBlindedSiblingMember(defaultSpecId, targetVariable, targetFormId, siblingMembers)
        || observedValues.Any(observed =>
            MatchesBlindedSiblingMember(defaultSpecId, observed.Variable, targetFormId, siblingMembers));

    private static bool MatchesBlindedSiblingMember(
        string defaultSpecId,
        string? variable,
        Guid targetFormId,
        IReadOnlyList<ClassifiedSiblingMember> siblingMembers)
    {
        if (string.IsNullOrWhiteSpace(variable) || siblingMembers.Count == 0)
        {
            return false;
        }

        var dot = variable.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0 && dot < variable.Length - 1)
        {
            var specId = variable[..dot];
            var itemId = variable[(dot + 1)..];
            return siblingMembers.Any(m =>
                m.IsBlinded
                && string.Equals(m.CollectionSpecId, specId, StringComparison.Ordinal)
                && string.Equals(m.ItemId, itemId, StringComparison.Ordinal));
        }

        if (siblingMembers.Any(m =>
                m.IsBlinded
                && m.FormId == targetFormId
                && string.Equals(m.ItemId, variable, StringComparison.Ordinal)))
        {
            return true;
        }

        return siblingMembers.Any(m =>
            m.IsBlinded
            && !string.Equals(m.CollectionSpecId, defaultSpecId, StringComparison.Ordinal)
            && string.Equals(m.ItemId, variable, StringComparison.Ordinal));
    }

    public async Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resource);
        var paths = await PathsOfAsync(tenant, [resource], cancellationToken).ConfigureAwait(false);
        return paths.GetValueOrDefault(resource, ScopePath.TenantWide);
    }

    public async Task<IReadOnlyDictionary<NodeRef, ScopePath>> PathsOfAsync(
        TenantId tenant, IReadOnlyCollection<NodeRef> resources, CancellationToken cancellationToken) =>
        (await ResolveVisibilityPathsAsync(tenant, resources, cancellationToken).ConfigureAwait(false)).Paths;

    public async Task<(IReadOnlyDictionary<NodeRef, ScopePath> Paths, IReadOnlySet<NodeRef>? PotentiallyBlindedEvidence)> ResolveVisibilityPathsAsync(
        TenantId tenant, IReadOnlyCollection<NodeRef> resources, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var distinct = resources.Distinct().ToList();
        if (distinct.Count == 0)
        {
            return (new Dictionary<NodeRef, ScopePath>(), FrozenSet<NodeRef>.Empty);
        }

        var byKind = distinct
            .Select(r => r.Unversioned())
            .Distinct()
            .Where(r => PathBearingKinds.Contains(r.Kind))
            .GroupBy(r => r.Kind, StringComparer.Ordinal)
            .ToList();

        var resolved = new Dictionary<(string Kind, Guid Id), ScopePath>();
        var potentiallyBlinded = new HashSet<NodeRef>();
        if (byKind.Count > 0)
        {
            await using var db = contexts.Create(tenant);
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                foreach (var group in byKind)
                {
                    await LoadPathsForKindAsync(
                            db,
                            tenant,
                            group.Key,
                            [.. group.Select(r => r.Id)],
                            resolved,
                            potentiallyBlinded,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }

        var result = new Dictionary<NodeRef, ScopePath>(distinct.Count);
        foreach (var resource in distinct)
        {
            result[resource] = resolved.GetValueOrDefault((resource.Kind, resource.Id), ScopePath.TenantWide);
        }

        var prefilteredBlinded = ReferenceEquals(_blinding, BlindedTreatmentClassifier.Instance)
            ? (IReadOnlySet<NodeRef>?)potentiallyBlinded
            : null;
        return (result, prefilteredBlinded);
    }

    public async Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(node);
        var paths = await StudySitePathsAsync(tenant, [node], cancellationToken).ConfigureAwait(false);
        return paths.GetValueOrDefault(node, []);
    }

    public async Task<IReadOnlyDictionary<NodeRef, IReadOnlyList<ScopePath>>> StudySitePathsAsync(
        TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        var distinct = nodes.Distinct().ToList();
        if (distinct.Count == 0)
        {
            return new Dictionary<NodeRef, IReadOnlyList<ScopePath>>();
        }

        var participantIds = distinct
            .Where(n => n.Kind == NodeKinds.Participant)
            .Select(n => ParticipantId.FromGuid(n.Id))
            .Distinct()
            .ToList();
        var siteIds = distinct
            .Where(n => n.Kind == NodeKinds.Site)
            .Select(n => SiteId.FromGuid(n.Id))
            .Distinct()
            .ToList();

        var reachedByObject = new Dictionary<(string Kind, Guid Id), List<ScopePath>>();
        if (participantIds.Count > 0 || siteIds.Count > 0)
        {
            await using var db = contexts.Create(tenant);
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (participantIds.Count > 0)
                {
                    var participantRows = await (
                            from e in db.Enrollments.AsNoTracking()
                            join ss in db.StudySites.AsNoTracking() on new { e.TenantId, Id = e.StudySiteId } equals new { ss.TenantId, ss.Id }
                            join study in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { study.TenantId, study.Id }
                            join site in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { site.TenantId, site.Id }
                            where e.TenantId == tenant && participantIds.Contains(e.ParticipantId)
                            select new { e.ParticipantId, study.SponsorId, ss.StudyId, site.Country, StudySiteId = ss.Id })
                        .Distinct()
                        .ToListAsync(cancellationToken).ConfigureAwait(false);
                    foreach (var row in participantRows)
                    {
                        AddReached(reachedByObject, NodeKinds.Participant, row.ParticipantId.Value, new ScopePath(row.SponsorId, row.StudyId, row.Country, row.StudySiteId));
                    }
                }

                if (siteIds.Count > 0)
                {
                    var siteRows = await (
                            from ss in db.StudySites.AsNoTracking()
                            join study in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { study.TenantId, study.Id }
                            join site in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { site.TenantId, site.Id }
                            where ss.TenantId == tenant && siteIds.Contains(ss.SiteId)
                            select new { ss.SiteId, study.SponsorId, ss.StudyId, site.Country, StudySiteId = ss.Id })
                        .ToListAsync(cancellationToken).ConfigureAwait(false);
                    foreach (var row in siteRows)
                    {
                        AddReached(reachedByObject, NodeKinds.Site, row.SiteId.Value, new ScopePath(row.SponsorId, row.StudyId, row.Country, row.StudySiteId));
                    }
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }

        var result = new Dictionary<NodeRef, IReadOnlyList<ScopePath>>(distinct.Count);
        foreach (var node in distinct)
        {
            result[node] = reachedByObject.TryGetValue((node.Kind, node.Id), out var list) ? list : [];
        }

        return result;
    }

    private static void AddReached(
        Dictionary<(string Kind, Guid Id), List<ScopePath>> reachedByObject, string kind, Guid id, ScopePath path)
    {
        if (!reachedByObject.TryGetValue((kind, id), out var list))
        {
            reachedByObject[(kind, id)] = list = [];
        }

        list.Add(path);
    }

    private static async Task LoadPathsForKindAsync(
        KernelDbContext db,
        TenantId tenant,
        string kind,
        Guid[] rawIds,
        Dictionary<(string Kind, Guid Id), ScopePath> resolved,
        HashSet<NodeRef> potentiallyBlinded,
        CancellationToken ct)
    {
        switch (kind)
        {
            case NodeKinds.Organization:
                {
                    var ids = rawIds.Select(OrganizationId.FromGuid).ToList();
                    var rows = await db.Organizations.AsNoTracking()
                        .Where(o => o.TenantId == tenant && ids.Contains(o.Id))
                        .Select(o => o.Id)
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var id in rows)
                    {
                        resolved[(kind, id.Value)] = new ScopePath(id);
                    }

                    break;
                }

            case NodeKinds.Site:
                {
                    var ids = rawIds.Select(SiteId.FromGuid).ToList();
                    var rows = await db.Sites.AsNoTracking()
                        .Where(s => s.TenantId == tenant && ids.Contains(s.Id))
                        .Select(s => new { s.Id, s.InstitutionId })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.InstitutionId);
                    }

                    break;
                }

            case NodeKinds.Study:
                {
                    var ids = rawIds.Select(StudyId.FromGuid).ToList();
                    var rows = await db.Studies.AsNoTracking()
                        .Where(s => s.TenantId == tenant && ids.Contains(s.Id))
                        .Select(s => new { s.Id, s.SponsorId })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.Id);
                    }

                    break;
                }

            case NodeKinds.StudySite:
                {
                    var ids = rawIds.Select(StudySiteId.FromGuid).ToList();
                    var rows = await (
                            from ss in db.StudySites.AsNoTracking()
                            join study in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { study.TenantId, study.Id }
                            join site in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { site.TenantId, site.Id }
                            where ss.TenantId == tenant && ids.Contains(ss.Id)
                            select new { ss.Id, study.SponsorId, ss.StudyId, site.Country })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId, row.Country, row.Id);
                    }

                    break;
                }

            case NodeKinds.Enrollment:
                {
                    var ids = rawIds.Select(EnrollmentId.FromGuid).ToList();
                    var rows = await (
                            from e in db.Enrollments.AsNoTracking()
                            join ss in db.StudySites.AsNoTracking() on new { e.TenantId, Id = e.StudySiteId } equals new { ss.TenantId, ss.Id }
                            join study in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { study.TenantId, study.Id }
                            join site in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { site.TenantId, site.Id }
                            where e.TenantId == tenant && ids.Contains(e.Id)
                            select new { e.Id, study.SponsorId, ss.StudyId, site.Country, StudySiteId = ss.Id })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId, row.Country, row.StudySiteId);
                    }

                    break;
                }

            case NodeKinds.ProtocolVersion:
                {
                    var ids = rawIds.Select(ProtocolVersionId.FromGuid).ToList();
                    var rows = await (
                            from v in db.ProtocolVersions.AsNoTracking()
                            join study in db.Studies.AsNoTracking() on new { v.TenantId, Id = v.StudyId } equals new { study.TenantId, study.Id }
                            where v.TenantId == tenant && ids.Contains(v.Id)
                            select new { v.Id, study.SponsorId, v.StudyId })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId);
                    }

                    break;
                }

            case NodeKinds.FormVersionSnapshot:
                {
                    var ids = rawIds.Select(FormVersionSnapshotId.FromGuid).ToList();
                    var rows = await (
                            from snapshot in db.FormVersionSnapshots.AsNoTracking()
                            join study in db.Studies.AsNoTracking() on new { snapshot.TenantId, Id = snapshot.StudyId } equals new { study.TenantId, study.Id }
                            where snapshot.TenantId == tenant && ids.Contains(snapshot.Id)
                            select new { snapshot.Id, study.SponsorId, snapshot.StudyId })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId);
                    }

                    break;
                }

            case NodeKinds.StudyStandardsProfile:
                {
                    var ids = rawIds.Select(StudyStandardsProfileId.FromGuid).ToList();
                    var rows = await (
                            from profile in db.Set<Cadence.Kernel.Domain.Standards.StudyStandardsProfile>().AsNoTracking()
                            join study in db.Studies.AsNoTracking() on new { profile.TenantId, Id = profile.StudyId } equals new { study.TenantId, study.Id }
                            where profile.TenantId == tenant && ids.Contains(profile.Id)
                            select new { profile.Id, study.SponsorId, profile.StudyId })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId);
                    }

                    break;
                }

            case NodeKinds.ValidationRun:
                {
                    var ids = rawIds.Select(ValidationRunId.FromGuid).ToList();
                    var rows = await (
                            from run in db.Set<ValidationRun>().AsNoTracking()
                            join study in db.Studies.AsNoTracking() on new { run.TenantId, Id = run.StudyId } equals new { study.TenantId, study.Id }
                            where run.TenantId == tenant && ids.Contains(run.Id)
                            select new { run.Id, study.SponsorId, run.StudyId })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId);
                    }

                    break;
                }

            case NodeKinds.ProtocolElement:
                // An element belongs to the study of the protocol versions that govern it (ADR-2474).
                await LoadRawPathsAsync(db, tenant, kind, rawIds, ProtocolElementPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.FormQuery:
                // A discrepancy query belongs to the study site and study of its governing enrollment (ADR-2625).
                await LoadRawPathsAsync(db, tenant, kind, rawIds, FormQueryPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.Artifact:
                {
                    var ids = rawIds.Select(ArtifactId.FromGuid).ToList();
                    var rows = await (
                            from a in db.Artifacts.AsNoTracking()
                            join study in db.Studies.AsNoTracking() on new { a.TenantId, Id = a.StudyId } equals new { study.TenantId, Id = (StudyId?)study.Id }
                            where a.TenantId == tenant && ids.Contains(a.Id)
                            select new { a.Id, study.SponsorId, StudyId = study.Id })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId);
                    }

                    break;
                }

            case NodeKinds.ArtifactVersion:
                {
                    var ids = rawIds.Select(ArtifactVersionId.FromGuid).ToList();
                    var rows = await (
                            from v in db.ArtifactVersions.AsNoTracking()
                            join a in db.Artifacts.AsNoTracking() on new { v.TenantId, Id = v.ArtifactId } equals new { a.TenantId, a.Id }
                            join study in db.Studies.AsNoTracking() on new { a.TenantId, Id = a.StudyId } equals new { study.TenantId, Id = (StudyId?)study.Id }
                            where v.TenantId == tenant && ids.Contains(v.Id)
                            select new { v.Id, study.SponsorId, StudyId = study.Id })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId);
                    }

                    break;
                }

            case NodeKinds.Grant:
                await LoadRawPathsAsync(db, tenant, kind, rawIds, GrantPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.QualificationRequirement:
                await LoadRawPathsAsync(db, tenant, kind, rawIds, QualificationRequirementPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.Effectivity:
                await LoadRawPathsAsync(db, tenant, kind, rawIds, EffectivityPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.Proposal:
                {
                    // A proposal is a study object (ADR-2489 §4.2): readers and deciders are authorized on its study (K-AI-3).
                    var ids = rawIds.Select(ProposalId.FromGuid).ToList();
                    var rows = await (
                            from p in db.Proposals.AsNoTracking()
                            join study in db.Studies.AsNoTracking() on new { p.TenantId, Id = p.StudyId } equals new { study.TenantId, study.Id }
                            where p.TenantId == tenant && ids.Contains(p.Id)
                            select new { p.Id, study.SponsorId, p.StudyId })
                        .ToListAsync(ct).ConfigureAwait(false);
                    foreach (var row in rows)
                    {
                        resolved[(kind, row.Id.Value)] = new ScopePath(row.SponsorId, row.StudyId);
                    }

                    break;
                }

            case NodeKinds.CollectionInstance:
                await LoadRawPathsAsync(db, tenant, kind, rawIds, CollectionInstancePathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.Observation:
                await LoadRawPathsAsync(db, tenant, kind, rawIds, ObservationPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.Assertion:
                await LoadRawPathsAsync(db, tenant, kind, rawIds, AssertionPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.Attestation:
                await LoadRawPathsAsync(db, tenant, kind, rawIds, AttestationPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            case NodeKinds.ValidationFinding:
                await LoadRawPathsAsync(db, tenant, kind, rawIds, ValidationFindingPathsSql, resolved, potentiallyBlinded, ct).ConfigureAwait(false);
                break;

            default:
                // Tenants, participants (who may be in several studies), roles, qualifications (held by a person across
                // studies), task configurations and reference data belong to no organization or study.
                break;
        }
    }

    private static async Task LoadRawPathsAsync(
        KernelDbContext db,
        TenantId tenant,
        string kind,
        Guid[] rawIds,
        string sql,
        Dictionary<(string Kind, Guid Id), ScopePath> resolved,
        HashSet<NodeRef> potentiallyBlinded,
        CancellationToken ct)
    {
        object[] parameters =
        [
            new NpgsqlParameter<Guid>("tenant", tenant.Value),
            new NpgsqlParameter<Guid[]>("ids", rawIds),
        ];
        var rows = await db.Database.SqlQueryRaw<ScopePathRow>(sql, parameters).ToListAsync(ct).ConfigureAwait(false);
        foreach (var row in rows)
        {
            if (row.ToScopePath() is { } path)
            {
                resolved[(kind, row.Id)] = path;
            }

            if (row.MayBeBlinded)
            {
                potentiallyBlinded.Add(new NodeRef(kind, row.Id));
            }
        }
    }

    private sealed record ScopePathRow(
        Guid Id,
        Guid? OrganizationId,
        Guid? StudyId,
        string? Country,
        Guid? StudySiteId,
        bool MayBeBlinded)
    {
        public ScopePath? ToScopePath() => BuildScopePath(OrganizationId, StudyId, Country, StudySiteId);
    }

    private sealed record ObservationClassificationRow(
        Guid Id,
        Guid? OrganizationId,
        Guid? StudyId,
        string? Country,
        Guid? StudySiteId,
        Guid ConceptId,
        string? ValueJson,
        string? ConceptExternalCode,
        string? ConceptPreferredLabel,
        string? ConceptDefinition,
        string? CollectionSpecId,
        string? ItemId)
    {
        public ScopePath? ToScopePath() => BuildScopePath(OrganizationId, StudyId, Country, StudySiteId);
    }

    private sealed record ValidationFindingClassificationRow(
        Guid Id,
        Guid? OrganizationId,
        Guid? StudyId,
        string? Country,
        Guid? StudySiteId,
        string TargetKind,
        string Dataset,
        string TargetKey,
        string? Variable,
        string ObservedJson,
        Guid? TargetFormId,
        string? TargetFormSpecId,
        Guid? TargetFormEnrollmentId,
        Guid? TargetObservationId,
        Guid? TargetObsConceptId,
        string? TargetObsValueJson,
        string? TargetObsConceptExternalCode,
        string? TargetObsConceptPreferredLabel,
        string? TargetObsConceptDefinition,
        string? TargetObsSpecId,
        string? TargetObsItemId)
    {
        public ScopePath? ToScopePath() => BuildScopePath(OrganizationId, StudyId, Country, StudySiteId);
    }

    private sealed record SiblingMemberRow(
        Guid EnrollmentId,
        Guid StudyId,
        Guid FormId,
        string CollectionSpecId,
        string ItemId,
        Guid ObservationId,
        Guid ConceptId,
        string? ValueJson,
        string? ConceptExternalCode,
        string? ConceptPreferredLabel,
        string? ConceptDefinition);

    private sealed record PendingSiblingFinding(
        Guid FindingId,
        ScopePath Scope,
        string TargetFormSpecId,
        string? Variable,
        IReadOnlyList<ObservedVariable> ObservedValues,
        Guid TargetFormId,
        Guid EnrollmentId);

    private sealed record ClassifiedSiblingMember(
        Guid FormId,
        string CollectionSpecId,
        string ItemId,
        bool IsBlinded);

    private static ScopePath? BuildScopePath(Guid? organizationId, Guid? studyId, string? country, Guid? studySiteId)
    {
        if (organizationId is not { } organization)
        {
            return null;
        }

        var study = studyId is { } studyGuid ? StudyId.FromGuid(studyGuid) : (StudyId?)null;
        var studySite = studySiteId is { } siteGuid ? StudySiteId.FromGuid(siteGuid) : (StudySiteId?)null;
        return new ScopePath(OrganizationId.FromGuid(organization), study, country, studySite);
    }
}
