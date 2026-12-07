using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// Clinical authority rules for participant lifecycle operations and emergency unblinding.
/// Preserves separation of duties between Sponsor roles and site/trial coordinators.
/// @req:PRD-SUB-001
/// </summary>
public static partial class SubjectAuthority
{
    private const string TrialCoordinatorRole = "trial_coordinator";

    [GeneratedRegex(@"^trial-[0-9a-f]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex TrialTenantPattern();

    public static bool CanManageParticipants(string role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return false;
        }

        string normalized = role.Trim().ToLowerInvariant();
        return normalized is "investigator" or "site_investigator" or "site investigator" or "site-investigator"
            or "principal_investigator" or "principal investigator" or "pi"
            or "sub_investigator" or "sub investigator" or "sub-investigator"
            or "lead_investigator" or "lead investigator"
            or "crc" or "site coordinator" or "site_coordinator" or "clinical research coordinator"
            or "trial_coordinator" or "trial coordinator" or "trial-coordinator" or "trialcoordinator";
    }

    public static bool CanManageParticipants(IReadOnlyCollection<string> roles) =>
        roles.Any(CanManageParticipants);

    public static bool CanManageParticipants(GxPCallerContext caller) =>
        caller.Roles.Any(CanManageParticipants);

    public static bool CanUnblind(string role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return false;
        }

        string normalized = role.Trim().ToLowerInvariant();
        return normalized is "principal_investigator" or "principal investigator" or "pi"
            or "authorized_er_physician" or "authorized er physician";
    }

    public static bool CanUnblind(IReadOnlyCollection<string> roles) =>
        roles.Any(CanUnblind);

    public static bool CanUnblind(GxPCallerContext caller) =>
        caller.Roles.Any(CanUnblind);

    public static DomainError? AuthorizeParticipantChange(GxPCallerContext caller, string? rawTenantCode = null) =>
        AuthorizeParticipantChange(caller.Roles, rawTenantCode);

    public static DomainError? AuthorizeParticipantChange(IReadOnlyCollection<string> roles, string? rawTenantCode = null)
    {
        List<string> normalizedRoles = roles
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(NormalizeRole)
            .ToList();

        bool hasNonTrialSiteRole = normalizedRoles.Any(r =>
            r is not TrialCoordinatorRole && CanManageParticipants(r));

        if (hasNonTrialSiteRole)
        {
            return null;
        }

        if (normalizedRoles.Contains(TrialCoordinatorRole, StringComparer.Ordinal)
            && IsVerifiedTrialTenant(rawTenantCode))
        {
            return null;
        }

        return SubjectErrors.UnauthorizedParticipantRole(string.Join(", ", roles));
    }

    public static DomainError? AuthorizeStateChange(
        GxPCallerContext caller,
        string targetState,
        string? rawTenantCode = null) =>
        AuthorizeStateChange(caller.Roles, targetState, rawTenantCode);

    public static DomainError? AuthorizeStateChange(
        IReadOnlyCollection<string> roles,
        string targetState,
        string? rawTenantCode = null)
    {
        if (string.Equals(targetState?.Trim(), "UNBLINDED", StringComparison.OrdinalIgnoreCase))
        {
            return CanUnblind(roles)
                ? null
                : SubjectErrors.UnauthorizedUnblindRole(string.Join(", ", roles));
        }

        return AuthorizeParticipantChange(roles, rawTenantCode);
    }

    public static bool IsVerifiedTrialTenant(string? rawTenantCode) =>
        !string.IsNullOrWhiteSpace(rawTenantCode) && TrialTenantPattern().IsMatch(rawTenantCode.Trim());

    private static string NormalizeRole(string role)
    {
        string normalized = role.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
        return normalized == "trialcoordinator" ? TrialCoordinatorRole : normalized;
    }
}
