using System;
using System.Text;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    /// <summary>
    /// Strips C# single-line comments (<c>//</c>), block comments (<c>/* ... */</c>), raw string literals
    /// (<c>""" ... """</c>), verbatim string literals (<c>@"..."</c>), regular string literals (<c>"..."</c>), and
    /// character literals (<c>'...'</c>) while preserving interpolated code holes (<c>{...}</c>) inside <c>$"..."</c>.
    /// </summary>
    internal static string StripCSharpCommentsAndLiterals(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0;
        int n = source.Length;

        while (i < n)
        {
            char c = source[i];

            if (c == '/' && i + 1 < n && source[i + 1] == '/')
            {
                i += 2;
                while (i < n && source[i] != '\n')
                {
                    i++;
                }

                continue;
            }

            if (c == '/' && i + 1 < n && source[i + 1] == '*')
            {
                sb.Append(' ');
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/'))
                {
                    if (source[i] == '\n')
                    {
                        sb.Append('\n');
                    }

                    i++;
                }

                i = Math.Min(n, i + 2);
                continue;
            }

            int dollarCount = 0;
            int probe = i;
            while (probe < n && source[probe] == '$')
            {
                dollarCount++;
                probe++;
            }

            if (probe + 2 < n && source[probe] == '"' && source[probe + 1] == '"' && source[probe + 2] == '"')
            {
                int quoteCount = 0;
                while (probe < n && source[probe] == '"')
                {
                    quoteCount++;
                    probe++;
                }

                sb.Append(' ');
                i = probe;
                while (i < n)
                {
                    if (source[i] == '"')
                    {
                        int closing = 0;
                        while (i + closing < n && source[i + closing] == '"')
                        {
                            closing++;
                        }

                        if (closing >= quoteCount)
                        {
                            i += closing;
                            break;
                        }

                        i += closing;
                        continue;
                    }

                    if (dollarCount > 0 && source[i] == '{')
                    {
                        int braces = 0;
                        while (i + braces < n && source[i + braces] == '{')
                        {
                            braces++;
                        }

                        if (braces >= dollarCount)
                        {
                            i += braces;
                            int depth = 1;
                            sb.Append(' ');
                            while (i < n && depth > 0)
                            {
                                if (source[i] == '{')
                                {
                                    depth++;
                                }
                                else if (source[i] == '}')
                                {
                                    depth--;
                                    if (depth == 0)
                                    {
                                        i += dollarCount;
                                        break;
                                    }
                                }

                                sb.Append(source[i]);
                                i++;
                            }

                            sb.Append(' ');
                            continue;
                        }
                    }

                    if (source[i] == '\n')
                    {
                        sb.Append('\n');
                    }

                    i++;
                }

                continue;
            }

            if ((c == '@' && i + 1 < n && source[i + 1] == '"') ||
                (c == '$' && i + 2 < n && source[i + 1] == '@' && source[i + 2] == '"') ||
                (c == '@' && i + 2 < n && source[i + 1] == '$' && source[i + 2] == '"'))
            {
                bool interpolated = c == '$' || source[i + 1] == '$';
                i += interpolated ? 3 : 2;
                sb.Append(' ');
                while (i < n)
                {
                    if (source[i] == '"')
                    {
                        if (i + 1 < n && source[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    if (interpolated && source[i] == '{')
                    {
                        if (i + 1 < n && source[i + 1] == '{')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        int depth = 1;
                        sb.Append(' ');
                        while (i < n && depth > 0)
                        {
                            if (source[i] == '{')
                            {
                                depth++;
                            }
                            else if (source[i] == '}')
                            {
                                depth--;
                                if (depth == 0)
                                {
                                    i++;
                                    break;
                                }
                            }

                            sb.Append(source[i]);
                            i++;
                        }

                        sb.Append(' ');
                        continue;
                    }

                    if (source[i] == '\n')
                    {
                        sb.Append('\n');
                    }

                    i++;
                }

                continue;
            }

            if (c == '$' && i + 1 < n && source[i + 1] == '"')
            {
                i += 2;
                sb.Append(' ');
                while (i < n && source[i] != '\n')
                {
                    if (source[i] == '\\')
                    {
                        i = Math.Min(n, i + 2);
                        continue;
                    }

                    if (source[i] == '"')
                    {
                        i++;
                        break;
                    }

                    if (source[i] == '{')
                    {
                        if (i + 1 < n && source[i + 1] == '{')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        int depth = 1;
                        sb.Append(' ');
                        while (i < n && depth > 0)
                        {
                            if (source[i] == '\\')
                            {
                                i = Math.Min(n, i + 2);
                                continue;
                            }

                            if (source[i] == '{')
                            {
                                depth++;
                            }
                            else if (source[i] == '}')
                            {
                                depth--;
                                if (depth == 0)
                                {
                                    i++;
                                    break;
                                }
                            }

                            sb.Append(source[i]);
                            i++;
                        }

                        sb.Append(' ');
                        continue;
                    }

                    i++;
                }

                continue;
            }

            if (c == '"')
            {
                i++;
                sb.Append(' ');
                while (i < n && source[i] != '\n')
                {
                    if (source[i] == '\\')
                    {
                        i = Math.Min(n, i + 2);
                        continue;
                    }

                    if (source[i] == '"')
                    {
                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '\'')
            {
                i++;
                sb.Append(' ');
                while (i < n && source[i] != '\n')
                {
                    if (source[i] == '\\')
                    {
                        i = Math.Min(n, i + 2);
                        continue;
                    }

                    if (source[i] == '\'')
                    {
                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Strips JS/TS/CSS line comments (<c>//</c>) and block comments (<c>/* ... */</c>) while keeping string and
    /// template literals intact so module import specifiers inside live code are preserved and commented-out imports are ignored.
    /// </summary>
    internal static string StripJsAndCssComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0;
        int n = source.Length;

        while (i < n)
        {
            char c = source[i];
            if (c == '/' && i + 1 < n && source[i + 1] == '/')
            {
                i += 2;
                while (i < n && source[i] != '\n')
                {
                    i++;
                }

                continue;
            }

            if (c == '/' && i + 1 < n && source[i + 1] == '*')
            {
                sb.Append(' ');
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/'))
                {
                    if (source[i] == '\n')
                    {
                        sb.Append('\n');
                    }

                    i++;
                }

                i = Math.Min(n, i + 2);
                continue;
            }

            if (c is '\'' or '"' or '`')
            {
                char quote = c;
                sb.Append(c);
                i++;
                while (i < n)
                {
                    if (source[i] == '\\')
                    {
                        sb.Append(source[i]);
                        if (i + 1 < n)
                        {
                            sb.Append(source[i + 1]);
                        }

                        i = Math.Min(n, i + 2);
                        continue;
                    }

                    sb.Append(source[i]);
                    if (source[i] == quote)
                    {
                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    internal static string StripHtmlComments(string html)
    {
        var sb = new StringBuilder(html.Length);
        int i = 0;
        while (i < html.Length)
        {
            if (i + 3 < html.Length &&
                html[i] == '<' &&
                html[i + 1] == '!' &&
                html[i + 2] == '-' &&
                html[i + 3] == '-')
            {
                int close = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                if (close < 0)
                {
                    break;
                }

                i = close + 3;
                sb.Append(' ');
                continue;
            }

            sb.Append(html[i]);
            i++;
        }

        return sb.ToString();
    }
}
