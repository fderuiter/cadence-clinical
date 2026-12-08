using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Kernel.References;
using Cadence.Products.Beacon.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// Resolves a tenant-scoped <see cref="ClinicalSubject"/> by <c>enrollment:&lt;uuid&gt;</c> /
/// <c>participant:&lt;uuid&gt;</c> <see cref="NodeRef"/>, surrogate UUID, linked kernel enrollment UUID,
/// or study-local subject code.
/// </summary>
internal static class SubjectLookup
{
    public static async Task<ClinicalSubject?> ResolveAsync(
        BeaconDbContext db,
        ClinicalTenantId tenantId,
        string subjectIdOrCode,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(subjectIdOrCode))
        {
            return null;
        }

        string trimmed = subjectIdOrCode.Trim();
        if (NodeRef.TryParse(trimmed, out NodeRef? nodeRef) && nodeRef is not null)
        {
            return nodeRef.Kind switch
            {
                NodeKinds.Enrollment => await db.ClinicalSubjects
                    .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.KernelEnrollmentId == nodeRef.Id, ct)
                    .ConfigureAwait(false),
                NodeKinds.Participant => await db.ClinicalSubjects
                    .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == new BeaconSubjectId(nodeRef.Id), ct)
                    .ConfigureAwait(false),
                _ => null,
            };
        }

        if (Guid.TryParse(trimmed, out Guid rawGuid))
        {
            var id = new BeaconSubjectId(rawGuid);
            ClinicalSubject? byId = await db.ClinicalSubjects
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == id, ct)
                .ConfigureAwait(false);
            if (byId is not null)
            {
                return byId;
            }

            ClinicalSubject? byEnrollment = await db.ClinicalSubjects
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.KernelEnrollmentId == rawGuid, ct)
                .ConfigureAwait(false);
            if (byEnrollment is not null)
            {
                return byEnrollment;
            }
        }

        var code = new BeaconSubjectCode(trimmed);
        return await db.ClinicalSubjects
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.SubjectCode == code, ct)
            .ConfigureAwait(false);
    }
}
