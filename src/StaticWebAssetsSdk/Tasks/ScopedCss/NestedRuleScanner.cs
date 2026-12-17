// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.StaticWebAssets.Tasks;

internal static class NestedRuleScanner
{
    private enum BlockKind { RuleList, Style, Ignored }

    // Top-level selectors belong to style rules outside any other style rule, including those inside
    // grouping at-rules such as @media. Nested selectors record the selector range of their enclosing rule.
    public static List<(int Start, int End, (int Start, int End) Parent)> FindSelectors(
        string text,
        out List<(int Start, int End)> topLevelSelectors)
    {
        List<(int Start, int End, (int Start, int End) Parent)> selectors = [];
        topLevelSelectors = [];
        var parents = new Stack<(BlockKind Block, bool InCustomProperty, (int Start, int End) Rule)>();
        var block = BlockKind.RuleList;
        var inCustomProperty = false;
        (int Start, int End) rule = (-1, -1);
        var start = -1;
        var parentheses = 0;
        var brackets = 0;

        for (var position = 0; position < text.Length; position++)
        {
            var character = text[position];
            if (character == '/' && position + 1 < text.Length && text[position + 1] == '*')
            {
                var end = text.IndexOf("*/", position + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    break;
                }

                position = end + 1;
                continue;
            }

            if (IsWhitespace(character))
            {
                continue;
            }

            var tokenStart = position;
            switch (character)
            {
                case '\\':
                    position = SkipEscape(text, position + 1, out _) - 1;
                    break;
                case '\'' or '"':
                    position = SkipString(text, position, character);
                    break;
                // Brackets inside an unquoted url() are part of the URL, not a selector.
                case '(' when brackets == 0:
                    parentheses++;
                    break;
                case ')' when parentheses > 0:
                    parentheses--;
                    break;
                case '[' when parentheses == 0:
                    brackets++;
                    break;
                case ']' when brackets > 0:
                    brackets--;
                    break;
                case ';' when parentheses == 0 && brackets == 0:
                    inCustomProperty = false;
                    start = -1;
                    continue;
                case '}' when parentheses == 0 && brackets == 0:
                    (block, inCustomProperty, rule) = parents.Count > 0 ? parents.Pop() : (BlockKind.RuleList, false, (-1, -1));
                    start = -1;
                    continue;
                case '{' when parentheses == 0 && brackets == 0:
                    inCustomProperty |= block != BlockKind.Ignored && IsCustomProperty(text, start, position);
                    parents.Push((block, inCustomProperty, rule));
                    if (block == BlockKind.Ignored || inCustomProperty)
                    {
                        block = BlockKind.Ignored;
                    }
                    else if (start >= 0 && text[start] == '@')
                    {
                        if (IsKeyframes(text, start + 1, position))
                        {
                            block = BlockKind.Ignored;
                        }
                    }
                    else if (start >= 0)
                    {
                        if (block == BlockKind.Style)
                        {
                            selectors.Add((start, position, rule));
                        }
                        else
                        {
                            topLevelSelectors.Add((start, position));
                        }

                        block = BlockKind.Style;
                        rule = (start, position);
                    }

                    inCustomProperty = false;
                    start = -1;
                    continue;
            }

            if (start < 0)
            {
                start = tokenStart;
            }
        }

        return selectors;
    }

    public static bool ContainsPosition(List<(int Start, int End)> selectors, int position)
    {
        var low = 0;
        var high = selectors.Count - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var selector = selectors[middle];
            if (position < selector.Start)
            {
                high = middle - 1;
            }
            else if (position > selector.End)
            {
                low = middle + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    private static int SkipString(string text, int start, char quote)
    {
        for (var position = start + 1; position < text.Length; position++)
        {
            switch (text[position])
            {
                case '\\':
                    position = SkipEscape(text, position + 1, out _) - 1;
                    break;
                case '\r' or '\n' or '\f':
                    return position - 1;
                case var character when character == quote:
                    return position;
            }
        }

        return text.Length - 1;
    }

    private static int SkipEscape(string text, int position, out int value)
    {
        value = 0;
        if (position == text.Length)
        {
            return position;
        }

        var start = position;
        while (position < text.Length && position - start < 6 && Uri.IsHexDigit(text[position]))
        {
            value = (value * 16) + Uri.FromHex(text[position++]);
        }

        if (position == start)
        {
            value = text[position];
        }
        else if (position == text.Length || !IsWhitespace(text[position]))
        {
            return position;
        }

        return text[position] == '\r' && position + 1 < text.Length && text[position + 1] == '\n'
            ? position + 2
            : position + 1;
    }

    private static bool IsWhitespace(char character) => character is ' ' or '\t' or '\r' or '\n' or '\f';

    private static bool IsIdentifierCharacter(char character) =>
        character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or >= '\u0080';

    private static bool IsKeyframes(string text, int start, int end)
    {
        var position = start;
        while (position < end && IsIdentifierCharacter(text[position]))
        {
            position++;
        }

        var name = text.AsSpan(start, position - start);
        return name.Equals("keyframes", StringComparison.OrdinalIgnoreCase)
            || name.Equals("-webkit-keyframes", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCustomProperty(string text, int start, int end)
    {
        if (start < 0 || text[start] is not ('-' or '\\'))
        {
            return false;
        }

        var position = start;
        for (var i = 0; i < 2; i++)
        {
            if (!TryReadIdentifierCharacter(text, ref position, end, out var value) || value != '-')
            {
                return false;
            }
        }

        while (TryReadIdentifierCharacter(text, ref position, end, out _))
        {
        }

        while (position < end)
        {
            if (IsWhitespace(text[position]))
            {
                position++;
            }
            else if (text[position] == '/' && position + 1 < end && text[position + 1] == '*')
            {
                var commentEnd = text.IndexOf("*/", position + 2, end - position - 2, StringComparison.Ordinal);
                if (commentEnd < 0)
                {
                    return false;
                }

                position = commentEnd + 2;
            }
            else
            {
                return text[position] == ':';
            }
        }

        return false;
    }

    private static bool TryReadIdentifierCharacter(string text, ref int position, int end, out int value)
    {
        value = 0;
        if (position >= end)
        {
            return false;
        }

        var character = text[position];
        if (IsIdentifierCharacter(character))
        {
            value = character;
            position++;
            return true;
        }

        if (character == '\\' && position + 1 < end && text[position + 1] is not ('\r' or '\n' or '\f'))
        {
            position = SkipEscape(text, position + 1, out value);
            return true;
        }

        return false;
    }
}
