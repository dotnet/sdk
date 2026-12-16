// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.Commands.Hidden.InternalReportInstallSuccess;
using Microsoft.DotNet.Cli.Telemetry;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.Utilities;

namespace Microsoft.DotNet.Tests.TelemetryTests;

[TestClass]
public class TelemetryCommandTests : SdkTest
{
    private readonly FakeRecordEventNameTelemetry _fakeTelemetry;

    public string? EventName { get; set; }

    public IDictionary<string, string> Properties { get; set; } = new Dictionary<string, string>();

    public TelemetryCommandTests()
    {
        _fakeTelemetry = new FakeRecordEventNameTelemetry();
        TelemetryEventEntry.Subscribe(_fakeTelemetry.TrackEvent);
        TelemetryEventEntry.TelemetryFilter = new TelemetryFilter(Sha256Hasher.HashWithNormalizedCasing);
    }

    [TestMethod]
    public void NoTelemetryIfCommandIsInvalid()
    {
        string[] args = { "publish", "-r" };
        Action a = () => { Cli.Program.ProcessArgsAndExecute(args); };
        a.Should().NotThrow<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void NoTelemetryIfCommandIsInvalid2()
    {
        string[] args = { "restore", "-v" };
        Action a = () => { Cli.Program.ProcessArgsAndExecute(args); };
        a.Should().NotThrow<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void TopLevelCommandNameShouldBeSentToTelemetry()
    {
        string[] args = { "help" };
        Cli.Program.ProcessArgsAndExecute(args);

        _fakeTelemetry.LogEntries.Should().Contain(e => e.EventName == "toplevelparser/command" &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("HELP"));
    }

    [TestMethod]
    public void DotnetNewCommandFirstArgumentShouldBeSentToTelemetry()
    {
        const string argumentToSend = "console";
        var newCommand = Cli.Parser.RootCommand.Subcommands.Single(command => command.Name == "new");
        var originalSubcommands = newCommand.Subcommands.ToArray();

        // Instantiating a template registers it on the shared parser and changes subsequent 'dotnet new' help.
        Cli.Program.ProcessArgsAndExecute(["new", argumentToSend, "--help"]);

        newCommand.Subcommands.Should().Equal(originalSubcommands);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey("argument") &&
                            e.Properties["argument"] == Sha256Hasher.Hash(argumentToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("NEW"));
    }

    [TestMethod]
    public void DotnetNewHelpShouldBeSentToTelemetry()
    {
        Cli.Program.ProcessArgsAndExecute(["new", "--help"]);

        _fakeTelemetry.LogEntries.Should().Contain(e =>
            e.EventName == "toplevelparser/command"
            && e.Properties.ContainsKey("verb")
            && e.Properties["verb"] == Sha256Hasher.Hash("NEW")
            && e.Properties.ContainsKey("help")
            && e.Properties["help"] == Sha256Hasher.Hash("TRUE"));
    }

    [TestMethod]
    public void DotnetHelpCommandFirstArgumentShouldBeSentToTelemetry()
    {
        const string argumentToSend = "something";
        string[] args = { "help", argumentToSend };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey("argument") &&
                            e.Properties["argument"] == Sha256Hasher.Hash(argumentToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("HELP"));
    }

    [TestMethod]
    public void DotnetAddCommandFirstArgumentShouldBeSentToTelemetry()
    {
        const string argumentToSend = "package";
        string[] args = { "add", argumentToSend, "aPackageName" };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey("argument") &&
                            e.Properties["argument"] == Sha256Hasher.Hash(argumentToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("ADD"));
    }

    [TestMethod]
    public void DotnetAddCommandFirstArgumentShouldBeSentToTelemetry2()
    {
        const string argumentToSend = "reference";
        string[] args = { "add", argumentToSend, "aPackageName" };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey("argument") &&
                            e.Properties["argument"] == Sha256Hasher.Hash(argumentToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("ADD"));
    }

    [TestMethod]
    public void DotnetRemoveCommandFirstArgumentShouldBeSentToTelemetry()
    {
        const string argumentToSend = "package";
        string[] args = { "remove", argumentToSend, "aPackageName" };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey("argument") &&
                            e.Properties["argument"] == Sha256Hasher.Hash(argumentToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("REMOVE"));
    }

    [TestMethod]
    public void DotnetListCommandFirstArgumentShouldBeSentToTelemetry()
    {
        const string argumentToSend = "reference";
        string[] args = { "list", argumentToSend, "aPackageName" };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" && e.Properties.ContainsKey("argument") &&
                            e.Properties["argument"] == Sha256Hasher.Hash(argumentToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("LIST"));
    }

    [TestMethod]
    public void DotnetSlnCommandFirstArgumentShouldBeSentToTelemetry()
    {
        const string argumentToSend = "list";
        string[] args = { "sln", "aSolution", argumentToSend };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey("argument") &&
                            e.Properties["argument"] == Sha256Hasher.Hash(argumentToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("SOLUTION"));
    }

    [TestMethod]
    public void DotnetNugetCommandFirstArgumentShouldBeSentToTelemetry()
    {
        const string argumentToSend = "push";

        string[] args = { "nuget", argumentToSend, "path" };

        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey("argument") &&
                            e.Properties["argument"] == Sha256Hasher.Hash(argumentToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("NUGET"));
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/47862")]
    public void DotnetNewCommandLanguageOpinionShouldBeSentToTelemetry()
    {
        const string optionKey = "language";
        const string optionValueToSend = "c#";
        string[] args = { "new", "console", "--" + optionKey, optionValueToSend };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" && e.Properties.ContainsKey(optionKey) &&
                            e.Properties[optionKey] == Sha256Hasher.Hash(optionValueToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("NEW"));
    }

    [TestMethod]
    public void AnyDotnetCommandVerbosityOpinionShouldBeSentToTelemetry()
    {
        const string optionKey = "verbosity";
        const string optionValueToSend = "minimal";
        string[] args = { "restore", "--" + optionKey, optionValueToSend };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey(optionKey) &&
                            e.Properties[optionKey] == Sha256Hasher.Hash(optionValueToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("RESTORE"));
    }

    [TestMethod]
    public void DotnetBuildAndPublishCommandOpinionsShouldBeSentToTelemetry()
    {
        const string optionKey = "configuration";
        const string optionValueToSend = "Debug";
        string[] args = { "build", "--" + optionKey, optionValueToSend };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey(optionKey) &&
                            e.Properties[optionKey] == Sha256Hasher.Hash(optionValueToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("BUILD"));
    }

    [TestMethod]
    public void DotnetPublishCommandRuntimeOpinionsShouldBeSentToTelemetry()
    {
        const string optionKey = "runtime";
        const string optionValueToSend = $"{ToolsetInfo.LatestWinRuntimeIdentifier}-x64";
        string[] args = { "publish", "--" + optionKey, optionValueToSend };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey(optionKey) &&
                            e.Properties[optionKey] == Sha256Hasher.Hash(optionValueToSend.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("PUBLISH"));
    }

    [TestMethod]
    public void DotnetBuildAndPublishCommandOpinionsShouldBeSentToTelemetryWhenThereIsMultipleOption()
    {
        string[] args = { "build", "--configuration", "Debug", "--runtime", $"{ToolsetInfo.LatestMacRuntimeIdentifier}-x64" };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" && e.Properties.ContainsKey("configuration") &&
                            e.Properties["configuration"] == Sha256Hasher.Hash("DEBUG") &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("BUILD"));

        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" && e.Properties.ContainsKey("runtime") &&
                            e.Properties["runtime"] == Sha256Hasher.Hash($"{ToolsetInfo.LatestMacRuntimeIdentifier.ToUpper()}-X64") &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("BUILD"));
    }

    [TestMethod]
    public void DotnetRunCleanTestCommandOpinionsShouldBeSentToTelemetryWhenThereIsMultipleOption()
    {
        string[] args = { "clean", "--configuration", "Debug", "--framework", ToolsetInfo.CurrentTargetFramework };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" && e.Properties.ContainsKey("configuration") &&
                            e.Properties["configuration"] == Sha256Hasher.Hash("DEBUG") &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("CLEAN"));

        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" && e.Properties.ContainsKey("framework") &&
                            e.Properties["framework"] == Sha256Hasher.Hash(ToolsetInfo.CurrentTargetFramework.ToUpper()) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("CLEAN"));
    }

    [TestMethod]
    public void DotnetUpdatePackageVulnerableOptionShouldBeSentToTelemetry()
    {
        const string optionKey = "vulnerable";
        string[] args = { "package", "update", "--vulnerable" };
        Cli.Program.ProcessArgsAndExecute(args);
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "sublevelparser/command" &&
                            e.Properties.ContainsKey(optionKey) &&
                            e.Properties.ContainsKey("verb") &&
                            e.Properties["verb"] == Sha256Hasher.Hash("PACKAGE UPDATE"));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void InternalreportinstallsuccessCommandCollectExeNameWithEventname()
    {
        FakeRecordEventNameTelemetry fakeTelemetry = new();
        string[] args = { "c:\\mypath\\dotnet-sdk-latest-win-x64.exe" };

        InternalReportInstallSuccessCommand.ProcessInputAndSendTelemetry(args, fakeTelemetry);

        fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "install/reportsuccess" && e.Properties.ContainsKey("exeName") &&
                            e.Properties["exeName"] == Sha256Hasher.Hash("DOTNET-SDK-LATEST-WIN-X64.EXE"));
    }

    [TestMethod]
    public void ExceptionShouldBeSentToTelemetry()
    {
        Exception? caughtException = null;
        try
        {
            string[] args = { "build" };
            Cli.Program.ProcessArgsAndExecute(args);
            throw new ArgumentException("test exception");
        }
        catch (Exception ex)
        {
            caughtException = ex;
            TelemetryEventEntry.SendFiltered(ex);
        }

        var stackTrace = caughtException?.StackTrace ?? string.Empty;
        _fakeTelemetry
            .LogEntries.Should()
            .Contain(e => e.EventName == "mainCatchException/exception" &&
                        e.Properties.ContainsKey("exceptionType") &&
                        e.Properties["exceptionType"] == "System.ArgumentException" &&
                        e.Properties.ContainsKey("detail") &&
                        e.Properties["detail"] != null &&
                        e.Properties["detail"]!.Contains(stackTrace));
    }
}
