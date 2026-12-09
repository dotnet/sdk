// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Telemetry;
using Parser = Microsoft.DotNet.Cli.Parser;

namespace Microsoft.DotNet.Tests.TelemetryTests;

[TestClass]
public class TelemetryCommandTests : SdkTest
{
    private static IDictionary<string, string?> Complete(ParseResult result)
    {
        FakeRecordEventNameTelemetry client = new();
        new CommandInvocationTelemetry(result, "valid").Complete(client, 7, TimeSpan.FromMilliseconds(125.5));
        var entry = client.LogEntries.Should().ContainSingle().Subject;
        entry.EventName.Should().Be("command/complete");
        entry.Properties["exitCode"].Should().Be("7");
        entry.Properties["durationMs"].Should().Be("125.5");
        entry.Properties["globalJson"].Should().Be("valid");
        return entry.Properties;
    }

    [TestMethod]
    public void ReducedHelpTreeRetainsDynamicallyConfiguredCommandIdentity()
    {
        Parser.TryParseGenericCommandHelp(["new", "--help"], out ParseResult? result).Should().BeTrue();
        var properties = Complete(result!);
        properties["command"].Should().Be("dotnet new");
        properties["help"].Should().Be("true");
    }

    [TestMethod]
    public void ReplacedCommandKeepsStaticTelemetryMetadata()
    {
        // `nuget why` is replaced by NuGet's own command; it must keep the AOT stub's identity and policies.
        var properties = Complete(Parser.Parse(["nuget", "why", "Newtonsoft.Json", "--framework", "net10.0"]));
        properties["command"].Should().Be("dotnet nuget why");
        properties["option.framework"].Should().Be("""["net10.0"]""");
    }

    [TestMethod]
    public void ImplicitOptionAndArgumentDefaultsAreNotCollected()
    {
        RootCommand root = new();
        Option<bool> option = new("--flag") { DefaultValueFactory = _ => true };
        Argument<string> argument = new("value")
        {
            DefaultValueFactory = _ => "default",
            TelemetryPolicy = TelemetryValuePolicy.Presence
        };
        root.Options.Add(option);
        root.Arguments.Add(argument);

        ParseResult result = root.Parse([]);
        result.Errors.Should().BeEmpty();
        result.GetValue(option).Should().BeTrue();
        result.GetValue(argument).Should().Be("default");
        Complete(result).Keys.Should().NotContain(["option.flag", "argument.value"]);
    }

    [TestMethod]
    public void ParseFailuresStillIdentifyTheCommandButOmitValues()
    {
        RootCommand root = new();
        Command child = new("child");
        child.Options.Add(new Option<bool>("--flag"));
        child.Options.Add(new Option<int>("--count"));
        root.Subcommands.Add(child);

        ParseResult result = root.Parse(["child", "--flag", "--count", "invalid"]);
        result.Errors.Should().NotBeEmpty();
        var properties = Complete(result);
        properties["command"].Should().Be("dotnet child");
        properties["parseError"].Should().Be("true");
        properties.Keys.Should().NotContain(k => k.StartsWith("option.") || k.StartsWith("argument."));
    }

    [TestMethod]
    public void PoliciesUseCanonicalSymbolKeysAndPreserveMultipleValues()
    {
        RootCommand root = new();
        Command parent = new("parent");
        Command child = new("child");
        Option<string[]> parentValues = new("--value", "-v") { Arity = ArgumentArity.OneOrMore, Recursive = true,
            TelemetryPolicy = TelemetryValuePolicy.AllowList("one", "two") };
        Argument<string[]> childValues = new("value") { Arity = ArgumentArity.OneOrMore,
            TelemetryPolicy = TelemetryValuePolicy.Hash };
        Option<bool> flag = new("--flag");
        Option<string> presence = new("--source") { TelemetryPolicy = TelemetryValuePolicy.Presence };
        parent.Options.Add(parentValues);
        child.Arguments.Add(childValues);
        child.Options.Add(flag);
        child.Options.Add(presence);
        parent.Subcommands.Add(child);
        root.Subcommands.Add(parent);

        var properties = Complete(root.Parse(["parent", "-v", "ONE", "--value", "two", "child",
            "secret-a", "secret-b", "--flag", "false", "--source", "https://secret"]));
        properties["option.value"].Should().Be("[\"one\",\"two\"]");
        properties["argument.value"].Should().Be(
            """["7456febb61a6fda1c40834789f766a63b00012de275a9fa0eb7419f4796cb2b8","c34a0e47c8d95e4e3f383988771c4600008bea9fbce14c13385c234b3fb09be4"]""");
        properties["option.flag"].Should().Be("false");
        properties["option.source"].Should().Be("true");
        string.Join(" ", properties.Values).Should().NotContain("secret");
    }

