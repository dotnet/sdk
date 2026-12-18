// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Nodes;
using FakeItEasy;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.TemplateEngine.Abstractions;
using Microsoft.TemplateEngine.Abstractions.Mount;
using Microsoft.TemplateEngine.Orchestrator.RunnableProjects.Abstractions;
using Microsoft.TemplateEngine.Orchestrator.RunnableProjects.ConfigModel;
using Microsoft.TemplateEngine.Orchestrator.RunnableProjects.Macros;
using Microsoft.TemplateEngine.Orchestrator.RunnableProjects.UnitTests.Fakes;
using Microsoft.TemplateEngine.Orchestrator.RunnableProjects.UnitTests.Serialization;
using Microsoft.TemplateEngine.Orchestrator.RunnableProjects.Validation;
using Microsoft.TemplateEngine.TestHelper;

namespace Microsoft.TemplateEngine.Orchestrator.RunnableProjects.UnitTests
{
    [TestClass]
    public class RunnableProjectConfigTests
    {
        public TestContext TestContext { get; set; } = null!;

        private static EnvironmentSettingsHelper s_environmentSettingsHelper = null!;

        [ClassInitialize]
        public static void ClassInitialize(TestContext _)
            => s_environmentSettingsHelper = new EnvironmentSettingsHelper();

        [ClassCleanup]
        public static void ClassCleanup() => s_environmentSettingsHelper?.Dispose();

        private const string InvalidMultiChoiceDefinition = /*lang=json,strict*/ """
            {
                "type": "parameter",
                "description": "sample switch",
                "datatype": "choice",
                "allowMultipleValues": true,
                "choices": [
                {
                    "choice": "First|Choice",
                    "description": "First Sample Choice"

                },
                {
                    "choice": "SecondChoice",
                    "description": "Second Sample Choice"
                },
                {
                    "choice": "ThirdChoice",
                    "description": "Third Sample Choice"

                }
                ],
                "defaultValue ": "ThirdChoice "
            }
            """;

        private const string ValidChoiceDefinition = /*lang=json,strict*/ """
            {
                "type": "parameter",
                "description": "sample switch",
                "datatype": "choice",
                "allowMultipleValues": true,
                "choices": [
                {
                    "choice": "FirstChoice",
                    "description": "First Sample Choice"

                },
                {
                    "choice": "SecondChoice",
                    "description": "Second Sample Choice"
                },
                {
                    "choice": "ThirdChoice",
                    "description": "Third Sample Choice"

                }
                ],
                "defaultValue ": "ThirdChoice "
            }
            """;

        private const string ValidComputedDefinition = /*lang=json,strict*/ """
            {
                "type": "computed",
                "datatype": "bool",
                "value": "10 != 11"
            }
            """;

        private const string ValidCustomMacroDefinition = /*lang=json,strict*/ """
            {
                "type": "fake",
                "generator": "fake",
                "parameters": {
                  "source": "dummy",
                  "pattern": "^hello$",
                  "name": "dummy"
                }
            }
            """;

        [TestMethod]
        [DataRow(ValidChoiceDefinition, false, true)]
        [DataRow(InvalidMultiChoiceDefinition, false, true)]
        [DataRow(ValidChoiceDefinition, true, true)]
        [DataRow(InvalidMultiChoiceDefinition, true, false)]
        public async Task PerformTemplateValidation_ChoiceValuesValidation(string paramDefinition, bool isMultichoice, bool expectedToBeValid)
        {
            //
            // Template content preparation
            //

            Guid inputTestGuid = new("12aa8f4e-a4aa-4ac1-927c-94cb99485ef1");
            string contentFileNamePrefix = "content - ";
            JsonObject choiceParam = JExtensions.ParseJsonObject(paramDefinition);
            choiceParam["AllowMultipleValues"] = isMultichoice;
            TemplateConfigModel config = new TemplateConfigModel("test")
            {
                Name = "name",
                ShortNameList = new[] { "shortName" },
                Symbols = new[]
                {
                    new ParameterSymbol("ParamA", choiceParam, null)
                }
            };

            IDictionary<string, string?> templateSourceFiles = new Dictionary<string, string?>
            {
                // template.json
                { TestFileSystemUtils.DefaultConfigRelativePath, config.ToJsonString() }
            };

            //content
            foreach (string guidFormat in GuidMacroConfig.DefaultFormats.Select(c => c.ToString()))
            {
                templateSourceFiles.Add(contentFileNamePrefix + guidFormat, inputTestGuid.ToString(guidFormat));
            }

            //
            // Dependencies preparation and mounting
            //

            List<(LogLevel, string)> loggedMessages = new();
            InMemoryLoggerProvider loggerProvider = new(loggedMessages);
            IEngineEnvironmentSettings environmentSettings = s_environmentSettingsHelper.CreateEnvironment(addLoggerProviders: new[] { loggerProvider });
            string sourceBasePath = environmentSettings.GetTempVirtualizedPath();

            TestFileSystemUtils.WriteTemplateSource(environmentSettings, sourceBasePath, templateSourceFiles);
            using IMountPoint sourceMountPoint = environmentSettings.MountPath(sourceBasePath);
            RunnableProjectGenerator rpg = new();

            using RunnableProjectConfig templateConfig = new RunnableProjectConfig(environmentSettings, rpg, config, sourceMountPoint.Root);
            await templateConfig.ValidateAsync(ValidationScope.Instantiation, TestContext.CancellationToken);

            if (expectedToBeValid)
            {
                Assert.IsTrue(templateConfig.IsValid);
                Assert.IsEmpty(templateConfig.ValidationErrors.Where(e => e is { Severity: IValidationEntry.SeverityLevel.Error } or { Severity: IValidationEntry.SeverityLevel.Warning }));
            }
            else
            {
                Assert.IsFalse(templateConfig.IsValid);
                IValidationEntry validationError = Assert.ContainsSingle(templateConfig.ValidationErrors.Where(e => e.Severity is IValidationEntry.SeverityLevel.Error or IValidationEntry.SeverityLevel.Warning));
                Assert.AreEqual("MV004", validationError.Code);
                Assert.AreEqual(
                    "Choice parameter 'ParamA' is invalid. It allows multiple values ('AllowMultipleValues=true'), while some of the configured choices contain separator characters ('|', ','). Invalid choices: {First|Choice}",
                    validationError.ErrorMessage);
            }
        }

