// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

namespace Microsoft.CodeAnalysis.Tools.Formatters
{
    /// <summary>
    /// Formats XAML (.xaml) and HTML (.html, .htm) markup documents according to .editorconfig indentation settings.
    /// </summary>
    internal sealed class MarkupDocumentFormatter : DocumentFormatter
    {
        private static readonly HashSet<string> s_htmlVoidTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "area", "base", "br", "col", "embed", "hr", "img", "input",
            "link", "meta", "param", "source", "track", "wbr"
        };

        private static readonly HashSet<string> s_htmlRawTextTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "script", "style", "pre", "textarea"
        };

        protected override string FormatWarningDescription => Resources.Fix_whitespace_formatting;

        public override string Name => "WHITESPACE";
        public override FixCategory Category => FixCategory.Whitespace;

        internal override Task<SourceText> FormatFileAsync(
            TextDocument document,
            SourceText sourceText,
            AnalyzerConfigOptions analyzerConfigOptions,
            FormatOptions formatOptions,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            if (!FormatterUtilities.IsMarkupDocument(document) ||
                !FormattingOptionsHelper.TryGetIndentUnit(analyzerConfigOptions, out var indentUnit))
            {
                return Task.FromResult(sourceText);
            }

            var isHtml = document.FilePath is string path &&
                (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));

            var lineEnding = FormattingOptionsHelper.GetLineEnding(analyzerConfigOptions, sourceText);

            var formatted = FormatMarkup(sourceText, indentUnit, lineEnding, isHtml, cancellationToken);
            return Task.FromResult(formatted);
        }

        internal static SourceText FormatMarkup(
            SourceText sourceText,
            string indentUnit,
            string lineEnding,
            bool isHtml,
            CancellationToken cancellationToken)
        {
            var lineCount = sourceText.Lines.Count;
            if (lineCount == 0)
            {
                return sourceText;
            }

            var hasTrailingNewline = sourceText.Lines[^1].Span.IsEmpty;
            var contentLineCount = hasTrailingNewline ? lineCount - 1 : lineCount;

            var sb = new StringBuilder(sourceText.Length);
            var depth = 0;
            var inComment = false;
            var inCdata = false;
            var inOpenTag = false;
            var openTagName = string.Empty;
            var openTagQuote = '\0';
            string? rawTextTag = null;
            var previousWasBlank = false;
            var wroteAnyLine = false;

            for (var i = 0; i < contentLineCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var rawLine = sourceText.Lines[i].ToString();
                var trimmedEnd = rawLine.TrimEnd(' ', '\t');
                var trimmed = trimmedEnd.TrimStart(' ', '\t');

                // Preserve whitespace-sensitive regions verbatim (comments, CDATA, raw text tags)
                if (rawTextTag is not null)
                {
                    var closeTag = $"</{rawTextTag}";
                    var closeIdx = rawLine.IndexOf(closeTag, StringComparison.OrdinalIgnoreCase);
                    if (closeIdx >= 0)
                    {
                        var isWhitespaceSensitiveTag = IsWhitespaceSensitiveRawTag(rawTextTag);
                        rawTextTag = null;
                        depth = Math.Max(0, depth - 1);

                        if (!isWhitespaceSensitiveTag && trimmed.StartsWith(closeTag, StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append(FormattingOptionsHelper.RepeatIndent(indentUnit, depth));
                            sb.Append(trimmed);
                        }
                        else
                        {
                            sb.Append(rawLine);
                        }

                        var closeTagEnd = rawLine.IndexOf('>', closeIdx + closeTag.Length);
                        if (closeTagEnd >= 0 && closeTagEnd + 1 < rawLine.Length)
                        {
                            ApplyRemainderMarkup(
                                rawLine[(closeTagEnd + 1)..],
                                isHtml,
                                ref depth,
                                ref inOpenTag,
                                ref openTagName,
                                ref openTagQuote,
                                ref inComment,
                                ref inCdata,
                                ref rawTextTag);
                        }
                    }
                    else
                    {
                        sb.Append(rawLine);
                    }

                    if (i < contentLineCount - 1 || hasTrailingNewline)
                    {
                        sb.Append(lineEnding);
                    }

                    previousWasBlank = false;
                    wroteAnyLine = true;
                    continue;
                }

                if (inComment)
                {
                    sb.Append(rawLine);
                    var commentEnd = rawLine.IndexOf("-->", StringComparison.Ordinal);
                    if (commentEnd >= 0)
                    {
                        inComment = false;
                        var afterIdx = commentEnd + 3;
                        if (afterIdx < rawLine.Length)
                        {
                            ApplyRemainderMarkup(
                                rawLine[afterIdx..],
                                isHtml,
                                ref depth,
                                ref inOpenTag,
                                ref openTagName,
                                ref openTagQuote,
                                ref inComment,
                                ref inCdata,
                                ref rawTextTag);
                        }
                    }

                    if (i < contentLineCount - 1 || hasTrailingNewline)
                    {
                        sb.Append(lineEnding);
                    }

                    previousWasBlank = false;
                    wroteAnyLine = true;
                    continue;
                }

                if (inCdata)
                {
                    sb.Append(rawLine);
                    var cdataEnd = rawLine.IndexOf("]]>", StringComparison.Ordinal);
                    if (cdataEnd >= 0)
                    {
                        inCdata = false;
                        var afterIdx = cdataEnd + 3;
                        if (afterIdx < rawLine.Length)
                        {
                            ApplyRemainderMarkup(
                                rawLine[afterIdx..],
                                isHtml,
                                ref depth,
                                ref inOpenTag,
                                ref openTagName,
                                ref openTagQuote,
                                ref inComment,
                                ref inCdata,
                                ref rawTextTag);
                        }
                    }

                    if (i < contentLineCount - 1 || hasTrailingNewline)
                    {
                        sb.Append(lineEnding);
                    }

                    previousWasBlank = false;
                    wroteAnyLine = true;
                    continue;
                }

                if (inOpenTag && openTagQuote != '\0')
                {
                    // Line starts inside a multi-line quoted attribute value; preserve verbatim.
                    sb.Append(rawLine);
                    if (TryFindTagEnd(rawLine, ref openTagQuote, out var tagCloseIdx, out var selfClosing))
                    {
                        CompleteOpenTag(
                            rawLine,
                            tagCloseIdx,
                            selfClosing,
                            isHtml,
                            ref depth,
                            ref inOpenTag,
                            ref openTagName,
                            ref openTagQuote,
                            ref inComment,
                            ref inCdata,
                            ref rawTextTag);
                    }

                    if (i < contentLineCount - 1 || hasTrailingNewline)
                    {
                        sb.Append(lineEnding);
                    }

                    previousWasBlank = false;
                    wroteAnyLine = true;
                    continue;
                }

                if (trimmed.Length == 0)
                {
                    if (wroteAnyLine && !previousWasBlank)
                    {
                        sb.Append(lineEnding);
                        previousWasBlank = true;
                    }

                    continue;
                }

                previousWasBlank = false;

                var lineIndent = depth;

                if (inOpenTag)
                {
                    // Continuation of a multi-line opening tag (e.g., XAML/HTML attributes)
                    lineIndent = depth + 1;
                    if (TryFindTagEnd(trimmed, ref openTagQuote, out var tagCloseIdx, out var selfClosing))
                    {
                        CompleteOpenTag(
                            trimmed,
                            tagCloseIdx,
                            selfClosing,
                            isHtml,
                            ref depth,
                            ref inOpenTag,
                            ref openTagName,
                            ref openTagQuote,
                            ref inComment,
                            ref inCdata,
                            ref rawTextTag);
                    }
                }
                else
                {
                    var startsWithClosing = trimmed.StartsWith("</", StringComparison.Ordinal);
                    if (startsWithClosing)
                    {
                        depth = Math.Max(0, depth - 1);
                        lineIndent = depth;
                    }

                    var (netDelta, opensMultiLineTag, nextTagName, nextTagQuote, enteredComment, enteredCdata, enteredRawTag) =
                        AnalyzeMarkupLine(trimmed, isHtml);

                    if (!startsWithClosing)
                    {
                        depth = Math.Max(0, depth + netDelta);
                    }
                    else if (netDelta > -1)
                    {
                        // e.g. </div><div> on the same line
                        depth = Math.Max(0, depth + netDelta + 1);
                    }

                    inOpenTag = opensMultiLineTag;
                    openTagName = nextTagName;
                    openTagQuote = nextTagQuote;
                    inComment = enteredComment;
                    inCdata = enteredCdata;
                    rawTextTag = enteredRawTag;
                }

                sb.Append(FormattingOptionsHelper.RepeatIndent(indentUnit, lineIndent));
                sb.Append(trimmed);

                if (i < contentLineCount - 1 || hasTrailingNewline)
                {
                    sb.Append(lineEnding);
                }

                wroteAnyLine = true;
            }

            var newText = sb.ToString();
            if (string.Equals(newText, sourceText.ToString(), StringComparison.Ordinal))
            {
                return sourceText;
            }

            return SourceText.From(newText, sourceText.Encoding, sourceText.ChecksumAlgorithm);
        }

        private static void CompleteOpenTag(
            string line,
            int tagCloseIdx,
            bool selfClosing,
            bool isHtml,
            ref int depth,
            ref bool inOpenTag,
            ref string openTagName,
            ref char openTagQuote,
            ref bool inComment,
            ref bool inCdata,
            ref string? rawTextTag)
        {
            inOpenTag = false;
            var isVoid = isHtml && s_htmlVoidTags.Contains(openTagName);
            if (!selfClosing && !isVoid)
            {
                depth++;

                if (isHtml && s_htmlRawTextTags.Contains(openTagName))
                {
                    var rawClose = $"</{openTagName}";
                    if (line.IndexOf(rawClose, tagCloseIdx + 1, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        rawTextTag = openTagName;
                    }
                }
            }

            if (rawTextTag is null && tagCloseIdx + 1 < line.Length)
            {
                ApplyRemainderMarkup(
                    line[(tagCloseIdx + 1)..],
                    isHtml,
                    ref depth,
                    ref inOpenTag,
                    ref openTagName,
                    ref openTagQuote,
                    ref inComment,
                    ref inCdata,
                    ref rawTextTag);
            }
        }

        private static void ApplyRemainderMarkup(
            string remainder,
            bool isHtml,
            ref int depth,
            ref bool inOpenTag,
            ref string openTagName,
            ref char openTagQuote,
            ref bool inComment,
            ref bool inCdata,
            ref string? rawTextTag)
        {
            var (netDelta, opensMultiLineTag, nextTagName, nextTagQuote, enteredComment, enteredCdata, enteredRawTag) =
                AnalyzeMarkupLine(remainder, isHtml);

            depth = Math.Max(0, depth + netDelta);
            inOpenTag = opensMultiLineTag;
            openTagName = nextTagName;
            openTagQuote = nextTagQuote;
            inComment = enteredComment;
            inCdata = enteredCdata;
            rawTextTag = enteredRawTag;
        }

        private static bool IsWhitespaceSensitiveRawTag(string tagName)
            => string.Equals(tagName, "pre", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tagName, "textarea", StringComparison.OrdinalIgnoreCase);

        private static bool TryFindTagEnd(string line, ref char inQuote, out int tagCloseIdx, out bool selfClosing)
        {
            selfClosing = false;
            tagCloseIdx = -1;

            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                if (inQuote != '\0')
                {
                    if (ch == inQuote)
                    {
                        inQuote = '\0';
                    }

                    continue;
                }

                if (ch is '"' or '\'')
                {
                    inQuote = ch;
                }
                else if (ch == '>')
                {
                    selfClosing = i > 0 && line[i - 1] == '/';
                    tagCloseIdx = i;
                    return true;
                }
            }

            return false;
        }

        private static (int netDelta, bool opensMultiLineTag, string openTagName, char openTagQuote, bool enteredComment, bool enteredCdata, string? enteredRawTag)
            AnalyzeMarkupLine(string line, bool isHtml)
        {
            var delta = 0;
            var i = 0;

            while (i < line.Length)
            {
                if (line.AsSpan(i).StartsWith("<!--", StringComparison.Ordinal))
                {
                    var endIdx = line.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    if (endIdx < 0)
                    {
                        return (delta, false, string.Empty, '\0', true, false, null);
                    }

                    i = endIdx + 3;
                    continue;
                }

                if (line.AsSpan(i).StartsWith("<![CDATA[", StringComparison.Ordinal))
                {
                    var endIdx = line.IndexOf("]]>", i + 9, StringComparison.Ordinal);
                    if (endIdx < 0)
                    {
                        return (delta, false, string.Empty, '\0', false, true, null);
                    }

                    i = endIdx + 3;
                    continue;
                }

                if (line[i] != '<')
                {
                    i++;
                    continue;
                }

                // Processing instruction <?...?> or doctype <!...>
                if (i + 1 < line.Length && (line[i + 1] == '?' || line[i + 1] == '!'))
                {
                    var quote = '\0';
                    var closeIdx = FindTagClose(line, i + 2, ref quote);
                    if (closeIdx < 0)
                    {
                        return (delta, false, string.Empty, '\0', false, false, null);
                    }

                    i = closeIdx + 1;
                    continue;
                }

                var isClosingTag = i + 1 < line.Length && line[i + 1] == '/';
                var nameStart = isClosingTag ? i + 2 : i + 1;
                var nameEnd = nameStart;
                while (nameEnd < line.Length && !char.IsWhiteSpace(line[nameEnd]) && line[nameEnd] is not '>' and not '/')
                {
                    nameEnd++;
                }

                var tagName = line[nameStart..nameEnd];
                var openQuote = '\0';
                var tagCloseIdx = FindTagClose(line, nameEnd, ref openQuote);
                if (tagCloseIdx < 0)
                {
                    // Multi-line opening tag
                    return (delta, !isClosingTag, tagName, openQuote, false, false, null);
                }

                var isSelfClosing = tagCloseIdx > i && line[tagCloseIdx - 1] == '/';
                if (isClosingTag)
                {
                    delta--;
                }
                else if (!isSelfClosing && tagName.Length > 0)
                {
                    var isVoid = isHtml && s_htmlVoidTags.Contains(tagName);
                    if (!isVoid)
                    {
                        delta++;

                        if (isHtml && s_htmlRawTextTags.Contains(tagName))
                        {
                            var rawClose = $"</{tagName}";
                            var rawCloseIdx = line.IndexOf(rawClose, tagCloseIdx + 1, StringComparison.OrdinalIgnoreCase);
                            if (rawCloseIdx < 0)
                            {
                                return (delta, false, string.Empty, '\0', false, false, tagName);
                            }
                        }
                    }
                }

                i = tagCloseIdx + 1;
            }

            return (delta, false, string.Empty, '\0', false, false, null);
        }

        private static int FindTagClose(string line, int startIndex, ref char inQuote)
        {
            for (var i = startIndex; i < line.Length; i++)
            {
                var ch = line[i];
                if (inQuote != '\0')
                {
                    if (ch == inQuote)
                    {
                        inQuote = '\0';
                    }

                    continue;
                }

                if (ch is '"' or '\'')
                {
                    inQuote = ch;
                }
                else if (ch == '>')
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
