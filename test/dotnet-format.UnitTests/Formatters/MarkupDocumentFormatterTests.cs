// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.Tools.Formatters;
using Microsoft.CodeAnalysis.Tools.Utilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.CodeAnalysis.Tools.Tests.Formatters
{
    [TestClass]
    public class MarkupDocumentFormatterTests
    {
        public TestContext TestContext { get; set; } = null!;
        [TestMethod]
        public void FormatsXamlIndentationAndAttributes()
        {
            var input = """
<Window x:Class="App.MainWindow"
xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
<Grid>
<Button
x:Name="OkButton"
Content="OK" />
</Grid>
</Window>
""";

            var expected = """
<Window x:Class="App.MainWindow"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
    <Grid>
        <Button
            x:Name="OkButton"
            Content="OK" />
    </Grid>
</Window>
""";

            var result = MarkupDocumentFormatter.FormatMarkup(
                SourceText.From(input),
                indentUnit: "    ",
                lineEnding: "\n",
                isHtml: false,
                CancellationToken.None);

            Assert.AreEqual(expected, result.ToString());
        }

        [TestMethod]
        public void FormatsMaui10SimplerXamlWithoutXmlnsDeclarations()
        {
            var input = """
<ContentPage x:Class="MyApp.MainPage"
Title="Home">
<VerticalStackLayout Spacing="12">
<Label
x:Name="GreetingLabel"
Text="Hello, MAUI 10!" />
<MyCustomView />
</VerticalStackLayout>
</ContentPage>
""";

            var expected = """
<ContentPage x:Class="MyApp.MainPage"
    Title="Home">
    <VerticalStackLayout Spacing="12">
        <Label
            x:Name="GreetingLabel"
            Text="Hello, MAUI 10!" />
        <MyCustomView />
    </VerticalStackLayout>
</ContentPage>
""";

            var result = MarkupDocumentFormatter.FormatMarkup(
                SourceText.From(input),
                indentUnit: "    ",
                lineEnding: "\n",
                isHtml: false,
                TestContext.CancellationToken);

            Assert.AreEqual(expected, result.ToString());
        }

        [TestMethod]
        public void FormatsHtmlWithVoidTagsAndRawBlocks()
        {
            var input = """
<!DOCTYPE html>
<html>
<head>
<meta charset="utf-8">
<style>
body { color: red; }
</style>
</head>
<body>
<div>
<p>Hello</p>
<br>
<img src="a.png">
</div>
</body>
</html>
""";

            var expected = """
<!DOCTYPE html>
<html>
  <head>
    <meta charset="utf-8">
    <style>
body { color: red; }
    </style>
  </head>
  <body>
    <div>
      <p>Hello</p>
      <br>
      <img src="a.png">
    </div>
  </body>
</html>
""";

            var result = MarkupDocumentFormatter.FormatMarkup(
                SourceText.From(input),
                indentUnit: "  ",
                lineEnding: "\n",
                isHtml: true,
                CancellationToken.None);

            Assert.AreEqual(expected, result.ToString());
        }

        [TestMethod]
        public async Task FolderWorkspaceFormatsXamlAndHtmlFiles()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"dotnet-format-markup-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                await File.WriteAllTextAsync(
                    Path.Combine(tempDir, ".editorconfig"),
                    """
                    root = true

                    [*.xaml]
                    indent_style = space
                    indent_size = 4

                    [*.html]
                    indent_style = space
                    indent_size = 2
                    """,
                    TestContext.CancellationToken);

                var xamlPath = Path.Combine(tempDir, "MainView.xaml");
                await File.WriteAllTextAsync(
                    xamlPath,
                    "<Grid>\n<TextBlock Text=\"Hi\" />\n</Grid>\n",
                    TestContext.CancellationToken);

                var htmlPath = Path.Combine(tempDir, "index.html");
                await File.WriteAllTextAsync(
                    htmlPath,
                    "<div>\n<span>Hi</span>\n</div>\n",
                    TestContext.CancellationToken);

                var options = FormatOptions.Instance with
                {
                    WorkspaceFilePath = tempDir,
                    WorkspaceType = WorkspaceType.Folder,
                    FixCategory = FixCategory.Whitespace,
                    SaveFormattedFiles = true,
                };

                var result = await CodeFormatter.FormatWorkspaceAsync(options, NullLogger.Instance, TestContext.CancellationToken);

                Assert.AreEqual(0, result.ExitCode);
                Assert.AreEqual(2, result.FilesFormatted);
                Assert.AreEqual("<Grid>\n    <TextBlock Text=\"Hi\" />\n</Grid>\n", await File.ReadAllTextAsync(xamlPath, TestContext.CancellationToken));
                Assert.AreEqual("<div>\n  <span>Hi</span>\n</div>\n", await File.ReadAllTextAsync(htmlPath, TestContext.CancellationToken));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void PreservesMultiLineTagsVoidTagsAndRawTextTags()
        {
            var input = """
<div>
  <a class="x"
    href="/y">Go</a>
  <input type="text"
    name="q">
  <pre
    class="code">
    indented line
last line</pre>
  <textarea>
  keep leading space
</textarea>
  <![CDATA[
    line 1


    line 2
  ]]>
  <!--
    <div class="commented">
      <span>keep structure</span>
    </div>
  -->
</div>
""";

            var result = MarkupDocumentFormatter.FormatMarkup(
                SourceText.From(input),
                indentUnit: "  ",
                lineEnding: "\n",
                isHtml: true,
                TestContext.CancellationToken);

            Assert.AreEqual(input, result.ToString());
        }

        [TestMethod]
        public void PreservesMultiLineXamlTagWithClosingTagOnEndLine()
        {
            var input = """
<Grid>
    <Button
        x:Name="OkButton">Click</Button>
    <TextBlock Text="After" />
</Grid>
""";

            var result = MarkupDocumentFormatter.FormatMarkup(
                SourceText.From(input),
                indentUnit: "    ",
                lineEnding: "\n",
                isHtml: false,
                TestContext.CancellationToken);

            Assert.AreEqual(input, result.ToString());
        }

        [TestMethod]
        public async Task FolderWorkspaceDoesNotFormatMarkupWithoutEditorConfigIndentSetting()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"dotnet-format-markup-optin-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var xamlPath = Path.Combine(tempDir, "MainView.xaml");
                var original = "<Grid>\n<TextBlock Text=\"Hi\" />\n</Grid>\n";
                await File.WriteAllTextAsync(xamlPath, original, TestContext.CancellationToken);

                var options = FormatOptions.Instance with
                {
                    WorkspaceFilePath = tempDir,
                    WorkspaceType = WorkspaceType.Folder,
                    FixCategory = FixCategory.Whitespace,
                    SaveFormattedFiles = true,
                };

                var result = await CodeFormatter.FormatWorkspaceAsync(options, NullLogger.Instance, TestContext.CancellationToken);

                Assert.AreEqual(0, result.ExitCode);
                Assert.AreEqual(0, result.FilesFormatted);
                Assert.AreEqual(original, await File.ReadAllTextAsync(xamlPath, TestContext.CancellationToken));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public async Task FolderWorkspaceDoesNotFormatWhenOnlyIndentStyleSpaceIsConfigured()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"dotnet-format-default-ec-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                await File.WriteAllTextAsync(
                    Path.Combine(tempDir, ".editorconfig"),
                    """
                    root = true

                    [*]
                    indent_style = space
                    """,
                    TestContext.CancellationToken);

                var cssPath = Path.Combine(tempDir, "site.css");
                var original = "body {\n  margin: 0;\n}\n";
                await File.WriteAllTextAsync(cssPath, original, TestContext.CancellationToken);

                var options = FormatOptions.Instance with
                {
                    WorkspaceFilePath = tempDir,
                    WorkspaceType = WorkspaceType.Folder,
                    FixCategory = FixCategory.Whitespace,
                    SaveFormattedFiles = true,
                };

                var result = await CodeFormatter.FormatWorkspaceAsync(options, NullLogger.Instance, TestContext.CancellationToken);

                Assert.AreEqual(0, result.ExitCode);
                Assert.AreEqual(0, result.FilesFormatted);
                Assert.AreEqual(original, await File.ReadAllTextAsync(cssPath, TestContext.CancellationToken));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void PreservesMultiLineAttributeValuesAndMarkupAfterPreservedRegions()
        {
            var htmlInput = """
<div><textarea>
text</textarea></div>
<p>After</p>
<!--
comment
--><div>
  <span>Inside</span>
</div>
""";

            var htmlResult = MarkupDocumentFormatter.FormatMarkup(
                SourceText.From(htmlInput),
                indentUnit: "  ",
                lineEnding: "\n",
                isHtml: true,
                TestContext.CancellationToken);

            Assert.AreEqual(htmlInput, htmlResult.ToString());

            var xamlInput = """
<Grid>
    <Label
        Text="First
Second" />
    <x:Code><![CDATA[
        var x = 1;
    ]]></x:Code>
    <TextBlock Text="Done" />
</Grid>
""";

            var xamlResult = MarkupDocumentFormatter.FormatMarkup(
                SourceText.From(xamlInput),
                indentUnit: "    ",
                lineEnding: "\n",
                isHtml: false,
                TestContext.CancellationToken);

            Assert.AreEqual(xamlInput, xamlResult.ToString());
        }
    }
}
