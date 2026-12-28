// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License. See License.txt in the project root for license information.

#nullable disable

using System.IO;
using Microsoft.Css.Parser.Test;
using Microsoft.Css.Parser.Text;
using Microsoft.Css.Parser.Tokens;
using Microsoft.Css.Parser.TreeItems;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.Css.Parser.Parser;

[TestClass]
public class ParseFilesTest
{
    [TestMethod]
    [DataRow("001")]
    [DataRow("090")]
    public void ParseFiles(string folder)
    {
        string[] files = Directory.GetFiles(Helpers.GetFixtureDirectory(folder), "*.css");
        Assert.IsNotEmpty(files);

        foreach (string file in files)
        {
            string text = Helpers.ReadFixture(file);
            StyleSheet stylesheet = Helpers.MakeStyleSheet(text);
            string actual = new DebugWriter().Serialize(new StringTextProvider(text), stylesheet);
            string expected = Helpers.ReadFixture(file + ".tree");

            Assert.AreEqual(expected.TrimEnd(' ', '\r', '\n', '\t'), actual.TrimEnd(' ', '\r', '\n', '\t'), file);
        }
    }

    [TestMethod]
    public void Stylesheet_ParseNestedTest()
    {
        string text = "@media print { .a { color:red; } }";
        ITextProvider tp = new StringTextProvider(text);
        TokenStream tokens = Helpers.MakeTokenStream(tp);
        tokens.Position = 3;

        StyleSheet s = new StyleSheet
        {
            IsNestedBlock = true
        };

        Assert.IsTrue(s.Parse(new ItemFactory(tp, null), tp, tokens));
        Assert.AreEqual(34, s.AfterEnd);
        Assert.IsInstanceOfType<TokenItem>(s.Children[0]);
        Assert.IsInstanceOfType<RuleSet>(s.Children[1]);
        Assert.IsInstanceOfType<TokenItem>(s.Children[2]);
        Assert.IsNotNull(s.OpenCurlyBrace);
        Assert.IsNotNull(s.CloseCurlyBrace);
    }

    [TestMethod]
    public void Stylesheet_ParseNotNestedTest()
    {
        string text = ".foo } { } {";
        StyleSheet s = Helpers.MakeStyleSheet(text);

        Assert.IsNull(s.OpenCurlyBrace);
        Assert.IsNull(s.CloseCurlyBrace);
    }
}
