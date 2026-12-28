// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License. See License.txt in the project root for license information.

#nullable disable

using System.IO;
using Microsoft.Css.Parser.Parser;
using Microsoft.Css.Parser.Text;
using Microsoft.Css.Parser.Tokens;
using Microsoft.Css.Parser.TreeItems;

namespace Microsoft.Css.Parser.Test
{
    internal static class Helpers
    {
        internal static string GetFixtureDirectory(string folder)
            => Path.Combine(AppContext.BaseDirectory, "CssParserFiles", folder);

        // The upstream token baselines record lengths for CRLF input.
        internal static string ReadFixture(string path)
            => File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

        static public TokenList MakeTokens(string text)
        {
            return MakeTokens(new StringTextProvider(text));
        }

        static public TokenList MakeTokens(ITextProvider textProvider)
        {
            CssTokenizer tokenizer = new CssTokenizer();
            TokenList tokens = tokenizer.Tokenize(textProvider, 0, textProvider.Length, keepWhiteSpace: false);
            return tokens;
        }

        static public TokenStream MakeTokenStream(string text)
        {
            return new TokenStream(MakeTokens(text));
        }

        static public TokenStream MakeTokenStream(ITextProvider textProvider)
        {
            return new TokenStream(MakeTokens(textProvider));
        }

        static public StyleSheet MakeStyleSheet(string text)
        {
            CssParser parser = new CssParser();
            return parser.Parse(text, insertComments: true);
        }
    }
}
