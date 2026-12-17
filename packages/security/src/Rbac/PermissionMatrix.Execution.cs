namespace Cadence.Security.Rbac;

public static partial class PermissionMatrix
{
    /// <summary>The role the eTMF service's signed caller carries when it posts completeness updates to Execution.</summary>
    public const string EtmfServiceRole = "etmf_service";

    /// <summary>The role of the clinical endpoint committee chair, who signs final adjudications.</summary>
    public const string CecChairRole = "cec_chair";

    /// <summary>
    /// The Execution module's route permissions (ADR-2510, ADR-2516). Route permissions are a coarse gate: the
    /// application services keep their own role checks (<c>SubjectAuthority</c>, SDV, e-signature signer
    /// roles), and no permission here admits a role those checks refuse for every request. Separation of duties
    /// (21 CFR 11.10(g), ICH E6(R3)): site staff enter and sign data, monitors verify it, data managers manage coding and
    /// imports, auditors only read, and only the pharmacist touches blinded supply.
    /// </summary>
    private static partial void AddExecutionGrants()
    {
        AddEdcGrants();
        AddRandomizationGrants();
        AddSupplyGrants();
        AddSiteComplianceGrants();
    }

    /// <summary>Subjects, eCRF forms and SDV.</summary>
    private static void AddEdcGrants()
    {
        // Subject reads beyond the sponsor, site and CRA roles that already hold them: monitors need them for
        // SDV, auditors and inspectors read everything, the unblinded pharmacist dispenses against a subject, and the
        // unblinded statistician inspects study participant enrollment and unblinded allocation details (ADR-2640).
        Grant("monitor", "subject_enrollment", "read");
        Grant(RoleNormalization.ROLE_AUDITOR_CANONICAL, "subject_enrollment", "read");
        Grant(RoleNormalization.ROLE_PHARMACIST, "subject_enrollment", "read");
        Grant(RoleNormalization.ROLE_UNBLINDED_STATISTICIAN, "subject_enrollment", "read");

        // Signing a form (PI approval, batch sign-off) is the investigator's act; the PI roles inherit it. Unlocking a
        // signed form for correction is a data-management action.
        Grant(RoleNormalization.ROLE_INVESTIGATOR, "ecrf_form", "sign");
        Grant(RoleNormalization.ROLE_SPONSOR_DM, "ecrf_form", "unlock");

        // Source data verification: the service admits CRAs, monitors, external monitors and data managers.
        foreach (string role in new[] { RoleNormalization.ROLE_SPONSOR_DM, RoleNormalization.ROLE_EXTERNAL_MONITOR })
        {
            Grant(role, "sdv", "read", "update", "flag");
        }
    }

    /// <summary>
    /// Randomisation (#5607, ADR-2640, PLAT-FEAT-704). Only the unblinded statistician reads, drafts, and approves
    /// scheme versions (the service also requires the approver to be someone other than the author). Site staff
    /// randomise a participant; the response names the allocation and kit, never the arm.
    /// </summary>
    private static void AddRandomizationGrants()
    {
        Grant(RoleNormalization.ROLE_UNBLINDED_STATISTICIAN, "randomization_scheme", "read", "draft", "approve");
        Grant(RoleNormalization.ROLE_INVESTIGATOR, "subject_enrollment", "randomize");
        Grant(RoleNormalization.ROLE_CRC, "subject_enrollment", "randomize");
        Grant(RoleNormalization.ROLE_TRIAL_COORDINATOR, "subject_enrollment", "randomize");
    }

    /// <summary>IP kits and cell and gene therapy chain of custody.</summary>
    private static void AddSupplyGrants()
    {
        // IP kit reconciliation and blinded inventory seeding are restricted to the unblinded pharmacist role (PLAT-FEAT-704).
        Grant(RoleNormalization.ROLE_PHARMACIST, "ip_kit_inventory", "seed");

        // Cell and gene therapy chain of custody: collection, bedside verification, infusion, returns and destruction
        // are recorded by the site and the pharmacy; sponsor, monitoring and audit roles read the trace.
        foreach (string role in new[] { RoleNormalization.ROLE_INVESTIGATOR, RoleNormalization.ROLE_CRC, RoleNormalization.ROLE_PHARMACIST })
        {
            Grant(role, "cgt_chain_of_custody", "read", "write");
        }

        foreach (string role in new[]
        {
            RoleNormalization.ROLE_SYSADMIN, RoleNormalization.ROLE_SPONSOR_DM, RoleNormalization.ROLE_SPONSOR_MM,
            RoleNormalization.ROLE_TRIAL_COORDINATOR, RoleNormalization.ROLE_CRA_CANONICAL, "monitor", RoleNormalization.ROLE_AUDITOR_CANONICAL,
        })
        {
            Grant(role, "cgt_chain_of_custody", "read");
        }
    }

    /// <summary>Site activation and the eTMF completeness feed that gates it.</summary>
    private static void AddSiteComplianceGrants()
    {
        // Activating a site is the sponsor's certification, as the CTMS greenlight is.
        foreach (string role in new[] { RoleNormalization.ROLE_SYSADMIN, RoleNormalization.ROLE_SPONSOR_DM })
        {
            Grant(role, "site_compliance", "read", "activate");
        }

        foreach (string role in new[]
        {
            RoleNormalization.ROLE_SPONSOR_MM, RoleNormalization.ROLE_INVESTIGATOR, RoleNormalization.ROLE_CRC,
            RoleNormalization.ROLE_TRIAL_COORDINATOR, RoleNormalization.ROLE_CRA_CANONICAL, "monitor", RoleNormalization.ROLE_AUDITOR_CANONICAL,
        })
        {
            Grant(role, "site_compliance", "read");
        }

        // The eTMF completeness webhook is called service to service. Only the eTMF service's signed identity holds
        // the role, so no person can mark a site's TMF complete and unblock its activation.
        Grant(EtmfServiceRole, "site_compliance", "etmf_sync");
    }
}
