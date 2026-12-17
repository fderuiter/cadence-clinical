using System;
using System.Collections.Generic;
using System.Linq;

namespace Cadence.Security.Rbac;

/// <summary>
/// Platform RBAC permission matrix mapping canonical roles to allowed resource-action sets.
/// @req:PRD-SYS-053
/// </summary>
public static partial class PermissionMatrix
{
    private static readonly Dictionary<string, Dictionary<string, HashSet<string>>> _rolePermissions =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Canonical operational and clinical staff roles permitted to read SOP guidance and log/view support tickets
    /// (excludes read-only auditors and study participants).
    /// </summary>
    private static readonly string[] OperationalStaffRoles =
    [
        RoleNormalization.ROLE_SYSADMIN,
        RoleNormalization.ROLE_SPONSOR_DESIGNER,
        RoleNormalization.ROLE_REVIEWER,
        RoleNormalization.ROLE_SPONSOR_DM,
        RoleNormalization.ROLE_SPONSOR_MM,
        RoleNormalization.ROLE_SPONSOR_STATISTICIAN,
        RoleNormalization.ROLE_UNBLINDED_STATISTICIAN,
        RoleNormalization.ROLE_IDMC,
        RoleNormalization.ROLE_INVESTIGATOR,
        RoleNormalization.ROLE_CRC,
        RoleNormalization.ROLE_TRIAL_COORDINATOR,
        RoleNormalization.ROLE_CRA_CANONICAL,
        "monitor",
        RoleNormalization.ROLE_EXTERNAL_MONITOR,
        RoleNormalization.ROLE_PHARMACIST,
        RoleNormalization.ROLE_FINANCE_OFFICER,
        "terminology_manager",
    ];

    public static IReadOnlyDictionary<string, Dictionary<string, HashSet<string>>> ROLE_PERMISSIONS => _rolePermissions;

    static PermissionMatrix()
    {
        // sysadmin
        _rolePermissions[RoleNormalization.ROLE_SYSADMIN] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["safety_report"] = ["create", "read"],
            ["notification"] = ["send"],
            ["soa"] = ["create", "read", "update", "delete"],
            ["study_design"] = ["create", "read", "update", "delete", "approve", "reorder"],
            ["library_object"] = ["create", "read", "update", "delete", "approve", "publish", "release"],
            ["protocol_version"] = ["sign", "transition_approved"],
            ["training_log"] = ["create", "read", "sign"],
            ["ctms_audit_logs"] = ["read"],
            ["ctms_monitoring_visit"] = ["create", "update", "read", "sign_off", "sync"],
            ["ctms_monitoring_letter"] = ["read", "read_type"],
            ["ctms_site_milestone"] = ["create", "update", "read"],
            ["etmf_document"] = ["tag", "create", "read", "read_raw", "redact", "sign", "transition_technical_qc", "transition_clinical_qc", "transition_approved", "transition_archived", "transition_rejected", "transition_draft", "transition_signed", "manage_expiration"],
            ["etmf_taxonomy"] = ["read"],
            ["quality_audit_logs"] = ["read"],
        };

