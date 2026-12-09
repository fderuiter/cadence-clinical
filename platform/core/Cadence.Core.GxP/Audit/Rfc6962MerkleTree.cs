using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Core.GxP.Audit;

/// <summary>
/// RFC 6962 binary Merkle tree inclusion proof for a single leaf in an ordered audit log.
/// </summary>
/// <param name="LeafIndex">Zero-based index of the leaf in the Merkle tree.</param>
/// <param name="TreeSize">Total number of leaves in the Merkle tree.</param>
/// <param name="LeafHash">Hex-encoded SHA-256 leaf hash (<c>SHA256(0x00 || leaf)</c>).</param>
/// <param name="RootHash">Hex-encoded SHA-256 Merkle tree root hash.</param>
/// <param name="AuditPath">Ordered sibling hashes from leaf to root.</param>
public sealed record Rfc6962InclusionProof(
    int LeafIndex,
    int TreeSize,
    string LeafHash,
    string RootHash,
    IReadOnlyList<string> AuditPath);

/// <summary>
/// Deterministic RFC 6962 domain-separated binary SHA-256 Merkle tree for GxP audit trails
/// and regulatory inspection binder inclusion proofs.
/// </summary>
public static class Rfc6962MerkleTree
{
    private const byte LeafPrefix = 0x00;
    private const byte NodePrefix = 0x01;

    /// <summary>Empty tree SHA-256 digest (RFC 6962 §2.1).</summary>
    public static string EmptyRootHash { get; } = Convert.ToHexStringLower(SHA256.HashData(Array.Empty<byte>()));

    /// <summary>Computes the RFC 6962 leaf hash <c>SHA256(0x00 || UTF8(leafValue))</c>.</summary>
    /// <param name="leafValue">Canonical string representation of the leaf (e.g. audit block hash).</param>
    public static string ComputeLeafHash(string leafValue)
    {
        ArgumentNullException.ThrowIfNull(leafValue);
        return Convert.ToHexStringLower(HashLeafBytes(Encoding.UTF8.GetBytes(leafValue)));
    }

    /// <summary>Computes the RFC 6962 binary Merkle root over an ordered sequence of string leaves.</summary>
    /// <param name="leaves">Ordered leaf strings.</param>
    public static string ComputeRoot(IReadOnlyList<string> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        if (leaves.Count == 0)
        {
            return EmptyRootHash;
        }

        byte[][] leafHashes = new byte[leaves.Count][];
        for (int i = 0; i < leaves.Count; i++)
        {
            leafHashes[i] = HashLeafBytes(Encoding.UTF8.GetBytes(leaves[i] ?? string.Empty));
        }

        return Convert.ToHexStringLower(ComputeSubtreeHash(leafHashes, 0, leafHashes.Length));
    }

    /// <summary>Generates an RFC 6962 Merkle inclusion proof for <paramref name="leafIndex"/>.</summary>
    /// <param name="leaves">Ordered leaf strings.</param>
    /// <param name="leafIndex">Zero-based index of the target leaf.</param>
    public static Rfc6962InclusionProof GenerateInclusionProof(IReadOnlyList<string> leaves, int leafIndex)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        if (leaves.Count == 0)
        {
            throw new ArgumentException("Cannot generate an inclusion proof for an empty Merkle tree.", nameof(leaves));
        }

