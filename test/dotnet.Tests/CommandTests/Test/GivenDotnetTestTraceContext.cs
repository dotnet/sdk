// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.DotNet.Cli;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Cli.Test.Tests;

[TestClass]
public sealed class GivenDotnetTestTraceContext : SdkTest
{
    private const string OuterTraceId = "30f1a2ed78f69d81d3b01c9377a5650c";
    private const string OuterTraceParent = "00-" + OuterTraceId + "-55279f040a84c4c9-01";

    [TestMethod]
    [DataRow(null, null, false)]
    [DataRow(OuterTraceParent, "vendor=value", false)]
    [DataRow(" " + OuterTraceParent + " ", " vendor=value ", false)]
    [DataRow(" " + OuterTraceParent + " ", " vendor=value ", true)]
    [DataRow("invalid", "vendor=stale", false)]
    [DataRow("invalid", "vendor=stale", true)]
    public void TestHostIsAChildOfTheCliInvocation(string? traceParent, string? traceState, bool managed)
    {
        var testAsset = TestAssetsManager.CopyTestAsset("TestProjectWithTests", identifier: $"{traceParent}_{managed}")
            .WithSource()
            .WithProjectChanges(project =>
            {
                XNamespace ns = project.Root!.Name.Namespace;
                project.Root.Add(new XElement(ns + "ItemGroup",
                    new XElement(ns + "PackageReference",
                        new XAttribute("Include", "Microsoft.Testing.Extensions.OpenTelemetry"),
                        new XAttribute("Version", "$(MicrosoftTestingPlatformVersion)"))));
            });
        string programPath = Path.Combine(testAsset.Path, "Program.cs");
        File.WriteAllText(programPath,
            """
            using System.Diagnostics;
            using System.Text.Json;
            using Microsoft.Testing.Extensions;

            """ + File.ReadAllText(programPath).Replace(
                "var testApplicationBuilder =",
                """
                using var listener = new ActivityListener
                {
                    ShouldListenTo = source => source.Name == "Microsoft.Testing.Platform",
                    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded,
                    ActivityStopped = activity =>
                    {
                        if (activity.OperationName == "TestHost")
                        {
                            File.WriteAllText("testhost-trace.json", JsonSerializer.Serialize(new
                            {
                                TraceId = activity.TraceId.ToString(),
                                ParentSpanId = activity.ParentSpanId.ToString(),
                                TraceState = activity.TraceStateString,
                            }));
                        }
                    },
                };
                ActivitySource.AddActivityListener(listener);

                var testApplicationBuilder =
                """,
                StringComparison.Ordinal).Replace(
                "testApplicationBuilder.RegisterTestFramework",
                """
                testApplicationBuilder.AddTestingPlatformDiagnostics();
                testApplicationBuilder.RegisterTestFramework
                """,
                StringComparison.Ordinal));

        new BuildCommand(testAsset).Execute().Should().Pass();

        string cliLog = Path.Combine(testAsset.Path, "cli-trace.json");
        string hostLog = Path.Combine(testAsset.Path, "testhost-trace.json");
        File.Delete(cliLog);
        File.Delete(hostLog);
        string[] testArgs = ["test", "--project", "TestProject.csproj", "--no-build"];
        string cliAssembly = Path.Combine(SdkTestContext.Current.ToolsetUnderTest.SdkFolderUnderTest, "dotnet.dll");
        var command = new DotnetCommand(Log, managed ? ["exec", cliAssembly, .. testArgs] : testArgs)
            .WithWorkingDirectory(testAsset.Path)
            .WithEnvironmentVariable("DOTNET_CLI_ENABLEAOT", "true")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "false")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_DISABLE_TRACE_EXPORT", "true")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_ENABLE_EXPORTER", "false")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_LOG_PATH", cliLog)
            .WithEnvironmentVariable("OTEL_SDK_DISABLED", "false")
            .WithEnvironmentVariable("MSBuildEnableWorkloadResolver", "false")
            .WithEnvironmentVariable("MSBUILDUSESERVER", "0");
        foreach (string variable in EnvironmentVariableNames.OtlpExporterEnvVars)
        {
            command.EnvironmentToRemove.Add(variable);
        }
        command.EnvironmentToRemove.Add("TESTINGPLATFORM_TRACEPARENT");
        command.EnvironmentToRemove.Add("TESTINGPLATFORM_TRACESTATE");

        if (traceParent is null)
        {
            command.EnvironmentToRemove.Add(Activities.TRACEPARENT);
        }
        else
        {
            command.WithEnvironmentVariable(Activities.TRACEPARENT, traceParent);
        }
        if (traceState is null)
        {
            command.EnvironmentToRemove.Add(Activities.TRACESTATE);
        }
        else
        {
            command.WithEnvironmentVariable(Activities.TRACESTATE, traceState);
        }

        command.Execute().Should().Pass();

        File.Exists(cliLog).Should().BeTrue("the CLI should record the invocation activity");
        File.Exists(hostLog).Should().BeTrue("MTP should record the test-host activity");
        JsonArray activities = JsonNode.Parse(File.ReadAllText(cliLog))!["activities"]!.AsArray();
        JsonNode invocation = activities.Single(activity => activity!["operationName"]!.GetValue<string>() == "invocation")!;
        JsonNode host = JsonNode.Parse(File.ReadAllText(hostLog))!;
        string invocationTraceId = invocation["identifiers"]!["traceId"]!.GetValue<string>();
        host["TraceId"]!.GetValue<string>().Should().Be(invocationTraceId);
        host["ParentSpanId"]!.GetValue<string>().Should().Be(invocation["identifiers"]!["spanId"]!.GetValue<string>());
        if (traceParent?.Trim() == OuterTraceParent)
        {
            invocationTraceId.Should().Be(OuterTraceId);
            host["TraceState"]!.GetValue<string>().Should().Be("vendor=value");
        }
        else
        {
            host["TraceState"].Should().BeNull();
        }
    }
}
