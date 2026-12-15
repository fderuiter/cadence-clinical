using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Kernel.Persistence.IdentityVault;

/// <summary>
/// Additive <c>identity_vault</c> tables and <c>SECURITY DEFINER</c> functions for GDPR/HIPAA personal-field
/// inventory governance and DSAR verified disposition tracking (<c>CORE-NFR-714</c>).
/// Zero direct table privileges are granted to the application role; every table enforces <c>FORCE ROW LEVEL SECURITY</c>.
/// </summary>
internal static class PrivacyGovernanceVaultSql
{
    private const string CurrentTenant = "kernel.current_tenant_id()";

    /// <summary>Additional vault tables added by the privacy governance migration.</summary>
    public static readonly string[] Tables =
    [
        "personal_field_inventory",
        "privacy_dispositions",
    ];

    /// <summary>Additional vault functions with argument lists for <c>GRANT EXECUTE</c>.</summary>
    public static readonly string[] Functions =
    [
        "put_personal_field_inventory(uuid, text, text, text, text, text, text, text, text, text, text, text, timestamptz)",
        "list_personal_field_inventory(text)",
        "get_personal_field_inventory(uuid)",
        "insert_privacy_disposition(uuid, text, text, uuid, text, text, text, text, timestamptz)",
        "complete_privacy_disposition(uuid, text, text, text, timestamptz, text, text, text, text)",
        "get_privacy_disposition(uuid)",
        "list_privacy_dispositions(text)",
    ];

