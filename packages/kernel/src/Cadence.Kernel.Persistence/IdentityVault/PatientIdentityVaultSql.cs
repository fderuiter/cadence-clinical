using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Kernel.Persistence.IdentityVault;

/// <summary>
/// Additive <c>identity_vault</c> tables and <c>SECURITY DEFINER</c> functions for blind-indexed configurable patient
/// identifiers, name-token prefix search, and patient identity stewardship (<c>WORK-FEAT-739..745</c>).
/// Zero direct table privileges are granted to the application role; every table enforces <c>FORCE ROW LEVEL SECURITY</c>.
/// </summary>
internal static class PatientIdentityVaultSql
{
    private const string CurrentTenant = "kernel.current_tenant_id()";

    /// <summary>Additional vault tables added by the patient identity stewardship migration.</summary>
    public static readonly string[] Tables =
    [
        "patient_identifiers",
        "patient_name_tokens",
        "patient_stewardship_state",
    ];

    /// <summary>Additional vault functions with argument lists for <c>GRANT EXECUTE</c>.</summary>
    public static readonly string[] Functions =
    [
        "put_patient_identifier(uuid, uuid, uuid, uuid, text, text, bytea, bytea, bytea, boolean, timestamptz)",
        "set_preferred_patient_identifier(uuid, uuid)",
        "withdraw_patient_identifier(uuid, text, text, timestamptz)",
        "put_patient_name_token(uuid, integer, bytea)",
        "put_patient_stewardship_state(uuid, boolean, uuid, text, timestamptz)",
        "get_patient_identifier(uuid)",
        "list_patient_identifiers(uuid)",
        "get_patient_stewardship_state(uuid)",
        "find_active_duplicate_identifier(uuid, text, uuid, bytea)",
        "search_active_patients(bytea[], bytea[], uuid, uuid, integer)",
    ];

