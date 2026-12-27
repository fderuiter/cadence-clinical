using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Products.Beacon.Persistence;

namespace Cadence.Products.Beacon.Audit;

/// <summary>
/// A disclosure audit service that can record a decision in the caller's transaction. Beacon requires one on a relational
/// database, so any decorator registered over the durable service has to implement it too.
/// </summary>
public interface IStagedConsentDisclosureAuditService : IConsentDisclosureAuditService
{
    /// <summary>
    /// Stages a consent disclosure decision and its Merkle audit entry on the caller's <paramref name="db"/>, so both commit
    /// with the transaction that evaluated the participant's consent.
    /// </summary>
    /// <param name="db">Context whose <c>ExecuteGxPProductWriteAsync</c> transaction the decision joins.</param>
    /// <param name="request">Disclosure decision evaluation inputs.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    Task<ConsentDisclosureAuditRecord> StageDecisionAsync(
        BeaconDbContext db,
        ConsentDisclosureEvaluationRequest request,
        CancellationToken cancellationToken = default);
}