    public const string Create = $$"""
        CREATE TABLE identity_vault.personal_field_inventory (
            tenant_id uuid NOT NULL REFERENCES kernel.tenants (id) ON DELETE RESTRICT,
            id uuid NOT NULL,
            field_key text NOT NULL CHECK (char_length(field_key) BETWEEN 1 AND 256),
            data_domain text NOT NULL CHECK (data_domain IN ('kernel.person', 'kernel.site_local', 'kernel.patient_identifier', 'beacon.subject_demographics')),
            processing_purpose text NOT NULL CHECK (char_length(processing_purpose) BETWEEN 1 AND 1000),
            regulatory_regime text NOT NULL CHECK (regulatory_regime IN ('GDPR', 'HIPAA', 'GDPR_AND_HIPAA')),
            gdpr_lawful_basis text NULL CHECK (char_length(gdpr_lawful_basis) <= 256),
            hipaa_authorization_ref text NULL CHECK (char_length(hipaa_authorization_ref) <= 256),
            retention_period text NOT NULL CHECK (char_length(retention_period) BETWEEN 1 AND 256),
            retention_trigger text NOT NULL CHECK (char_length(retention_trigger) BETWEEN 1 AND 256),
            required_access_capability text NOT NULL CHECK (char_length(required_access_capability) BETWEEN 1 AND 128),
            disposition_method text NOT NULL CHECK (disposition_method IN ('crypto_shred', 'anonymize', 'retain_under_legal_obligation')),
            version_index integer NOT NULL DEFAULT 1 CHECK (version_index >= 1),
            recorded_by text NOT NULL CHECK (char_length(recorded_by) BETWEEN 1 AND 256),
            recorded_at timestamptz NOT NULL,
            PRIMARY KEY (tenant_id, id),
            CONSTRAINT ux_vault_personal_field_inventory_domain_key UNIQUE (tenant_id, data_domain, field_key)
        );

        CREATE INDEX ix_vault_personal_field_inventory_domain
            ON identity_vault.personal_field_inventory (tenant_id, data_domain, field_key);

        CREATE TABLE identity_vault.privacy_dispositions (
            tenant_id uuid NOT NULL REFERENCES kernel.tenants (id) ON DELETE RESTRICT,
            id uuid NOT NULL,
            request_type text NOT NULL CHECK (request_type IN ('Access', 'Rectification', 'Restriction', 'Portability', 'Erasure')),
            subject_kind text NOT NULL CHECK (subject_kind IN ('Person', 'Participant')),
            subject_id uuid NOT NULL,
            jurisdictional_framework text NOT NULL CHECK (jurisdictional_framework IN ('GDPR', 'HIPAA')),
            legal_hold_status text NOT NULL CHECK (legal_hold_status IN ('Pending', 'Clear', 'BlockedActive', 'Unconfirmed')),
            status text NOT NULL CHECK (status IN ('Requested', 'InReview', 'Completed', 'RefusedLegalHold', 'RefusedJurisdiction')),
            requested_by text NOT NULL CHECK (char_length(requested_by) BETWEEN 1 AND 256),
            requested_at timestamptz NOT NULL,
            completed_by text NULL CHECK (char_length(completed_by) <= 256),
            completed_at timestamptz NULL,
            verification_digest text NULL CHECK (char_length(verification_digest) <= 128),
            linked_audit_event_id text NULL CHECK (char_length(linked_audit_event_id) <= 128),
            outcome_notes text NULL CHECK (char_length(outcome_notes) <= 1000),
            PRIMARY KEY (tenant_id, id)
        );

        CREATE INDEX ix_vault_privacy_dispositions_subject
            ON identity_vault.privacy_dispositions (tenant_id, subject_kind, subject_id);

        CREATE INDEX ix_vault_privacy_dispositions_status
            ON identity_vault.privacy_dispositions (tenant_id, status, requested_at DESC);

        ALTER TABLE identity_vault.personal_field_inventory ENABLE ROW LEVEL SECURITY;
        ALTER TABLE identity_vault.personal_field_inventory FORCE ROW LEVEL SECURITY;
        CREATE POLICY tenant_isolation ON identity_vault.personal_field_inventory
            USING (tenant_id = {{CurrentTenant}}) WITH CHECK (tenant_id = {{CurrentTenant}});

        ALTER TABLE identity_vault.privacy_dispositions ENABLE ROW LEVEL SECURITY;
        ALTER TABLE identity_vault.privacy_dispositions FORCE ROW LEVEL SECURITY;
        CREATE POLICY tenant_isolation ON identity_vault.privacy_dispositions
            USING (tenant_id = {{CurrentTenant}}) WITH CHECK (tenant_id = {{CurrentTenant}});

        CREATE FUNCTION identity_vault.put_personal_field_inventory(
            p_id uuid, p_field_key text, p_data_domain text, p_processing_purpose text,
            p_regulatory_regime text, p_gdpr_lawful_basis text, p_hipaa_authorization_ref text,
            p_retention_period text, p_retention_trigger text, p_required_access_capability text,
            p_disposition_method text, p_recorded_by text, p_recorded_at timestamptz) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            INSERT INTO identity_vault.personal_field_inventory AS i
                (tenant_id, id, field_key, data_domain, processing_purpose, regulatory_regime,
                 gdpr_lawful_basis, hipaa_authorization_ref, retention_period, retention_trigger,
                 required_access_capability, disposition_method, version_index, recorded_by, recorded_at)
            VALUES (t, p_id, p_field_key, p_data_domain, p_processing_purpose, p_regulatory_regime,
                    p_gdpr_lawful_basis, p_hipaa_authorization_ref, p_retention_period, p_retention_trigger,
                    p_required_access_capability, p_disposition_method, 1, p_recorded_by, p_recorded_at)
            ON CONFLICT (tenant_id, data_domain, field_key) DO UPDATE
                SET processing_purpose = excluded.processing_purpose,
                    regulatory_regime = excluded.regulatory_regime,
                    gdpr_lawful_basis = excluded.gdpr_lawful_basis,
                    hipaa_authorization_ref = excluded.hipaa_authorization_ref,
                    retention_period = excluded.retention_period,
                    retention_trigger = excluded.retention_trigger,
                    required_access_capability = excluded.required_access_capability,
                    disposition_method = excluded.disposition_method,
                    version_index = i.version_index + 1,
                    recorded_by = excluded.recorded_by,
                    recorded_at = excluded.recorded_at;
        END
        $fn$;

        CREATE FUNCTION identity_vault.list_personal_field_inventory(p_data_domain text)
            RETURNS TABLE (
                id uuid, field_key text, data_domain text, processing_purpose text, regulatory_regime text,
                gdpr_lawful_basis text, hipaa_authorization_ref text, retention_period text, retention_trigger text,
                required_access_capability text, disposition_method text, version_index integer,
                recorded_by text, recorded_at timestamptz)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT i.id, i.field_key, i.data_domain, i.processing_purpose, i.regulatory_regime,
                   i.gdpr_lawful_basis, i.hipaa_authorization_ref, i.retention_period, i.retention_trigger,
                   i.required_access_capability, i.disposition_method, i.version_index,
                   i.recorded_by, i.recorded_at
            FROM identity_vault.personal_field_inventory i
            WHERE i.tenant_id = identity_vault.require_tenant()
              AND (p_data_domain IS NULL OR i.data_domain = p_data_domain)
            ORDER BY i.data_domain ASC, i.field_key ASC
        $fn$;

        CREATE FUNCTION identity_vault.get_personal_field_inventory(p_id uuid)
            RETURNS TABLE (
                id uuid, field_key text, data_domain text, processing_purpose text, regulatory_regime text,
                gdpr_lawful_basis text, hipaa_authorization_ref text, retention_period text, retention_trigger text,
                required_access_capability text, disposition_method text, version_index integer,
                recorded_by text, recorded_at timestamptz)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT i.id, i.field_key, i.data_domain, i.processing_purpose, i.regulatory_regime,
                   i.gdpr_lawful_basis, i.hipaa_authorization_ref, i.retention_period, i.retention_trigger,
                   i.required_access_capability, i.disposition_method, i.version_index,
                   i.recorded_by, i.recorded_at
            FROM identity_vault.personal_field_inventory i
            WHERE i.tenant_id = identity_vault.require_tenant() AND i.id = p_id
        $fn$;

        CREATE FUNCTION identity_vault.put_privacy_disposition(
            p_id uuid, p_request_type text, p_subject_kind text, p_subject_id uuid,
            p_jurisdictional_framework text, p_legal_hold_status text, p_status text,
            p_requested_by text, p_requested_at timestamptz,
            p_completed_by text, p_completed_at timestamptz,
            p_verification_digest text, p_linked_audit_event_id text, p_outcome_notes text) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            INSERT INTO identity_vault.privacy_dispositions AS d
                (tenant_id, id, request_type, subject_kind, subject_id, jurisdictional_framework,
                 legal_hold_status, status, requested_by, requested_at,
                 completed_by, completed_at, verification_digest, linked_audit_event_id, outcome_notes)
            VALUES (t, p_id, p_request_type, p_subject_kind, p_subject_id, p_jurisdictional_framework,
                    p_legal_hold_status, p_status, p_requested_by, p_requested_at,
                    p_completed_by, p_completed_at, p_verification_digest, p_linked_audit_event_id, p_outcome_notes)
            ON CONFLICT (tenant_id, id) DO UPDATE
                SET legal_hold_status = excluded.legal_hold_status,
                    status = excluded.status,
                    completed_by = excluded.completed_by,
                    completed_at = excluded.completed_at,
                    verification_digest = excluded.verification_digest,
                    linked_audit_event_id = excluded.linked_audit_event_id,
                    outcome_notes = excluded.outcome_notes;
        END
        $fn$;

        CREATE FUNCTION identity_vault.get_privacy_disposition(p_id uuid)
            RETURNS TABLE (
                id uuid, request_type text, subject_kind text, subject_id uuid,
                jurisdictional_framework text, legal_hold_status text, status text,
                requested_by text, requested_at timestamptz,
                completed_by text, completed_at timestamptz,
                verification_digest text, linked_audit_event_id text, outcome_notes text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT d.id, d.request_type, d.subject_kind, d.subject_id,
                   d.jurisdictional_framework, d.legal_hold_status, d.status,
                   d.requested_by, d.requested_at,
                   d.completed_by, d.completed_at,
                   d.verification_digest, d.linked_audit_event_id, d.outcome_notes
            FROM identity_vault.privacy_dispositions d
            WHERE d.tenant_id = identity_vault.require_tenant() AND d.id = p_id
        $fn$;

        CREATE FUNCTION identity_vault.list_privacy_dispositions(p_status text)
            RETURNS TABLE (
                id uuid, request_type text, subject_kind text, subject_id uuid,
                jurisdictional_framework text, legal_hold_status text, status text,
                requested_by text, requested_at timestamptz,
                completed_by text, completed_at timestamptz,
                verification_digest text, linked_audit_event_id text, outcome_notes text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT d.id, d.request_type, d.subject_kind, d.subject_id,
                   d.jurisdictional_framework, d.legal_hold_status, d.status,
                   d.requested_by, d.requested_at,
                   d.completed_by, d.completed_at,
                   d.verification_digest, d.linked_audit_event_id, d.outcome_notes
            FROM identity_vault.privacy_dispositions d
            WHERE d.tenant_id = identity_vault.require_tenant()
              AND (p_status IS NULL OR d.status = p_status)
            ORDER BY d.requested_at DESC, d.id ASC
        $fn$;

        REVOKE ALL ON FUNCTION identity_vault.put_personal_field_inventory(uuid, text, text, text, text, text, text, text, text, text, text, text, timestamptz) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.list_personal_field_inventory(text) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.get_personal_field_inventory(uuid) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.put_privacy_disposition(uuid, text, text, uuid, text, text, text, text, timestamptz, text, timestamptz, text, text, text) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.get_privacy_disposition(uuid) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.list_privacy_dispositions(text) FROM PUBLIC;
        """;