    [TestMethod]
    public void AllowListOrHashReportsApprovedValuesAndHashesOthers()
    {
        bool listRead = false;
        TelemetryValuePolicy policy = TelemetryValuePolicy.AllowListOrHash(() => { listRead = true; return ["Approved"]; });
        RootCommand root = new();
        root.Options.Add(new Option<string>("--single") { TelemetryPolicy = policy });
        root.Options.Add(new Option<string[]>("--many") { TelemetryPolicy = policy });

        Complete(root.Parse([]));
        listRead.Should().BeFalse("the list is read only when a value is supplied");

        var properties = Complete(root.Parse(["--single", "approved", "--many", "APPROVED", "--many", "custom"]));
        properties["option.single"].Should().Be("Approved");
        properties["option.many"].Should().Be(
            """["Approved","7cd5885327fd60e825d67d32f9d22b018227a208aa3c4819da15b36b5d5869d3"]""");
    }

    [TestMethod]
    public void UnannotatedBooleansAreCollectedAndOtherValuesAreOmitted()
    {
        RootCommand root = new();
        Command child = new("child");
        child.Options.Add(new Option<bool>("--flag"));
        child.Options.Add(new Option<bool>("--unused"));
        child.Options.Add(new Option<bool>("--present") { TelemetryPolicy = TelemetryValuePolicy.Presence });
        child.Options.Add(new Option<string>("--name"));
        child.Arguments.Add(new Argument<bool>("enabled"));
        root.Subcommands.Add(child);

        var properties = Complete(root.Parse(["child", "false", "--flag", "--present", "false", "--name", "secret"]));
        properties["option.flag"].Should().Be("true");
        properties["argument.enabled"].Should().Be("false");
        properties["option.present"].Should().Be("true");
        properties.Keys.Should().NotContain(["option.unused", "option.name"]);
        string.Join(" ", properties.Values).Should().NotContain("secret");
    }

    [TestMethod]
    public void UnannotatedEnumsAreCollectedByName()
    {
        RootCommand root = new();
        Command child = new("child");
        child.Options.Add(new Option<DayOfWeek?>("--day"));
        child.Options.Add(new Option<DayOfWeek[]>("--days") { AllowMultipleArgumentsPerToken = true });
        child.Arguments.Add(new Argument<DayOfWeek>("day"));
        root.Subcommands.Add(child);

        var properties = Complete(root.Parse(["child", "friday", "--day", "MONDAY", "--days", "Tuesday", "Wednesday"]));
        properties["option.day"].Should().Be("Monday");
        properties["option.days"].Should().Be("[\"Tuesday\",\"Wednesday\"]");
        properties["argument.day"].Should().Be("Friday");
    }

    [TestMethod]
    public void AcceptOnlyFromAmongWithTrackingRestrictsAndCollectsApprovedValues()
    {
        RootCommand root = new();
        Option<string> format = new Option<string>("--format").AcceptOnlyFromAmongWithTracking("table", "json");
        Argument<string> mode = new Argument<string>("mode").AcceptOnlyFromAmongWithTracking("fast", "slow");
        root.Options.Add(format);
        root.Arguments.Add(mode);

        root.Parse(["fast", "--format", "xml"]).Errors.Should().NotBeEmpty();
        root.Parse(["medium", "--format", "json"]).Errors.Should().NotBeEmpty();

        var properties = Complete(root.Parse(["slow", "--format", "json"]));
        properties["option.format"].Should().Be("json");
        properties["argument.mode"].Should().Be("slow");
    }

