// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

internal static class StartupHook
{
    public static void Initialize()
    {
        if (Path.GetFileName(Environment.GetCommandLineArgs()[0]) == "dotnet-watch.dll")
        {
            // Only the outer CLI should hit the test's blocking telemetry endpoint.
            Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
            Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_ENABLE_EXPORTER", null);
            Environment.SetEnvironmentVariable("OTEL_SDK_DISABLED", "true");
            Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null);

            if (OperatingSystem.IsWindows())
            {
                // With redirected input, watch handles shutdown via its test console,
                // not the Ctrl+Break sent to the outer CLI's console group.
                Console.CancelKeyPress += (_, args) => args.Cancel = true;
            }
        }
    }
}