    public const string Create = $$"""
        CREATE TABLE identity_vault.patient_identifiers (
            tenant_id uuid NOT NULL REFERENCES kernel.tenants (id) ON DELETE RESTRICT,
            id uuid NOT NULL,
            participant_id uuid NOT NULL,
            identifier_type_id uuid NOT NULL,
            location_id uuid NULL,
            uniqueness_scope text NOT NULL CHECK (uniqueness_scope IN ('global', 'location', 'none')),
            key_id text NULL CHECK (char_length(key_id) <= 64),
            wrapped_data_key bytea NULL,
            ciphertext bytea NULL,
            value_blind_index bytea NULL,
            is_preferred boolean NOT NULL DEFAULT false,
            is_voided boolean NOT NULL DEFAULT false,
            void_reason text NULL CHECK (char_length(void_reason) <= 1000),
            voided_by text NULL CHECK (char_length(voided_by) <= 256),
            voided_at timestamptz NULL,
            recorded_at timestamptz NOT NULL,
            erased_at timestamptz NULL,
            PRIMARY KEY (tenant_id, id),
            FOREIGN KEY (tenant_id, participant_id) REFERENCES kernel.participants (tenant_id, id) ON DELETE RESTRICT,
            CONSTRAINT ck_vault_patient_identifiers_sealed_until_erased CHECK (
                (erased_at IS NULL AND key_id IS NOT NULL AND wrapped_data_key IS NOT NULL AND ciphertext IS NOT NULL AND value_blind_index IS NOT NULL)
                OR (erased_at IS NOT NULL AND key_id IS NULL AND wrapped_data_key IS NULL AND ciphertext IS NULL AND value_blind_index IS NULL))
        );

        CREATE UNIQUE INDEX ux_vault_patient_identifiers_global
            ON identity_vault.patient_identifiers (tenant_id, identifier_type_id, value_blind_index)
            WHERE is_voided = false AND erased_at IS NULL AND uniqueness_scope = 'global';

        CREATE UNIQUE INDEX ux_vault_patient_identifiers_location
            ON identity_vault.patient_identifiers (tenant_id, identifier_type_id, location_id, value_blind_index)
            WHERE is_voided = false AND erased_at IS NULL AND uniqueness_scope = 'location';

        CREATE UNIQUE INDEX ux_vault_patient_identifiers_preferred
            ON identity_vault.patient_identifiers (tenant_id, participant_id)
            WHERE is_preferred = true AND is_voided = false AND erased_at IS NULL;

        CREATE INDEX ix_vault_patient_identifiers_participant
            ON identity_vault.patient_identifiers (tenant_id, participant_id);

        CREATE INDEX ix_vault_patient_identifiers_blind_index
            ON identity_vault.patient_identifiers (tenant_id, value_blind_index)
            WHERE is_voided = false AND erased_at IS NULL;

        CREATE TABLE identity_vault.patient_name_tokens (
            tenant_id uuid NOT NULL REFERENCES kernel.tenants (id) ON DELETE RESTRICT,
            participant_id uuid NOT NULL,
            name_version integer NOT NULL CHECK (name_version >= 1),
            token_blind_index bytea NOT NULL,
            is_active boolean NOT NULL DEFAULT true,
            PRIMARY KEY (tenant_id, participant_id, name_version, token_blind_index),
            FOREIGN KEY (tenant_id, participant_id) REFERENCES kernel.participants (tenant_id, id) ON DELETE RESTRICT
        );

        CREATE INDEX ix_vault_patient_name_tokens_lookup
            ON identity_vault.patient_name_tokens (tenant_id, token_blind_index)
            WHERE is_active = true;

        CREATE TABLE identity_vault.patient_stewardship_state (
            tenant_id uuid NOT NULL REFERENCES kernel.tenants (id) ON DELETE RESTRICT,
            participant_id uuid NOT NULL,
            is_voided boolean NOT NULL DEFAULT false,
            superseded_by_participant_id uuid NULL,
            void_reason text NULL CHECK (char_length(void_reason) <= 1000),
            voided_at timestamptz NULL,
            PRIMARY KEY (tenant_id, participant_id),
            FOREIGN KEY (tenant_id, participant_id) REFERENCES kernel.participants (tenant_id, id) ON DELETE RESTRICT
        );

        ALTER TABLE identity_vault.patient_identifiers ENABLE ROW LEVEL SECURITY;
        ALTER TABLE identity_vault.patient_identifiers FORCE ROW LEVEL SECURITY;
        CREATE POLICY tenant_isolation ON identity_vault.patient_identifiers
            USING (tenant_id = {{CurrentTenant}}) WITH CHECK (tenant_id = {{CurrentTenant}});

        ALTER TABLE identity_vault.patient_name_tokens ENABLE ROW LEVEL SECURITY;
        ALTER TABLE identity_vault.patient_name_tokens FORCE ROW LEVEL SECURITY;
        CREATE POLICY tenant_isolation ON identity_vault.patient_name_tokens
            USING (tenant_id = {{CurrentTenant}}) WITH CHECK (tenant_id = {{CurrentTenant}});

        ALTER TABLE identity_vault.patient_stewardship_state ENABLE ROW LEVEL SECURITY;
        ALTER TABLE identity_vault.patient_stewardship_state FORCE ROW LEVEL SECURITY;
        CREATE POLICY tenant_isolation ON identity_vault.patient_stewardship_state
            USING (tenant_id = {{CurrentTenant}}) WITH CHECK (tenant_id = {{CurrentTenant}});

        CREATE FUNCTION identity_vault.put_patient_identifier(
            p_id uuid, p_participant uuid, p_identifier_type_id uuid, p_location_id uuid, p_uniqueness_scope text,
            p_key_id text, p_wrapped_data_key bytea, p_ciphertext bytea, p_value_blind_index bytea,
            p_is_preferred boolean, p_recorded_at timestamptz) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            IF p_is_preferred THEN
                UPDATE identity_vault.patient_identifiers
                    SET is_preferred = false
                    WHERE tenant_id = t AND participant_id = p_participant AND is_preferred = true AND id <> p_id;
            END IF;
            INSERT INTO identity_vault.patient_identifiers
                (tenant_id, id, participant_id, identifier_type_id, location_id, uniqueness_scope,
                 key_id, wrapped_data_key, ciphertext, value_blind_index, is_preferred, recorded_at)
            VALUES (t, p_id, p_participant, p_identifier_type_id, p_location_id, p_uniqueness_scope,
                    p_key_id, p_wrapped_data_key, p_ciphertext, p_value_blind_index, p_is_preferred, p_recorded_at);
        END
        $fn$;

        CREATE FUNCTION identity_vault.set_preferred_patient_identifier(p_participant uuid, p_identifier uuid) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            UPDATE identity_vault.patient_identifiers
                SET is_preferred = false
                WHERE tenant_id = t AND participant_id = p_participant AND is_preferred = true AND id <> p_identifier;
            UPDATE identity_vault.patient_identifiers
                SET is_preferred = true
                WHERE tenant_id = t AND participant_id = p_participant AND id = p_identifier
                  AND is_voided = false AND erased_at IS NULL;
        END
        $fn$;

        CREATE FUNCTION identity_vault.withdraw_patient_identifier(
            p_identifier uuid, p_reason text, p_voided_by text, p_voided_at timestamptz) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            UPDATE identity_vault.patient_identifiers
                SET is_voided = true, is_preferred = false, void_reason = p_reason, voided_by = p_voided_by, voided_at = p_voided_at
                WHERE tenant_id = t AND id = p_identifier AND is_voided = false AND erased_at IS NULL;
        END
        $fn$;

        CREATE FUNCTION identity_vault.put_patient_name_token(
            p_participant uuid, p_name_version integer, p_token_blind_index bytea) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            INSERT INTO identity_vault.patient_name_tokens
                (tenant_id, participant_id, name_version, token_blind_index, is_active)
            VALUES (t, p_participant, p_name_version, p_token_blind_index, true)
            ON CONFLICT (tenant_id, participant_id, name_version, token_blind_index) DO UPDATE
                SET is_active = true;
        END
        $fn$;

        CREATE FUNCTION identity_vault.put_patient_stewardship_state(
            p_participant uuid, p_is_voided boolean, p_superseded_by uuid, p_void_reason text, p_voided_at timestamptz) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            INSERT INTO identity_vault.patient_stewardship_state
                (tenant_id, participant_id, is_voided, superseded_by_participant_id, void_reason, voided_at)
            VALUES (t, p_participant, p_is_voided, p_superseded_by, p_void_reason, p_voided_at)
            ON CONFLICT (tenant_id, participant_id) DO UPDATE
                SET is_voided = excluded.is_voided,
                    superseded_by_participant_id = excluded.superseded_by_participant_id,
                    void_reason = excluded.void_reason,
                    voided_at = excluded.voided_at;
            IF p_is_voided THEN
                UPDATE identity_vault.patient_name_tokens
                    SET is_active = false
                    WHERE tenant_id = t AND participant_id = p_participant;
                IF p_superseded_by IS NOT NULL THEN
                    UPDATE identity_vault.patient_identifiers
                        SET participant_id = p_superseded_by,
                            is_preferred = false
                        WHERE tenant_id = t
                          AND participant_id = p_participant
                          AND is_voided = false
                          AND erased_at IS NULL;
                ELSE
                    UPDATE identity_vault.patient_identifiers
                        SET is_voided = true,
                            is_preferred = false,
                            void_reason = COALESCE(void_reason, p_void_reason),
                            voided_at = COALESCE(voided_at, p_voided_at)
                        WHERE tenant_id = t
                          AND participant_id = p_participant
                          AND is_voided = false
                          AND erased_at IS NULL;
                END IF;
            END IF;
        END
        $fn$;

        CREATE FUNCTION identity_vault.get_patient_identifier(p_identifier uuid)
            RETURNS TABLE (
                id uuid, participant_id uuid, identifier_type_id uuid, location_id uuid, uniqueness_scope text,
                key_id text, wrapped_data_key bytea, ciphertext bytea,
                is_preferred boolean, is_voided boolean, void_reason text, voided_by text, voided_at timestamptz,
                recorded_at timestamptz, erased_at timestamptz)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT i.id, i.participant_id, i.identifier_type_id, i.location_id, i.uniqueness_scope,
                   i.key_id, i.wrapped_data_key, i.ciphertext,
                   i.is_preferred, i.is_voided, i.void_reason, i.voided_by, i.voided_at,
                   i.recorded_at, i.erased_at
            FROM identity_vault.patient_identifiers i
            WHERE i.tenant_id = identity_vault.require_tenant() AND i.id = p_identifier
        $fn$;

        CREATE FUNCTION identity_vault.list_patient_identifiers(p_participant uuid)
            RETURNS TABLE (
                id uuid, participant_id uuid, identifier_type_id uuid, location_id uuid, uniqueness_scope text,
                key_id text, wrapped_data_key bytea, ciphertext bytea,
                is_preferred boolean, is_voided boolean, void_reason text, voided_by text, voided_at timestamptz,
                recorded_at timestamptz, erased_at timestamptz)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT i.id, i.participant_id, i.identifier_type_id, i.location_id, i.uniqueness_scope,
                   i.key_id, i.wrapped_data_key, i.ciphertext,
                   i.is_preferred, i.is_voided, i.void_reason, i.voided_by, i.voided_at,
                   i.recorded_at, i.erased_at
            FROM identity_vault.patient_identifiers i
            WHERE i.tenant_id = identity_vault.require_tenant() AND i.participant_id = p_participant
            ORDER BY i.is_preferred DESC, i.recorded_at ASC, i.id ASC
        $fn$;

        CREATE FUNCTION identity_vault.get_patient_stewardship_state(p_participant uuid)
            RETURNS TABLE (
                participant_id uuid, is_voided boolean, superseded_by_participant_id uuid,
                void_reason text, voided_at timestamptz)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT s.participant_id, s.is_voided, s.superseded_by_participant_id, s.void_reason, s.voided_at
            FROM identity_vault.patient_stewardship_state s
            WHERE s.tenant_id = identity_vault.require_tenant() AND s.participant_id = p_participant
        $fn$;

        CREATE FUNCTION identity_vault.find_active_duplicate_identifier(
            p_identifier_type_id uuid, p_uniqueness_scope text, p_location_id uuid, p_value_blind_index bytea) RETURNS uuid
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT i.participant_id
            FROM identity_vault.patient_identifiers i
            WHERE i.tenant_id = identity_vault.require_tenant()
              AND i.identifier_type_id = p_identifier_type_id
              AND i.value_blind_index = p_value_blind_index
              AND i.is_voided = false
              AND i.erased_at IS NULL
              AND (p_uniqueness_scope = 'global' OR (p_uniqueness_scope = 'location' AND i.location_id = p_location_id))
            LIMIT 1
        $fn$;

        CREATE FUNCTION identity_vault.search_active_patients(
            p_name_token_hashes bytea[], p_identifier_hashes bytea[],
            p_identifier_type_id uuid, p_location_id uuid, p_limit integer) RETURNS SETOF uuid
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            WITH t AS (SELECT identity_vault.require_tenant() AS tenant_id),
            id_matches AS (
                SELECT DISTINCT i.participant_id, 1000000 AS match_rank
                FROM identity_vault.patient_identifiers i, t
                WHERE i.tenant_id = t.tenant_id
                  AND p_identifier_hashes IS NOT NULL
                  AND array_length(p_identifier_hashes, 1) > 0
                  AND i.value_blind_index = ANY(p_identifier_hashes)
                  AND i.is_voided = false
                  AND i.erased_at IS NULL
                  AND (p_identifier_type_id IS NULL OR i.identifier_type_id = p_identifier_type_id)
                  AND (p_location_id IS NULL OR i.location_id = p_location_id)
            ),
            required_tokens AS (
                SELECT COUNT(DISTINCT h)::integer AS token_count
                FROM unnest(COALESCE(p_name_token_hashes, ARRAY[]::bytea[])) AS h
            ),
            name_matches AS (
                SELECT n.participant_id, COUNT(DISTINCT n.token_blind_index)::integer AS match_rank
                FROM identity_vault.patient_name_tokens n
                CROSS JOIN t
                CROSS JOIN required_tokens rt
                WHERE n.tenant_id = t.tenant_id
                  AND rt.token_count > 0
                  AND p_identifier_type_id IS NULL
                  AND n.is_active = true
                  AND n.token_blind_index = ANY(p_name_token_hashes)
                  AND (p_location_id IS NULL OR EXISTS (
                      SELECT 1 FROM identity_vault.patient_identifiers li
                      WHERE li.tenant_id = t.tenant_id
                        AND li.participant_id = n.participant_id
                        AND li.location_id = p_location_id
                        AND li.is_voided = false
                        AND li.erased_at IS NULL
                  ))
                GROUP BY n.participant_id, rt.token_count
                HAVING COUNT(DISTINCT n.token_blind_index) = rt.token_count
            ),
            combined AS (
                SELECT participant_id, match_rank FROM id_matches
                UNION ALL
                SELECT participant_id, match_rank FROM name_matches
            ),
            ranked AS (
                SELECT participant_id, MAX(match_rank) AS match_rank
                FROM combined
                GROUP BY participant_id
            )
            SELECT r.participant_id
            FROM ranked r
            CROSS JOIN t
            LEFT JOIN identity_vault.patient_stewardship_state s
                ON s.tenant_id = t.tenant_id AND s.participant_id = r.participant_id
            WHERE COALESCE(s.is_voided, false) = false
              AND s.superseded_by_participant_id IS NULL
            ORDER BY r.match_rank DESC, r.participant_id ASC
            LIMIT GREATEST(1, LEAST(COALESCE(p_limit, 100), 1000))
        $fn$;

        REVOKE ALL ON FUNCTION identity_vault.put_patient_identifier(uuid, uuid, uuid, uuid, text, text, bytea, bytea, bytea, boolean, timestamptz) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.set_preferred_patient_identifier(uuid, uuid) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.withdraw_patient_identifier(uuid, text, text, timestamptz) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.put_patient_name_token(uuid, integer, bytea) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.put_patient_stewardship_state(uuid, boolean, uuid, text, timestamptz) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.get_patient_identifier(uuid) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.list_patient_identifiers(uuid) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.get_patient_stewardship_state(uuid) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.find_active_duplicate_identifier(uuid, text, uuid, bytea) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.search_active_patients(bytea[], bytea[], uuid, uuid, integer) FROM PUBLIC;
        """;