        if (leafIndex < 0 || leafIndex >= leaves.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(leafIndex), $"Leaf index {leafIndex} is outside [0, {leaves.Count - 1}].");
        }

        byte[][] leafHashes = new byte[leaves.Count][];
        for (int i = 0; i < leaves.Count; i++)
        {
            leafHashes[i] = HashLeafBytes(Encoding.UTF8.GetBytes(leaves[i] ?? string.Empty));
        }

        var path = new List<string>();
        BuildAuditPath(leafHashes, leafIndex, 0, leafHashes.Length, path);
        string root = Convert.ToHexStringLower(ComputeSubtreeHash(leafHashes, 0, leafHashes.Length));

        return new Rfc6962InclusionProof(
            leafIndex,
            leaves.Count,
            Convert.ToHexStringLower(leafHashes[leafIndex]),
            root,
            path);
    }

    /// <summary>Verifies an RFC 6962 Merkle inclusion proof against its claimed <see cref="Rfc6962InclusionProof.RootHash"/>.</summary>
    /// <param name="proof">Inclusion proof to verify.</param>
    public static bool VerifyInclusionProof(Rfc6962InclusionProof proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        if (proof.TreeSize <= 0 || proof.LeafIndex < 0 || proof.LeafIndex >= proof.TreeSize)
        {
            return false;
        }

        if (!TryDecodeHex(proof.LeafHash, out byte[]? current) || !TryDecodeHex(proof.RootHash, out byte[]? expectedRoot))
        {
            return false;
        }

        int fn = proof.LeafIndex;
        int sn = proof.TreeSize - 1;
        int pathIdx = 0;

        while (sn > 0)
        {
            if (pathIdx >= proof.AuditPath.Count)
            {
                return false;
            }

            if (!TryDecodeHex(proof.AuditPath[pathIdx++], out byte[]? sibling))
            {
                return false;
            }

            if ((fn & 1) == 1 || fn == sn)
            {
                current = HashNodeBytes(sibling!, current!);
                while ((fn & 1) == 0 && fn != 0)
                {
                    fn >>= 1;
                    sn >>= 1;
                }
            }
            else
            {
                current = HashNodeBytes(current!, sibling!);
            }

            fn >>= 1;
            sn >>= 1;
        }

        return pathIdx == proof.AuditPath.Count
            && CryptographicOperations.FixedTimeEquals(current!, expectedRoot!);
    }

    private static void BuildAuditPath(byte[][] leaves, int targetIndex, int start, int count, List<string> path)
    {
        if (count <= 1)
        {
            return;
        }

        int split = LargestPowerOfTwoLessThan(count);
        if (targetIndex < start + split)
        {
            BuildAuditPath(leaves, targetIndex, start, split, path);
            byte[] rightHash = ComputeSubtreeHash(leaves, start + split, count - split);
            path.Add(Convert.ToHexStringLower(rightHash));
        }
        else
        {
            BuildAuditPath(leaves, targetIndex, start + split, count - split, path);
            byte[] leftHash = ComputeSubtreeHash(leaves, start, split);
            path.Add(Convert.ToHexStringLower(leftHash));
        }
    }

    private static byte[] ComputeSubtreeHash(byte[][] leaves, int start, int count)
    {
        if (count == 1)
        {
            return leaves[start];
        }

        int split = LargestPowerOfTwoLessThan(count);
        byte[] left = ComputeSubtreeHash(leaves, start, split);
        byte[] right = ComputeSubtreeHash(leaves, start + split, count - split);
        return HashNodeBytes(left, right);
    }

    private static int LargestPowerOfTwoLessThan(int n)
    {
        int k = 1;
        while ((k << 1) < n)
        {
            k <<= 1;
        }

        return k;
    }

    private static byte[] HashLeafBytes(byte[] leafBytes)
    {
        byte[] buffer = new byte[1 + leafBytes.Length];
        buffer[0] = LeafPrefix;
        Buffer.BlockCopy(leafBytes, 0, buffer, 1, leafBytes.Length);
        return SHA256.HashData(buffer);
    }

    private static byte[] HashNodeBytes(byte[] left, byte[] right)
    {
        byte[] buffer = new byte[1 + left.Length + right.Length];
        buffer[0] = NodePrefix;
        Buffer.BlockCopy(left, 0, buffer, 1, left.Length);
        Buffer.BlockCopy(right, 0, buffer, 1 + left.Length, right.Length);
        return SHA256.HashData(buffer);
    }

    private static bool TryDecodeHex(string? hex, out byte[]? bytes)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 64)
        {
            bytes = null;
            return false;
        }

        try
        {
            bytes = Convert.FromHexString(hex);
            return true;
        }
        catch (FormatException)
        {
            bytes = null;
            return false;
        }
    }
}
