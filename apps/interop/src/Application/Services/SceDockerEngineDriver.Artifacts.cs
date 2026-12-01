using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Apps.Interop.Application.Services;

public partial class SceDockerEngineDriver
{
    internal static List<GeneratedArtifactDto> CollectArtifacts(string dirPath, long maxOutputBytes = DefaultMaxOutputBytes)
    {
        var artifacts = new List<GeneratedArtifactDto>();
        if (string.IsNullOrWhiteSpace(dirPath) || maxOutputBytes <= 0 || !Directory.Exists(dirPath))
        {
            return artifacts;
        }

        long effectiveMaxBytes = Math.Min(maxOutputBytes, MaxOutputBytesLimit);
        var rootInfo = new DirectoryInfo(dirPath);
        if (IsSymbolicLinkOrReparsePoint(rootInfo))
        {
            return artifacts;
        }

        string canonicalRoot = Path.GetFullPath(rootInfo.FullName)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        long totalBytesCollected = 0;
        var pendingDirs = new Stack<DirectoryInfo>();
        pendingDirs.Push(rootInfo);

        while (pendingDirs.Count > 0)
        {
            var currentDir = pendingDirs.Pop();
            FileSystemInfo[] entries;
            try
            {
                entries = currentDir.EnumerateFileSystemInfos()
                    .OrderBy(e => e.Name, StringComparer.Ordinal)
                    .ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            // Push subdirectories in reverse alphabetical order so Pop visits them in deterministic order.
            for (int i = entries.Length - 1; i >= 0; i--)
            {
                if (entries[i] is DirectoryInfo subDir && !IsSymbolicLinkOrReparsePoint(subDir))
                {
                    string canonicalSubDir = Path.GetFullPath(subDir.FullName);
                    if (IsUnder(canonicalSubDir, canonicalRoot))
                    {
                        pendingDirs.Push(subDir);
                    }
                }
            }

            foreach (var entry in entries)
            {
                if (entry is not FileInfo fileInfo)
                {
                    continue;
                }

                if (fileInfo.Name.StartsWith("script.", StringComparison.Ordinal))
                {
                    continue;
                }

                if (IsSymbolicLinkOrReparsePoint(fileInfo)
                    || !TryResolveContainedFilePath(fileInfo, canonicalRoot, out string canonicalFile))
                {
                    continue;
                }

                long remainingBytes = effectiveMaxBytes - totalBytesCollected;
                if (remainingBytes < 0)
                {
                    break;
                }

                if (!TryReadBoundedFileBytes(fileInfo, canonicalFile, remainingBytes, out byte[] fileBytes))
                {
                    continue;
                }

                totalBytesCollected += fileBytes.Length;
                string content = Encoding.UTF8.GetString(fileBytes);
                string sha256 = Convert.ToHexStringLower(SHA256.HashData(fileBytes));
                string ext = Path.GetExtension(canonicalFile).ToLowerInvariant();

                string artifactType = ext switch
                {
                    ".csv" or ".tsv" => "DATASET",
                    ".json" or ".xml" => "TABLE",
                    ".png" or ".jpg" or ".pdf" or ".svg" => "FIGURE",
                    ".txt" or ".log" => "LOG",
                    _ => "TABLE"
                };

                string mimeType = ext switch
                {
                    ".csv" => "text/csv",
                    ".json" => "application/json",
                    ".pdf" => "application/pdf",
                    ".png" => "image/png",
                    _ => "text/plain"
                };

                string preview = content.Length > 2048 ? content[..2048] + "..." : content;

                artifacts.Add(new GeneratedArtifactDto(
                    ArtifactId: "art-" + Guid.NewGuid().ToString("N")[..12],
                    Name: fileInfo.Name,
                    ArtifactType: artifactType,
                    FilePath: Path.GetRelativePath(canonicalRoot, canonicalFile),
                    MimeType: mimeType,
                    SizeBytes: fileBytes.LongLength,
                    Sha256Digest: sha256,
                    ContentPreview: preview
                ));
            }
        }

        return artifacts;
    }

    private static bool IsSymbolicLinkOrReparsePoint(FileSystemInfo info)
    {
        try
        {
            if (info.LinkTarget is not null)
            {
                return true;
            }

            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }

            return info.ResolveLinkTarget(returnFinalTarget: true) is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool TryResolveContainedFilePath(FileInfo fileInfo, string canonicalRoot, out string canonicalFile)
    {
        canonicalFile = Path.GetFullPath(fileInfo.FullName);
        if (!IsUnder(canonicalFile, canonicalRoot))
        {
            return false;
        }

        var parent = fileInfo.Directory;
        while (parent is not null)
        {
            string parentPath = Path.GetFullPath(parent.FullName)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (string.Equals(parentPath, canonicalRoot, StringComparison.Ordinal))
            {
                return !IsSymbolicLinkOrReparsePoint(parent);
            }

            if (!IsUnder(parentPath, canonicalRoot) || IsSymbolicLinkOrReparsePoint(parent))
            {
                return false;
            }

            parent = parent.Parent;
        }

        return false;
    }

    private static bool TryReadBoundedFileBytes(
        FileInfo fileInfo,
        string canonicalFile,
        long maxBytesToRead,
        out byte[] bytes)
    {
        bytes = [];
        try
        {
            fileInfo.Refresh();
            if (!fileInfo.Exists || IsSymbolicLinkOrReparsePoint(fileInfo))
            {
                return false;
            }

            long length = fileInfo.Length;
            if (length < 0 || length > maxBytesToRead || length > int.MaxValue - 1)
            {
                return false;
            }

            using var stream = new FileStream(canonicalFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < 0 || stream.Length > maxBytesToRead)
            {
                return false;
            }

            int limit = (int)maxBytesToRead;
            var buffer = new byte[(int)Math.Min(stream.Length + 1, limit + 1L)];
            int totalRead = 0;
            while (totalRead < buffer.Length)
            {
                int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > limit)
                {
                    return false;
                }
            }

            bytes = totalRead == buffer.Length ? buffer : buffer[..totalRead];
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsUnder(string path, string folder) =>
        path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static bool IsValidEnvironmentVariableName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && (char.IsLetter(name[0]) || name[0] == '_')
        && name.All(c => char.IsLetterOrDigit(c) || c == '_');

    private static void AppendBoundedLine(StringBuilder builder, string? line, long maxBytes)
    {
        if (line is null || builder.Length >= maxBytes)
        {
            return;
        }

        long remaining = maxBytes - builder.Length;
        if (line.Length + Environment.NewLine.Length <= remaining)
        {
            builder.AppendLine(line);
        }
        else if (remaining > 0)
        {
            builder.Append(line.AsSpan(0, (int)Math.Min(line.Length, remaining)));
        }
    }

    private static string ComputeArtifactsMerkleDigest(List<GeneratedArtifactDto> artifacts)
    {
        if (artifacts.Count == 0) return ComputeSha256("empty_artifacts");
        var sortedDigests = artifacts.Select(a => a.Sha256Digest).OrderBy(d => d).ToList();
        return ComputeSha256(string.Join("|", sortedDigests));
    }

    private static string ComputeSha256(string raw)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(raw);
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }
}
