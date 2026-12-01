using System;

namespace Cadence.Apps.Imaging.Domain;

public class ImagingSeriesEnvelope
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyEnvelopeId { get; set; } = string.Empty;
    public string SeriesInstanceUid { get; set; } = string.Empty;
    public int? SeriesNumber { get; set; }
    public string Modality { get; set; } = string.Empty;
    public string? BodyPartExamined { get; set; }
    public string? SeriesDescription { get; set; }
    public int InstanceCount { get; set; }
    public string? ProtocolName { get; set; }
    public string? FrameOfReferenceUid { get; set; }
}
