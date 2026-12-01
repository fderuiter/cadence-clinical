namespace Cadence.Security.Rbac;

public static partial class PermissionMatrix
{
    /// <summary>The Knowledge module's route permissions (ADR-2510, ADR-2516).</summary>
    private static partial void AddKnowledgeGrants()
    {
        // Rolling a training curriculum out to every site of a study is a sponsor action; site staff record their own
        // training through training_log.
        foreach (string role in new[] { RoleNormalization.ROLE_SYSADMIN, RoleNormalization.ROLE_SPONSOR_DM })
        {
            Grant(role, "training_curriculum", "assign");
        }

        // The delegation-of-authority log is read by the site team and by the people who monitor or inspect it; only
        // principal investigators sign it (PermissionMatrix.cs).
        foreach (string role in new[]
        {
            RoleNormalization.ROLE_INVESTIGATOR, RoleNormalization.ROLE_CRC, RoleNormalization.ROLE_CRA_CANONICAL, "monitor",
            RoleNormalization.ROLE_SPONSOR_DM, RoleNormalization.ROLE_AUDITOR_CANONICAL,
        })
        {
            Grant(role, "delegation_log", "read");
        }

        // Published SOPs, categories, and contextual help are readable by every clinical, operational, and audit staff
        // role across /studies, /ecrf, /ctms, and /ssu; study participants (subject) do not access staff SOPs.
        foreach (string role in OperationalStaffRoles)
        {
            Grant(role, "knowledge", "read");
        }

        // Sponsor governance and platform administration roles author, review, approve, and publish controlled SOPs;
        // four-eyes separation is enforced at approval and publication time so an author or last editor cannot self-sign.
        foreach (string role in new[]
        {
            RoleNormalization.ROLE_SYSADMIN,
            RoleNormalization.ROLE_SPONSOR_DESIGNER,
            RoleNormalization.ROLE_SPONSOR_DM,
            RoleNormalization.ROLE_SPONSOR_MM,
            RoleNormalization.ROLE_REVIEWER,
        })
        {
            Grant(role, "knowledge", "write", "approve", "publish");
        }

        Grant(RoleNormalization.ROLE_AUDITOR_CANONICAL, "knowledge", "read");
    }
}
