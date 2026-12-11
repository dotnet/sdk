// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.Configurer;
using Microsoft.DotNet.FileBasedPrograms;
using Microsoft.DotNet.ProjectTools;
using Microsoft.NET.TestFramework.Utilities;

namespace Microsoft.DotNet.Cli.Tests;

/// <summary>
///  Integration tests that run the actual AOT binary (dn.exe / dn) end-to-end.
///  These tests require the AOT binary to be present in the SDK layout.
///  They are categorized with <c>[TestCategory("AOT")]</c> so they can be filtered in CI
///  (e.g. by the <c>AOT</c> test category).
/// </summary>
[TestCategory("AOT")]
[TestClass]
public partial class AotIntegrationTests
{
    public TestContext TestContext { get; set; } = null!;

    private ITestOutputHelper? _logBacking;
    private ITestOutputHelper _log => _logBacking ??= new TestContextOutputHelper(TestContext);

    private static string? FindDnPath()
    {
        string? configuredPath = Environment.GetEnvironmentVariable("DOTNET_AOT_TEST_DN_PATH");
        if (!string.IsNullOrEmpty(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        // Look for dn in the SDK layout (same location as dotnet)
        string? dotnetPath = Environment.ProcessPath;
        if (dotnetPath is null)
        {
            return null;
        }

        string? sdkDir = Path.GetDirectoryName(dotnetPath);
        if (sdkDir is null)
        {
            return null;
        }

        string dnName = OperatingSystem.IsWindows() ? "dn.exe" : "dn";
        string dnPath = Path.Combine(sdkDir, dnName);
        return File.Exists(dnPath) ? dnPath : null;
    }

    private (int exitCode, string stdout, string stderr) RunDn(
        string[] args,
        bool enableAot = true,
        int timeoutMs = 30_000,
        Dictionary<string, string>? extraEnv = null,
        string? workingDirectory = null)
    {
        string? dnPath = FindDnPath();
        if (dnPath is null)
        {
            return (-1, "", "dn binary not found");
        }

        var psi = new ProcessStartInfo
        {
            FileName = dnPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };

        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        if (enableAot)
        {
            psi.Environment["DOTNET_CLI_ENABLEAOT"] = "true";
        }
        else
        {
            // The AOT fast path is enabled by default, so explicitly disable it (rather than just
            // removing the variable) to exercise the managed-fallback behavior.
            psi.Environment["DOTNET_CLI_ENABLEAOT"] = "false";
        }

        if (extraEnv is not null)
        {
            foreach (KeyValuePair<string, string> entry in extraEnv)
            {
                psi.Environment[entry.Key] = entry.Value;
            }
        }

        _log.WriteLine($"Running: {dnPath} {string.Join(" ", args)}");
        _log.WriteLine($"  DOTNET_CLI_ENABLEAOT={enableAot}");

        using var process = Process.Start(psi)!;

        // Read streams asynchronously before WaitForExit to avoid deadlocks
        // when the child process fills the OS pipe buffer.
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(TestContext.CancellationToken);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(TestContext.CancellationToken);

        if (!process.WaitForExit(timeoutMs))
        {
            process.Kill();
            return (-1, "", "[TIMEOUT]");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();

        _log.WriteLine($"  Exit code: {process.ExitCode}");
        if (!string.IsNullOrEmpty(stdout)) _log.WriteLine($"  Stdout: {stdout.TrimEnd()}");
        if (!string.IsNullOrEmpty(stderr)) _log.WriteLine($"  Stderr: {stderr.TrimEnd()}");

        return (process.ExitCode, stdout, stderr);
    }

    private (int exitCode, string stdout, string stderr) RunProcess(
        string executablePath,
        string[] args,
        string workingDirectory,
        Dictionary<string, string> environment,
        int timeoutMs = 60_000)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }
        foreach ((string name, string value) in environment)
        {
            psi.Environment[name] = value;
        }

        using var process = Process.Start(psi)!;
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(TestContext.CancellationToken);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(TestContext.CancellationToken);
        if (!process.WaitForExit(timeoutMs))
        {
            process.Kill(entireProcessTree: true);
            return (-1, "", "[TIMEOUT]");
        }

        return (process.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    private void SkipIfDnUnavailable()
    {
        if (FindDnPath() is null)
        {
            Assert.Inconclusive("AOT binary (dn) not found in SDK layout. Build with NativeAOT to enable these tests.");
        }
    }

    [TestMethod]
    public void AotTestModules_RunsManagedTestModule()
    {
        SkipIfDnUnavailable();
        string? testModule = Environment.GetEnvironmentVariable("DOTNET_AOT_TEST_MANAGED_TEST_MODULE");
        if (string.IsNullOrEmpty(testModule) || !File.Exists(testModule))
        {
            Assert.Inconclusive("A managed Microsoft.Testing.Platform module was not provided for Native AOT validation.");
        }

        var environment = new Dictionary<string, string>
        {
            ["DOTNET_CLI_CONTEXT_VERBOSE"] = bool.TrueString,
            ["DOTNET_CLI_CONTEXT_VERBOSE_TO_STDERR"] = bool.TrueString,
            ["DOTNET_TEST_RUNNER"] = "Microsoft.Testing.Platform",
        };
        var (exitCode, stdout, stderr) = RunDn(
            [
                "test",
                "--test-modules", Path.GetFileName(testModule),
                "--root-directory", Path.GetDirectoryName(testModule)!,
                "--no-progress",
                "--no-ansi",
                "--",
                "--filter", "FullyQualifiedName~AotParserTests.ParseVersion_HasNoErrors",
            ],
            enableAot: true,
            timeoutMs: 60_000,
            extraEnv: environment);

        Assert.AreEqual(0, exitCode, stderr);
        stderr.Should().Contain("AOT test tier: TestModules.");
        stdout.Should().Contain("total: 1");
        stdout.Should().Contain("succeeded: 1");
    }

    private static Dictionary<string, string> CreateRunEnvironment(string hostPath)
    {
        string dotnetRoot = Path.GetDirectoryName(hostPath)!;
        var environment = new Dictionary<string, string>
        {
            ["DOTNET_ROOT"] = dotnetRoot,
            ["DOTNET_SKIP_WORKLOAD_INTEGRITY_CHECK"] = bool.TrueString,
            ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = bool.FalseString,
            ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = bool.FalseString,
            ["DOTNET_NOLOGO"] = "1",
        };
        string? rootVariableName = EnvironmentVariableNames.TryGetDotNetRootVariableName(
            RuntimeInformation.RuntimeIdentifier,
            RuntimeInformation.RuntimeIdentifier,
            $"v{Product.TargetFrameworkVersion}");
        if (rootVariableName is not null)
        {
            environment[rootVariableName] = dotnetRoot;
        }

        string packagesPath = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Join(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".nuget",
                "packages");
        if (Directory.Exists(packagesPath))
        {
            environment["NUGET_PACKAGES"] = packagesPath;
        }

        return environment;
    }

    [TestMethod]
    public void AotVersion_WithEnableAot_OutputsVersionAndExitsZero()
    {
        SkipIfDnUnavailable();

        var (exitCode, stdout, _) = RunDn(["--version"], enableAot: true);

        Assert.AreEqual(0, exitCode);
        Assert.IsFalse(string.IsNullOrWhiteSpace(stdout), "Expected version output");
    }

    // Emulates the deployed muxer layout: dotnet-aot lives in a directory other than dn's own, so
    // AppContext.BaseDirectory is no longer the SDK directory. Verifies that --info's Base Path still
    // reports the sdk_dir passed in by the host.
    [TestMethod]
    public void AotInfo_SeparatedLayout_BasePathIsResolvedSdkDirectory()
    {
        SkipIfDnUnavailable();

        string dnPath = FindDnPath()!;
        string sdkLayoutDir = Path.GetDirectoryName(dnPath)!;
        string aotLib = OperatingSystem.IsWindows() ? "dotnet-aot.dll"
            : OperatingSystem.IsMacOS() ? "libdotnet-aot.dylib"
            : "libdotnet-aot.so";
        string aotLibraryDir = Environment.GetEnvironmentVariable("DOTNET_AOT_LIBRARY_DIR") ?? sdkLayoutDir;
        string aotSource = Path.Combine(aotLibraryDir, aotLib);
        if (!File.Exists(aotSource))
        {
            Assert.Inconclusive($"{aotLib} not found; build with NativeAOT to enable this test.");
        }

        string sdkSubDir = Path.Combine(Path.GetTempPath(), "aot-sep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sdkSubDir);
        try
        {
            // These are synthetic sentinel values; only their end-to-end appearance in --version matters.
            const string expectedVersion = "11.0.100-preview.7.12345.67";
            File.Copy(aotSource, Path.Combine(sdkSubDir, aotLib));
            File.WriteAllLines(
                Path.Combine(sdkSubDir, ".version"),
                ["0123456789abcdef", expectedVersion]);

            var env = new Dictionary<string, string>
            {
                ["DOTNET_AOT_SDK_DIR"] = sdkSubDir,
                ["DOTNET_AOT_LIBRARY_DIR"] = sdkSubDir,
                // Telemetry's SDK-resolution probe can print installed SDKs to stdout on Windows.
                ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            };

            var (exitCode, stdout, _) = RunDn(["--info"], enableAot: true, extraEnv: env);

            Assert.AreEqual(0, exitCode);

            bool basePathReferencesSdkDir = false;
            foreach (string line in stdout.Split('\n'))
            {
                if (line.Contains("Base Path:") && line.Contains(sdkSubDir))
                {
                    basePathReferencesSdkDir = true;
                    break;
                }
            }

            Assert.IsTrue(basePathReferencesSdkDir,
                $"--info Base Path did not reference the resolved SDK directory '{sdkSubDir}'. Output:\n{stdout}");

            var (versionExitCode, versionOutput, _) = RunDn(["--version"], enableAot: true, extraEnv: env);
            Assert.AreEqual(0, versionExitCode);
            Assert.AreEqual(expectedVersion, versionOutput.Trim());
        }
        finally
        {
            Directory.Delete(sdkSubDir, recursive: true);
        }
    }

    [TestMethod]
    public void AotInfo_WithEnableAot_OutputsInfoAndExitsZero()
    {
        SkipIfDnUnavailable();

        var (exitCode, stdout, _) = RunDn(["--info"], enableAot: true);

        Assert.AreEqual(0, exitCode);
        stdout.Should().Contain(".NET SDK:");
        stdout.Should().Contain("Version:");
        stdout.Should().Contain("Workload version:");
        stdout.Should().Contain("MSBuild version:");
        stdout.Should().Contain("Runtime Environment:");
    }

    [TestMethod]
    public void AotNoArgs_WithEnableAot_ShowsUsage()
    {
        SkipIfDnUnavailable();

        var (exitCode, stdout, _) = RunDn([], enableAot: true);

        Assert.AreEqual(0, exitCode);
        stdout.Should().Contain("Usage:");
    }

    [TestMethod]
    [DataRow("dotnet bu", 9, new[] { "build", "build-server", "msbuild" })]
    [DataRow("dotnet --ver", 12, new[] { "--version" })]
    public void AotComplete_RootLabels_RunWithoutManagedFallbackOrFirstRunSideEffects(
        string input, int position, string[] expected)
    {
        SkipIfDnUnavailable();

        string testDirectory = Path.Combine(Path.GetTempPath(), $"dotnet-aot-complete-{Guid.NewGuid():N}");
        string sdkDirectory = Path.Combine(testDirectory, "sdk");
        string cliHome = Path.Combine(testDirectory, "home");
        Directory.CreateDirectory(sdkDirectory);
        Directory.CreateDirectory(cliHome);

        var environment = new Dictionary<string, string>
        {
            ["DOTNET_AOT_SDK_DIR"] = sdkDirectory,
            ["DOTNET_AOT_LIBRARY_DIR"] = sdkDirectory,
            ["DOTNET_CLI_HOME"] = cliHome,
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = bool.TrueString,
            ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = bool.FalseString,
            ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = bool.FalseString,
            ["DOTNET_SKIP_WORKLOAD_INTEGRITY_CHECK"] = bool.TrueString,
            ["DOTNET_NOLOGO"] = bool.FalseString,
        };

        try
        {
            CopyAotLibrary(sdkDirectory);

            var (exitCode, stdout, stderr) = RunDn(
                ["complete", "--position", position.ToString(), input],
                enableAot: true,
                extraEnv: environment);

            Assert.AreEqual(0, exitCode, stderr);
            Assert.IsTrue(string.IsNullOrEmpty(stderr), stderr);
            Assert.AreSequenceEqual(
                expected,
                stdout.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            Assert.IsFalse(File.Exists(Path.Combine(
                cliHome,
                ".dotnet",
                FirstTimeUseNoticeSentinel.SENTINEL)));
            Assert.IsEmpty(Directory.EnumerateFiles(cliHome, "*.sentinel", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    [TestMethod]
    public void AotComplete_CommandSpecificProviders_FallBackToManaged()
    {
        SkipIfDnUnavailable();

        string testDirectory = Path.Combine(Path.GetTempPath(), $"dotnet-aot-complete-fallback-{Guid.NewGuid():N}");
        string sdkDirectory = Path.Combine(testDirectory, "sdk");
        string cliHome = Path.Combine(testDirectory, "home");
        string customHive = Path.Combine(testDirectory, "hive");
        Directory.CreateDirectory(sdkDirectory);
        Directory.CreateDirectory(cliHome);

        var environment = new Dictionary<string, string>
        {
            ["DOTNET_AOT_SDK_DIR"] = sdkDirectory,
            ["DOTNET_AOT_LIBRARY_DIR"] = sdkDirectory,
            ["DOTNET_CLI_HOME"] = cliHome,
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = bool.TrueString,
            ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = bool.FalseString,
            ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = bool.FalseString,
            ["DOTNET_SKIP_WORKLOAD_INTEGRITY_CHECK"] = bool.TrueString,
            ["DOTNET_NOLOGO"] = bool.TrueString,
        };
        string completionInput = $"new --debug:custom-hive \"{customHive}\" ";

        try
        {
            // The SDK root must contain both the loaded native library and the managed fallback.
            string managedSdkDirectory = Environment.GetEnvironmentVariable("DOTNET_AOT_SDK_DIR")
                ?? Path.GetDirectoryName(FindDnPath()!)!;
            // Template providers discover installed packages relative to this SDK's Sdks directory.
            environment["MSBuildSDKsPath"] = Path.Combine(managedSdkDirectory, "Sdks");
            foreach (string file in Directory.EnumerateFiles(managedSdkDirectory))
            {
                File.Copy(file, Path.Combine(sdkDirectory, Path.GetFileName(file)));
            }
            CopyAotLibrary(sdkDirectory);

            var (warmupExitCode, _, warmupError) = RunDn(
                ["complete", completionInput],
                enableAot: true,
                extraEnv: environment);
            Assert.AreEqual(0, warmupExitCode, warmupError);

            var (aotExitCode, aotOutput, aotError) = RunDn(
                ["complete", completionInput],
                enableAot: true,
                extraEnv: environment);
            var (managedExitCode, managedOutput, managedError) = RunDn(
                ["complete", completionInput],
                enableAot: false,
                extraEnv: environment);

            Assert.AreEqual(0, aotExitCode, aotError);
            Assert.AreEqual(0, managedExitCode, managedError);
            Assert.IsTrue(string.IsNullOrEmpty(aotError), aotError);
            Assert.IsTrue(string.IsNullOrEmpty(managedError), managedError);
            aotOutput.Should().Contain("console");
            Assert.AreEqual(managedOutput, aotOutput);
        }
        finally
        {
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    private static void CopyAotLibrary(string sdkDirectory)
    {
        string aotLibraryDirectory = Environment.GetEnvironmentVariable("DOTNET_AOT_LIBRARY_DIR")
            ?? Path.GetDirectoryName(FindDnPath()!)!;
        string aotLibraryFileName = OperatingSystem.IsWindows() ? "dotnet-aot.dll"
            : OperatingSystem.IsMacOS() ? "libdotnet-aot.dylib"
            : "libdotnet-aot.so";
        File.Copy(
            Path.Combine(aotLibraryDirectory, aotLibraryFileName),
            Path.Combine(sdkDirectory, aotLibraryFileName),
            overwrite: true);
    }

    /// <summary>
    /// Verifies synthetic no-build launch across explicit, positional, shorthand, and profile forms, plus conservative managed fallback.
    /// </summary>
    [TestMethod]
    public void AotRun_NoBuildSyntheticCache_LaunchesAndConservativelyFallsBack()
    {
        SkipIfDnUnavailable();

        string testDirectory = TestPathUtility.ResolveTempPrefixLink(
            Path.Join(Path.GetTempPath(), $"dotnet-aot-run-file-{Guid.NewGuid():N}"));
        Directory.CreateDirectory(testDirectory);
        string? nugetConfigPath = Environment.GetEnvironmentVariable("DOTNET_AOT_TEST_NUGET_CONFIG");
        if (string.IsNullOrEmpty(nugetConfigPath) || !File.Exists(nugetConfigPath))
        {
            Assert.Inconclusive("DOTNET_AOT_TEST_NUGET_CONFIG must identify the NuGet configuration for cached run-file integration setup.");
        }
        File.Copy(nugetConfigPath, Path.Join(testDirectory, "NuGet.config"));

        string entryPointPath = Path.Join(testDirectory, "Program.cs");
        File.WriteAllText(entryPointPath, """
            if (Environment.GetEnvironmentVariable("REPORT_PROFILE") == "1")
            {
                Console.WriteLine(
                    "AOT_PROFILE:" +
                    Environment.GetEnvironmentVariable("TEST_AOT_RUN") + ":" +
                    string.Join("|", args) + ":" +
                    Environment.GetEnvironmentVariable("PROFILE_ONLY") + ":" +
                    Environment.GetEnvironmentVariable("ASPNETCORE_URLS") + ":" +
                    Environment.GetEnvironmentVariable("DOTNET_LAUNCH_PROFILE") + ":" +
                    Environment.CurrentDirectory);
            }
            else
            {
                Console.WriteLine("AOT_RUN_FILE:" + Environment.GetEnvironmentVariable("TEST_AOT_RUN") + ":" + string.Join("|", args));
            }
            """);
        string artifactsPath = VirtualProjectBuilder.GetArtifactsPath(entryPointPath);
        if (Directory.Exists(artifactsPath))
        {
            Directory.Delete(artifactsPath, recursive: true);
        }

        string? hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrEmpty(hostPath) || !File.Exists(hostPath))
        {
            Assert.Inconclusive("DOTNET_HOST_PATH must identify the dotnet host for cached run-file integration setup.");
        }

        var environment = CreateRunEnvironment(hostPath);

        try
        {
            var setupEnvironment = new Dictionary<string, string>(environment)
            {
                ["DOTNET_CLI_ENABLEAOT"] = bool.FalseString,
                ["DOTNET_HOST_PATH"] = hostPath,
            };
            var (setupExitCode, setupOutput, setupError) = RunProcess(
                hostPath,
                ["run", "--file", entryPointPath, "--no-launch-profile"],
                testDirectory,
                setupEnvironment);

            Assert.AreEqual(0, setupExitCode, setupOutput + setupError);
            Assert.AreEqual("AOT_RUN_FILE::", setupOutput.Trim());

            string successCachePath = Path.Join(artifactsPath, FileBasedAppRunPlan.BuildSuccessCacheFileName);
            RunFileBuildCacheEntry? syntheticCacheEntry;
            using (FileStream stream = File.OpenRead(successCachePath))
            {
                syntheticCacheEntry = JsonSerializer.Deserialize(
                    stream,
                    RunFileBuildCacheJsonSerializerContext.Default.RunFileBuildCacheEntry);
            }
            Assert.IsNotNull(syntheticCacheEntry);
            syntheticCacheEntry.BuildLevel = BuildLevel.Csc;
            syntheticCacheEntry.Run = null;
            syntheticCacheEntry.BuildResultFile = null;
            syntheticCacheEntry.CscArguments = [];
            using (FileStream stream = File.Create(successCachePath))
            {
                JsonSerializer.Serialize(
                    stream,
                    syntheticCacheEntry,
                    RunFileBuildCacheJsonSerializerContext.Default.RunFileBuildCacheEntry);
            }

            environment["DOTNET_CLI_CONTEXT_VERBOSE"] = bool.TrueString;
            environment["DOTNET_CLI_CONTEXT_VERBOSE_TO_STDERR"] = bool.TrueString;
            var (exitCode, stdout, stderr) = RunDn(
                [
                    "run",
                    "--file", entryPointPath,
                    "--no-build",
                    "--no-launch-profile",
                    "-e", "TEST_AOT_RUN=value",
                    "--", "arg one", "--flag",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, exitCode, stderr);
            Assert.AreEqual("AOT_RUN_FILE:value:arg one|--flag", stdout.Trim());
            Assert.Contains("AOT run tier: LaunchOnly (NoBuildSyntheticCache).", stderr);
            Assert.DoesNotContain("Getting target command: for csc-built program.", stderr);

            var (positionalExitCode, positionalStdout, positionalStderr) = RunDn(
                [
                    "run",
                    entryPointPath,
                    "--no-build",
                    "--no-launch-profile",
                    "-e", "TEST_AOT_RUN=value",
                    "--", "arg one", "--flag",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, positionalExitCode, positionalStderr);
            Assert.AreEqual("AOT_RUN_FILE:value:arg one|--flag", positionalStdout.Trim());
            Assert.Contains("AOT run tier: LaunchOnly (NoBuildSyntheticCache).", positionalStderr);
            Assert.DoesNotContain("Getting target command: for csc-built program.", positionalStderr);

            var (shorthandExitCode, shorthandStdout, shorthandStderr) = RunDn(
                [
                    entryPointPath,
                    "--no-build",
                    "--no-launch-profile",
                    "-e", "TEST_AOT_RUN=value",
                    "--", "arg one", "--flag",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, shorthandExitCode, shorthandStderr);
            Assert.AreEqual("AOT_RUN_FILE:value:arg one|--flag", shorthandStdout.Trim());
            Assert.Contains("AOT run tier: LaunchOnly (NoBuildSyntheticCache).", shorthandStderr);
            Assert.DoesNotContain("Getting target command: for csc-built program.", shorthandStderr);

            var launchArtifacts = FileBasedAppRunPlan.GetCscBuiltProgramLaunchArtifacts(entryPointPath, artifactsPath);
            string profileWorkingDirectory = Path.Join(testDirectory, "profile-working-directory");
            Directory.CreateDirectory(profileWorkingDirectory);
            string launchSettingsPath = Path.Join(testDirectory, "Program.run.json");
            WriteLaunchSettings(launchSettingsPath, launchArtifacts.AppHost);

            var (projectProfileExitCode, projectProfileStdout, projectProfileStderr) = RunDn(
                [
                    "run",
                    "--file", entryPointPath,
                    "--no-build",
                    "--launch-profile", "ProjectProfile",
                    "-e", "TEST_AOT_RUN=cli-value",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, projectProfileExitCode, projectProfileStderr);
            Assert.AreEqual(
                $"AOT_PROFILE:cli-value:profileArg1|profileArg2:profile-value:https://localhost:5001:ProjectProfile:{testDirectory}",
                projectProfileStdout.Trim());
            Assert.Contains($"Using launch settings from {launchSettingsPath}", projectProfileStderr);
            Assert.Contains("AOT run tier: LaunchOnly (NoBuildSyntheticCache).", projectProfileStderr);
            Assert.DoesNotContain("Getting target command: for csc-built program.", projectProfileStderr);

            var (shorthandProfileExitCode, shorthandProfileStdout, shorthandProfileStderr) = RunDn(
                [
                    entryPointPath,
                    "--no-build",
                    "--launch-profile", "ProjectProfile",
                    "-e", "TEST_AOT_RUN=cli-value",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, shorthandProfileExitCode, shorthandProfileStderr);
            Assert.AreEqual(projectProfileStdout.Trim(), shorthandProfileStdout.Trim());
            Assert.Contains("AOT run tier: LaunchOnly (NoBuildSyntheticCache).", shorthandProfileStderr);

            byte[] successCacheBeforeExecutableProfile = File.ReadAllBytes(successCachePath);
            File.Delete(successCachePath);
            DateTime artifactsTimeBeforeExecutableProfile = Directory.GetLastWriteTimeUtc(artifactsPath);

            var (executableProfileExitCode, executableProfileStdout, executableProfileStderr) = RunDn(
                [
                    "run",
                    "--file", entryPointPath,
                    "--no-build",
                    "--launch-profile", "ExecutableProfile",
                    "-e", "TEST_AOT_RUN=cli-value",
                    "--", "cli arg",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, executableProfileExitCode, executableProfileStderr);
            Assert.AreEqual(
                $"AOT_PROFILE:cli-value:cli arg:executable-value::ExecutableProfile:{profileWorkingDirectory}",
                executableProfileStdout.Trim());
            Assert.Contains($"Using launch settings from {launchSettingsPath}", executableProfileStderr);
            Assert.Contains("AOT run tier: LaunchOnly (ExecutableLaunchProfile).", executableProfileStderr);
            Assert.DoesNotContain("Getting target command:", executableProfileStderr);
            Assert.AreEqual(artifactsTimeBeforeExecutableProfile, Directory.GetLastWriteTimeUtc(artifactsPath));
            File.WriteAllBytes(successCachePath, successCacheBeforeExecutableProfile);

            string projectPath = Path.Join(testDirectory, "App.csproj");
            File.WriteAllText(projectPath, $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net{{Product.TargetFrameworkVersion}}</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                </Project>
                """);
            var (projectBuildExitCode, projectBuildOutput, projectBuildError) = RunProcess(
                hostPath,
                ["build", projectPath, "--tl:off"],
                testDirectory,
                setupEnvironment);
            Assert.AreEqual(0, projectBuildExitCode, projectBuildOutput + projectBuildError);

            var projectRunEnvironment = new Dictionary<string, string>(environment)
            {
                ["DOTNET_CLI_ENABLEAOT"] = bool.TrueString,
                ["DOTNET_HOST_PATH"] = hostPath,
            };
            var (projectExitCode, projectStdout, projectStderr) = RunProcess(
                hostPath,
                [
                    "run",
                    entryPointPath,
                    "--no-build",
                    "--no-launch-profile",
                    "-e", "TEST_AOT_RUN=value",
                    "--", "arg one", "--flag",
                ],
                testDirectory,
                projectRunEnvironment);

            Assert.AreEqual(0, projectExitCode, projectStderr);
            Assert.AreEqual($"AOT_RUN_FILE:value:{entryPointPath}|arg one|--flag", projectStdout.Trim());
            Assert.DoesNotContain("AOT run tier: LaunchOnly", projectStderr);

            var (projectShorthandExitCode, projectShorthandStdout, projectShorthandStderr) = RunDn(
                [
                    entryPointPath,
                    "--no-build",
                    "--no-launch-profile",
                    "-e", "TEST_AOT_RUN=value",
                    "--", "arg one", "--flag",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, projectShorthandExitCode, projectShorthandStderr);
            Assert.AreEqual("AOT_RUN_FILE:value:arg one|--flag", projectShorthandStdout.Trim());
            Assert.Contains("AOT run tier: LaunchOnly (NoBuildSyntheticCache).", projectShorthandStderr);
            File.Delete(projectPath);

            File.AppendAllText(entryPointPath, $"{Environment.NewLine}// #: conservative fallback");
            RunFileBuildCacheEntry? fallbackCacheEntry;
            using (FileStream stream = File.OpenRead(successCachePath))
            {
                fallbackCacheEntry = JsonSerializer.Deserialize(
                    stream,
                    RunFileBuildCacheJsonSerializerContext.Default.RunFileBuildCacheEntry);
            }
            Assert.IsNotNull(fallbackCacheEntry);
            fallbackCacheEntry.CscArguments = ["/nologo"];
            using (FileStream stream = File.Create(successCachePath))
            {
                JsonSerializer.Serialize(
                    stream,
                    fallbackCacheEntry,
                    RunFileBuildCacheJsonSerializerContext.Default.RunFileBuildCacheEntry);
            }
            File.SetLastWriteTimeUtc(entryPointPath, File.GetLastWriteTimeUtc(successCachePath).AddSeconds(2));
            byte[] successCacheBeforeFallback = File.ReadAllBytes(successCachePath);

            var (fallbackExitCode, fallbackStdout, fallbackStderr) = RunDn(
                [
                    "run",
                    "--file", entryPointPath,
                    "--no-build",
                    "--no-launch-profile",
                    "-e", "TEST_AOT_RUN=value",
                    "--", "arg one", "--flag",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, fallbackExitCode, fallbackStderr);
            Assert.AreEqual("AOT_RUN_FILE:value:arg one|--flag", fallbackStdout.Trim());
            Assert.Contains("Getting target command: for csc-built program.", fallbackStderr);
            Assert.DoesNotContain("AOT run tier: LaunchOnly", fallbackStderr);
            Assert.AreSequenceEqual(successCacheBeforeFallback, File.ReadAllBytes(successCachePath));
        }
        finally
        {
            Directory.Delete(testDirectory, recursive: true);
            if (Directory.Exists(artifactsPath))
            {
                Directory.Delete(artifactsPath, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that the product muxer launches validated cached run properties without rewriting the cache.
    /// </summary>
    [TestMethod]
    public void AotRun_ValidatedCachedRunPropertiesLaunches()
    {
        SkipIfDnUnavailable();

        string testDirectory = Path.Join(Path.GetTempPath(), $"dotnet-aot-run-file-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);
        string entryPointPath = Path.Join(testDirectory, "Program.cs");
        File.WriteAllText(entryPointPath, """
            #:property AssemblyName=CachedApp
            #:property PublishAot=false
            Console.WriteLine("AOT_CACHED:v1:" + Environment.GetEnvironmentVariable("TEST_AOT_RUN") + ":" + string.Join("|", args));
            """);
        string artifactsPath = VirtualProjectBuilder.GetArtifactsPath(entryPointPath);
        if (Directory.Exists(artifactsPath))
        {
            Directory.Delete(artifactsPath, recursive: true);
        }

        string? hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrEmpty(hostPath) || !File.Exists(hostPath))
        {
            Assert.Inconclusive("DOTNET_HOST_PATH must identify the dotnet host for cached-run integration setup.");
        }

        var environment = CreateRunEnvironment(hostPath);
        var setupEnvironment = new Dictionary<string, string>(environment)
        {
            ["DOTNET_CLI_ENABLEAOT"] = bool.FalseString,
            ["DOTNET_HOST_PATH"] = hostPath,
        };

        try
        {
            var (setupExitCode, setupOutput, setupError) = RunProcess(
                hostPath,
                ["run", "--file", entryPointPath, "--no-launch-profile"],
                testDirectory,
                setupEnvironment);
            Assert.AreEqual(0, setupExitCode, setupOutput + setupError);
            Assert.AreEqual("AOT_CACHED:v1::", setupOutput.Trim());

            string successCachePath = Path.Join(artifactsPath, FileBasedAppRunPlan.BuildSuccessCacheFileName);
            byte[] successCacheBeforeNativeLaunch = File.ReadAllBytes(successCachePath);
            environment["DOTNET_CLI_CONTEXT_VERBOSE"] = bool.TrueString;
            environment["DOTNET_CLI_CONTEXT_VERBOSE_TO_STDERR"] = bool.TrueString;

            var (exitCode, stdout, stderr) = RunDn(
                [
                    "run",
                    "--file", entryPointPath,
                    "--no-launch-profile",
                    "-e", "TEST_AOT_RUN=value",
                    "--", "arg one", "--flag",
                ],
                enableAot: true,
                extraEnv: environment,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, exitCode, stderr);
            Assert.AreEqual("AOT_CACHED:v1:value:arg one|--flag", stdout.Trim());
            Assert.Contains("AOT run tier: CachedLaunch (CacheValid).", stderr);
            Assert.DoesNotContain("Getting target command:", stderr);
            Assert.AreSequenceEqual(successCacheBeforeNativeLaunch, File.ReadAllBytes(successCachePath));
        }
        finally
        {
            Directory.Delete(testDirectory, recursive: true);
            if (Directory.Exists(artifactsPath))
            {
                Directory.Delete(artifactsPath, recursive: true);
            }
        }
    }

    private static void WriteLaunchSettings(string path, string executablePath)
    {
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteStartObject("profiles");

        writer.WriteStartObject("ProjectProfile");
        writer.WriteString("commandName", "Project");
        writer.WriteString("commandLineArgs", "profileArg1 profileArg2");
        writer.WriteString("applicationUrl", "https://localhost:5001");
        writer.WriteStartObject("environmentVariables");
        writer.WriteString("REPORT_PROFILE", "1");
        writer.WriteString("PROFILE_ONLY", "profile-value");
        writer.WriteString("TEST_AOT_RUN", "profile-value");
        writer.WriteEndObject();
        writer.WriteEndObject();

        writer.WriteStartObject("ExecutableProfile");
        writer.WriteString("commandName", "Executable");
        writer.WriteString("executablePath", executablePath);
        writer.WriteString("workingDirectory", "profile-working-directory");
        writer.WriteString("commandLineArgs", "executableProfileArg");
        writer.WriteStartObject("environmentVariables");
        writer.WriteString("REPORT_PROFILE", "1");
        writer.WriteString("PROFILE_ONLY", "executable-value");
        writer.WriteString("TEST_AOT_RUN", "profile-value");
        writer.WriteEndObject();
        writer.WriteEndObject();

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    [TestMethod]
    public void BuildHelp_ShowsPropertyOptionInNativeAot()
    {
        SkipIfDnUnavailable();

        var (aotExitCode, aotOutput, aotError) = RunDn(["build", "--help"], enableAot: true);

        Assert.AreEqual(0, aotExitCode, aotError);
        aotOutput.Should().Contain($"-p, -property <{CommandDefinitionStrings.PropertyArgumentName}>");
        Regex.Replace(aotOutput, @"\s+", " ").Should().Contain(CommandDefinitionStrings.PropertyOptionDescription);
    }

    [TestMethod]
    [DataRow("--property")]
    [DataRow("-property")]
    [DataRow("/property")]
    [DataRow("/p")]
    [DataRow("-p")]
    [DataRow("--p")]
    public void BuildPropertyAliases_PreserveManagedInvocationFromNativeAot(string alias)
    {
        SkipIfDnUnavailable();

        string directory = Path.Combine(Path.GetTempPath(), $"aot-build-properties-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string projectPath = Path.Combine(directory, "Properties.proj");
            File.WriteAllText(projectPath, "<Project />");
            string[] args =
            [
                "build", projectPath, "--no-restore", "--nologo",
                "--getProperty:First,Second",
                alias, "First=original;Second=two", $"{alias}:First=updated"
            ];

            var (managedExitCode, managedOutput, managedError) = RunDn(args, enableAot: false, workingDirectory: directory);
            var (aotExitCode, aotOutput, aotError) = RunDn(args, enableAot: true, workingDirectory: directory);

            Assert.AreEqual(0, managedExitCode, managedError);
            Assert.AreEqual(0, aotExitCode, aotError);
            Assert.AreEqual(managedOutput, aotOutput);
            using var output = JsonDocument.Parse(aotOutput);
            var properties = output.RootElement.GetProperty("Properties");
            Assert.AreEqual("updated", properties.GetProperty("First").GetString());
            Assert.AreEqual("two", properties.GetProperty("Second").GetString());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void AotBuild_WithEnableAot_FallsBackToManaged()
    {
        SkipIfDnUnavailable();

        string testDirectory = Path.Join(Path.GetTempPath(), $"dotnet-aot-build-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);
        try
        {
            const string projectFileName = "ManagedFallback.proj";
            string projectPath = Path.Join(testDirectory, projectFileName);
            File.Copy(
                Path.Join(AppContext.BaseDirectory, "TestAssets", "AotManagedFallback", projectFileName),
                projectPath);

            var (exitCode, stdout, stderr) = RunDn(
                ["build", projectPath, "--no-restore", "--verbosity", "minimal", "-nologo"],
                enableAot: true,
                workingDirectory: testDirectory);

            Assert.AreEqual(0, exitCode, stdout + stderr);
            Assert.Contains("AOT_MANAGED_FALLBACK:Core", stdout);
        }
        finally
        {
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void AotExternalCommand_WaitsForSecondSigIntBeforeExitingQuietly()
    {
        SkipIfDnUnavailable();

        string testDirectory = Path.Join(Path.GetTempPath(), $"dotnet-aot-cancellation-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);
        string markerPath = Path.Join(testDirectory, "ready");
        string hostTracePath = Path.Join(testDirectory, "host-trace");
        string commandPath = Path.Join(testDirectory, "dotnet-aot-cancellation-test");
        File.WriteAllText(
            commandPath,
            $"#!/bin/sh{Environment.NewLine}echo ready > '{markerPath}'{Environment.NewLine}sleep 30{Environment.NewLine}");
        File.SetUnixFileMode(
            commandPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        ProcessStartInfo startInfo = new(FindDnPath()!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = testDirectory,
        };
        startInfo.ArgumentList.Add("aot-cancellation-test");
        startInfo.Environment["DOTNET_CLI_ENABLEAOT"] = "true";
        startInfo.Environment["DOTNET_CLI_HOME"] = testDirectory;
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false";
        startInfo.Environment["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "false";
        startInfo.Environment["DOTNET_SKIP_WORKLOAD_INTEGRITY_CHECK"] = "true";
        startInfo.Environment["DOTNET_NOLOGO"] = "true";
        startInfo.Environment["DOTNET_HOST_TRACE"] = "1";
        startInfo.Environment["DOTNET_HOST_TRACE_VERBOSITY"] = "4";
        startInfo.Environment["DOTNET_HOST_TRACEFILE"] = hostTracePath;
        startInfo.Environment["PATH"] =
            testDirectory + Path.PathSeparator + startInfo.Environment["PATH"];

        using Process process = new() { StartInfo = startInfo };
        try
        {
            process.Start();
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(TestContext.CancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(TestContext.CancellationToken);
            SpinWait.SpinUntil(() => File.Exists(markerPath), TimeSpan.FromSeconds(10))
                .Should().BeTrue("the external command should start");

            process.SafeHandle.Signal(PosixSignal.SIGINT).Should().BeTrue();
            Thread.Sleep(TimeSpan.FromMilliseconds(750));
            process.HasExited.Should().BeFalse("the first SIGINT should allow the external command to finish");

            Stopwatch stopwatch = Stopwatch.StartNew();
            process.SafeHandle.Signal(PosixSignal.SIGINT).Should().BeTrue();
            process.WaitForExit(10_000).Should().BeTrue();

            ProcessExitStatus status = process.WaitForExitStatus();
            Task.WhenAll(stdoutTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken).GetAwaiter().GetResult();
            string standardError = stderrTask.GetAwaiter().GetResult();
            string diagnostics = $"signal: {status.Signal}, elapsed: {stopwatch.Elapsed}; " +
                $"stdout: {stdoutTask.GetAwaiter().GetResult()}; stderr: {standardError}";
            status.ExitCode.Should().Be(130, "{0}", diagnostics);
            status.Signal.Should().BeNull("{0}", diagnostics);
            if (File.Exists(hostTracePath))
            {
                File.ReadAllText(hostTracePath).Should().NotContain("--- Invoked hostfxr_run_app",
                    "the test must execute the command in the Native AOT CLI, not through managed fallback");
            }
            stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
            standardError.Should().NotContain("Unhandled exception");
            standardError.Should().NotContain("The operation was canceled");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            try { Directory.Delete(testDirectory, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public void Version_WithAotDisabled_StillWorks()
    {
        SkipIfDnUnavailable();

        // With DOTNET_CLI_ENABLEAOT disabled, everything goes through managed fallback
        var (exitCode, stdout, stderr) = RunDn(["--version"], enableAot: false);

        // Managed fallback requires dotnet.dll + all dependencies in the layout.
        // In a partial layout (e.g. local dev with only dn.exe published),
        // the fallback correctly fails because dotnet.dll is missing.
        if (exitCode != 0 && stderr.Contains("dotnet.dll"))
        {
            Assert.Inconclusive("Managed fallback not available (dotnet.dll not in layout)");
        }

        Assert.AreEqual(0, exitCode);
        Assert.IsFalse(string.IsNullOrWhiteSpace(stdout));
    }

    [TestMethod]
    public void Info_WithAotDisabled_ShowsFullInfo()
    {
        SkipIfDnUnavailable();

        var (exitCode, stdout, stderr) = RunDn(["--info"], enableAot: false);

        if (exitCode != 0 && stderr.Contains("dotnet.dll"))
        {
            Assert.Inconclusive("Managed fallback not available (dotnet.dll not in layout)");
        }

        Assert.AreEqual(0, exitCode);
        // Managed fallback should include workload and MSBuild info
        stdout.Should().Contain("Version:");
    }
}
