using System;
using System.Collections.Generic;

using Cadence.Apps.Execution.Domain.Subjects;

namespace Cadence.Apps.Execution.Application.Compliance;

/// <summary>
/// <c>POST /api/v1/execution/sites/{siteId}/attest-readiness</c> request body for standalone non-<c>Orbit</c>
/// workspaces (<c>Blueprint</c> + <c>Capture</c>) where a sponsor data manager or administrator self-attests
/// external regulatory site readiness in place of automated eTMF completeness.
/// @req:PRD-SUB-001
/// </summary>
public sealed record SiteReadinessAttestationRequest(
    StudyCode StudyId,
    IReadOnlyList<string>? VerifiedArtifacts)
{
    public const string IrbIecApproval = "IRB_IEC_APPROVAL";
    public const string InvestigatorProtocolSignature = "INVESTIGATOR_PROTOCOL_SIGNATURE";
    public const string DelegationQualificationLog = "DELEGATION_QUALIFICATION_LOG";
    public const string SiteInitiationReadiness = "SITE_INITIATION_READINESS";

    public static readonly IReadOnlyList<string> RequiredArtifacts =
    [
        IrbIecApproval,
        InvestigatorProtocolSignature,
        DelegationQualificationLog,
        SiteInitiationReadiness,
    ];

    public static bool TryNormalizeVerifiedArtifacts(
        IReadOnlyList<string>? supplied,
        out IReadOnlyList<string> normalized)
    {
        if (supplied is null || supplied.Count == 0)
        {
            normalized = Array.Empty<string>();
            return false;
        }

        var provided = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in supplied)
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                provided.Add(raw.Trim());
            }
        }

        foreach (string required in RequiredArtifacts)
        {
            if (!provided.Contains(required))
            {
                normalized = Array.Empty<string>();
                return false;
            }
        }

        normalized = RequiredArtifacts;
        return true;
    }
}
