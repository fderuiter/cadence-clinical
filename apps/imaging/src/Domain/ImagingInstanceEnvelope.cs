using System;

namespace Cadence.Apps.Imaging.Domain;

public class ImagingInstanceEnvelope
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SeriesEnvelopeId { get; set; } = string.Empty;
    public string SopInstanceUid { get; set; } = string.Empty;
    public string SopClassUid { get; set; } = string.Empty;
    public int? InstanceNumber { get; set; }
    public int Rows { get; set; }
    public int Columns { get; set; }
    public int BitsAllocated { get; set; } = 16;
    public string? PixelSpacingJson { get; set; }
    public double? SliceThickness { get; set; }
    public double? SliceLocation { get; set; }
    public double? WindowCenter { get; set; }
    public double? WindowWidth { get; set; }
    public string ObjectKey { get; set; } = string.Empty;
    public string ChecksumSha256 { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool BurnedInPhiMasked { get; set; }
    public string? CertificateId { get; set; }
}
