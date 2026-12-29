// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

namespace Microsoft.CodeAnalysis.Tools.Formatters
{
    internal enum BraceLanguageKind
    {
        Css,
        Scss,
        Script,
    }

    /// <summary>
    /// Formats CSS (.css), SCSS (.scss), JavaScript (.js, .jsx, .mjs, .cjs), and TypeScript (.ts, .tsx, .mts, .cts)
    /// documents according to .editorconfig indentation settings.
    /// </summary>
    internal sealed class BraceLanguageDocumentFormatter : DocumentFormatter
    {
        private static readonly HashSet<string> s_regexPrecedingKeywords = new(StringComparer.Ordinal)
        {
            "return", "throw", "case", "delete", "void", "typeof",
            "in", "instanceof", "new", "yield", "await", "else", "do", "of"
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
            if (!FormatterUtilities.IsStyleSheetOrScriptDocument(document) ||
                !FormattingOptionsHelper.TryGetIndentUnit(analyzerConfigOptions, out var indentUnit))
            {
                return Task.FromResult(sourceText);
            }

            var languageKind = GetLanguageKind(document.FilePath);
            var lineEnding = FormattingOptionsHelper.GetLineEnding(analyzerConfigOptions, sourceText);

            var formatted = FormatBraceLanguage(sourceText, indentUnit, lineEnding, languageKind, cancellationToken);
            return Task.FromResult(formatted);
        }

