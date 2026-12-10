using Cadence.Kernel.Protocol.Design;

namespace Cadence.Kernel.Protocol;

/// <summary>
/// Exports a canonical <see cref="ProtocolDesign"/> schedule into a lossless CDISC USDM 4.0 JSON timeline payload
/// preserving epochs, encounters, activities, scheduled activity instances, and timing constraints (<c>CORE-FEAT-710</c>).
/// </summary>
public interface IUsdmTimelineExporter
{
    /// <summary>
    /// Serializes the schedule relationships of <paramref name="design"/> as a USDM 4.0 wrapper JSON document that
    /// round-trips cleanly through the USDM importer.
    /// </summary>
    /// <param name="design">Protocol design whose schedule relationships should be exported.</param>
    /// <param name="studyId">Optional external study identifier (defaults to <c>Study_1</c>).</param>
    /// <param name="studyName">Optional study name/code (defaults to <paramref name="design"/> title).</param>
    string ExportTimelineJson(ProtocolDesign design, string? studyId = null, string? studyName = null);
}