        // sponsor_designer
        _rolePermissions[RoleNormalization.ROLE_SPONSOR_DESIGNER] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["soa"] = ["create", "read", "update", "delete"],
            ["study_design"] = ["create", "read", "update", "delete", "approve", "reorder"],
            ["library_object"] = ["create", "read", "update", "delete"],
            ["protocol_version"] = ["sign", "transition_approved"],
            ["training_log"] = ["read"],
        };

        // protocol_reviewer
        _rolePermissions[RoleNormalization.ROLE_REVIEWER] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["soa"] = ["read"],
            ["study_design"] = ["read"],
        };

        // sponsor_dm
        _rolePermissions[RoleNormalization.ROLE_SPONSOR_DM] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["notification"] = ["send"],
            ["soa"] = ["read"],
            ["study_design"] = ["read", "approve"],
            ["library_object"] = ["read", "approve", "publish"],
            ["subject_enrollment"] = ["read"],
            ["protocol_version"] = ["transition_approved"],
            ["training_log"] = ["create", "read", "sign"],
            ["ctms_audit_logs"] = ["read"],
            ["ctms_monitoring_visit"] = ["create", "update", "read", "sign_off", "sync"],
            ["ctms_monitoring_letter"] = ["read", "read_type"],
            ["ctms_site_milestone"] = ["create", "update", "read"],
            ["etmf_document"] = ["tag", "create", "read", "read_raw", "redact", "sign", "transition_technical_qc", "transition_clinical_qc", "transition_approved", "transition_archived", "transition_rejected", "transition_draft", "transition_signed", "manage_expiration"],
            ["etmf_taxonomy"] = ["read"],
            ["quality_audit_logs"] = ["read"],
            // SCE: issues and revokes database-lock tokens; cannot run or read unblinded analyses (#5382)
            ["sce_lock_token"] = ["read", "issue", "revoke"]
        };

        // sponsor_mm
        _rolePermissions[RoleNormalization.ROLE_SPONSOR_MM] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["safety_report"] = ["create", "read"],
            ["notification"] = ["send"],
            ["soa"] = ["read"],
            ["study_design"] = ["read"],
            ["subject_enrollment"] = ["read"],
            ["observation"] = ["review"],
            ["training_log"] = ["read"]
        };

        // sponsor_statistician
        _rolePermissions[RoleNormalization.ROLE_SPONSOR_STATISTICIAN] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["soa"] = ["read"],
            ["study_design"] = ["read"],
            ["training_log"] = ["read"],
            // SCE: blinded programs and runs only (#5382)
            ["sce_program"] = ["create", "read"],
            ["sce_run"] = ["execute", "read"]
        };

        // investigator
        _rolePermissions[RoleNormalization.ROLE_INVESTIGATOR] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["soa"] = ["read"],
            ["study_design"] = ["read"],
            ["subject_enrollment"] = ["create", "read", "update"],
            ["sdv"] = ["read"],
            ["training_log"] = ["create", "read", "sign"],
            ["ctms_site_milestone"] = ["read"],
            ["etmf_document"] = ["read"],
            ["etmf_taxonomy"] = ["read"],
        };

        // crc
        _rolePermissions[RoleNormalization.ROLE_CRC] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["soa"] = ["read"],
            ["study_design"] = ["read"],
            ["subject_enrollment"] = ["create", "read", "update"],
            ["training_log"] = ["create", "read", "sign"],
            ["ctms_site_milestone"] = ["read"],
            ["etmf_document"] = ["read"],
            ["etmf_taxonomy"] = ["read"],
        };

        // trial_coordinator (self-service trial workspace coordinator; write authority restricted to trial-* tenants)
        _rolePermissions[RoleNormalization.ROLE_TRIAL_COORDINATOR] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["soa"] = ["read"],
            ["study_design"] = ["read"],
            ["subject_enrollment"] = ["create", "read", "update"],
            ["training_log"] = ["create", "read", "sign"],
            ["ctms_site_milestone"] = ["read"],
            ["etmf_document"] = ["read"],
            ["etmf_taxonomy"] = ["read"],
        };

        // cra
        _rolePermissions[RoleNormalization.ROLE_CRA_CANONICAL] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["notification"] = ["send"],
            ["soa"] = ["read"],
            ["study_design"] = ["read"],
            ["subject_enrollment"] = ["read"],
            ["sdv"] = ["create", "read", "update", "delete", "flag"],
            ["training_log"] = ["create", "read", "sign"],
            ["ctms_monitoring_visit"] = ["create", "update", "read", "sync"],
            ["ctms_monitoring_letter"] = ["read", "read_type"],
            ["ctms_site_milestone"] = ["create", "update", "read"],
            ["etmf_document"] = ["tag", "create", "read", "redact", "sign", "transition_clinical_qc"],
            ["etmf_taxonomy"] = ["read"],
        };

        // monitor
        _rolePermissions["monitor"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["notification"] = ["send"],
            ["soa"] = ["read"],
            ["study_design"] = ["read"],
            ["sdv"] = ["create", "read", "update", "delete", "flag"],
            ["training_log"] = ["create", "read", "sign"],
            ["ctms_monitoring_visit"] = ["read", "sign_off", "sync"],
            ["ctms_monitoring_letter"] = ["read", "read_type"],
            ["ctms_site_milestone"] = ["create", "update", "read"],
            ["etmf_document"] = ["tag", "create", "read", "redact", "sign", "transition_clinical_qc"],
            ["etmf_taxonomy"] = ["read"],
        };

        // subject
        // A participant reaches only their own ePRO/eCOA; site eCRF data entry is site work (ADR-2516).
        _rolePermissions[RoleNormalization.ROLE_SUBJECT] = new(StringComparer.OrdinalIgnoreCase)
        {
        };

        // auditor
        _rolePermissions[RoleNormalization.ROLE_AUDITOR_CANONICAL] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["soa"] = ["read"],
            ["training_log"] = ["read"],
            ["ctms_audit_logs"] = ["read"],
            ["ctms_monitoring_visit"] = ["read"],
            ["ctms_monitoring_letter"] = ["read", "read_type"],
            ["ctms_site_milestone"] = ["read"],
            ["etmf_document"] = ["read"],
            ["etmf_taxonomy"] = ["read"],
            ["quality_audit_logs"] = ["read"],
        };

        // external_monitor
        _rolePermissions[RoleNormalization.ROLE_EXTERNAL_MONITOR] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["etmf_document"] = ["read"],
            ["etmf_taxonomy"] = ["read"],
            ["training_log"] = ["read"]
        };

        // admin
        _rolePermissions["admin"] = _rolePermissions[RoleNormalization.ROLE_SPONSOR_DM];

        // RTSM specific roles
        _rolePermissions[RoleNormalization.ROLE_UNBLINDED_STATISTICIAN] = new(StringComparer.OrdinalIgnoreCase)
        {
            // SCE: runs unblinded analyses with a lock token issued to them, and reads unblinded runs (#5382)
            ["sce_program"] = ["create", "read"],
            ["sce_lock_token"] = ["read"],
            ["sce_run"] = ["execute", "read", "execute_unblinded", "read_unblinded"]
        };

        _rolePermissions[RoleNormalization.ROLE_IDMC] = new(StringComparer.OrdinalIgnoreCase)
        {
            // SCE: reviews unblinded runs; does not run them (#5382)
            ["sce_program"] = ["read"],
            ["sce_run"] = ["read", "read_unblinded"]
        };

        _rolePermissions[RoleNormalization.ROLE_PHARMACIST] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["rtsm_supply"] = ["read", "write"]
        };

        _rolePermissions[RoleNormalization.ROLE_EMERGENCY_UNBLINDER] = new(StringComparer.OrdinalIgnoreCase)
        {
        };

        _rolePermissions["terminology_manager"] = new(StringComparer.OrdinalIgnoreCase)
        {
        };

        // Module permission catalogs (PermissionMatrix.<Module>.cs), before the investigator is cloned into the PI roles.
        AddModuleGrants();

        // Derived PI / ER Physician / Lead Investigator
        var piBase = ClonePermissions(_rolePermissions[RoleNormalization.ROLE_INVESTIGATOR]);
        piBase["rtsm_unblind"] = ["write"];
        piBase["eisf_document"] = ["create", "read", "update", "delete", "sync"];
        // Only the PI (and those acting as PI) signs the site delegation log; a sub-investigator does not (#5311, ADR-2648).
        piBase["delegation_log"] = ["read", "sign"];
        piBase["ctms_doa"].UnionWith(["sign_off", "sign"]);

        _rolePermissions[RoleNormalization.ROLE_PRINCIPAL_INVESTIGATOR] = ClonePermissions(piBase);
        _rolePermissions[RoleNormalization.ROLE_AUTHORIZED_ER_PHYSICIAN] = ClonePermissions(piBase);
        _rolePermissions[RoleNormalization.ROLE_LEAD_INVESTIGATOR] = ClonePermissions(piBase);
    }

    /// <summary>
    /// Grants <paramref name="role"/> the <paramref name="actions"/> on <paramref name="resource"/>, adding to what it
    /// already holds. Module catalogs call this from their part of <see cref="AddModuleGrants"/>.
    /// </summary>
    private static void Grant(string role, string resource, params string[] actions)
    {
        if (!_rolePermissions.TryGetValue(role, out var permissions))
        {
            permissions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            _rolePermissions[role] = permissions;
        }

        if (!permissions.TryGetValue(resource, out var granted))
        {
            granted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            permissions[resource] = granted;
        }

        granted.UnionWith(actions);
    }

    private static void AddModuleGrants()
    {
        AddExecutionGrants();
        AddPaymentsGrants();
        AddInteropGrants();
        AddEtmfGrants();
        AddImagingGrants();
        AddEconsentGrants();
        AddKnowledgeGrants();
        AddTicketsGrants();
        AddCtmsGrants();
        AddSafetyGrants();
    }

    private static partial void AddExecutionGrants();

    private static partial void AddPaymentsGrants();

    private static partial void AddInteropGrants();

    private static partial void AddEtmfGrants();

    private static partial void AddImagingGrants();

    private static partial void AddEconsentGrants();

    private static partial void AddKnowledgeGrants();

    private static partial void AddTicketsGrants();

    private static partial void AddCtmsGrants();

    private static partial void AddSafetyGrants();
}
