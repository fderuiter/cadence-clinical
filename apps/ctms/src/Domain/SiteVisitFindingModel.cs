using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public record SiteVisitFindingModel(
    string Text,
    string Severity,
    string ResolutionStatus
);
