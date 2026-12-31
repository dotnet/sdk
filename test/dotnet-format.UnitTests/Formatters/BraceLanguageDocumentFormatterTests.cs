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

        [TestMethod]
        public void PreservesNestedIfBlocksAndRegexAfterReturn()
        {
            var input = """
function f(x, s) {
    if (x) {
        return /[{]/.test(s);
    }
    return false;
}
""";

            var result = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                SourceText.From(input),
                indentUnit: "    ",
                lineEnding: "\n",
                BraceLanguageKind.Script,
                TestContext.CancellationToken);

            Assert.AreEqual(input, result.ToString());
        }

        [TestMethod]
        public void PreservesCssUrlWithDoubleSlash()
        {
            var input = """
.hero {
  background: url(https://example.com/a.png);
  color: #111;
}
.next {
  margin: 0;
}
""";

            var result = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                SourceText.From(input),
                indentUnit: "  ",
                lineEnding: "\n",
                BraceLanguageKind.Css,
                TestContext.CancellationToken);

            Assert.AreEqual(input, result.ToString());
        }

        [TestMethod]
        public void PreservesNestedTemplateLiteralsAndTrailingSpaces()
        {
            var input = "const html = `   \n  <ul>\n    ${items.map(i => `<li>${i}</li>`).join('')}\n  </ul>  \n`;\nconst after = 1;\n";

            var result = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                SourceText.From(input),
                indentUnit: "  ",
                lineEnding: "\n",
                BraceLanguageKind.Script,
                TestContext.CancellationToken);

            Assert.AreEqual(input, result.ToString());
        }

        [TestMethod]
        public void PreservesWellFormattedJsxSwitchCaseUnbracedIfAndChains()
        {
            var input = """
function render(items, flag) {
  if (flag)
    return null;
  switch (items.length) {
    case 1:
      return (
        <div>
          <span>One</span>
        </div>
      );
    default:
      return fetch('/api')
        .then(r => r.json());
  }
}
""";

            var result = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                SourceText.From(input),
                indentUnit: "  ",
                lineEnding: "\n",
                BraceLanguageKind.Script,
                TestContext.CancellationToken);

            Assert.AreEqual(input, result.ToString());
        }

        [TestMethod]
        public async Task FolderWorkspaceSkipsNodeModulesAndMinifiedFiles()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"dotnet-format-skip-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path.Combine(tempDir, "node_modules", "pkg"));
            Directory.CreateDirectory(Path.Combine(tempDir, "wwwroot", "lib"));
            try
            {
                await File.WriteAllTextAsync(
                    Path.Combine(tempDir, ".editorconfig"),
                    """
                    root = true

                    [*.{js,css}]
                    indent_style = space
                    indent_size = 2
                    """,
                    TestContext.CancellationToken);

                var vendorJs = Path.Combine(tempDir, "node_modules", "pkg", "index.js");
                var originalVendor = "function a() {\nreturn 1;\n}\n";
                await File.WriteAllTextAsync(vendorJs, originalVendor, TestContext.CancellationToken);

                var libCss = Path.Combine(tempDir, "wwwroot", "lib", "site.css");
                var originalLib = "body {\nmargin: 0;\n}\n";
                await File.WriteAllTextAsync(libCss, originalLib, TestContext.CancellationToken);

                var minJs = Path.Combine(tempDir, "app.min.js");
                var originalMin = "function b(){\nreturn 2;\n}\n";
                await File.WriteAllTextAsync(minJs, originalMin, TestContext.CancellationToken);

                var appJs = Path.Combine(tempDir, "app.js");
                await File.WriteAllTextAsync(appJs, "function c() {\nreturn 3;\n}\n", TestContext.CancellationToken);

                var options = FormatOptions.Instance with
                {
                    WorkspaceFilePath = tempDir,
                    WorkspaceType = WorkspaceType.Folder,
                    FixCategory = FixCategory.Whitespace,
                    SaveFormattedFiles = true,
                };

                var result = await CodeFormatter.FormatWorkspaceAsync(options, NullLogger.Instance, TestContext.CancellationToken);

                Assert.AreEqual(0, result.ExitCode);
                Assert.AreEqual(1, result.FilesFormatted);
                Assert.AreEqual(originalVendor, await File.ReadAllTextAsync(vendorJs, TestContext.CancellationToken));
                Assert.AreEqual(originalLib, await File.ReadAllTextAsync(libCss, TestContext.CancellationToken));
                Assert.AreEqual(originalMin, await File.ReadAllTextAsync(minJs, TestContext.CancellationToken));
                Assert.AreEqual("function c() {\n  return 3;\n}\n", await File.ReadAllTextAsync(appJs, TestContext.CancellationToken));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void NarrowingIndentIsIdempotentAndAlignsCallbackClosers()
        {
            var input = """
function f(x) {
    if (x) {
        return 1;
    }
}
setTimeout(() => {
    doWork();
}, 100);
""";

            var expected = """
function f(x) {
  if (x) {
    return 1;
  }
}
setTimeout(() => {
  doWork();
}, 100);
""";

            var firstPass = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                SourceText.From(input),
                indentUnit: "  ",
                lineEnding: "\n",
                BraceLanguageKind.Script,
                TestContext.CancellationToken);

            Assert.AreEqual(expected, firstPass.ToString());

            var secondPass = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                firstPass,
                indentUnit: "  ",
                lineEnding: "\n",
                BraceLanguageKind.Script,
                TestContext.CancellationToken);

            Assert.AreEqual(expected, secondPass.ToString());
        }

        [TestMethod]
        public void PreservesJsxClosingTagsAndMultiStatementSwitchCases()
        {
            var input = """
function renderList(items, x) {
  switch (x) {
    case 1:
      run();
      break;
    default:
      return (
        <ul>
          {items.map(item => <li>{item}</li>)}
        </ul>
      );
  }
}
""";

            var result = BraceLanguageDocumentFormatter.FormatBraceLanguage(
                SourceText.From(input),
                indentUnit: "  ",
                lineEnding: "\n",
                BraceLanguageKind.Script,
                TestContext.CancellationToken);

            Assert.AreEqual(input, result.ToString());
        }
    }
}
