using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Cadence.ToolingCore.Services;

public static partial class AdrValidatorService
{
    /// <summary>
    /// Abstracts file and directory reads across the working tree and an authoritative staged <see cref="GitIndexReader"/>
    /// so <c>--pre-commit</c> ADR validation remains strictly hermetic without duplicating validation logic.
    /// </summary>
    internal readonly struct AdrContentSource
    {
        private readonly GitIndexReader? _indexReader;
        private readonly string? _repoRoot;

        private AdrContentSource(GitIndexReader? indexReader, string? repoRoot)
        {
            _indexReader = indexReader;
            _repoRoot = repoRoot;
        }

        public static AdrContentSource Disk => default;

        public static AdrContentSource Create(GitIndexReader? indexReader, string? repoRoot) =>
            indexReader is { HasAuthoritativeIndex: true } && !string.IsNullOrWhiteSpace(repoRoot)
                ? new AdrContentSource(indexReader, Path.GetFullPath(repoRoot))
                : Disk;

        private bool UseIndex => _indexReader is not null && _repoRoot is not null;

        public bool DirectoryExists(string fullPath) =>
            UseIndex ? _indexReader!.DirectoryExists(fullPath) : Directory.Exists(fullPath);

        public bool FileExists(string fullPath) =>
            UseIndex ? _indexReader!.FileExists(fullPath) : File.Exists(fullPath);

        public bool TryReadText(string fullPath, out string content, out string? errorMessage)
        {
            if (UseIndex)
            {
                if (_indexReader!.TryReadText(fullPath, out content))
                {
                    errorMessage = null;
                    return true;
                }

                errorMessage = "File not found in staged Git index.";
                return false;
            }

            try
            {
                content = File.ReadAllText(fullPath);
                errorMessage = null;
                return true;
            }
            catch (Exception ex)
            {
                content = string.Empty;
                errorMessage = ex.Message;
                return false;
            }
        }

        public string[] ReadAllLines(string fullPath)
        {
            if (UseIndex)
            {
                return _indexReader!.TryReadLines(fullPath, out string[] lines) ? lines : [];
            }

            return File.ReadAllLines(fullPath);
        }

        public string ReadFirstLine(string fullPath)
        {
            if (UseIndex)
            {
                return _indexReader!.TryReadLines(fullPath, out string[] lines) && lines.Length > 0
                    ? lines[0]
                    : string.Empty;
            }

            return File.ReadLines(fullPath).FirstOrDefault() ?? string.Empty;
        }

        public IEnumerable<string> GetTopLevelMarkdownFiles(string dirFullPath)
        {
            if (!UseIndex)
            {
                return Directory.GetFiles(dirFullPath, "*.md", SearchOption.TopDirectoryOnly);
            }

            string? prefix = TryGetIndexPrefix(dirFullPath);
            if (prefix is null)
            {
                return [];
            }

            StringComparison comparison = PathComparison();
            var matches = new List<string>();
            foreach (string path in _indexReader!.Paths)
            {
                if (!path.StartsWith(prefix, comparison))
                {
                    continue;
                }

                ReadOnlySpan<char> remainder = path.AsSpan(prefix.Length);
                if (remainder.IndexOf('/') >= 0 || !remainder.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                matches.Add(Path.Combine(_repoRoot!, path));
            }

            return matches;
        }

        public IEnumerable<string> GetAllMarkdownFilesRecursive(string dirFullPath)
        {
            if (!UseIndex)
            {
                return Directory.GetFiles(dirFullPath, "*.md", SearchOption.AllDirectories);
            }

            string? prefix = TryGetIndexPrefix(dirFullPath);
            if (prefix is null)
            {
                return [];
            }

            StringComparison comparison = PathComparison();
            var matches = new List<string>();
            foreach (string path in _indexReader!.Paths)
            {
                if (path.StartsWith(prefix, comparison) &&
                    path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(Path.Combine(_repoRoot!, path));
                }
            }

            return matches;
        }

        public IEnumerable<string> GetDirectSubdirectoryNames(string dirFullPath)
        {
            if (!UseIndex)
            {
                return Directory.GetDirectories(dirFullPath)
                    .Select(Path.GetFileName)
                    .OfType<string>();
            }

            string? prefix = TryGetIndexPrefix(dirFullPath);
            if (prefix is null)
            {
                return [];
            }

            StringComparison comparison = PathComparison();
            StringComparer comparer = OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal;
            var subdirs = new HashSet<string>(comparer);
            foreach (string path in _indexReader!.Paths)
            {
                if (!path.StartsWith(prefix, comparison))
                {
                    continue;
                }

                string remainder = path[prefix.Length..];
                int slashIndex = remainder.IndexOf('/');
                if (slashIndex > 0)
                {
                    subdirs.Add(remainder[..slashIndex]);
                }
            }

            return subdirs;
        }

        private string? TryGetIndexPrefix(string dirFullPath)
        {
            string? relDir = GitIndexReader.TryNormalizeRelativePath(_repoRoot!, dirFullPath);
            if (relDir is null)
            {
                return null;
            }

            return relDir.Length == 0 ? string.Empty : relDir.TrimEnd('/') + "/";
        }

        private static StringComparison PathComparison() =>
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }
}
