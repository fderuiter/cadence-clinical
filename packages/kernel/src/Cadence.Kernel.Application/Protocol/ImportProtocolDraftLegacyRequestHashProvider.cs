using System.Text.Json;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Application.Protocol;

/// <summary>
/// Preserves legacy (<see cref="IdempotencyDigestVersions.LegacyV0"/>) request-hash serialization for
/// <see cref="ImportProtocolDraft"/> commands carrying an explicit <see cref="ImportProtocolDraft.RequestFingerprint"/>.
/// </summary>
internal sealed class ImportProtocolDraftLegacyRequestHashProvider : ILegacyRequestHashProvider
{
    public bool CanHandle(ICommand command) =>
        command is ImportProtocolDraft { RequestFingerprint: { Length: > 0 } };

    public string SerializeLegacyPayload(ICommand command, JsonSerializerOptions jsonOptions)
    {
        var importDraft = (ImportProtocolDraft)command;
        return JsonSerializer.Serialize(
            new
            {
                importDraft.TenantId,
                importDraft.StudyId,
                importDraft.RequestFingerprint,
                importDraft.IdempotencyKey,
                importDraft.ReasonForChange,
            },
            jsonOptions);
    }
}
