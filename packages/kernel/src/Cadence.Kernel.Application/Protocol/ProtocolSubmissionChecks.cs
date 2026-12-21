using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol.Design;

namespace Cadence.Kernel.Application.Protocol;

/// <summary>
/// A check a draft protocol version must pass before it is submitted for review, beyond its own structure and
/// references. Modules register one to enforce a rule that needs their data, for example K-STD-1 (every collected
/// Concept has a mapping in the study's declared standards, ADR-2463). A check runs inside the submit command, so it may
/// declare lineage inputs of the protocol version with <see cref="IKernelUnitOfWork.LinkInput"/>.
/// </summary>
public interface IProtocolSubmissionCheck
{
    /// <summary>Why <paramref name="design"/> of <paramref name="study"/> cannot be submitted, or null when it passes.</summary>
    Task<KernelError?> CheckAsync(StudyId study, ProtocolDesign design, ICommandContext context, CancellationToken cancellationToken);
}

/// <summary>
/// K-SEM-1 / K-PROT-2: every code listed in <see cref="TerminologyBinding.AllowedCodes"/> on a
/// <see cref="CollectionItem"/> must belong to the bound codelist in the pinned <see cref="CodeSystemVersionId"/>
/// before a protocol version can be submitted for review. Fails closed when the Concept Registry is unavailable or
/// when any allowed code is not a member of the registered codelist.
/// </summary>
internal sealed class ProtocolTerminologySubsetCheck(IConceptRegistry? concepts = null) : IProtocolSubmissionCheck
{
    public async Task<KernelError?> CheckAsync(
        StudyId study,
        ProtocolDesign design,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(design);

        var subsetItems = design.CollectionSpecs
            .SelectMany(static spec => spec.Items)
            .Where(static item => item.Terminology?.AllowedCodes is { Count: > 0 })
            .ToList();
        if (subsetItems.Count == 0)
        {
            return null;
        }

        if (concepts is null)
        {
            return ProtocolErrors.ReferenceUnknown.WithMessage(
                $"{ProtocolErrors.ReferenceUnknown.Message} Cannot verify terminology allowedCodes membership because IConceptRegistry is unavailable.");
        }

        var groupMembersCache = new Dictionary<(CodeSystemVersionId VersionId, string Codelist), HashSet<string>>();
        foreach (var item in subsetItems)
        {
            var binding = item.Terminology!;
            if (string.IsNullOrWhiteSpace(binding.Codelist))
            {
                return ProtocolErrors.ReferenceUnknown.WithMessage(
                    $"{ProtocolErrors.ReferenceUnknown.Message} Item '{item.Id}' specifies terminology allowedCodes without a codelist.");
            }

            var cacheKey = (binding.CodeSystemVersionId, binding.Codelist);
            if (!groupMembersCache.TryGetValue(cacheKey, out var members))
            {
                var entries = await concepts
                    .GetGroupAsync(context.TenantId, binding.CodeSystemVersionId, binding.Codelist, cancellationToken)
                    .ConfigureAwait(false);
                members = new HashSet<string>(entries.Select(static e => e.Code), StringComparer.Ordinal);
                groupMembersCache[cacheKey] = members;
            }

            if (members.Count == 0)
            {
                return ProtocolErrors.ReferenceUnknown.WithMessage(
                    $"{ProtocolErrors.ReferenceUnknown.Message} Item '{item.Id}' references codelist '{binding.Codelist}' in code-system version {binding.CodeSystemVersionId}, which has no registered entries.");
            }

            var invalidCodes = binding.AllowedCodes!
                .Where(code => !members.Contains(code))
                .ToList();
            if (invalidCodes.Count > 0)
            {
                return ProtocolErrors.ReferenceUnknown.WithMessage(
                    $"{ProtocolErrors.ReferenceUnknown.Message} Item '{item.Id}' terminology allowedCodes contains code(s) not in codelist '{binding.Codelist}' of code-system version {binding.CodeSystemVersionId}: {string.Join(", ", invalidCodes)}.");
            }
        }

        return null;
    }
}