        [TestMethod]
        [DataRow("ParamA", "FirstChoice", null, false)]
        [DataRow("Param-A", "First.Choice", null, false)]
        [DataRow(@"Param\A", @"First\Choice", null, false)]
        [DataRow("Param/A", "FirstChoice", "MV013", false)]
        [DataRow("/ParamA", "FirstChoice", "MV013", false)]
        [DataRow("ParamA/", "FirstChoice", "MV013", false)]
        [DataRow("ParamA", "First/Choice", "MV014", false)]
        [DataRow("ParamA", "/", "MV014", false)]
        [DataRow("ComputedA", null, null, false)]
        [DataRow("Computed/A", null, null, false)]
        [DataRow("Computed/A", null, null, true)]
        [DataRow("Param/A", "FirstChoice", "MV013", true)]
        [DataRow("ParamA", "First/Choice", "MV014", true)]
        public async Task PerformTemplateValidation_ForwardSlashes(string symbolName, string? choiceName, string? expectedCode, bool isScanning)
        {
            JsonObject symbol = choiceName is null
                ? new JsonObject { ["type"] = "computed", ["value"] = "true" }
                : new JsonObject
                {
                    ["type"] = "parameter",
                    ["datatype"] = "choice",
                    ["choices"] = new JsonArray(new JsonObject { ["choice"] = choiceName }),
                };
            JsonObject configJson = new()
            {
                ["identity"] = "test",
                ["name"] = "name",
                ["shortName"] = "shortName",
                ["symbols"] = new JsonObject { [symbolName] = symbol },
            };
            TemplateConfigModel config = TemplateConfigModel.FromJObject(configJson);

            IEngineEnvironmentSettings environmentSettings = s_environmentSettingsHelper.CreateEnvironment();
            string sourceBasePath = environmentSettings.GetTempVirtualizedPath();
            TestFileSystemUtils.WriteTemplateSource(environmentSettings, sourceBasePath, new Dictionary<string, string?>
            {
                { TestFileSystemUtils.DefaultConfigRelativePath, configJson.ToJsonString() },
            });
            using IMountPoint sourceMountPoint = environmentSettings.MountPath(sourceBasePath);
            using RunnableProjectConfig templateConfig = new(environmentSettings, new RunnableProjectGenerator(), config, sourceMountPoint.Root);
            await templateConfig.ValidateAsync(isScanning ? ValidationScope.Scanning : ValidationScope.Instantiation, TestContext.CancellationToken);

            IValidationEntry[] diagnostics = templateConfig.ValidationErrors
                .Where(e => e.Severity is IValidationEntry.SeverityLevel.Error or IValidationEntry.SeverityLevel.Warning)
                .ToArray();
            if (expectedCode is null)
            {
                Assert.IsEmpty(diagnostics);
            }
            else
            {
                IValidationEntry diagnostic = Assert.ContainsSingle(diagnostics);
                Assert.AreEqual(expectedCode, diagnostic.Code);
                Assert.AreEqual(IValidationEntry.SeverityLevel.Warning, diagnostic.Severity);
                Assert.Contains(symbolName, diagnostic.ErrorMessage);
                if (expectedCode == "MV014")
                {
                    Assert.Contains(choiceName!, diagnostic.ErrorMessage);
                }
            }

            Assert.IsTrue(templateConfig.IsValid);
        }

