// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Utils.Tests;

[TestClass]
[ResourceLock(WellKnownResources.Console)]
public class ReporterTests
{
    // The console reporters must write through the current Console.Out/Console.Error. Writing through a writer
    // captured before Console.SetOut takes console writer locks in the opposite order from Console.Out writes and
    // deadlocked test hosts on Linux and macOS (https://github.com/dotnet/sdk/issues/57241).
    [TestMethod]
    public void ConsoleOutReporterWritesToTheCurrentConsoleOut()
    {
        Reporter reporter = Reporter.ConsoleOutReporter;
        TextWriter original = Console.Out;
        var redirected = new StringWriter();
        try
        {
            Console.SetOut(redirected);
            reporter.WriteLine("written after redirect");
        }
        finally
        {
            Console.SetOut(original);
        }

        redirected.ToString().Should().Be("written after redirect" + Environment.NewLine);
    }

    [TestMethod]
    public void ConsoleErrReporterWritesToTheCurrentConsoleError()
    {
        Reporter reporter = Reporter.ConsoleErrReporter;
        TextWriter original = Console.Error;
        var redirected = new StringWriter();
        try
        {
            Console.SetError(redirected);
            reporter.WriteLine("written after redirect");
        }
        finally
        {
            Console.SetError(original);
        }

        redirected.ToString().Should().Be("written after redirect" + Environment.NewLine);
    }
}