    public const string Drop = """
        DROP FUNCTION IF EXISTS identity_vault.list_privacy_dispositions(text);
        DROP FUNCTION IF EXISTS identity_vault.get_privacy_disposition(uuid);
        DROP FUNCTION IF EXISTS identity_vault.put_privacy_disposition(uuid, text, text, uuid, text, text, text, text, timestamptz, text, timestamptz, text, text, text);
        DROP FUNCTION IF EXISTS identity_vault.get_personal_field_inventory(uuid);
        DROP FUNCTION IF EXISTS identity_vault.list_personal_field_inventory(text);
        DROP FUNCTION IF EXISTS identity_vault.put_personal_field_inventory(uuid, text, text, text, text, text, text, text, text, text, text, text, timestamptz);
        DROP TABLE IF EXISTS identity_vault.privacy_dispositions;
        DROP TABLE IF EXISTS identity_vault.personal_field_inventory;
        """;

    public const string HardenLifecycleUp = $$"""
        ALTER TABLE identity_vault.privacy_dispositions
            ADD COLUMN IF NOT EXISTS fulfillment_mode text NULL
                CHECK (fulfillment_mode IN ('AutomatedVaultErasure', 'AttestedExternalFulfillment', 'Refused'));

        DROP FUNCTION IF EXISTS identity_vault.put_privacy_disposition(uuid, text, text, uuid, text, text, text, text, timestamptz, text, timestamptz, text, text, text);
        DROP FUNCTION IF EXISTS identity_vault.get_privacy_disposition(uuid);
        DROP FUNCTION IF EXISTS identity_vault.list_privacy_dispositions(text);

        CREATE FUNCTION identity_vault.insert_privacy_disposition(
            p_id uuid, p_request_type text, p_subject_kind text, p_subject_id uuid,
            p_jurisdictional_framework text, p_legal_hold_status text, p_status text,
            p_requested_by text, p_requested_at timestamptz) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            INSERT INTO identity_vault.privacy_dispositions
                (tenant_id, id, request_type, subject_kind, subject_id, jurisdictional_framework,
                 legal_hold_status, status, requested_by, requested_at)
            VALUES (t, p_id, p_request_type, p_subject_kind, p_subject_id, p_jurisdictional_framework,
                    p_legal_hold_status, p_status, p_requested_by, p_requested_at);
        END
        $fn$;

        CREATE FUNCTION identity_vault.complete_privacy_disposition(
            p_id uuid, p_legal_hold_status text, p_status text,
            p_completed_by text, p_completed_at timestamptz,
            p_verification_digest text, p_linked_audit_event_id text,
            p_outcome_notes text, p_fulfillment_mode text) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
        DECLARE t uuid := identity_vault.require_tenant();
        BEGIN
            UPDATE identity_vault.privacy_dispositions
                SET legal_hold_status = p_legal_hold_status,
                    status = p_status,
                    completed_by = p_completed_by,
                    completed_at = p_completed_at,
                    verification_digest = p_verification_digest,
                    linked_audit_event_id = p_linked_audit_event_id,
                    outcome_notes = p_outcome_notes,
                    fulfillment_mode = p_fulfillment_mode
                WHERE tenant_id = t
                  AND id = p_id
                  AND status NOT IN ('Completed', 'RefusedLegalHold', 'RefusedJurisdiction');
            IF NOT FOUND THEN
                RAISE EXCEPTION 'identity_vault: privacy disposition is missing or already terminal'
                    USING ERRCODE = '{{IdentityVaultSql.DispositionTerminalSqlState}}';
            END IF;
        END
        $fn$;

        CREATE FUNCTION identity_vault.get_privacy_disposition(p_id uuid)
            RETURNS TABLE (
                id uuid, request_type text, subject_kind text, subject_id uuid,
                jurisdictional_framework text, legal_hold_status text, status text,
                requested_by text, requested_at timestamptz,
                completed_by text, completed_at timestamptz,
                verification_digest text, linked_audit_event_id text, outcome_notes text,
                fulfillment_mode text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT d.id, d.request_type, d.subject_kind, d.subject_id,
                   d.jurisdictional_framework, d.legal_hold_status, d.status,
                   d.requested_by, d.requested_at,
                   d.completed_by, d.completed_at,
                   d.verification_digest, d.linked_audit_event_id, d.outcome_notes,
                   d.fulfillment_mode
            FROM identity_vault.privacy_dispositions d
            WHERE d.tenant_id = identity_vault.require_tenant() AND d.id = p_id
        $fn$;

        CREATE FUNCTION identity_vault.list_privacy_dispositions(p_status text)
            RETURNS TABLE (
                id uuid, request_type text, subject_kind text, subject_id uuid,
                jurisdictional_framework text, legal_hold_status text, status text,
                requested_by text, requested_at timestamptz,
                completed_by text, completed_at timestamptz,
                verification_digest text, linked_audit_event_id text, outcome_notes text,
                fulfillment_mode text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
            SELECT d.id, d.request_type, d.subject_kind, d.subject_id,
                   d.jurisdictional_framework, d.legal_hold_status, d.status,
                   d.requested_by, d.requested_at,
                   d.completed_by, d.completed_at,
                   d.verification_digest, d.linked_audit_event_id, d.outcome_notes,
                   d.fulfillment_mode
            FROM identity_vault.privacy_dispositions d
            WHERE d.tenant_id = identity_vault.require_tenant()
              AND (p_status IS NULL OR d.status = p_status)
            ORDER BY d.requested_at DESC, d.id ASC
        $fn$;

        REVOKE ALL ON FUNCTION identity_vault.insert_privacy_disposition(uuid, text, text, uuid, text, text, text, text, timestamptz) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.complete_privacy_disposition(uuid, text, text, text, timestamptz, text, text, text, text) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.get_privacy_disposition(uuid) FROM PUBLIC;
        REVOKE ALL ON FUNCTION identity_vault.list_privacy_dispositions(text) FROM PUBLIC;
        """;

    public const string HardenLifecycleDown = """
        DROP FUNCTION IF EXISTS identity_vault.list_privacy_dispositions(text);
        DROP FUNCTION IF EXISTS identity_vault.get_privacy_disposition(uuid);
        DROP FUNCTION IF EXISTS identity_vault.complete_privacy_disposition(uuid, text, text, text, timestamptz, text, text, text, text);
        DROP FUNCTION IF EXISTS identity_vault.insert_privacy_disposition(uuid, text, text, uuid, text, text, text, text, timestamptz);
        ALTER TABLE identity_vault.privacy_dispositions DROP COLUMN IF EXISTS fulfillment_mode;
        """;

    public static void CreatePrivacyGovernanceVault(this MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(Create);

    public static void DropPrivacyGovernanceVault(this MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(Drop);

    public static void HardenPrivacyDispositionLifecycle(this MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(HardenLifecycleUp);

    public static void RevertPrivacyDispositionLifecycle(this MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(HardenLifecycleDown);
}