    [TestMethod]
    [DataRow("parent --value one child", "one")]
    [DataRow("parent child --value one", "one")]
    [DataRow("parent --value one child --value two", "two")]
    public void SameNamedOptionsAtDifferentLevelsReportTheDeepestSuppliedValue(string input, string expected)
    {
        RootCommand root = new();
        Command parent = new("parent");
        Command child = new("child");
        parent.Options.Add(new Option<string>("--value") { Recursive = true,
            TelemetryPolicy = TelemetryValuePolicy.AllowList("one", "two") });
        child.Options.Add(new Option<string>("--value") { TelemetryPolicy = TelemetryValuePolicy.AllowList("one", "two") });
        parent.Subcommands.Add(child);
        root.Subcommands.Add(parent);
        var properties = Complete(root.Parse(input.Split(' ')));
        properties["option.value"].Should().Be(expected);
    }

    [TestMethod]
    public void UnknownAllowListValuesUnannotatedSymbolsAndUnmatchedTokensAreOmitted()
    {
        RootCommand root = new();
        Command child = new("child") { TreatUnmatchedTokensAsErrors = false };
        child.Options.Add(new Option<string>("--safe") { TelemetryPolicy = TelemetryValuePolicy.AllowList("approved") });
        child.Options.Add(new Option<string>("--password"));
        child.Arguments.Add(new Argument<string>("value"));
        root.Subcommands.Add(child);

        ParseResult result = root.Parse(["child", "private-argument", "--safe", "private-value", "--password", "private-password", "private-unmatched"]);
        result.Errors.Should().BeEmpty();
        result.UnmatchedTokens.Should().ContainSingle().Which.Should().Be("private-unmatched");
        var properties = Complete(result);
        properties.Keys.Should().NotContain(k => k.StartsWith("option.") || k.StartsWith("argument."));
        string.Join(" ", properties.Values).Should().NotContain("private");
    }

    [TestMethod]
    public void CommandsReportTheirCanonicalSymbolNameWithoutAnnotation()
    {
        RootCommand root = new();
        Command parent = new("parent");
        Command child = new("child");
        child.Aliases.Add("c");
        parent.Subcommands.Add(child);
        root.Subcommands.Add(parent);
        var properties = Complete(root.Parse(["parent", "c"]));
        properties["command"].Should().Be("dotnet parent child");
        properties["commandKind"].Should().Be("built-in");
    }

    [TestMethod]
    public void DynamicCommandsAreReportedHashed()
    {
        RootCommand root = new();
        Command trusted = new("new");
        Command dynamic = new("private-template") { HashTelemetryName = true };
        dynamic.Aliases.Add("private-alias");
        dynamic.Options.Add(new Option<string>("--private-option"));
        dynamic.Options.Add(new Option<bool>("--dry-run") { TelemetryPolicy = TelemetryValuePolicy.Presence });
        trusted.Subcommands.Add(dynamic);
        root.Subcommands.Add(trusted);
        var properties = Complete(root.Parse(["new", "private-alias", "--private-option", "secret", "--dry-run"]));
        const string hash = "6b0fe9d9764fe9a45155f1d29e2c1f57ca6bc1ebde92573a889d26a68bc99a63";
        properties["command"].Should().Be($"dotnet new {hash}");
        properties["commandKind"].Should().Be("dynamic");
        properties["option.dry-run"].Should().Be("true");
        string.Join(" ", properties.Keys.Concat(properties.Values)).Should().NotContain("private").And.NotContain("secret");
    }

    [TestMethod]
    public void ExternalCommandsDoNotExposeUserDefinedNames()
    {
        var properties = Complete(Parser.Parse(["private-external-command", "--password", "secret"]));
        properties["command"].Should().Be("dotnet");
        properties["commandKind"].Should().Be("external");
        string.Join(" ", properties.Values).Should().NotContain("private").And.NotContain("secret");
    }

    [TestMethod]
    public void SnapshotIsNotChangedByAnExecutingCommand()
    {
        RootCommand root = new();
        Command child = new("child");
        Option<string> option = new("--value") { TelemetryPolicy = TelemetryValuePolicy.AllowList("approved") };
        child.Options.Add(option);
        root.Subcommands.Add(child);
        var invocation = new CommandInvocationTelemetry(root.Parse(["child", "--value", "approved"]));
        child.HashTelemetryName = true;
        option.TelemetryPolicy = null;
        FakeRecordEventNameTelemetry client = new();
        invocation.Complete(client, 0, TimeSpan.Zero);
        var properties = client.LogEntries.Single().Properties;
        properties["command"].Should().Be("dotnet child");
        properties["option.value"].Should().Be("approved");
    }
}
