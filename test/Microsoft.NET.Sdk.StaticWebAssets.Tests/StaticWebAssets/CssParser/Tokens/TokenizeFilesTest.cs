// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License. See License.txt in the project root for license information.

#nullable disable

using System.Globalization;
using System.IO;
using Microsoft.Css.Parser.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.Css.Parser.Test.Tokens;

[TestClass]
public class TokenizeFilesTest
{
    [TestMethod]
    [DataRow("001")]
    [DataRow("090")]
    public void TokenizeFiles(string folder)
    {
        string[] files = Directory.GetFiles(Helpers.GetFixtureDirectory(folder), "*.css");
        Assert.IsNotEmpty(files);

        foreach (string file in files)
        {
            TokenList actual = Helpers.MakeTokens(Helpers.ReadFixture(file));
            using StreamReader reader = File.OpenText(file + ".tokens");
            reader.ReadLine(); // Skip the column headings.

            int lineNumber = 2;
            foreach (CssToken token in actual)
            {
                string line = reader.ReadLine();
                Assert.IsNotNull(line, $"{file}.tokens:{lineNumber}");
                string[] chunks = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                Assert.AreEqual(chunks[0], token.TokenType.ToString(), $"{file}.tokens:{lineNumber}");

                if (token.TokenType != CssTokenType.EndOfFile)
                {
                    Assert.AreEqual(int.Parse(chunks[1], CultureInfo.InvariantCulture), token.Length, $"{file}.tokens:{lineNumber}");
                }

                lineNumber++;
            }

            Assert.IsNull(reader.ReadLine(), $"{file}.tokens:{lineNumber}");
        }
    }

    internal static void CompareTokenArrays(CssToken[] expected, TokenList actual)
    {
        Assert.AreEqual(expected.Length, actual.Count);

        for (int i = 0; i < actual.Count; i++)
        {
            Assert.AreEqual(expected[i].TokenType, actual[i].TokenType);
            Assert.AreEqual(expected[i].Start, actual[i].Start);
            Assert.AreEqual(expected[i].Length, actual[i].Length);
        }
    }
}
