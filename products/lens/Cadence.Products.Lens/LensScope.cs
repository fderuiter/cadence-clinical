using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Lens;

internal static class LensScope
{
    public static bool CanAccess(IGxPScopeGuard scope, GxPCallerContext caller, ClinicalStudyId study, ClinicalSiteId? site) =>
        !caller.IsParticipant && !study.IsEmpty && scope.CanAccessStudy(caller, study.ToString())
        && (site is { IsEmpty: false }
            ? scope.CanAccessSite(caller, site.Value.ToString())
            : site is null && scope.CanAccessSite(caller, "*"));
}
