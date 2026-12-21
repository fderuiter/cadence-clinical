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
/// Submission check verifying that every code listed in a collection item's
/// <see cref="TerminologyBinding.AllowedCodes"/> is a member of the bound registered codelist in the tenant's
/// <see cref="IConceptRegistry"/> (K-SEM-1, ADR-KERNEL-20261221).
/// </summary>
internal sealed class ProtocolTerminologySubsetCheck(IConceptRegistry? concepts = null) : IProtocolSubmissionCheck
{
    public async Task<KernelError?> CheckAsync(
        StudyId study,
        ProtocolDesign design,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (concepts is null)
        {
            return null;
        }

        Dictionary<(CodeSystemVersionId, string), HashSet<string>>? groupCache = null;
        foreach (var spec in design.CollectionSpecs)
        {
            foreach (var item in spec.Items)
            {
                if (item.Terminology is not { AllowedCodes: { Count: > 0 } allowedCodes } binding
                    || string.IsNullOrWhiteSpace(binding.Codelist))
                {
                    continue;
                }

                groupCache ??= [];
                var key = (binding.CodeSystemVersionId, binding.Codelist);
                if (!groupCache.TryGetValue(key, out HashSet<string>? memberCodes))
                {
                    var entries = await concepts
                        .GetGroupAsync(context.TenantId, binding.CodeSystemVersionId, binding.Codelist, cancellationToken)
                        .ConfigureAwait(false);
                    memberCodes = entries.Select(static e => e.Code).ToHashSet(StringComparer.Ordinal);
                    groupCache[key] = memberCodes;
                }

                if (memberCodes.Count == 0)
                {
                    return ProtocolErrors.ReferenceUnknown.WithMessage(
                        $"{ProtocolErrors.ReferenceUnknown.Message} Unknown: codelist '{binding.Codelist}' in code-system version {binding.CodeSystemVersionId} (referenced by item '{item.Id}').");
                }

                foreach (var allowedCode in allowedCodes)
                {
                    if (!memberCodes.Contains(allowedCode))
                    {
                        return ProtocolErrors.ReferenceUnknown.WithMessage(
                            $"{ProtocolErrors.ReferenceUnknown.Message} Unknown: allowed code '{allowedCode}' in codelist '{binding.Codelist}' of code-system version {binding.CodeSystemVersionId} (referenced by item '{item.Id}').");
                    }
                }
            }
        }

        return null;
    }
}
