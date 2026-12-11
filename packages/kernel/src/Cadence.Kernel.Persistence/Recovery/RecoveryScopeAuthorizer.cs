using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// Fail-closed scope and capability authorizer for Kernel recovery operations (<c>CORE-FEAT-753</c>,
/// <c>CORE-FEAT-754</c>, <c>CORE-FEAT-755</c>). Evaluates tenant, study, site, patient, and blinding boundaries
/// before any database access and returns a uniform generic denial revealing zero restricted records, fields, counts,
/// or identifiers.
/// </summary>
public sealed class RecoveryScopeAuthorizer : IRecoveryScopeAuthorizer
{
    /// <inheritdoc />
    public KernelError? Authorize(RecoveryCallerContext caller, RecoveryScope scope, string requiredCapability) =>
        RecoveryCanonicalSigner.AuthorizeScope(caller, scope, requiredCapability);
}
