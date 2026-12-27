// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.Tools.Formatters;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.CodeAnalysis.Tools.Tests.Formatters
{
    [TestClass]
    public class BraceLanguageDocumentFormatterTests
    {
        public TestContext TestContext { get; set; } = null!;
        [TestMethod]
        public void FormatsCssAndScssNesting()
        {
            var input = """
.card {
color: #333;
.title {
font-weight: bold;
}
}
""";

            var expected = """
.card {
  color: #333;
  .title {
    font-weight: bold;
  }
}
""";

            var result = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                SourceText.From(input),
                indentUnit: "  ",
                lineEnding: "\n",
                isScript: false,
                CancellationToken.None);

            Assert.AreEqual(expected, result.ToString());
        }

        [TestMethod]
        public void FormatsTypeScriptAndJavaScriptWithStringsCommentsAndRegex()
        {
            var input = """
export function matchItems(items: string[]) {
const re = /[{}\[\]]/g;
// comment with { brace }
/*
* doc line
*/
return items.filter((item) => {
return re.test(item);
});
}
""";

            var expected = """
export function matchItems(items: string[]) {
    const re = /[{}\[\]]/g;
    // comment with { brace }
    /*
     * doc line
     */
    return items.filter((item) => {
        return re.test(item);
    });
}
""";

            var result = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                SourceText.From(input),
                indentUnit: "    ",
                lineEnding: "\n",
                isScript: true,
                CancellationToken.None);

            Assert.AreEqual(expected, result.ToString());
        }

        [TestMethod]
        public async Task FolderWorkspaceFormatsCssScssJsAndTsFiles()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"dotnet-format-web-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                await File.WriteAllTextAsync(
                    Path.Combine(tempDir, ".editorconfig"),
                    """
                    root = true

                    [*.{css,scss,js,ts}]
                    indent_style = space
                    indent_size = 2
                    """,
                    TestContext.CancellationToken);

                var cssPath = Path.Combine(tempDir, "site.css");
                await File.WriteAllTextAsync(cssPath, "body {\nmargin: 0;\n}\n", TestContext.CancellationToken);

                var scssPath = Path.Combine(tempDir, "theme.scss");
                await File.WriteAllTextAsync(scssPath, "$c: #fff;\n.btn {\ncolor: $c;\n}\n", TestContext.CancellationToken);

                var jsPath = Path.Combine(tempDir, "app.js");
                await File.WriteAllTextAsync(jsPath, "function hi() {\nreturn 1;\n}\n", TestContext.CancellationToken);

                var tsPath = Path.Combine(tempDir, "app.ts");
                await File.WriteAllTextAsync(tsPath, "export interface User {\nname: string;\n}\n", TestContext.CancellationToken);

                var options = FormatOptions.Instance with
                {
                    WorkspaceFilePath = tempDir,
                    WorkspaceType = WorkspaceType.Folder,
                    FixCategory = FixCategory.Whitespace,
                    SaveFormattedFiles = true,
                };

                var result = await CodeFormatter.FormatWorkspaceAsync(options, NullLogger.Instance, TestContext.CancellationToken);

                Assert.AreEqual(0, result.ExitCode);
                Assert.AreEqual(4, result.FilesFormatted);
                Assert.AreEqual("body {\n  margin: 0;\n}\n", await File.ReadAllTextAsync(cssPath, TestContext.CancellationToken));
                Assert.AreEqual("$c: #fff;\n.btn {\n  color: $c;\n}\n", await File.ReadAllTextAsync(scssPath, TestContext.CancellationToken));
                Assert.AreEqual("function hi() {\n  return 1;\n}\n", await File.ReadAllTextAsync(jsPath, TestContext.CancellationToken));
                Assert.AreEqual("export interface User {\n  name: string;\n}\n", await File.ReadAllTextAsync(tsPath, TestContext.CancellationToken));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
