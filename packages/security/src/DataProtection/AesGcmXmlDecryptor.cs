using System;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

using Cadence.Security.FieldProtection;

using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cadence.Security.DataProtection;

/// <summary>
/// Decrypts and authenticates ASP.NET Core Data Protection XML key elements encrypted by <see cref="AesGcmXmlEncryptor"/>.
/// Fails closed with <see cref="CryptographicException"/> when the master key is wrong or the XML payload has been tampered with.
/// </summary>
public sealed class AesGcmXmlDecryptor : IXmlDecryptor
{
    private readonly IServiceProvider _services;

    /// <summary>
    /// Instantiated by ASP.NET Core Data Protection's <c>IActivator</c> with the host's <see cref="IServiceProvider"/>.
    /// </summary>
    public AesGcmXmlDecryptor(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <inheritdoc />
    public XElement Decrypt(XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);

        var options = _services.GetRequiredService<IOptions<CadenceDataProtectionOptions>>().Value;
        byte[] masterKey;
        try
        {
            masterKey = FieldProtectionKey.Decode(
                options.EncryptionKeyBase64,
                CadenceDataProtectionOptions.MasterKeyConfigurationKey);
        }
        catch (InvalidOperationException ex)
        {
            throw new CryptographicException(
                $"Cannot decrypt Data Protection XML key because {CadenceDataProtectionOptions.MasterKeyConfigurationKey} is missing or invalid.",
                ex);
        }

        try
        {
            string expectedKeyId = FieldProtectionKey.ComputeKeyId(masterKey, AesGcmXmlEncryptor.KeyIdLabel);
            string? storedKeyId = encryptedElement
                .Element(AesGcmXmlEncryptor.DataProtectionXmlNamespace + "keyId")
                ?.Value
                .Trim();

            if (!string.IsNullOrEmpty(storedKeyId) &&
                !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(storedKeyId),
                    Encoding.UTF8.GetBytes(expectedKeyId)))
            {
                throw new CryptographicException(
                    $"Data Protection XML key was encrypted with key id '{storedKeyId}', which does not match the configured {CadenceDataProtectionOptions.MasterKeyConfigurationKey} ('{expectedKeyId}').");
            }

            string? rawValue = encryptedElement
                .Element(AesGcmXmlEncryptor.DataProtectionXmlNamespace + "value")
                ?.Value
                .Trim();

            if (string.IsNullOrEmpty(rawValue) ||
                !rawValue.StartsWith(AesGcmXmlEncryptor.EnvelopePrefix, StringComparison.Ordinal))
            {
                throw new CryptographicException("Data Protection encryptedKey element does not carry a recognized v1 AES-256-GCM envelope.");
            }

            byte[] packed;
            try
            {
                packed = Convert.FromBase64String(rawValue[AesGcmXmlEncryptor.EnvelopePrefix.Length..]);
            }
            catch (FormatException ex)
            {
                throw new CryptographicException("Data Protection encryptedKey payload is not valid base64.", ex);
            }

            int minBytes = AesGcmXmlEncryptor.NonceSizeBytes + AesGcmXmlEncryptor.TagSizeBytes + 1;
            if (packed.Length < minBytes)
            {
                throw new CryptographicException("Data Protection encryptedKey payload is truncated.");
            }

            int plaintextLength = packed.Length - AesGcmXmlEncryptor.NonceSizeBytes - AesGcmXmlEncryptor.TagSizeBytes;
            ReadOnlySpan<byte> nonce = packed.AsSpan(0, AesGcmXmlEncryptor.NonceSizeBytes);
            ReadOnlySpan<byte> ciphertext = packed.AsSpan(AesGcmXmlEncryptor.NonceSizeBytes, plaintextLength);
            ReadOnlySpan<byte> tag = packed.AsSpan(AesGcmXmlEncryptor.NonceSizeBytes + plaintextLength, AesGcmXmlEncryptor.TagSizeBytes);

            byte[] associatedData = Encoding.UTF8.GetBytes(AesGcmXmlEncryptor.AssociatedDataPrefix + expectedKeyId);
            byte[] plaintext = new byte[plaintextLength];
            try
            {
                using var cipher = new AesGcm(masterKey, AesGcmXmlEncryptor.TagSizeBytes);
                cipher.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
                string xml = Encoding.UTF8.GetString(plaintext);
                return XElement.Parse(xml, LoadOptions.PreserveWhitespace);
            }
            catch (XmlException ex)
            {
                throw new CryptographicException("Decrypted Data Protection key element is not valid XML.", ex);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(masterKey);
        }
    }
}
