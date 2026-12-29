// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.UseAutoValidateAntiforgeryToken,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class UseAutoValidateAntiforgeryTokenTests
    {
        public TestContext TestContext { get; set; }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, DiagnosticDescriptor rule, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
           => VerifyCS.Diagnostic(rule)
               .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
               .WithArguments(arguments);

        protected async Task VerifyCSharpWithDependenciesAsync(string source, params DiagnosticResult[] expected)
        {
            var csharpTest = new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithAspNetCoreMvc,
                TestState =
                {
                    Sources = { source, "public class MyValidateAntiForgeryAttribute : System.Attribute {}" }
                },
            };

            csharpTest.ExpectedDiagnostics.AddRange(expected);

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_ChildrenOfIAsyncAuthorizationFilter_NotCallMethodsOf_DescedantOfIAntiForgery_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        return null;
                    }
                }

                class TestClass : Controller
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """,
            GetCSharpResultAt(26, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpDelete"));
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_ChildrenOfIAuthorizationFilter_NotCallMethodsOf_DescedantOfIAntiForgery_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class FilterClass : IAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public void OnAuthorization (AuthorizationFilterContext context)
                    {
                    }
                }

                class TestClass : Controller
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """,
            GetCSharpResultAt(25, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpDelete"));
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_DerivedIAuthorizationFilter_NotCallMethodsOf_DescedantOfIAntiForgery_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                abstract class AbstractClass : IAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public void OnAuthorization (AuthorizationFilterContext context)
                    {
                        defaultAntiforgery.ValidateRequestAsync(null).Wait();
                    }
                }

                class FilterClass : AbstractClass
                {
                    public void OnAuthorization (AuthorizationFilterContext context)
                    {
                    }
                }

                class TestClass : Controller
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """,
            GetCSharpResultAt(33, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpDelete"));
        }

        [TestMethod]
        public async Task Test_ChildrenOfController_ActionMethodWithHttpPostAndHttpGetAttributes_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class TestClass : Controller
                {
                    [HttpGet]
                    [HttpPost]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """,
            GetCSharpResultAt(13, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpPost"));
        }

        [TestMethod]
        public async Task Test_ChildrenOfController_ActionMethodWithHttpPatchAttribute_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class TestClass : Controller
                {
                    [HttpPatch]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """,
            GetCSharpResultAt(13, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpPatch"));
        }

        [TestMethod]
        public async Task Test_ChildrenOfController_ActionMethodWithHttpPostAttribute_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class TestClass : Controller
                {
                    [HttpPost]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """,
            GetCSharpResultAt(12, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpPost"));
        }

        [TestMethod]
        public async Task Test_ChildrenOfController_ActionMethodWithHttpPutAttribute_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class TestClass : Controller
                {
                    [HttpPut]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """,
            GetCSharpResultAt(12, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpPut"));
        }

        [TestMethod]
        public async Task Test_ChildrenOfController_ActionMethodWithHttpDeleteAttribute_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class TestClass : Controller
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """,
            GetCSharpResultAt(12, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpDelete"));
        }

        [TestMethod]
        public async Task Test_WithoutValidateAntiForgeryAttribute_ActionMethodWithTwoHttpVervAttributes_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class TestClass : Controller
                {
                    [HttpDelete]
                    [HttpPost]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """,
            GetCSharpResultAt(17, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpDelete"));
        }

        [TestMethod]
        public async Task Test_NoValidateAntiForgeryTokenAttribute_ActionMethodMissingHttpVerbAttribute_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class TestClass : Controller
                {
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """,
            GetCSharpResultAt(15, 35, UseAutoValidateAntiforgeryToken.MissHttpVerbAttributeRule, "CustomizedActionMethod"));
        }

        [TestMethod, WorkItem(2844, "https://github.com/dotnet/roslyn-analyzers/issues/2844")]
        public async Task Test_ConcurrencyIssue_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                class TestClass : Controller
                {
                    [HttpPut]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class TestClass2 : Controller
                {
                    [HttpPut]
                    public AcceptedAtActionResult CustomizedActionMethod2 (string actionName)
                    {
                        return null;
                    }
                }

                class TestClass3 : Controller
                {
                    [HttpPut]
                    public AcceptedAtActionResult CustomizedActionMethod3 (string actionName)
                    {
                        return null;
                    }
                }

                class TestClass4 : Controller
                {
                    [HttpPut]
                    public AcceptedAtActionResult CustomizedActionMethod4 (string actionName)
                    {
                        return null;
                    }
                }

                class TestClass5 : Controller
                {
                    [HttpPut]
                    public AcceptedAtActionResult CustomizedActionMethod5 (string actionName)
                    {
                        return null;
                    }
                }
                """,
            GetCSharpResultAt(12, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpPut"),
            GetCSharpResultAt(21, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod2", "HttpPut"),
            GetCSharpResultAt(30, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod3", "HttpPut"),
            GetCSharpResultAt(39, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod4", "HttpPut"),
            GetCSharpResultAt(48, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod5", "HttpPut"));
        }

        [TestMethod]
        public async Task EditorConfigConfiguration_OnlyLookAtDerivedClassesOfController_DefaultValue_DiagnosticAsync()
        {
            var csharpTest = new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithAspNetCoreMvc,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System;
                            using Microsoft.AspNetCore.Mvc;

                            public class MyValidateAntiForgeryAttribute : Attribute {}

                            [MyValidateAntiForgeryAttribute]
                            class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                            {
                            }

                            class TestClass : ControllerBase
                            {
                                [HttpDelete]
                                public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                                {
                                    return null;
                                }
                            }
                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", """
                        root = true

                        [*]
                        dotnet_code_quality.CA5391.exclude_aspnet_core_mvc_controllerbase = false
                        """) }
                },
            };

            csharpTest.ExpectedDiagnostics.Add(
                GetCSharpResultAt(15, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpDelete")
            );

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_ChildrenOfIAsyncAuthorizationFilter_DirectlyCallMethodsOf_ChildrenOfIAntiForgery_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_DerivedFilter_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                abstract class AbstractAuthorizationFilter : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class FilterClass : AbstractAuthorizationFilter
                {
                }

                class TestClass : Controller
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_DerivedFilterOverrides_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : Controller
                {
                }

                abstract class AbstractAuthorizationFilter : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public virtual Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class FilterClass : AbstractAuthorizationFilter
                {
                    public override Task OnAuthorizationAsync (AuthorizationFilterContext content)
                    {
                        return Task.CompletedTask;
                    }
                }

                class TestClass : Controller
                {
                    [HttpPost]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """,
                GetCSharpResultAt(36, 35, UseAutoValidateAntiforgeryToken.UseAutoValidateAntiforgeryTokenRule, "CustomizedActionMethod", "HttpPost"));
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_MethodReferItSelft_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public void BlahMethod(AuthorizationFilterContext context)
                    {
                        OnAuthorizationAsync(context);
                    }

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        if (count > 0)
                        {
                            count--;
                            BlahMethod(context);
                        }

                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }

                    private int count;
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_DelegateField_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                {
                }

                public delegate Task TestDelegate();

                public class ClassContainsDelegateField
                {
                    public TestDelegate delegateField;
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        ClassContainsDelegateField classContainsDelegateField = new ClassContainsDelegateField();
                        classContainsDelegateField.delegateField = () =>
                        {
                            HttpContext httpContext = null;
                            return defaultAntiforgery.ValidateRequestAsync(httpContext);
                        };

                        return classContainsDelegateField.delegateField();
                    }
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_StaticDelegateField_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                {
                }

                public delegate Task TestDelegate(DefaultAntiforgery defaultAntiforgery);

                public class ClassContainsDelegateField
                {
                    public static TestDelegate staticDelegateField = (DefaultAntiforgery defaultAntiforgery) =>
                    {
                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    };
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        return ClassContainsDelegateField.staticDelegateField(defaultAntiforgery);
                    }
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Interface_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                {
                }

                interface BlahInterface
                {
                    void BlahMethod();
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public BlahInterface blahInterface;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        blahInterface.BlahMethod();
                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_ChildrenOfIAsyncAuthorizationFilter_DirectlyCallMethodsOf_ChildrenOfIAntiForgeryImplicitly_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public IAntiforgery antiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return antiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_ChildrenOfIAsyncAuthorizationFilter_DirectlyCallMethodsOf_DescedantOfIAntiForgery_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public MyAntiforgery myAntiforgery;

                    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;
                        return myAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class MyAntiforgery : IAntiforgery
                {
                    public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) => null;
                    public AntiforgeryTokenSet GetTokens(HttpContext httpContext) => null;
                    public Task<bool> IsRequestValidAsync(HttpContext httpContext) => null;
                    public void SetCookieTokenAndHeader(HttpContext httpContext) {}
                    public Task ValidateRequestAsync(HttpContext httpContext) => null;
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod(string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_ChildrenOfIAsyncAuthorizationFilter_IndirectlyCallMethodsOf_ChildrenOfIAntiForgery_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return ThirdMethod(httpContext);
                    }

                    public Task ThirdMethod(HttpContext httpContext)
                    {
                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_ChildrenOfIAsyncAuthorizationFilter_IndirectlyCallMethodsOf_DescedantOfIAntiForgery_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public MyAntiforgery myAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return ThirdMethod(httpContext);
                    }

                    public Task ThirdMethod(HttpContext httpContext)
                    {
                        return myAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class MyAntiforgery : IAntiforgery
                {
                    public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) => null;
                    public AntiforgeryTokenSet GetTokens(HttpContext httpContext) => null;
                    public Task<bool> IsRequestValidAsync(HttpContext httpContext) => null;
                    public void SetCookieTokenAndHeader(HttpContext httpContext) {}
                    public Task ValidateRequestAsync(HttpContext httpContext) => null;
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_DescedantOfIAsyncAuthorizationFilter_DirectlyCallMethodsOf_ChildrenOfIAntiForgery_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                public interface IMyAsyncAuthorizationFilter : IAsyncAuthorizationFilter
                {
                }

                class FilterClass : IMyAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_AddIsAGenericMethod_ChildrenOfIAsyncAuthorizationFilter_DirectlyCallMethodsOf_ChildrenOfIAntiForgery_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_ChildrenOfIFilterMetadata_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class FilterClass : IFilterMetadata
                {
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_Add_DescedantOfIFilterMetadata_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                public interface IMyFilterMetadata : IFilterMetadata
                {
                }

                class MyValidateAntiForgeryClass : IMyFilterMetadata
                {
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(MyValidateAntiForgeryClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_AddIsAGenericMethod_ChildrenOfIFilterMetadata_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class FilterClass : IFilterMetadata
                {
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_AddIsAGenericMethod_DescedantOfIFilterMetadata_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                public interface IMyFilterMetadata : IFilterMetadata
                {
                }

                class MyValidateAntiForgeryClass : IMyFilterMetadata
                {
                }

                class TestClass : ControllerBase
                {
                    [HttpDelete]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(MyValidateAntiForgeryClass));
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ActionMethodIsNotPublic_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class TestClass : ControllerBase
                {
                    [HttpPost]
                    private AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ActionMethodIsStatic_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class TestClass : ControllerBase
                {
                    [HttpPost]
                    public static AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ActionMethodWithNonActionAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass
                {
                }

                class TestClass : ControllerBase
                {
                    [NonAction]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_OverridenMethodWithNonActionAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                {
                }

                class TestClass : Controller
                {
                    [HttpDelete]
                    public override AcceptedAtActionResult AcceptedAtAction (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ActionMethodWitoutAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using Microsoft.AspNetCore.Mvc;

                class TestClass : ControllerBase
                {
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ChildrenOfControllerBase_ActionMethodWithBothValidateAntiForgeryAndHttpPostAttributes_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using Microsoft.AspNetCore.Mvc;

                class TestClass : ControllerBase
                {
                    [MyValidateAntiForgeryAttribute]
                    [HttpPost]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ChildrenOfControllerBase_ActionMethodWithHttpPostAttributeWhileTypeWithValidateAntiForgeryAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class TestClass : ControllerBase
                {
                    [HttpPost]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_NotUsingValidateAntiForgeryAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using Microsoft.AspNetCore.Mvc;

                class TestClass : ControllerBase
                {
                    [HttpPost]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ActionMethodWithHttpGetAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using Microsoft.AspNetCore.Mvc;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                {
                }

                class TestClass : ControllerBase
                {
                    [HttpGet]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ValidateAntiForgeryTokenAttributeOnActionMethod_ActionMethodMissingHttpVerbAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                class TestClass : ControllerBase
                {
                    [MyValidateAntiForgeryAttribute]
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ValidateAntiForgeryTokenAttributeOnController_ActionMethodMissingHttpVerbAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class TestClass : ControllerBase
                {
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_NoValidateAntiForgeryTokenAttribute_ActionMethodMissingHttpVerbAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                class TestClass : ControllerBase
                {
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_GlobalAntiForgeryFilter_ActionMethodMissingHttpVerbAttribute_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Antiforgery.Internal;
                using Microsoft.AspNetCore.Http;
                using Microsoft.AspNetCore.Mvc;
                using Microsoft.AspNetCore.Mvc.Filters;

                [MyValidateAntiForgeryAttribute]
                class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                {
                }

                class FilterClass : IAsyncAuthorizationFilter
                {
                    public DefaultAntiforgery defaultAntiforgery;

                    public Task OnAuthorizationAsync (AuthorizationFilterContext context)
                    {
                        HttpContext httpContext = null;

                        return defaultAntiforgery.ValidateRequestAsync(httpContext);
                    }
                }

                class TestClass : ControllerBase
                {
                    public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                    {
                        return null;
                    }
                }

                class BlahClass
                {
                    public void TestMethod ()
                    {
                        var filterCollection = new FilterCollection ();
                        filterCollection.Add(typeof(FilterClass));
                    }
                }
                """);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("dotnet_code_quality.CA5391.exclude_aspnet_core_mvc_controllerbase = true")]
        public async Task EditorConfigConfiguration_OnlyLookAtDerivedClassesOfController_NonDefaultValue_NoDiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithAspNetCoreMvc,
                TestState =
                {
                    Sources =
                    {
                        """
                            using System;
                            using Microsoft.AspNetCore.Mvc;

                            public class MyValidateAntiForgeryAttribute : Attribute {}

                            [MyValidateAntiForgeryAttribute]
                            class MakeSureValidateAntiForgeryAttributeIsUsedSomeWhereClass : ControllerBase
                            {
                            }

                            class TestClass : ControllerBase
                            {
                                [HttpDelete]
                                public AcceptedAtActionResult CustomizedActionMethod (string actionName)
                                {
                                    return null;
                                }
                            }
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) }
                },
            }.RunAsync(TestContext.CancellationToken);
        }
    }
}
