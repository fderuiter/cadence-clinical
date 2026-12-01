using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class ConsentSignature
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TemplateId { get; set; } = string.Empty;
    public int VersionIndex { get; set; }
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string Role { get; set; } = "SUBJECT";
    public string? SignerName { get; set; }
    /// <summary>Signer contact address. Encrypted at rest (#4770).</summary>
    public string? SignerEmail { get; set; }
    public string? Meaning { get; set; }
    public required DateTimeOffset SignedAt { get; set; }
    /// <summary>SHA-256 (lowercase hex) of the consent document content that was signed.</summary>
    public string? DigestSha256 { get; set; }
    /// <summary>
    /// SHA-256 binding of the captured signature to <see cref="DigestSha256"/>, computed with
    /// <see cref="ConsentSignatureBinding.Compute"/>. The raw signature capture (drawn image, typed name payload) is
    /// not stored (#4770); a presented capture is verified with <see cref="ConsentSignatureBinding.Matches"/>.
    /// </summary>
    public string? SignatureBindingSha256 { get; set; }
    public string? LarRelationship { get; set; }
    public string? LarAuthorityBasis { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
