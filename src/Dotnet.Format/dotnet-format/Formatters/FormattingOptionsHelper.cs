// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.CodeAnalysis.Tools.Formatters
{
    internal static class FormattingOptionsHelper
    {
        public static string GetIndentUnit(AnalyzerConfigOptions analyzerConfigOptions, int defaultIndentSize = 4)
        {
            if (analyzerConfigOptions.TryGetValue("indent_style", out var indentStyle) &&
                string.Equals(indentStyle, "tab", StringComparison.OrdinalIgnoreCase))
            {
                return "\t";
            }

            var indentSize = defaultIndentSize;
            if (analyzerConfigOptions.TryGetValue("indent_size", out var indentSizeValue))
            {
                if (string.Equals(indentSizeValue, "tab", StringComparison.OrdinalIgnoreCase))
                {
                    if (analyzerConfigOptions.TryGetValue("tab_width", out var tabWidthValue) &&
                        int.TryParse(tabWidthValue, out var tabWidth) &&
                        tabWidth > 0)
                    {
                        indentSize = tabWidth;
                    }
                }
                else if (int.TryParse(indentSizeValue, out var parsedSize) && parsedSize > 0)
                {
                    indentSize = parsedSize;
                }
            }

            return new string(' ', indentSize);
        }

        public static string GetLineEnding(AnalyzerConfigOptions analyzerConfigOptions, SourceText sourceText)
        {
            if (EndOfLineFormatter.TryGetEndOfLine(analyzerConfigOptions, out var endOfLine))
            {
                return endOfLine;
            }

            foreach (var line in sourceText.Lines)
            {
                var breakLength = line.EndIncludingLineBreak - line.End;
                if (breakLength > 0)
                {
                    return sourceText.ToString(new TextSpan(line.End, breakLength));
                }
            }

            return Environment.NewLine;
        }

        public static string RepeatIndent(string indentUnit, int level)
        {
            if (level <= 0)
            {
                return string.Empty;
            }

            if (indentUnit.Length == 1)
            {
                return new string(indentUnit[0], level);
            }

            var sb = new StringBuilder(indentUnit.Length * level);
            for (var i = 0; i < level; i++)
            {
                sb.Append(indentUnit);
            }

            return sb.ToString();
        }
    }
}
