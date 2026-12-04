using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Vigil.Contracts;
using Cadence.Products.Vigil.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Vigil.SafetyCases;

internal sealed class VigilSafetyCaseService(
    VigilDbContext database,
    IGxPScopeGuard scopeGuard,
    IGxPAuthorityEvaluator authority) : IVigilSafetyCases
{
    public async Task<SafetyCaseSummary?> FindAsync(
        GxPCallerContext caller,
        ClinicalStudyId study,
        ClinicalSiteId site,
        Guid caseId,
        CancellationToken cancellationToken)
    {
        if (caller.IsParticipant || !scopeGuard.CanAccessStudy(caller, study.ToString())
            || !scopeGuard.CanAccessSite(caller, site.ToString())
            || !await authority.IsAuthorizedAsync(caller, "vigil.safety.read", study.ToString(), cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        SafetyCase? record = await database.SafetyCases.AsNoTracking().SingleOrDefaultAsync(
            row => row.Id == caseId && row.TenantId == caller.TenantId && row.StudyKey == study && row.SiteKey == site,
            cancellationToken).ConfigureAwait(false);

        return record is null ? null : new SafetyCaseSummary(record.Id, record.EventCode, record.ReportedTerm, record.OnsetDate, record.IsSerious);
    }
}
