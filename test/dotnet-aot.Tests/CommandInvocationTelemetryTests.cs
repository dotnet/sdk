// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Telemetry;

namespace Microsoft.DotNet.Cli.Tests;

[TestClass]
public class CommandInvocationTelemetryTests
{
    [TestMethod]
    public void ReducedHelpIncludesCanonicalCommandAndCompletion()
    {
        Assert.IsTrue(Parser.TryParseGenericCommandHelp(["sln", "--help"], out ParseResult? result));
        RecordingClient client = new();
        new CommandInvocationTelemetry(result).Complete(client, 0, TimeSpan.FromMilliseconds(42));
        Assert.AreEqual(1, client.Count);
        Assert.AreEqual("command/complete", client.EventName);
        Assert.AreEqual("dotnet solution", client.Properties!["command"]);
        Assert.AreEqual("true", client.Properties["help"]);
        Assert.AreEqual("0", client.Properties["exitCode"]);
        Assert.AreEqual("42", client.Properties["durationMs"]);
    }

    [TestMethod]
    public void NativeCollectorHashesNormalizedValuesAndOmitsUnannotatedValues()
    {
        RootCommand root = new();
        root.Options.Add(new Option<string>("--value") { TelemetryPolicy = TelemetryValuePolicy.Hash });
        root.Options.Add(new Option<string>("--unannotated"));
        RecordingClient client = new();
        new CommandInvocationTelemetry(root.Parse(["--value", "MiXeD", "--unannotated", "private"]))
            .Complete(client, 0, TimeSpan.Zero);
        Assert.AreEqual("d3a933a34d90b2703bbbfee80952ddfc33032f915d242ae6586e7f116d272e12",
            client.Properties!["option.value"]);
        Assert.DoesNotContain("option.unannotated", client.Properties.Keys);
    }

    [TestMethod]
    public void NuGetWhyReportsSameIdentityAsManagedCli()
    {
        // Also proves that the NuGet well-known framework list is readable after Native AOT compilation.
        RecordingClient client = new();
        new CommandInvocationTelemetry(Parser.Parse(["nuget", "why", "Newtonsoft.Json", "--framework", "net10.0", "--framework", "net10"]))
            .Complete(client, 0, TimeSpan.Zero);
        Assert.AreEqual("dotnet nuget why", client.Properties!["command"]);
        Assert.AreEqual("""["net10.0","1ef21b93dd9e908633a6d84f809252bcbeaace719f0204f678d337e318549b1a"]""",
            client.Properties["option.framework"]);
    }

    private sealed class RecordingClient : ITelemetryClient
    {
        public bool Enabled => true;
        public int Count { get; private set; }
        public string? EventName { get; private set; }
        public IDictionary<string, string?>? Properties { get; private set; }

        public void TrackEvent(string eventName, IDictionary<string, string?>? properties)
        {
            Count++;
            EventName = eventName;
            Properties = properties;
        }
    }
}
