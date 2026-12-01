using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class As2Transmission
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TransmissionId { get; set; } = string.Empty;
    public string? CaseId { get; set; }
    public string? StudyId { get; set; }
    public string? WorldwideUniqueCaseId { get; set; }
    public string MessageId { get; set; } = string.Empty;
    public string As2From { get; set; } = string.Empty;
    public string As2To { get; set; } = string.Empty;
    public string TargetAuthority { get; set; } = string.Empty;
    public string Environment { get; set; } = "PRODUCTION";
    public string Status { get; set; } = "PENDING";
    public string PayloadDigestSha256 { get; set; } = string.Empty;
    public string Mic { get; set; } = string.Empty;
    public string EncryptionAlgorithm { get; set; } = "AES-256-GCM";
    public string SignatureAlgorithm { get; set; } = "SHA-256-RSA";
    public int OutboundPayloadSize { get; set; }
    public string? OutboundXml { get; set; }
    public string? MdnMessageId { get; set; }
    public string? MdnDisposition { get; set; }
    public string? MdnMic { get; set; }
    public string? MdnStatus { get; set; }
    public DateTimeOffset? MdnReceivedAt { get; set; }
    public string? AckAStatus { get; set; }
    public DateTimeOffset? AckAReceivedAt { get; set; }
    public string? AckBStatus { get; set; }
    public DateTimeOffset? AckBReceivedAt { get; set; }
    public string AckBErrorsJson { get; set; } = "[]";
    public string? AckCStatus { get; set; }
    public DateTimeOffset? AckCReceivedAt { get; set; }
    public string AckCDetailsJson { get; set; } = "{}";
    public string? ErrorMessage { get; set; }
    public int RetryCount { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