        [TestMethod]
        public void VerifyComputedSymbolsParsedCorrectly()
        {
            //
            // Template content preparation
            //

            //fill test data here
            TemplateConfigModel config = new TemplateConfigModel("test")
            {
                Name = "name",
                ShortNameList = new[] { "shortName" },
                Symbols = new[]
                {
                    new ComputedSymbol("computed1", JExtensions.ParseJsonObject(ValidComputedDefinition)),
                    new ComputedSymbol("computed2", JExtensions.ParseJsonObject(ValidComputedDefinition))
                }
            };

            //
            // Dependencies preparation and mounting
            //

            IEngineEnvironmentSettings environmentSettings = s_environmentSettingsHelper.CreateEnvironment();

            string sourceBasePath = environmentSettings.GetTempVirtualizedPath();
            using IMountPoint mountPoint = environmentSettings.MountPath(sourceBasePath);
            using RunnableProjectConfig templateConfig = new RunnableProjectConfig(environmentSettings, new RunnableProjectGenerator(), config, mountPoint.Root);

            //verify
            Assert.HasCount(7, templateConfig.GlobalOperationConfig.Macros);
            var evaluatedMacros = templateConfig.GlobalOperationConfig.Macros.Where(m => m.Type == "evaluate");
            Assert.HasCount(2, evaluatedMacros);
            evaluatedMacros.Select(m => m.VariableName).Should().Equal(new string[] { "computed1", "computed2" });
            // default symbols are different for OS
            templateConfig.GlobalOperationConfig.SymbolNames.Count.Should().BeGreaterThanOrEqualTo(3);
            templateConfig.GlobalOperationConfig.SymbolNames.Should().Contain(new string[] { "computed1", "computed2" });
        }

        [TestMethod]
        public void VerifyCustomGeneratedSymbolsParsedCorrectly()
        {
            //
            // Template content preparation
            //

            //fill test data here
            TemplateConfigModel config = new TemplateConfigModel("test")
            {
                Name = "name",
                ShortNameList = new[] { "shortName" },
                Symbols = new[]
                {
                    new GeneratedSymbol("fake1", JExtensions.ParseJsonObject(ValidCustomMacroDefinition))
                }
            };

            //
            // Dependencies preparation and mounting
            //

            IEngineEnvironmentSettings environmentSettings = s_environmentSettingsHelper.CreateEnvironment(
                additionalComponents: new[]
                    {
                        (typeof(IMacro), (IIdentifiedComponent)new FakeMacro()),
                        (typeof(IGeneratedSymbolMacro), new FakeMacro())
                    });

            string sourceBasePath = environmentSettings.GetTempVirtualizedPath();
            using IMountPoint mountPoint = environmentSettings.MountPath(sourceBasePath);
            using RunnableProjectConfig templateConfig = new RunnableProjectConfig(environmentSettings, new RunnableProjectGenerator(), config, mountPoint.Root);

            var customMacros = templateConfig.GlobalOperationConfig.Macros.Where(m => m.Type == "fake");
            //verify
            Assert.HasCount(6, templateConfig.GlobalOperationConfig.Macros);
            Assert.ContainsSingle(customMacros);
            Assert.AreEqual("fake1", customMacros.First().VariableName);
            // default symbols are different for OS
            templateConfig.GlobalOperationConfig.SymbolNames.Count.Should().BeGreaterThanOrEqualTo(2);
            templateConfig.GlobalOperationConfig.SymbolNames.Should().Contain(new string[] { "fake1" });
        }

        [TestMethod]
        public void VerifyDerivedSymbolsParsedCorrectly()
        {
            //
            // Template content preparation
            //

            //fill test data here
            TemplateConfigModel config = new TemplateConfigModel("test")
            {
                Name = "name",
                ShortNameList = new[] { "shortName" },
                Symbols = new[]
                {
                    (BaseSymbol)new ParameterSymbol("original", "whatever"),
                    new DerivedSymbol("derivedTest", valueTransform: "fakeForm", valueSource: "original", replaces: "something")
                }
            };

            //
            // Dependencies preparation and mounting
            //

            IEngineEnvironmentSettings environmentSettings = s_environmentSettingsHelper.CreateEnvironment(
                additionalComponents: new[]
                    {
                        (typeof(IMacro), (IIdentifiedComponent)new FakeMacro()),
                        (typeof(IGeneratedSymbolMacro), new FakeMacro())
                    });

            string sourceBasePath = environmentSettings.GetTempVirtualizedPath();
            using IMountPoint mountPoint = environmentSettings.MountPath(sourceBasePath);
            using RunnableProjectConfig templateConfig = new RunnableProjectConfig(environmentSettings, new RunnableProjectGenerator(), config, mountPoint.Root);

            //verify
            Assert.HasCount(7, templateConfig.GlobalOperationConfig.Macros);
            Assert.ContainsSingle(templateConfig.GlobalOperationConfig.Macros.Where(m => m.VariableName == "derivedTest{-VALUE-FORMS-}identity"));

            templateConfig.GlobalOperationConfig.SymbolNames.Should().Contain(new string[] { "original", "derivedTest" });
        }
    }
}
