// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotAlwaysSkipTokenValidationInDelegates,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotAlwaysSkipTokenValidationInDelegatesTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [DataRow("AudienceValidator = [|(a, b, c)")]
        [DataRow("LifetimeValidator = [|(a, b, c, d)")]
        public async Task TestLambdaDiagnostic(string declaration)
        {
            string code = $$"""
                using System;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.{{declaration}} => { return true; }|];
                    }
                }
                """;

            await VerifyCSharpAnalyzerAsync(code);
        }

        [TestMethod]
        [DataRow("AudienceValidator = [|(a, b, c)")]
        [DataRow("LifetimeValidator = [|(a, b, c, d)")]
        public async Task TestLambdaWithLiteralValueDiagnostic(string declaration)
        {
            string code = $$"""
                using System;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.{{declaration}} => true|];
                    }
                }
                """;
            await VerifyCSharpAnalyzerAsync(code);
        }

        [TestMethod]
        [DataRow("AudienceValidator")]
        [DataRow("LifetimeValidator")]
        public async Task TestAnonymousMethodDiagnostic(string declaration)
        {
            string code = $$"""
                using System;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.{{declaration}} = [|delegate { return true; }|];
                    }
                }
                """;
            await VerifyCSharpAnalyzerAsync(code);
        }

        [TestMethod]
        public async Task TestDelegateCreationLocalFunctionDiagnostic_LifetimeValidator()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.LifetimeValidator = [|new LifetimeValidator(AcceptAllLifetimes)|];

                        bool AcceptAllLifetimes(
                            DateTime? start,
                            DateTime? end,
                            SecurityToken securityToken,
                            TokenValidationParameters validationParameters)
                        {
                            return true;
                        }
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestDelegateCreationLocalFunctionDiagnostic_AudienceValidator()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator = [|new AudienceValidator(AcceptAllAudiences)|];

                        bool AcceptAllAudiences(
                            IEnumerable<string> audiences,
                            SecurityToken securityToken,
                            TokenValidationParameters validationParameters)
                        {
                            return true;
                        }
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestDelegateCreationDiagnostic_LifetimeValidator()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    bool AcceptAllLifetimes(
                        DateTime? start,
                        DateTime? end,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters)
                    {
                        return true;
                    }

                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.LifetimeValidator = [|new LifetimeValidator(AcceptAllLifetimes)|];
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestDelegateCreationDiagnostic_AudienceValidator()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    bool AcceptAllAudiences(
                        IEnumerable<string> audiences,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters)
                    {
                        return true;
                    }

                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator = [|new AudienceValidator(AcceptAllAudiences)|];
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestDelegateCreationNormalMethodWithLambdaDiagnostic_AudienceValidator()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    bool AcceptAllAudiences(
                        IEnumerable<string> audiences,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters) => true;

                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator = [|new AudienceValidator(AcceptAllAudiences)|];
                    }
                }
                """);
        }

        // Ideally we could detect this but we'll have to rely on CodeQL instead for more robust detection.
        [TestMethod]
        public async Task TestDelegatedMethodFromDifferentAssemblyNoDiagnostic()
        {
            string source1 = """
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                namespace AcceptAllAudiencesNamespace
                {
                    public class AcceptAllAudiencesClass
                    {
                        public static bool AcceptAllAudiences(
                            IEnumerable<string> audiences,
                            SecurityToken securityToken,
                            TokenValidationParameters validationParameters)
                        {
                            return true;
                        }
                    }
                }
                """;

            var source2 = """
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;
                using AcceptAllAudiencesNamespace;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator = new AudienceValidator(AcceptAllAudiencesClass.AcceptAllAudiences);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithWilson,
                TestState =
                {
                    Sources = { source2 },
                },
                SolutionTransforms =
                {
                    (solution, projectId) =>
                    {
                        var sideProject = solution.AddProject("DependencyProject", "DependencyProject", LanguageNames.CSharp)
                            .AddDocument("Dependency.cs", source1).Project
                            .AddMetadataReferences(solution.GetProject(projectId).MetadataReferences)
                            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

                        return sideProject.Solution.GetProject(projectId)
                            .AddProjectReference(new ProjectReference(sideProject.Id))
                            .Solution;
                    }
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        // Ideally we could detect this but we'll have to rely on CodeQL instead for more robust detection.
        [TestMethod]
        public async Task TestDelegatedMethodFromLocalFromDifferentAssemblyNoDiagnostic()
        {
            string source1 = """
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                namespace AcceptAllAudiencesNamespace
                {
                    public class AcceptAllAudiencesClass
                    {
                        public static bool AcceptAllAudiences2(
                            IEnumerable<string> audiences,
                            SecurityToken securityToken,
                            TokenValidationParameters validationParameters)
                        {
                            return true;
                        }
                    }
                }
                """;

            var source2 = """
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;
                using AcceptAllAudiencesNamespace;

                class TestClass
                {
                    public bool AcceptAllAudiences(
                        IEnumerable<string> audiences,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters)
                    {
                        return AcceptAllAudiencesClass.AcceptAllAudiences2(audiences, securityToken, validationParameters);
                    }

                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator = new AudienceValidator(AcceptAllAudiences);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithWilson,
                TestState =
                {
                    Sources = { source2 },
                },
                SolutionTransforms =
                {
                    (solution, projectId) =>
                    {
                        var sideProject = solution.AddProject("DependencyProject", "DependencyProject", LanguageNames.CSharp)
                            .AddDocument("Dependency.cs", source1).Project
                            .AddMetadataReferences(solution.GetProject(projectId).MetadataReferences)
                            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

                        return sideProject.Solution.GetProject(projectId)
                            .AddProjectReference(new ProjectReference(sideProject.Id))
                            .Solution;
                    }
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestLambdaNoDiagnostic()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator = (a, b, c) => { if(a != null) {return true;} return false;};
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestLambdaWithLiteralValueNoDiagnostic()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator = (a, b, c) => false;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestAnonymousMethodNoDiagnostic()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator += delegate { return false; };
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestDelegateCreationLocalFunctionNoDiagnostic()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator  = new AudienceValidator(AcceptAllAudiences);

                        bool AcceptAllAudiences(
                            IEnumerable<string> audiences,
                            SecurityToken securityToken,
                            TokenValidationParameters validationParameters)
                        {
                            if(audiences != null)
                            {
                                return true;
                            }

                            return false;
                        }
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestDelegateCreationNoDiagnostic()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public bool AcceptAllAudiences(
                        IEnumerable<string> audiences,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters)
                    {
                        if(audiences != null)
                        {
                            return true;
                        }

                        return false;
                    }

                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator  = new AudienceValidator(AcceptAllAudiences);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestDelegateCreationNoDiagnostic2()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public bool AcceptAllAudiences(
                        IEnumerable<string> audiences,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters)
                    {
                        if(audiences != null)
                        {
                            return true;
                        }

                        return false;
                    }

                    public void TestMethod()
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestDelegateCreationNormalMethodWithLambdaNoDiagnostic()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public bool AcceptAllAudiences(
                        IEnumerable<string> audiences,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters) => false;

                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator  = new AudienceValidator(AcceptAllAudiences);
                    }
                }
                """);
        }

        // Ideally we could detect this but we'll have to rely on CodeQL instead for more robust detection.
        [TestMethod]
        public async Task TestDelegateCreationFromLocalFromLocalNoDiagnostic()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Collections.Generic;
                using Microsoft.IdentityModel.Tokens;

                class TestClass
                {
                    public bool AcceptAllAudiences2(
                        IEnumerable<string> audiences,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters)
                    {
                        return true;
                    }

                    public bool AcceptAllAudiences(
                        IEnumerable<string> audiences,
                        SecurityToken securityToken,
                        TokenValidationParameters validationParameters)
                    {
                        return AcceptAllAudiences2(
                          audiences,
                          securityToken,
                          validationParameters);
                    }

                    public void TestMethod()
                    {
                        TokenValidationParameters parameters = new TokenValidationParameters();
                        parameters.AudienceValidator  = new AudienceValidator(AcceptAllAudiences);
                    }
                }
                """);
        }

        private async Task VerifyCSharpAnalyzerAsync(string source, params DiagnosticResult[] expected)
        {
            var csharpTest = new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithWilson,
                TestState =
                {
                    Sources = { source },
                },
            };

            csharpTest.ExpectedDiagnostics.AddRange(expected);

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }
    }
}