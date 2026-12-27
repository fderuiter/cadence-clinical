using System;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Protocol.Design;

namespace Cadence.Ddf;

/// <summary>
/// The narrower value format a USDM or ODM datatype states. The importers map several datatypes to one
/// <see cref="ObservationValueKind"/>; this keeps the difference, or reports it when the design has no place for it.
/// </summary>
internal static class ItemDatatypes
{
    /// <summary>The format <paramref name="rawDatatype"/> states for an item of <paramref name="kind"/>, or null when it states none.</summary>
    public static ItemValueFormat? FormatOf(string? rawDatatype, ObservationValueKind? kind, Action<string> note)
    {
        var datatype = rawDatatype?.Trim().ToLowerInvariant();
        switch (datatype)
        {
            case "integer" or "int" when kind is ObservationValueKind.Quantity:
                return ItemValueFormat.WholeNumber;
            case "date" when kind is ObservationValueKind.DateTime:
                return ItemValueFormat.Date;
            case "time" or "partialdate" or "partialtime" or "durationdatetime" or "intervaldatetime" when kind is ObservationValueKind.DateTime:
                note($"datatype '{rawDatatype!.Trim()}' is carried as a date and time; the limit to that datatype is not carried by the protocol design.");
                return null;
            default:
                return null;
        }
    }
}
