using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class BiometricLivenessVerification
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string ConsentId { get; set; } = string.Empty;
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string LivenessToken { get; set; } = string.Empty;
    public string LivenessTokenHash { get; set; } = string.Empty;
    public decimal AntiSpoofScore { get; set; }
    public bool IsLive { get; set; }
    public string Status { get; set; } = "VERIFIED";
    public required DateTimeOffset VerifiedAt { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