    public const string Drop = """
        DROP FUNCTION IF EXISTS identity_vault.search_active_patients(bytea[], bytea[], uuid, uuid, integer);
        DROP FUNCTION IF EXISTS identity_vault.find_active_duplicate_identifier(uuid, text, uuid, bytea);
        DROP FUNCTION IF EXISTS identity_vault.get_patient_stewardship_state(uuid);
        DROP FUNCTION IF EXISTS identity_vault.list_patient_identifiers(uuid);
        DROP FUNCTION IF EXISTS identity_vault.get_patient_identifier(uuid);
        DROP FUNCTION IF EXISTS identity_vault.put_patient_stewardship_state(uuid, boolean, uuid, text, timestamptz);
        DROP FUNCTION IF EXISTS identity_vault.put_patient_name_token(uuid, integer, bytea);
        DROP FUNCTION IF EXISTS identity_vault.withdraw_patient_identifier(uuid, text, text, timestamptz);
        DROP FUNCTION IF EXISTS identity_vault.set_preferred_patient_identifier(uuid, uuid);
        DROP FUNCTION IF EXISTS identity_vault.put_patient_identifier(uuid, uuid, uuid, uuid, text, text, bytea, bytea, bytea, boolean, timestamptz);
        DROP TABLE IF EXISTS identity_vault.patient_stewardship_state;
        DROP TABLE IF EXISTS identity_vault.patient_name_tokens;
        DROP TABLE IF EXISTS identity_vault.patient_identifiers;
        """;

    public static void CreatePatientIdentityVault(this MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(Create);

    public static void DropPatientIdentityVault(this MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(Drop);
}