        internal static BraceLanguageKind GetLanguageKind(string? filePath)
        {
            if (filePath is null)
            {
                return BraceLanguageKind.Script;
            }

            if (filePath.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            {
                return BraceLanguageKind.Css;
            }

            if (filePath.EndsWith(".scss", StringComparison.OrdinalIgnoreCase))
            {
                return BraceLanguageKind.Scss;
            }

            return BraceLanguageKind.Script;
        }

        internal static SourceText FormatBraceLanguage(
            SourceText sourceText,
            string indentUnit,
            string lineEnding,
            bool isScript,
            CancellationToken cancellationToken)
            => FormatBraceLanguage(
                sourceText,
                indentUnit,
                lineEnding,
                isScript ? BraceLanguageKind.Script : BraceLanguageKind.Scss,
                cancellationToken);

        internal static SourceText FormatBraceLanguage(
            SourceText sourceText,
            string indentUnit,
            string lineEnding,
            BraceLanguageKind languageKind,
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
            var indentStack = new Stack<(int contribution, int lineIndex, int actualLineIndent)>();
            var switchCaseIndents = new Stack<int>();
            var templateBraceDepths = new Stack<int>();
            var inBlockComment = false;
            var previousWasBlank = false;
            var wroteAnyLine = false;
            var previousTrimmed = string.Empty;

            for (var i = 0; i < contentLineCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var rawLine = sourceText.Lines[i].ToString();
                var wasInTemplateText = IsInTemplateText(templateBraceDepths);
                var trimmedEnd = rawLine.TrimEnd(' ', '\t');
                var trimmed = trimmedEnd.TrimStart(' ', '\t');

                if (wasInTemplateText)
                {
                    // Preserve template literal lines verbatim (including blank lines and trailing spaces)
                    sb.Append(rawLine);
                    ScanLine(
                        trimmed,
                        i,
                        languageKind,
                        previousTrimmed,
                        rawLine,
                        indentUnit,
                        0,
                        isCaseLabel: false,
                        switchCaseIndents,
                        ref inBlockComment,
                        templateBraceDepths,
                        indentStack,
                        ref depth);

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

                if (inBlockComment)
                {
                    var prefix = FormattingOptionsHelper.RepeatIndent(indentUnit, depth);
                    sb.Append(prefix);
                    if (trimmed.StartsWith('*'))
                    {
                        sb.Append(' ');
                    }

                    sb.Append(trimmed);

                    ScanLine(
                        trimmed,
                        i,
                        languageKind,
                        previousTrimmed,
                        rawLine,
                        indentUnit,
                        0,
                        isCaseLabel: false,
                        switchCaseIndents,
                        ref inBlockComment,
                        templateBraceDepths,
                        indentStack,
                        ref depth);

                    if (i < contentLineCount - 1 || hasTrailingNewline)
                    {
                        sb.Append(lineEnding);
                    }

                    wroteAnyLine = true;
                    previousTrimmed = trimmed;
                    continue;
                }

                var depthBeforeLine = depth;
                var existingIndent = GetLeadingWhitespace(rawLine);
                var existingIndentLevel = GetIndentLevel(existingIndent, indentUnit);
                var isCaseLabel = languageKind == BraceLanguageKind.Script && IsSwitchCaseLabel(trimmed);
                var (leadingDepthReduction, poppedOpenerIndent, actualLineIndent) = ScanLine(
                    trimmed,
                    i,
                    languageKind,
                    previousTrimmed,
                    existingIndent,
                    indentUnit,
                    existingIndentLevel,
                    isCaseLabel,
                    switchCaseIndents,
                    ref inBlockComment,
                    templateBraceDepths,
                    indentStack,
                    ref depth);

                // If this line opened a multi-line template literal, preserve trailing spaces on the opening line.
                var endsInTemplateText = IsInTemplateText(templateBraceDepths);
                var lineBody = endsInTemplateText ? rawLine.TrimStart(' ', '\t') : trimmed;

                if (ShouldPreserveRelativeIndent(languageKind, previousTrimmed, trimmed, existingIndent, indentUnit, actualLineIndent))
                {
                    sb.Append(existingIndent);
                    sb.Append(lineBody);
                }
                else
                {
                    sb.Append(FormattingOptionsHelper.RepeatIndent(indentUnit, actualLineIndent));
                    sb.Append(lineBody);
                }

                if (i < contentLineCount - 1 || hasTrailingNewline)
                {
                    sb.Append(lineEnding);
                }

                wroteAnyLine = true;
                previousTrimmed = trimmed;
            }

            var newText = sb.ToString();
            if (string.Equals(newText, sourceText.ToString(), StringComparison.Ordinal))
            {
                return sourceText;
            }

            return SourceText.From(newText, sourceText.Encoding, sourceText.ChecksumAlgorithm);
        }

        private static bool IsInTemplateText(Stack<int> templateBraceDepths)
            => templateBraceDepths.Count > 0 && templateBraceDepths.Peek() == 0;

        private static string GetLeadingWhitespace(string rawLine)
        {
            var len = 0;
            while (len < rawLine.Length && rawLine[len] is ' ' or '\t')
            {
                len++;
            }

            return len == 0 ? string.Empty : rawLine[..len];
        }

        private static int GetIndentLevel(string existingIndent, string indentUnit)
        {
            if (existingIndent.Length == 0)
            {
                return 0;
            }

            var indentUnitWidth = indentUnit == "\t" ? 4 : indentUnit.Length;
            var columns = 0;
            foreach (var ch in existingIndent)
            {
                columns += ch == '\t' ? indentUnitWidth : 1;
            }

            return columns / indentUnitWidth;
        }

        private static bool ShouldPreserveRelativeIndent(
            BraceLanguageKind languageKind,
            string previousTrimmed,
            string currentTrimmed,
            string existingIndent,
            string indentUnit,
            int lineIndent)
        {
            if (existingIndent.Length == 0)
            {
                return false;
            }

            var indentUnitWidth = indentUnit == "\t" ? 4 : indentUnit.Length;
            var expectedColumns = lineIndent * indentUnitWidth;
            var existingColumns = 0;
            foreach (var ch in existingIndent)
            {
                existingColumns += ch == '\t' ? indentUnitWidth : 1;
            }

            if (existingColumns <= expectedColumns)
            {
                return false;
            }

            if (languageKind == BraceLanguageKind.Script)
            {
                // Preserve JSX/TSX tag nesting, `{...}` children, case bodies, unbraced control flow, and chained calls
                if (currentTrimmed.StartsWith('<') ||
                    currentTrimmed.StartsWith('.') ||
                    previousTrimmed.StartsWith('<') ||
                    previousTrimmed.EndsWith('>') ||
                    previousTrimmed.EndsWith(':') ||
                    previousTrimmed.EndsWith(')') ||
                    string.Equals(previousTrimmed, "else", StringComparison.Ordinal) ||
                    string.Equals(previousTrimmed, "do", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            else
            {
                // Preserve multi-line CSS/SCSS property values
                if (previousTrimmed.Contains(':', StringComparison.Ordinal) &&
                    !previousTrimmed.EndsWith(';') &&
                    !previousTrimmed.EndsWith('{'))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSwitchCaseLabel(string trimmed)
        {
            if (trimmed.StartsWith("case", StringComparison.Ordinal) &&
                trimmed.Length > 4 &&
                (char.IsWhiteSpace(trimmed[4]) || trimmed[4] == '(') &&
                trimmed.EndsWith(':'))
            {
                return true;
            }

            return trimmed.StartsWith("default", StringComparison.Ordinal) &&
                   trimmed.EndsWith(':') &&
                   trimmed[7..^1].Trim().Length == 0;
        }

        private static (int leadingDepthReduction, int poppedOpenerIndent, int actualLineIndent) ScanLine(
            string line,
            int lineIndex,
            BraceLanguageKind languageKind,
            string previousTrimmed,
            string existingIndent,
            string indentUnit,
            int existingIndentLevel,
            bool isCaseLabel,
            Stack<int> switchCaseIndents,
            ref bool inBlockComment,
            Stack<int> templateBraceDepths,
            Stack<(int contribution, int lineIndex, int actualLineIndent)> indentStack,
            ref int depth)
        {
            var isScript = languageKind == BraceLanguageKind.Script;
            var supportsLineComments = languageKind != BraceLanguageKind.Css;
            var leadingDepthReduction = 0;
            var poppedOpenerIndent = -1;
            var depthBeforeLine = depth;
            var readingLeadingClosers = !inBlockComment && !IsInTemplateText(templateBraceDepths);
            var lineAddedIndent = false;
            var actualLineIndentComputed = false;
            var actualLineIndent = depthBeforeLine;
            var inSingleQuote = false;
            var inDoubleQuote = false;
            var inRegex = false;
            var regexCharClass = false;
            var canStartRegex = true;

            int ComputeActualLineIndent()
            {
                var baseIndent = poppedOpenerIndent >= 0
                    ? poppedOpenerIndent
                    : Math.Max(0, depthBeforeLine - leadingDepthReduction);

                while (switchCaseIndents.Count > 0 && baseIndent < switchCaseIndents.Peek())
                {
                    switchCaseIndents.Pop();
                }

                if (isCaseLabel)
                {
                    if (switchCaseIndents.Count == 0 || switchCaseIndents.Peek() < baseIndent)
                    {
                        switchCaseIndents.Push(baseIndent);
                    }

                    return baseIndent;
                }

                if (poppedOpenerIndent < 0 &&
                    switchCaseIndents.Count > 0 &&
                    baseIndent >= switchCaseIndents.Peek())
                {
                    baseIndent++;
                }

                if (ShouldPreserveRelativeIndent(languageKind, previousTrimmed, line, existingIndent, indentUnit, baseIndent))
                {
                    return Math.Max(baseIndent, existingIndentLevel);
                }

                return baseIndent;
            }

            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];

                if (inBlockComment)
                {
                    if (ch == '*' && i + 1 < line.Length && line[i + 1] == '/')
                    {
                        inBlockComment = false;
                        i++;
                    }

                    continue;
                }

                if (IsInTemplateText(templateBraceDepths))
                {
                    if (ch == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (ch == '$' && i + 1 < line.Length && line[i + 1] == '{')
                    {
                        // Enter expression mode inside ${...}
                        templateBraceDepths.Push(1);
                        canStartRegex = true;
                        i++;
                        continue;
                    }

                    if (ch == '`')
                    {
                        templateBraceDepths.Pop();
                        canStartRegex = false;
                    }

                    continue;
                }

                if (inSingleQuote)
                {
                    if (ch == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (ch == '\'')
                    {
                        inSingleQuote = false;
                        canStartRegex = false;
                    }

                    continue;
                }

                if (inDoubleQuote)
                {
                    if (ch == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (ch == '"')
                    {
                        inDoubleQuote = false;
                        canStartRegex = false;
                    }

                    continue;
                }

                if (inRegex)
                {
                    if (ch == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (ch == '[')
                    {
                        regexCharClass = true;
                    }
                    else if (ch == ']')
                    {
                        regexCharClass = false;
                    }
                    else if (ch == '/' && !regexCharClass)
                    {
                        inRegex = false;
                        canStartRegex = false;
                    }

                    continue;
                }

                if (readingLeadingClosers)
                {
                    if (ch is '}' or ']' or ')')
                    {
                        if (ch == '}' && templateBraceDepths.Count > 0 && templateBraceDepths.Peek() > 0)
                        {
                            var remaining = templateBraceDepths.Pop() - 1;
                            if (remaining > 0)
                            {
                                templateBraceDepths.Push(remaining);
                            }

                            canStartRegex = false;
                            continue;
                        }

                        if (indentStack.Count > 0)
                        {
                            var (popped, openLine, openerActualIndent) = indentStack.Pop();
                            depth = Math.Max(0, depth - popped);
                            leadingDepthReduction += popped;
                            poppedOpenerIndent = openerActualIndent;
                            if (popped == 1 && openLine == lineIndex)
                            {
                                lineAddedIndent = false;
                            }
                        }

                        canStartRegex = false;
                        continue;
                    }

                    if (char.IsWhiteSpace(ch))
                    {
                        continue;
                    }

                    readingLeadingClosers = false;
                    actualLineIndent = ComputeActualLineIndent();
                    actualLineIndentComputed = true;
                }

                if (!actualLineIndentComputed && !inBlockComment && !IsInTemplateText(templateBraceDepths))
                {
                    actualLineIndent = ComputeActualLineIndent();
                    actualLineIndentComputed = true;
                }

                // CSS/SCSS url(...) — skip contents so unquoted https:// is not treated as a comment
                if (!isScript &&
                    (ch == 'u' || ch == 'U') &&
                    line.AsSpan(i).StartsWith("url(", StringComparison.OrdinalIgnoreCase) &&
                    (i == 0 || !IsIdentifierChar(line[i - 1])))
                {
                    var urlEnd = FindUrlClose(line, i + 4);
                    if (urlEnd >= 0)
                    {
                        i = urlEnd;
                        continue;
                    }
                }

                // Line comment (not valid in plain CSS)
                if (supportsLineComments && ch == '/' && i + 1 < line.Length && line[i + 1] == '/')
                {
                    break;
                }

                // Block comment start
                if (ch == '/' && i + 1 < line.Length && line[i + 1] == '*')
                {
                    inBlockComment = true;
                    i++;
                    continue;
                }

                // Regex literal in JS/TS
                if (isScript && ch == '<' && i + 1 < line.Length && line[i + 1] == '/')
                {
                    // Closing JSX/TSX tag `</...>` must not start a regex literal
                    canStartRegex = false;
                    i++;
                    continue;
                }

                if (isScript && ch == '/' && canStartRegex)
                {
                    inRegex = true;
                    regexCharClass = false;
                    continue;
                }

                if (ch == '\'')
                {
                    inSingleQuote = true;
                    continue;
                }

                if (ch == '"')
                {
                    inDoubleQuote = true;
                    continue;
                }

                if (isScript && ch == '`')
                {
                    templateBraceDepths.Push(0);
                    continue;
                }

                if (ch is '{' or '[' or '(')
                {
                    if (ch == '{' && templateBraceDepths.Count > 0 && templateBraceDepths.Peek() > 0)
                    {
                        templateBraceDepths.Push(templateBraceDepths.Pop() + 1);
                        canStartRegex = true;
                        continue;
                    }

                    var contribution = lineAddedIndent ? 0 : 1;
                    indentStack.Push((contribution, lineIndex, actualLineIndent));
                    depth += contribution;
                    lineAddedIndent = true;
                    canStartRegex = true;
                }
                else if (ch is '}' or ']' or ')')
                {
                    if (ch == '}' && templateBraceDepths.Count > 0 && templateBraceDepths.Peek() > 0)
                    {
                        var remaining = templateBraceDepths.Pop() - 1;
                        if (remaining > 0)
                        {
                            templateBraceDepths.Push(remaining);
                        }

                        canStartRegex = false;
                        continue;
                    }

                    if (indentStack.Count > 0)
                    {
                        var (popped, openLine, _) = indentStack.Pop();
                        depth = Math.Max(0, depth - popped);
                        if (popped == 1 && openLine == lineIndex)
                        {
                            lineAddedIndent = false;
                        }
                    }

                    canStartRegex = false;
                }
                else if (isScript && IsIdentifierStart(ch))
                {
                    var end = i + 1;
                    while (end < line.Length && IsIdentifierChar(line[end]))
                    {
                        end++;
                    }

                    var ident = line[i..end];
                    canStartRegex = s_regexPrecedingKeywords.Contains(ident);
                    i = end - 1;
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    canStartRegex = ch is '=' or ',' or ':' or ';' or '!' or '&' or '|' or '?' or '+' or '-' or '*' or '%' or '<' or '>' or '~' or '^';
                }
            }

            if (!actualLineIndentComputed)
            {
                actualLineIndent = ComputeActualLineIndent();
            }

            return (leadingDepthReduction, poppedOpenerIndent, actualLineIndent);
        }

        private static bool IsIdentifierStart(char ch)
            => char.IsLetter(ch) || ch is '_' or '$';

        private static bool IsIdentifierChar(char ch)
            => char.IsLetterOrDigit(ch) || ch is '_' or '$';

        private static int FindUrlClose(string line, int startIndex)
        {
            var quote = '\0';
            for (var i = startIndex; i < line.Length; i++)
            {
                var ch = line[i];
                if (quote != '\0')
                {
                    if (ch == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (ch == quote)
                    {
                        quote = '\0';
                    }

                    continue;
                }

                if (ch is '\'' or '"')
                {
                    quote = ch;
                }
                else if (ch == ')')
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
