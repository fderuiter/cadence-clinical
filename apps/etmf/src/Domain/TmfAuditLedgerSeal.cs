using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Core.Domain;

namespace Cadence.Apps.Etmf.Domain;

public sealed class TmfAuditLedgerSeal
{
    public int BlockIndex { get; set; }
    public string PreviousBlockHash { get; set; } = string.Empty;
    public string CurrentBlockHash { get; set; } = string.Empty;
    public required DateTimeOffset Timestamp { get; set; }
    public int SealedRecordCount { get; set; }
    public string MerkleRootHash { get; set; } = string.Empty;
}
