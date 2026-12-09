// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Commands.NuGet;
using Microsoft.DotNet.Cli.Extensions;
using Parser = Microsoft.DotNet.Cli.Parser;

namespace Microsoft.DotNet.Tests.ParserTests
{
    [TestClass]
    public class NuGetCommandParserTests
    {
        [TestMethod]
        [DataRow("--framework net472")]
        [DataRow("-f net472")]
        [DataRow("--framework net472 --framework net6.0")]
        [DataRow("-f net472 -f net6.0")]
        [DataRow("--framework net472 -f net6.0")]
        public void NuGetWhyCommandCanParseFrameworkOptions(string inputOptions)
        {
            var result = Parser.Parse($"dotnet nuget why C:\\path Fake.Package {inputOptions}");

            result.Errors.Should().BeEmpty();
            var parsedArguments = result.GetArguments();

            foreach (var token in inputOptions.Split())
            {
                Assert.Contains(token, parsedArguments);
            }
        }

        [TestMethod]
        public void NuGetWhyStubMatchesNuGetDefinition()
        {
            // The static stub (used by AOT) must stay in sync with the command NuGet contributes.
            System.CommandLine.Command host = new("nuget");
            global::NuGet.CommandLine.XPlat.Commands.Why.WhyCommand.GetWhyCommand(host);
            var nuget = host.Subcommands.Single();
            var stub = new NuGetWhyCommandDefinition();

            Assert.AreEqual(nuget.Name, stub.Name);
            Assert.AreSequenceEqual(nuget.Aliases.Order(), stub.Aliases.Order());
            Assert.AreSequenceEqual(Describe(nuget.Arguments), Describe(stub.Arguments));
            Assert.AreSequenceEqual(Describe(nuget.Options), Describe(stub.Options));
            Assert.AreSequenceEqual(nuget.Subcommands.Select(c => c.Name), stub.Subcommands.Select(c => c.Name));

            // The managed CLI swaps in NuGet's command in place and keeps the stub's telemetry policy.
            var managedWhy = Parser.RootCommand.NuGetCommand.Subcommands.Single(c => c.Name == "why");
            Assert.AreNotSame(Parser.RootCommand.NuGetCommand.WhyCommand, managedWhy);
            Assert.AreEqual(
                Parser.RootCommand.NuGetCommand.Subcommands.IndexOf(managedWhy),
                new NuGetCommandDefinition().Subcommands.Select(c => c.Name).ToList().IndexOf("why"));
            Assert.AreSame(stub.FrameworkOption.TelemetryPolicy, managedWhy.Options.Single(o => o.Name == "--framework").TelemetryPolicy);

            static IEnumerable<string> Describe(IEnumerable<System.CommandLine.Symbol> symbols) => symbols.Select(s => s switch
            {
                System.CommandLine.Option o => $"{o.Name}|{string.Join(",", o.Aliases.Order())}|{o.Arity.MinimumNumberOfValues}-{o.Arity.MaximumNumberOfValues}|{o.ValueType}",
                System.CommandLine.Argument a => $"{a.Name}|{a.Arity.MinimumNumberOfValues}-{a.Arity.MaximumNumberOfValues}|{a.ValueType}|{a.HasDefaultValue}",
                _ => s.Name,
            });
        }
    }
}
