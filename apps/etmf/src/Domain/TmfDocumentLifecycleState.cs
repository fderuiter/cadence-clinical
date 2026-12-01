using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Core.Domain;

namespace Cadence.Apps.Etmf.Domain;

public static class TmfDocumentLifecycleState
{
    public const string Draft = "DRAFT";
    public const string TechnicalQc = "TECHNICAL_QC";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Filed = "FILED";
    public const string Archived = "ARCHIVED";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Draft,
        TechnicalQc,
        Approved,
        Rejected,
        Filed,
        Archived
    };
}
