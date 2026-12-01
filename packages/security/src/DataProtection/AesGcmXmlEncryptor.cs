using System;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

using Cadence.Security.FieldProtection;

using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace Cadence.Security.DataProtection;

/// <summary>
/// Encrypts ASP.NET Core Data Protection XML key elements at rest using authenticated AES-256-GCM (ADR-2494).
/// Each key element is encrypted with a fresh 96-bit random nonce, a 128-bit authentication tag, and domain-separated
/// associated data binding the key identifier, so XML key files written to shared volumes contain only ciphertext.
/// </summary>
public sealed class AesGcmXmlEncryptor : IXmlEncryptor
{
    internal const int NonceSizeBytes = 12;
    internal const int TagSizeBytes = 16;
    internal const string EnvelopePrefix = "v1:";
    internal const string KeyIdLabel = "cadence.dataprotection.keyid.v1";
    internal const string AssociatedDataPrefix = "cadence.dataprotection.xml.v1:";
    internal static readonly XNamespace DataProtectionXmlNamespace = "http://schemas.asp.net/2015/03/dataProtection"; // deid-ignore: ASP.NET Core Data Protection XML namespace URI

    private readonly byte[] _masterKey;
    private readonly string _keyId;
    private readonly byte[] _associatedData;

    /// <summary>
    /// Creates an AES-256-GCM XML encryptor from the Base64-encoded 32-byte master key in <paramref name="base64MasterKey"/>.
    /// </summary>
    public AesGcmXmlEncryptor(string base64MasterKey)
    {
        byte[] decoded = FieldProtectionKey.Decode(base64MasterKey, CadenceDataProtectionOptions.MasterKeyConfigurationKey);
        _masterKey = decoded;
        _keyId = FieldProtectionKey.ComputeKeyId(_masterKey, KeyIdLabel);
        _associatedData = Encoding.UTF8.GetBytes(AssociatedDataPrefix + _keyId);
    }

    /// <inheritdoc />
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);

        byte[] plaintext = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        byte[] packed = new byte[NonceSizeBytes + plaintext.Length + TagSizeBytes];
        Span<byte> nonce = packed.AsSpan(0, NonceSizeBytes);
        Span<byte> ciphertext = packed.AsSpan(NonceSizeBytes, plaintext.Length);
        Span<byte> tag = packed.AsSpan(NonceSizeBytes + plaintext.Length, TagSizeBytes);

        try
        {
            RandomNumberGenerator.Fill(nonce);
            using var cipher = new AesGcm(_masterKey, TagSizeBytes);
            cipher.Encrypt(nonce, plaintext, ciphertext, tag, _associatedData);

            string payload = string.Concat(EnvelopePrefix, Convert.ToBase64String(packed));
            var encryptedElement = new XElement(
                DataProtectionXmlNamespace + "encryptedKey",
                new XComment(" Encrypted at rest with Cadence AES-256-GCM Data Protection master key (ADR-2494). "),
                new XElement(DataProtectionXmlNamespace + "keyId", _keyId),
                new XElement(DataProtectionXmlNamespace + "value", payload));

            return new EncryptedXmlInfo(encryptedElement, typeof(AesGcmXmlDecryptor));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
