using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Modules;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Modules.Intelligence.Infrastructure.Tasks;

/// <summary>
/// <see cref="IAgentRunAudit"/> over a tenant-scoped context, so Row-Level Security limits every query to the caller's
/// tenant. The study of a governed run is in its request JSON (<see cref="GovernedRunRecord"/>); the query narrows on it
/// in SQL and confirms it on the parsed entry.
/// </summary>
internal sealed class EfAgentRunAudit(IModuleTenantContextFactory<IntelligenceDbContext> contexts) : IAgentRunAudit
{
    public async Task<IReadOnlyList<AgentRun>> RunsAsync(TenantId tenant, AgentRunAuditQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var db = contexts.Create(tenant);
        var runs = db.AgentRuns.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.TaskKey))
        {
            runs = runs.Where(r => r.TaskKey == query.TaskKey);
        }

        if (!string.IsNullOrWhiteSpace(query.StudyRef))
        {
            var marker = $"\"study_ref\":\"{query.StudyRef}\"";
            runs = runs.Where(r => r.RequestJson.Contains(marker));
        }

        var found = await runs
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .Take(Math.Clamp(query.Limit, 1, 200))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(query.StudyRef)
            ? found
            : [.. found.Where(r => GovernedRunRecord.Read(r).StudyRef == query.StudyRef)];
    }
}
