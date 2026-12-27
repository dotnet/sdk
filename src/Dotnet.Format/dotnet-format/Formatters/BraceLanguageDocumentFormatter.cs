// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

namespace Microsoft.CodeAnalysis.Tools.Formatters
{
    /// <summary>
    /// Formats CSS (.css), SCSS (.scss), JavaScript (.js, .jsx, .mjs, .cjs), and TypeScript (.ts, .tsx, .mts, .cts)
    /// documents according to .editorconfig indentation settings.
    /// </summary>
    internal sealed class BraceLanguageDocumentFormatter : DocumentFormatter
    {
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
            if (!FormatterUtilities.IsStyleSheetOrScriptDocument(document))
            {
                return Task.FromResult(sourceText);
            }

            var isScript = FormatterUtilities.IsScriptDocument(document);
            var indentUnit = FormattingOptionsHelper.GetIndentUnit(analyzerConfigOptions);
            var lineEnding = FormattingOptionsHelper.GetLineEnding(analyzerConfigOptions, sourceText);

            var formatted = FormatBraceLanguage(sourceText, indentUnit, lineEnding, isScript, cancellationToken);
            return Task.FromResult(formatted);
        }

        internal static SourceText FormatBraceLanguage(
            SourceText sourceText,
            string indentUnit,
            string lineEnding,
            bool isScript,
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
            var indentStack = new Stack<int>();
            var inBlockComment = false;
            var inTemplateLiteral = false;
            var previousWasBlank = false;
            var wroteAnyLine = false;

            for (var i = 0; i < contentLineCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var rawLine = sourceText.Lines[i].ToString();
                var trimmedEnd = rawLine.TrimEnd(' ', '\t');
                var trimmed = trimmedEnd.TrimStart(' ', '\t');

                if (trimmed.Length == 0)
                {
                    if (inTemplateLiteral)
                    {
                        sb.Append(lineEnding);
                        wroteAnyLine = true;
                    }
                    else if (wroteAnyLine && !previousWasBlank)
                    {
                        sb.Append(lineEnding);
                        previousWasBlank = true;
                    }

                    continue;
                }

                previousWasBlank = false;

                if (inTemplateLiteral)
                {
                    // Preserve exact content inside multi-line template literals
                    sb.Append(trimmedEnd);
                    (inBlockComment, inTemplateLiteral, _) = ScanLine(trimmed, isScript, inBlockComment, inTemplateLiteral, indentStack, ref depth);

                    if (i < contentLineCount - 1 || hasTrailingNewline)
                    {
                        sb.Append(lineEnding);
                    }

                    wroteAnyLine = true;
                    continue;
                }

                if (inBlockComment)
                {
                    var prefix = FormattingOptionsHelper.RepeatIndent(indentUnit, depth);
                    sb.Append(prefix);
                    if (trimmed.StartsWith('*'))
                    {
                        sb.Append(' ');
                    }

                    sb.Append(trimmed);

                    (inBlockComment, inTemplateLiteral, _) = ScanLine(trimmed, isScript, inBlockComment, inTemplateLiteral, indentStack, ref depth);

                    if (i < contentLineCount - 1 || hasTrailingNewline)
                    {
                        sb.Append(lineEnding);
                    }

                    wroteAnyLine = true;
                    continue;
                }

                var depthBeforeLine = depth;
                (inBlockComment, inTemplateLiteral, var leadingDepthReduction) =
                    ScanLine(trimmed, isScript, inBlockComment, inTemplateLiteral, indentStack, ref depth);
                var lineIndent = Math.Max(0, depthBeforeLine - leadingDepthReduction);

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

        private static (bool inBlockComment, bool inTemplateLiteral, int leadingDepthReduction) ScanLine(
            string line,
            bool isScript,
            bool inBlockComment,
            bool inTemplateLiteral,
            Stack<int> indentStack,
            ref int depth)
        {
            var leadingDepthReduction = 0;
            var readingLeadingClosers = !inBlockComment && !inTemplateLiteral;
            var lineAddedIndent = false;
            var inSingleQuote = false;
            var inDoubleQuote = false;
            var inRegex = false;
            var regexCharClass = false;
            var canStartRegex = true;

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

                if (inTemplateLiteral)
                {
                    if (ch == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (ch == '`')
                    {
                        inTemplateLiteral = false;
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
                        var popped = indentStack.Count > 0 ? indentStack.Pop() : 0;
                        depth = Math.Max(0, depth - popped);
                        leadingDepthReduction += popped;
                        canStartRegex = false;
                        continue;
                    }

                    if (char.IsWhiteSpace(ch))
                    {
                        continue;
                    }

                    readingLeadingClosers = false;
                }

                // Line comment
                if (ch == '/' && i + 1 < line.Length && line[i + 1] == '/')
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
                    inTemplateLiteral = true;
                    continue;
                }

                if (ch is '{' or '[' or '(')
                {
                    var contribution = lineAddedIndent ? 0 : 1;
                    indentStack.Push(contribution);
                    depth += contribution;
                    lineAddedIndent = true;
                    canStartRegex = true;
                }
                else if (ch is '}' or ']' or ')')
                {
                    var popped = indentStack.Count > 0 ? indentStack.Pop() : 0;
                    depth = Math.Max(0, depth - popped);
                    if (popped > 0 && indentStack.All(v => v == 0))
                    {
                        lineAddedIndent = false;
                    }

                    canStartRegex = false;
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    canStartRegex = ch is '=' or ',' or ':' or ';' or '!' or '&' or '|' or '?' or '+' or '-' or '*' or '%' or '<' or '>';
                }
            }

            return (inBlockComment, inTemplateLiteral, leadingDepthReduction);
        }
    }
}
