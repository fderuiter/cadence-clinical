using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Ecrf.Infrastructure;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Platform.Host;

/// <summary>
/// Composition-root implementation of <see cref="IClinicalFormScopeResolver"/> reading canonical
/// <c>Cadence.Products.Folio.Ecrf</c> <c>FormInstance</c> metadata from <see cref="ExecutionModuleDbContext"/>
/// and resolving canonical <c>SiteCode</c>, <c>StudySiteId</c>, <c>SiteId</c>, and <c>SubjectCode</c> from
/// the Clinical Kernel scope graph without any cross-schema SQL joins (<c>K-XS-2</c>).
/// </summary>
internal sealed class PlatformClinicalFormScopeResolver(
    IModuleTenantContextFactory<ExecutionModuleDbContext> executionContexts,
    IKernelScopeGraph scopeGraph) : IClinicalFormScopeResolver
{
    public async Task<ClinicalFormScope?> ResolveAsync(
        TenantId tenantId,
        Guid formId,
        CancellationToken cancellationToken = default)
    {
        if (formId == Guid.Empty)
        {
            return null;
        }

        await using ExecutionModuleDbContext db = executionContexts.Create(tenantId);
        var form = await db.FormInstances
            .AsNoTracking()
            .Where(f => f.TenantId == tenantId && f.Id == formId)
            .Select(f => new
            {
                f.Id,
                f.TenantId,
                f.StudyId,
                f.EnrollmentId,
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (form is null)
        {
            return null;
        }

        string? subjectCode = null;
        string? siteCode = null;
        Guid? studySiteId = null;
        Guid? siteId = null;

        ScopeNode? enrollmentNode = await scopeGraph
            .FindAsync(tenantId, NodeRef.For(form.EnrollmentId), cancellationToken)
            .ConfigureAwait(false);
        if (enrollmentNode is not null)
        {
            subjectCode = string.IsNullOrWhiteSpace(enrollmentNode.Summary.Code)
                ? null
                : enrollmentNode.Summary.Code.Trim();

            if (enrollmentNode.ZoomParent is { Kind: NodeKinds.StudySite } studySiteRef)
            {
                studySiteId = studySiteRef.Id;
                ScopeNode? siteNode = await scopeGraph
                    .FindAsync(tenantId, studySiteRef, cancellationToken)
                    .ConfigureAwait(false);
                if (siteNode is not null && !string.IsNullOrWhiteSpace(siteNode.Summary.Code))
                {
                    siteCode = siteNode.Summary.Code.Trim();
                }

                SiteId? resolvedSiteId = await scopeGraph
                    .FindSiteIdForStudySiteAsync(tenantId, StudySiteId.FromGuid(studySiteRef.Id), cancellationToken)
                    .ConfigureAwait(false);
                siteId = resolvedSiteId?.Value;
            }
        }

        return new ClinicalFormScope(
            form.Id,
            form.TenantId.Value,
            form.StudyId.Value,
            form.EnrollmentId.Value,
            siteCode,
            subjectCode,
            studySiteId,
            siteId);
    }
}
