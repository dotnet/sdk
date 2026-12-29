// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Moq;

namespace Microsoft.DotNet.HotReload.UnitTests
{
    [TestClass]
    public class HotReloadAgentTest
    {
        [TestMethod]
        public void ClearHotReloadEnvironmentVariables_DoesNotThrow_WhenStartupHooksNotSet()
        {
            // Ensure DOTNET_STARTUP_HOOKS is not set
            var original = Environment.GetEnvironmentVariable("DOTNET_STARTUP_HOOKS");
            try
            {
                Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null);

                // Should not throw NullReferenceException
                HotReloadAgent.ClearHotReloadEnvironmentVariables(typeof(StartupHook));
            }
            finally
            {
                Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", original);
            }
        }

        [TestMethod]
        public void ClearHotReloadEnvironmentVariables_ClearsStartupHook()
        {
            Assert.AreEqual("",
                HotReloadAgent.RemoveCurrentAssembly(typeof(StartupHook), typeof(StartupHook).Assembly.Location));
        }

        [TestMethod]
        public void ClearHotReloadEnvironmentVariables_PreservedOtherStartupHooks()
        {
            var customStartupHook = "/path/mycoolstartup.dll";
            Assert.AreEqual(customStartupHook,
                HotReloadAgent.RemoveCurrentAssembly(typeof(StartupHook), typeof(StartupHook).Assembly.Location + Path.PathSeparator + customStartupHook));
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows)]
        public void ClearHotReloadEnvironmentVariables_RemovesHotReloadStartup_InCaseInvariantManner()
        {
            var customStartupHook = "/path/mycoolstartup.dll";
            Assert.AreEqual(customStartupHook,
                HotReloadAgent.RemoveCurrentAssembly(typeof(StartupHook), customStartupHook + Path.PathSeparator + typeof(StartupHook).Assembly.Location.ToUpperInvariant()));
        }

        [TestMethod]
        public void TopologicalSort_Works()
        {
            // Arrange
            var assembly1 = GetAssembly("System.Private.CoreLib", Array.Empty<AssemblyName>());
            var assembly2 = GetAssembly("System.Text.Json", new[] { new AssemblyName("System.Private.CoreLib"), });
            var assembly3 = GetAssembly("Microsoft.AspNetCore.Components", new[] { new AssemblyName("System.Private.CoreLib"), });
            var assembly4 = GetAssembly("Microsoft.AspNetCore.Components.Web", new[] { new AssemblyName("Microsoft.AspNetCore.Components"), new AssemblyName("System.Text.Json"), });

            var sortedList = MetadataUpdateHandlerInvoker.TopologicalSort(new[] { assembly2, assembly4, assembly1, assembly3 });

            // Assert
            Assert.AreSequenceEqual(new[] { assembly1, assembly2, assembly3, assembly4 }, sortedList, ReferenceEqualityComparer.Instance);
        }

        [TestMethod]
        public void TopologicalSort_IgnoresUnknownReferencedAssemblies()
        {
            // Arrange
            var assembly1 = GetAssembly("System.Private.CoreLib", Array.Empty<AssemblyName>());
            var assembly2 = GetAssembly("System.Text.Json", new[] { new AssemblyName("netstandard"), new AssemblyName("System.Private.CoreLib"), });
            var assembly3 = GetAssembly("Microsoft.AspNetCore.Components", new[] { new AssemblyName("System.Private.CoreLib"), new AssemblyName("Microsoft.Extensions.DependencyInjection"), });
            var assembly4 = GetAssembly("Microsoft.AspNetCore.Components.Web", new[] { new AssemblyName("Microsoft.AspNetCore.Components"), new AssemblyName("System.Text.Json"), });

            var sortedList = MetadataUpdateHandlerInvoker.TopologicalSort(new[] { assembly2, assembly4, assembly1, assembly3 });

            // Assert
            Assert.AreSequenceEqual(new[] { assembly1, assembly2, assembly3, assembly4 }, sortedList, ReferenceEqualityComparer.Instance);
        }

        [TestMethod]
        public void TopologicalSort_WithCycles()
        {
            // Arrange
            var assembly1 = GetAssembly("System.Private.CoreLib", Array.Empty<AssemblyName>());
            var assembly2 = GetAssembly("System.Text.Json", new[] { new AssemblyName("System.Collections.Immutable"), new AssemblyName("System.Private.CoreLib"), });
            var assembly3 = GetAssembly("System.Collections.Immutable", new[] { new AssemblyName("System.Text.Json"), new AssemblyName("System.Private.CoreLib"), });
            var assembly4 = GetAssembly("Microsoft.AspNetCore.Components", new[] { new AssemblyName("System.Private.CoreLib"), new AssemblyName("Microsoft.Extensions.DependencyInjection"), });
            var assembly5 = GetAssembly("Microsoft.AspNetCore.Components.Web", new[] { new AssemblyName("Microsoft.AspNetCore.Components"), new AssemblyName("System.Text.Json"), });

            var sortedList = MetadataUpdateHandlerInvoker.TopologicalSort(new[] { assembly2, assembly4, assembly1, assembly3, assembly5 });

            // Assert
            Assert.AreSequenceEqual(new[] { assembly1, assembly3, assembly2, assembly4, assembly5 }, sortedList, ReferenceEqualityComparer.Instance);
        }

        [TestMethod]
        [DataRow(typeof(HandlerWithClearCache))]
        [DataRow(typeof(HandlerWithUpdateApplication))]
        [DataRow(typeof(HandlerWithUpdateContent))]
        public void GetHandlerActions_SingleAction(Type handlerType)
        {
            var reporter = new AgentReporter();
            var invoker = new MetadataUpdateHandlerInvoker(reporter);
            var actions = invoker.GetUpdateHandlerActions([handlerType]);

            Assert.IsEmpty(reporter.GetAndClearLogEntries(ResponseLoggingLevel.Verbose));

            if (handlerType == typeof(HandlerWithUpdateContent))
            {
                Assert.ContainsSingle(actions.UpdateContentHandlers);
                Assert.IsEmpty(actions.ClearCacheHandlers);
                Assert.IsEmpty(actions.UpdateApplicationHandlers);
            }
            else if (handlerType == typeof(HandlerWithUpdateApplication))
            {
                Assert.ContainsSingle(actions.UpdateApplicationHandlers);
                Assert.IsEmpty(actions.ClearCacheHandlers);
                Assert.IsEmpty(actions.UpdateContentHandlers);
            }
            else if (handlerType == typeof(HandlerWithClearCache))
            {
                Assert.ContainsSingle(actions.ClearCacheHandlers);
                Assert.IsEmpty(actions.UpdateContentHandlers);
                Assert.IsEmpty(actions.UpdateApplicationHandlers);
            }
        }

        [TestMethod]
        public void GetHandlerActions_DiscoversActionsOnTypeWithAllActions()
        {
            var reporter = new AgentReporter();
            var invoker = new MetadataUpdateHandlerInvoker(reporter);
            var actions = invoker.GetUpdateHandlerActions([typeof(HandlerWithAllActions)]);

            Assert.IsEmpty(reporter.GetAndClearLogEntries(ResponseLoggingLevel.Verbose));
            Assert.AreEqual(typeof(HandlerWithAllActions).GetMethod("ClearCache", BindingFlags.Static | BindingFlags.NonPublic), actions.ClearCacheHandlers.Single().Method);
            Assert.AreEqual(typeof(HandlerWithAllActions).GetMethod("UpdateApplication", BindingFlags.Static | BindingFlags.NonPublic), actions.UpdateApplicationHandlers.Single().Method);
            Assert.AreEqual(typeof(HandlerWithAllActions).GetMethod("UpdateContent", BindingFlags.Static | BindingFlags.NonPublic), actions.UpdateContentHandlers.Single().Method);
        }

        [TestMethod]
        public void GetHandlerActions_LogsMessageIfMethodHasIncorrectSignature()
        {
            var reporter = new AgentReporter();
            var invoker = new MetadataUpdateHandlerInvoker(reporter);

            var handlerType = typeof(HandlerWithIncorrectSignature);
            var actions = invoker.GetUpdateHandlerActions([handlerType]);

            var log = reporter.GetAndClearLogEntries(ResponseLoggingLevel.WarningsAndErrors);
            Assert.AreSequenceEqual(
            [
                $"Warning: Type '{handlerType}' has method 'Void ClearCache()' that does not match the required signature.",
                $"Warning: Type '{handlerType}' has method 'Void UpdateContent()' that does not match the required signature.",
                $"Warning: Type '{handlerType}' has method 'Void ReportDiagnostics(System.String[])' that does not match the required signature.",
                $"Warning: Type '{handlerType}' has method 'Void ReportUpdateStarted(Int32)' that does not match the required signature.",
                $"Warning: Type '{handlerType}' has method 'Void OnInitialized()' that does not match the required signature."
            ],
            log.Select(e => $"{e.severity}: {e.message}"));

            Assert.IsEmpty(actions.ClearCacheHandlers);
            Assert.IsEmpty(actions.UpdateContentHandlers);
            Assert.IsEmpty(actions.ReportDiagnosticsHandlers);
            Assert.ContainsSingle(actions.UpdateApplicationHandlers);
        }

        [TestMethod]
        public void ReportDiagnostics_InvokesHandlers()
        {
            var reporter = new AgentReporter();
            var invoker = new MetadataUpdateHandlerInvoker(reporter);
            var actions = invoker.GetUpdateHandlerActions([typeof(HandlerWithReportDiagnostics)]);
            Assert.IsEmpty(reporter.GetAndClearLogEntries(ResponseLoggingLevel.Verbose));

            HandlerWithReportDiagnostics.Log.Clear();
            actions.ReportDiagnostics(reporter, [("error CS0001", HotReloadDiagnosticKind.CompilationError), ("error ENC0002", HotReloadDiagnosticKind.RudeEditError)]);

            Assert.AreSequenceEqual(["error CS0001:1|error ENC0002:2"], HandlerWithReportDiagnostics.Log);

            var logEntry = Assert.ContainsSingle(reporter.GetAndClearLogEntries(ResponseLoggingLevel.WarningsAndErrors));
            Assert.AreEqual(AgentMessageSeverity.Warning, logEntry.severity);
            Assert.StartsWith($"Exception from '{typeof(HandlerWithReportDiagnostics).FullName}.ReportDiagnostics'", logEntry.message);
        }

        [TestMethod]
        public void GetHandlerActions_LogsMessageIfNoActionsAreDiscovered()
        {
            var reporter = new AgentReporter();
            var invoker = new MetadataUpdateHandlerInvoker(reporter);

            var handlerType = typeof(HandlerWithNoActions);
            var actions = invoker.GetUpdateHandlerActions([handlerType]);

            var log = reporter.GetAndClearLogEntries(ResponseLoggingLevel.WarningsAndErrors);
            var logEntry = Assert.ContainsSingle(log);
            Assert.AreEqual(
                $"Expected to find a static method 'ClearCache', 'UpdateApplication', 'UpdateContent', 'ReportDiagnostics', 'ReportUpdateStarted' or 'OnInitialized' on type '{handlerType.AssemblyQualifiedName}' but none exists.", logEntry.message);

            Assert.AreEqual(AgentMessageSeverity.Warning, logEntry.severity);
            Assert.IsEmpty(actions.ClearCacheHandlers);
            Assert.IsEmpty(actions.UpdateApplicationHandlers);
        }

        private static Assembly GetAssembly(string fullName, AssemblyName[] dependencies)
        {
            var assembly = new Mock<Assembly>();
            assembly.Setup(a => a.GetName()).Returns(new AssemblyName(fullName));
            assembly.SetupGet(a => a.FullName).Returns(fullName);
            assembly.Setup(a => a.GetReferencedAssemblies()).Returns(dependencies);
            assembly.Setup(a => a.ToString()).Returns(fullName);
            return assembly.Object;
        }

        private class HandlerWithClearCache
        {
            internal static void ClearCache(Type[]? _) { }
        }

        private class HandlerWithUpdateApplication
        {
            internal static void UpdateApplication(Type[]? _) { }
        }

        private class HandlerWithUpdateContent
        {
            public static void UpdateContent(string assemblyName, bool isApplicationProject, string relativePath, byte[] contents) { }
        }

        private class HandlerWithAllActions
        {
            internal static void ClearCache(Type[]? _) { }
            internal static void UpdateApplication(Type[]? _) { }
            internal static void UpdateContent(string assemblyName, bool isApplicationProject, string relativePath, byte[] contents) { }
        }

        private class HandlerWithIncorrectSignature
        {
            internal static void ClearCache() { }   
            internal static void UpdateContent() { }
            internal static void UpdateApplication(Type[]? _) { }
            internal static void ReportDiagnostics(string[] _) { }
            internal static void ReportUpdateStarted(int _) { }
            internal static void OnInitialized() { }
        }

        private static class HandlerWithReportDiagnostics
        {
            public static readonly List<string> Log = [];

            internal static void ReportDiagnostics(IReadOnlyList<(string message, int kind)> diagnostics)
            {
                Log.Add(string.Join("|", diagnostics.Select(d => $"{d.message}:{d.kind}")));
                throw new InvalidOperationException("Bug!");
            }
        }

        private class HandlerWithNoActions
        {
            internal static void SomeMethod() { }
        }
    }
}
