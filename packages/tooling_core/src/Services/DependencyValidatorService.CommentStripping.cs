using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    private static readonly HashSet<string> JsRegexPrefixKeywords = new(StringComparer.Ordinal)
    {
        "await",
        "case",
        "delete",
        "in",
        "instanceof",
        "new",
        "of",
        "return",
        "throw",
        "typeof",
        "void",
        "yield",
    };

    [GeneratedRegex(@"<!--[\s\S]*?-->", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlCommentRegex();

    [GeneratedRegex(@"(?is)(<script\b[^>]*>)([\s\S]*?)(</script>)", RegexOptions.CultureInvariant)]
    private static partial Regex VueScriptBlockRegex();

    [GeneratedRegex(@"(?is)(<style\b[^>]*>)([\s\S]*?)(</style>)", RegexOptions.CultureInvariant)]
    private static partial Regex VueStyleBlockRegex();

    [GeneratedRegex(@"/\*[\s\S]*?\*/", RegexOptions.CultureInvariant)]
    private static partial Regex BlockCommentRegex();

    internal static string StripCSharpComments(string source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(source.Length);
        int i = 0;
        int len = source.Length;

        while (i < len)
        {
            char ch = source[i];
            char next = i + 1 < len ? source[i + 1] : '\0';

            if (ch == '/' && next == '/')
            {
                int nl = source.IndexOf('\n', i + 2);
                if (nl < 0)
                {
                    break;
                }

                i = nl;
                continue;
            }

            if (ch == '/' && next == '*')
            {
                int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                sb.Append(' ');
                if (end < 0)
                {
                    break;
                }

                i = end + 2;
                continue;
            }

            if (TryCopyCSharpLiteral(source, ref i, sb))
            {
                continue;
            }

            sb.Append(ch);
            i++;
        }

        return sb.ToString();
    }

    internal static string StripJsOrVueComments(string source, string filePath = "")
    {
        if (string.IsNullOrEmpty(source))
        {
            return string.Empty;
        }

        if (filePath.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
        {
            return BlockCommentRegex().Replace(source, " ");
        }

        if (filePath.EndsWith(".vue", StringComparison.OrdinalIgnoreCase) ||
            filePath.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
            source.Contains("<template", StringComparison.Ordinal))
        {
            string withoutHtml = HtmlCommentRegex().Replace(source, " ");
            string withoutScriptComments = VueScriptBlockRegex().Replace(
                withoutHtml,
                m => $"{m.Groups[1].Value}{StripJsComments(m.Groups[2].Value)}{m.Groups[3].Value}");
            return VueStyleBlockRegex().Replace(
                withoutScriptComments,
                m => $"{m.Groups[1].Value}{BlockCommentRegex().Replace(m.Groups[2].Value, " ")}{m.Groups[3].Value}");
        }

        return StripJsComments(source);
    }

    internal static string StripJsComments(string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return string.Empty;
        }

        var outSb = new StringBuilder(code.Length);
        int i = 0;
        int len = code.Length;
        char prevNonWs = '\0';
        string prevWord = string.Empty;

        while (i < len)
        {
            char ch = code[i];
            char next = i + 1 < len ? code[i + 1] : '\0';

            if (ch == '/' && next == '/')
            {
                int nl = code.IndexOf('\n', i + 2);
                if (nl < 0)
                {
                    break;
                }

                i = nl;
                continue;
            }

            if (ch == '/' && next == '*')
            {
                int end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                outSb.Append(' ');
                if (end < 0)
                {
                    break;
                }

                i = end + 2;
                continue;
            }

            if (ch is '\'' or '"' or '`')
            {
                CopyEscapedQuotedLiteral(code, ref i, ch, outSb);
                prevNonWs = ch;
                prevWord = string.Empty;
                continue;
            }

            if (ch == '/' && IsJsRegexPrefix(prevNonWs, prevWord))
            {
                CopyJsRegexLiteral(code, ref i, outSb);
                prevNonWs = '/';
                prevWord = string.Empty;
                continue;
            }

            if (char.IsAsciiLetter(ch) || ch is '_' or '$')
            {
                int wordStart = i++;
                while (i < len && (char.IsAsciiLetterOrDigit(code[i]) || code[i] is '_' or '$'))
                {
                    i++;
                }

                prevWord = code[wordStart..i];
                outSb.Append(prevWord);
                prevNonWs = prevWord[^1];
                continue;
            }

            outSb.Append(ch);
            if (!char.IsWhiteSpace(ch))
            {
                prevNonWs = ch;
                prevWord = string.Empty;
            }

            i++;
        }

        return outSb.ToString();
    }

    private static bool TryCopyCSharpLiteral(string source, ref int index, StringBuilder sb)
    {
        int len = source.Length;
        char ch = source[index];

        if (ch == '"' && index + 2 < len && source[index + 1] == '"' && source[index + 2] == '"')
        {
            CopyRawStringLiteral(source, ref index, sb);
            return true;
        }

        if (IsVerbatimStringPrefix(source, index, out int quoteIndex))
        {
            CopyVerbatimStringLiteral(source, ref index, quoteIndex, sb);
            return true;
        }

        if (ch is '"' or '\'')
        {
            CopyEscapedQuotedLiteral(source, ref index, ch, sb);
            return true;
        }

        return false;
    }

    private static bool IsVerbatimStringPrefix(string source, int index, out int quoteIndex)
    {
        int len = source.Length;
        if (source[index] == '@' && index + 1 < len && source[index + 1] == '"')
        {
            quoteIndex = index + 1;
            return true;
        }

        if (index + 2 < len &&
            ((source[index] == '$' && source[index + 1] == '@' && source[index + 2] == '"') ||
             (source[index] == '@' && source[index + 1] == '$' && source[index + 2] == '"')))
        {
            quoteIndex = index + 2;
            return true;
        }

        quoteIndex = -1;
        return false;
    }

    private static void CopyRawStringLiteral(string source, ref int index, StringBuilder sb)
    {
        int len = source.Length;
        int quoteCount = 0;
        while (index + quoteCount < len && source[index + quoteCount] == '"')
        {
            quoteCount++;
        }

        sb.Append(source, index, quoteCount);
        index += quoteCount;
        string closingQuotes = new('"', quoteCount);
        int end = source.IndexOf(closingQuotes, index, StringComparison.Ordinal);
        if (end < 0)
        {
            sb.Append(source, index, len - index);
            index = len;
            return;
        }

        int copyLen = (end + quoteCount) - index;
        sb.Append(source, index, copyLen);
        index = end + quoteCount;
    }

    private static void CopyVerbatimStringLiteral(string source, ref int index, int quoteIndex, StringBuilder sb)
    {
        int len = source.Length;
        sb.Append(source, index, (quoteIndex - index) + 1);
        index = quoteIndex + 1;

        while (index < len)
        {
            if (source[index] == '"' && index + 1 < len && source[index + 1] == '"')
            {
                sb.Append("\"\"");
                index += 2;
                continue;
            }

            char current = source[index++];
            sb.Append(current);
            if (current == '"')
            {
                break;
            }
        }
    }

    private static void CopyEscapedQuotedLiteral(string source, ref int index, char quote, StringBuilder sb)
    {
        int len = source.Length;
        sb.Append(quote);
        index++;

        while (index < len)
        {
            char current = source[index++];
            sb.Append(current);
            if (current == '\\' && index < len)
            {
                sb.Append(source[index++]);
                continue;
            }

            if (current == quote)
            {
                break;
            }
        }
    }

    private static bool IsJsRegexPrefix(char prevNonWs, string prevWord) =>
        prevNonWs == '\0' ||
        "([{:;,=!?&|+-*%<>^~".Contains(prevNonWs, StringComparison.Ordinal) ||
        (prevWord.Length > 0 && JsRegexPrefixKeywords.Contains(prevWord));

    private static void CopyJsRegexLiteral(string code, ref int index, StringBuilder outSb)
    {
        int len = code.Length;
        outSb.Append(code[index++]);
        bool inCharClass = false;

        while (index < len)
        {
            char c = code[index++];
            outSb.Append(c);
            if (c == '\\' && index < len)
            {
                outSb.Append(code[index++]);
                continue;
            }

            if (c == '[')
            {
                inCharClass = true;
            }
            else if (c == ']')
            {
                inCharClass = false;
            }
            else if ((c == '/' && !inCharClass) || c == '\n')
            {
                break;
            }
        }
    }

    private static bool HasIgnoredSegment(string relativePath, HashSet<string> ignoredSegments)
    {
        foreach (string part in relativePath.Split('/'))
        {
            if (ignoredSegments.Contains(part))
            {
                return true;
            }
        }

        return false;
    }

    private static void CollectFilesByExtension(
        string repoRoot,
        string currentDir,
        string extension,
        HashSet<string> ignoredDirNames,
        List<string> results)
    {
        if (!Directory.Exists(currentDir))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(currentDir))
        {
            if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(Path.GetRelativePath(repoRoot, file).Replace('\\', '/'));
            }
        }

        foreach (string subDir in Directory.GetDirectories(currentDir))
        {
            if (ignoredDirNames.Contains(Path.GetFileName(subDir)))
            {
                continue;
            }

            CollectFilesByExtension(repoRoot, subDir, extension, ignoredDirNames, results);
        }
    }
}
