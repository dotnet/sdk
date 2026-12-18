// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

namespace Microsoft.DotNet.Watch.UnitTests;

[TestClass]
public class MetadataUpdateHandlerTests : DotNetWatchTestBase
{
    [TestMethod]
    public async Task NoActions()
    {
        var testAsset = TestAssets.CopyTestAsset("WatchHotReloadApp")
            .WithSource();

        var sourcePath = Path.Combine(testAsset.Path, "Program.cs");

        var source = File.ReadAllText(sourcePath, Encoding.UTF8)
            .Replace("// <metadata update handler placeholder>", """
            [assembly: System.Reflection.Metadata.MetadataUpdateHandler(typeof(AppUpdateHandler))]
            """)
            + """
            class AppUpdateHandler
            {
            }
            """;

        File.WriteAllText(sourcePath, source, Encoding.UTF8);

        App.Start(testAsset, []);

        await App.WaitUntilOutputContains(MessageDescriptor.WaitingForChanges);

        UpdateSourceFile(sourcePath, source.Replace("Console.WriteLine(\".\");", "Console.WriteLine(\"<Updated>\");"));

        await App.WaitUntilOutputContains("<Updated>");

        await App.WaitUntilOutputContains(
            $"dotnet watch ⚠ [WatchHotReloadApp ({ToolsetInfo.CurrentTargetFramework})] Expected to find a static method 'ClearCache', 'UpdateApplication', 'UpdateContent', 'ReportDiagnostics', 'ReportUpdateStarted' or 'OnInitialized' on type 'AppUpdateHandler, WatchHotReloadApp, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null' but none exists.");
    }

    [TestMethod]
    public async Task ReportUpdateStarted()
    {
        var testAsset = TestAssets.CopyTestAsset("WatchHotReloadApp").WithSource();
        var sourcePath = Path.Combine(testAsset.Path, "Program.cs");
        var source = File.ReadAllText(sourcePath, Encoding.UTF8)
            .Replace("// <metadata update handler placeholder>", """
            [assembly: System.Reflection.Metadata.MetadataUpdateHandler(typeof(AppUpdateHandler))]
            """)
            + """
            class AppUpdateHandler
            {
                private static void ReportUpdateStarted()
                {
                    Console.WriteLine("<Hot Reload started>");
                    throw new InvalidOperationException("Handler failed");
                }

                private static void OnInitialized(string? errorMessage)
                {
                    Console.WriteLine(errorMessage == null ? "<Initialized>" : $"<Initialization failed: {errorMessage}>");
                }

                private static void ReportUpdateStarted<T>() => throw new InvalidOperationException("Wrong overload");

                private static void ReportDiagnostics(System.Collections.Generic.IReadOnlyList<(string message, int kind)> diagnostics)
                    => Console.WriteLine($"<Diagnostics: {string.Join(", ", diagnostics.Select(d => d.message))}>");
            }
            """;

        File.WriteAllText(sourcePath, source, Encoding.UTF8);
        App.EnvironmentVariables["DOTNET_USE_POLLING_FILE_WATCHER"] = "0";
        App.Start(testAsset, []);
        await App.WaitUntilOutputContains("<Initialized>");
        await App.WaitUntilOutputContains(MessageDescriptor.WaitingForChanges);
        await App.WaitUntilOutputContains("Process identifier = ");
        App.AssertOutputDoesNotContain("<Hot Reload started>");

        UpdateSourceFile(sourcePath, source.Replace("""Console.WriteLine(".");""", "Console.WriteLine(Undefined);"));

        await App.WaitForOutputLineContaining("<Hot Reload started>");
        var diagnostics = await App.WaitForOutputLineContaining("<Diagnostics: ");
        Assert.Contains("CS0103", diagnostics);
        await App.WaitUntilOutputContains("Exception from 'AppUpdateHandler.ReportUpdateStarted': System.InvalidOperationException: Handler failed");
        App.AssertOutputContains("Invoking update started handlers.");

        var tempFile = Path.Combine(testAsset.Path, "Transient.cs");
        File.WriteAllText(tempFile, "");
        File.Delete(tempFile);

        await App.WaitForOutputLineContaining("<Hot Reload started>");
        Assert.AreEqual(diagnostics, await App.WaitForOutputLineContaining("<Diagnostics: "));
        App.AssertOutputContains($"File change: Add '{tempFile}'.");
        App.AssertOutputContains($"File change: Delete '{tempFile}'.");
        App.AssertOutputDoesNotContain(MessageDescriptor.FileAdditionTriggeredReEvaluation);
        App.AssertOutputDoesNotContain("File deleted:");

        UpdateSourceFile(sourcePath, source.Replace("""Console.WriteLine(".");""", """Console.WriteLine("<Updated>");"""));
        await App.WaitUntilOutputContains("<Updated>");
    }

    [TestMethod]
    [CombinatorialData]
    public async Task Exception(bool verbose)
    {
        var testAsset = TestAssets.CopyTestAsset("WatchHotReloadApp", identifier: verbose.ToString())
            .WithSource();

        var sourcePath = Path.Combine(testAsset.Path, "Program.cs");

        var source = File.ReadAllText(sourcePath, Encoding.UTF8)
            .Replace("// <metadata update handler placeholder>", """
            [assembly: System.Reflection.Metadata.MetadataUpdateHandler(typeof(AppUpdateHandler))]
            """)
            + """
            class AppUpdateHandler
            {
                public static void ClearCache(Type[] types) => throw new System.InvalidOperationException("Bug!");
            }
            """;

        File.WriteAllText(sourcePath, source, Encoding.UTF8);

        if (!verbose)
        {
            App.SuppressVerboseLogging();
        }

        App.Start(testAsset, []);

        await App.WaitUntilOutputContains(MessageDescriptor.WaitingForChanges);

        UpdateSourceFile(sourcePath, source.Replace("Console.WriteLine(\".\");", "Console.WriteLine(\"<Updated>\");"));

        await App.WaitUntilOutputContains("<Updated>");

        await App.WaitUntilOutputContains($"dotnet watch ⚠ [WatchHotReloadApp ({ToolsetInfo.CurrentTargetFramework})] Exception from 'AppUpdateHandler.ClearCache': System.InvalidOperationException: Bug!");

        if (verbose)
        {
            await App.WaitUntilOutputContains(MessageDescriptor.UpdateBatchCompleted);
        }
        else
        {
            // shouldn't see any agent messages:
            App.AssertOutputDoesNotContain("🕵️");
        }
    }
}
