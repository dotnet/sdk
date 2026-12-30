// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<Microsoft.NetCore.Analyzers.Security.ReviewCodeForCommandExecutionVulnerabilities, Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class ReviewCodeForCommandExecutionVulnerabilitiesTests : TaintedDataAnalyzerTestBase<ReviewCodeForCommandExecutionVulnerabilities, ReviewCodeForCommandExecutionVulnerabilities>
    {
        protected override DiagnosticDescriptor Rule => ReviewCodeForCommandExecutionVulnerabilities.Rule;

        [TestMethod]
        public async Task DoNotWarnAboutTaintedArgumentIfDoesNotEnterSinkAsync()
        {
            await VerifyCSharpWithDependenciesAsync(@"
using System;
using System.Diagnostics;

public partial class WebForm : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        string in1 = Request.Form[""in1""];
        string in2 = Request.Form[""in2""];
        Foo(in1, in2);
    }

    protected void Foo(string a, string b)
    {
        Process p = Process.Start(a, """", b, null, """");
    }
}",
                GetCSharpResultAt(16, 21, 9, 22, "Process Process.Start(string fileName, string arguments, string userName, SecureString password, string domain)", "void WebForm.Foo(string a, string b)", "NameValueCollection HttpRequest.Form", "void WebForm.Page_Load(object sender, EventArgs e)"));
        }

        [TestMethod]
        public async Task DocSample1_CSharp_fileName_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync(@"
using System;
using System.Diagnostics;

public partial class WebForm : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        string input = Request.Form[""in""];
        Process p = Process.Start(input);
    }
}",
                GetCSharpResultAt(10, 21, 9, 24, "Process Process.Start(string fileName)", "void WebForm.Page_Load(object sender, EventArgs e)", "NameValueCollection HttpRequest.Form", "void WebForm.Page_Load(object sender, EventArgs e)"));
        }

        [TestMethod]
        public async Task DocSample1_VB_fileName_DiagnosticAsync()
        {
            await new VerifyVB.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultForTaintedDataAnalysis,
                TestState =
                {
                    Sources =
                    {
                        @"
Imports System
Imports System.Diagnostics

Partial Public Class WebForm
    Inherits System.Web.UI.Page

    Protected Sub Page_Load(sender As Object, eventArgs as EventArgs)
        Dim input As String = Me.Request.Form(""in"")
        Dim p As Process = Process.Start(input)
    End Sub
End Class
",
                    },
                    ExpectedDiagnostics =
                    {
                        GetBasicResultAt(10, 28, 9, 31, "Function Process.Start(fileName As String) As Process", "Sub WebForm.Page_Load(sender As Object, eventArgs As EventArgs)", "Property HttpRequest.Form As NameValueCollection", "Sub WebForm.Page_Load(sender As Object, eventArgs As EventArgs)"),
                    },
                },
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Process_Start_arguments_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync(@"
using System;
using System.Diagnostics;
using System.Web;
using System.Web.UI;

public partial class WebForm : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        string input = Request.Form[""in""];
        Process p = Process.Start(""copy"", input + "" \\\\somewhere\\public"");
    }
}",
                GetCSharpResultAt(12, 21, 11, 24, "Process Process.Start(string fileName, string arguments)", "void WebForm.Page_Load(object sender, EventArgs e)", "NameValueCollection HttpRequest.Form", "void WebForm.Page_Load(object sender, EventArgs e)"));
        }

        [TestMethod]
        public async Task ProcessStartInfo_Constructor_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync(@"
using System;
using System.Diagnostics;
using System.Web;
using System.Web.UI;

public partial class WebForm : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        string input = Request.Form[""in""];
        ProcessStartInfo i = new ProcessStartInfo(input);
    }
}",
                GetCSharpResultAt(12, 30, 11, 24, "ProcessStartInfo.ProcessStartInfo(string fileName)", "void WebForm.Page_Load(object sender, EventArgs e)", "NameValueCollection HttpRequest.Form", "void WebForm.Page_Load(object sender, EventArgs e)"));
        }

        [TestMethod]
        public async Task ProcessStartInfo_Arguments_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync(@"
using System;
using System.Diagnostics;
using System.Web;
using System.Web.UI;

public partial class WebForm : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        string input = Request.Form[""in""];
        ProcessStartInfo i = new ProcessStartInfo(""copy"") 
        {
            Arguments = input + "" \\\\somewhere\\public"",
        };
    }
}",
                GetCSharpResultAt(14, 13, 11, 24, "string ProcessStartInfo.Arguments", "void WebForm.Page_Load(object sender, EventArgs e)", "NameValueCollection HttpRequest.Form", "void WebForm.Page_Load(object sender, EventArgs e)"));
        }

        [TestMethod]
        public async Task AspNetCoreHttpRequest_Process_Start_fileName_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync(@"
using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        string input = Request.Form[""in""];
        Process p = Process.Start(input);

        return View();
    }
}",
                GetCSharpResultAt(10, 21, 9, 24, "Process Process.Start(string fileName)", "IActionResult HomeController.Index()", "IFormCollection HttpRequest.Form", "IActionResult HomeController.Index()"));
        }

        [TestMethod]
        [DataRow("Sink(input);", DisplayName = "Method")]
        [DataRow("Action<string> f = x => Sink(x); f(input);", DisplayName = "Lambda in local")]
        [DataRow("Action<string> f = Sink; f(input);", DisplayName = "Method group in local")]
        [DataRow("Run(x => Sink(x), input);", DisplayName = "Lambda as argument")]
        [DataRow("Run(Sink, input);", DisplayName = "Method group as argument")]
        [DataRow("Local(input); static void Local(string s) => Sink(s);", DisplayName = "Local function")]
        [DataRow("foreach (var x in new[] { input }) Sink(x);", DisplayName = "Body of foreach")]
        [DataRow("foreach (var x in new Items(input)) { }", DisplayName = "GetEnumerator extension")]
        [DataRow("Recursive(input, 1);", DisplayName = "Recursive method")]
        [DataRow("new Derived(input);", DisplayName = "Base constructor")]
        [DataRow("new Primary(input).Run();", DisplayName = "Primary constructor")]
        public async Task SinkReachedIndirectly_DiagnosticAsync(string body)
        {
            var expected = new DiagnosticResult(Rule).WithLocation(0).WithLocation(1).WithArguments(
                "Process Process.Start(string fileName)", "void HomeController.Sink(string s)", "string input", "void HomeController.Index(string input)");

            await GetCSharpDataflowCountAsync(
                GetControllerSource(body, sink: "{|#0:System.Diagnostics.Process.Start(s)|}", parameter: "{|#1:string input|}"),
                withDependencies: true,
                expected);
        }

        [TestMethod]
        [DataRow("_ = new Dto().Name + input;", DisplayName = "Auto-property")]
        [DataRow("_ = new Point(1, input.Length);", DisplayName = "Constructor without body")]
        [DataRow("foreach (var x in new[] { input }) { }", DisplayName = "foreach")]
        [DataRow("using (new Resource()) { } _ = input;", DisplayName = "using statement")]
        [DataRow("using var x = new Resource(); _ = input;", DisplayName = "using declaration")]
        [DataRow("using (new ResourceWithSink()) { } _ = input;", DisplayName = "IDisposable.Dispose is not followed by dataflow analysis")]
        [DataRow("_ = new DateTime(input.Length) - DateTime.Now;", DisplayName = "Operator from metadata")]
        [DataRow("Wrapper x = input; x += x;", DisplayName = "Operators from source")]
        [DataRow("var (x, y) = new Point(1, input.Length);", DisplayName = "Deconstruction")]
        [DataRow("Func<string, int> f = x => x.Length; f(input);", DisplayName = "Delegate")]
        [DataRow("RecursiveWithoutSink(input, 1);", DisplayName = "Recursive methods")]
        public async Task NoReachableSink_SkipsDataflowAsync(string body)
        {
            Assert.AreEqual(0, await GetCSharpDataflowCountAsync(GetControllerSource(body), withDependencies: true));
        }

        [TestMethod]
        [DataRow("foreach (var x in new ItemsWithSink()) { } _ = input;", DisplayName = "foreach")]
        [DataRow("foreach (var x in new ItemsWithSinkInMoveNext()) { } _ = input;", DisplayName = "MoveNext in foreach")]
        [DataRow("Action f = () => { foreach (var x in new ItemsWithSink()) { } }; _ = input;", DisplayName = "foreach in lambda")]
        [DataRow("Local(); _ = input; void Local() { foreach (var x in new ItemsWithSink()) { } }", DisplayName = "foreach in local function")]
        [DataRow("using (new RefResourceWithSink()) { } _ = input;", DisplayName = "using statement with ref struct")]
        [DataRow("using var x = new RefResourceWithSink(); _ = input;", DisplayName = "using declaration with ref struct")]
        [DataRow("lock (new System.Threading.Lock()) { } _ = input;", DisplayName = "lock on System.Threading.Lock from source")]
        public async Task SinkReachedByImplicitCall_RunsDataflowAsync(string body)
        {
            Assert.AreEqual(1, await GetCSharpDataflowCountAsync(GetControllerSource(body), withDependencies: true));
        }

        [TestMethod]
        public async Task SharedRecursiveCallees_RunsDataflowOnlyForMethodsThatReachSinkAsync()
        {
            // The result for a method must not depend on which of the methods that call it is analyzed first.
            Assert.AreEqual(3, await GetCSharpDataflowCountAsync("""
                public class HomeController : Microsoft.AspNetCore.Mvc.Controller
                {
                    public void ReachesSink1(string input) { _ = input; A(1); }
                    public void ReachesSink2(string input) { _ = input; B(1); }
                    public void ReachesSink3(string input) { _ = input; C(1); }
                    public void DoesNotReachSink1(string input) { _ = input; D(1); }
                    public void DoesNotReachSink2(string input) { _ = input; E(1); }

                    private static void A(int n) { if (n > 0) B(n - 1); D(n); }
                    private static void B(int n) { if (n > 0) A(n - 1); C(n); }
                    private static void C(int n) { D(n); System.Diagnostics.Process.Start("constant"); }
                    private static void D(int n) { if (n > 0) E(n - 1); }
                    private static void E(int n) { if (n > 0) D(n - 1); }
                }
                """, withDependencies: true));
        }

        [TestMethod]
        [DataRow(1000, false, 0, DisplayName = "Within the limit, no sink")]
        [DataRow(1100, false, 2, DisplayName = "Beyond the limit, no sink")]
        [DataRow(1100, true, 2, DisplayName = "Beyond the limit, sink")]
        public async Task LongCallChain_RunsDataflowBeyondLimitAsync(int methodCount, bool hasSink, int expectedCount)
        {
            string methods = string.Join("\n", Enumerable.Range(0, methodCount).Select(i => $"    private static void M{i}() => M{i + 1}();"));
            string sink = hasSink ? "System.Diagnostics.Process.Start(\"constant\")" : "System.Console.WriteLine()";

            Assert.AreEqual(expectedCount, await GetCSharpDataflowCountAsync($$"""
                public class HomeController : Microsoft.AspNetCore.Mvc.Controller
                {
                    public void Index1(string input) { _ = input; M0(); }
                    public void Index2(string input) { _ = input; M0(); }

                {{methods}}
                    private static void M{{methodCount}}() => {{sink}};
                }
                """, withDependencies: true));
        }

        [TestMethod]
        public async Task NoSource_SkipsSinkReachabilityCheckAsync()
        {
            var counts = await GetCSharpAnalysisCountsAsync("""
                public class C
                {
                    public string M(string input)
                    {
                        System.Console.WriteLine(input);
                        return N(input).ToString();
                    }

                    private static int N(string input) => input.Length;
                }
                """, withDependencies: true);

            Assert.AreEqual((0, 0, 0), counts);
        }

        private static string GetControllerSource(string body, string sink = "System.Diagnostics.Process.Start(s)", string parameter = "string input") => $$"""
            using System;

            public class HomeController : Microsoft.AspNetCore.Mvc.Controller
            {
                public void Index({{parameter}})
                {
                    {{body}}
                }

                public static void Sink(string s) => {{sink}};

                private static void Run(Action<string> action, string s) => action(s);

                private static void Recursive(string s, int n)
                {
                    if (n > 0)
                        Recursive(s, n - 1);
                    Sink(s);
                }

                private static void RecursiveWithoutSink(string s, int n) => RecursiveWithoutSink2(s, n);

                private static void RecursiveWithoutSink2(string s, int n)
                {
                    if (n > 0)
                        RecursiveWithoutSink(s, n - 1);
                }
            }

            public class Dto { public string Name { get; set; } }

            public class Point(int x, int y)
            {
                public int X { get; } = x;
                public int Y { get; } = y;
                public void Deconstruct(out int x, out int y) { x = X; y = Y; }
            }

            public class Wrapper
            {
                public static implicit operator Wrapper(string s) => new Wrapper();
                public static Wrapper operator +(Wrapper a, Wrapper b) => a;
            }

            public class Base { public Base(string s) { HomeController.Sink(s); } }

            public class Derived : Base { public Derived(string s) : base(s) { } }

            public class Primary(string s) { public void Run() => HomeController.Sink(s); }

            public class Items { public readonly string S; public Items(string s) { S = s; } }

            public static class ItemsExtensions
            {
                public static System.Collections.Generic.IEnumerator<string> GetEnumerator(this Items items)
                {
                    HomeController.Sink(items.S);
                    return null;
                }
            }

            public class ItemsWithSink
            {
                public System.Collections.Generic.IEnumerator<string> GetEnumerator()
                {
                    HomeController.Sink("constant");
                    return null;
                }
            }

            public class ItemsWithSinkInMoveNext
            {
                public int Current => 0;
                public ItemsWithSinkInMoveNext GetEnumerator() => this;
                public bool MoveNext() { HomeController.Sink("constant"); return false; }
            }

            public class Resource : IDisposable { public void Dispose() { } }

            public class ResourceWithSink : IDisposable { public void Dispose() => HomeController.Sink("constant"); }

            public ref struct RefResourceWithSink { public void Dispose() => HomeController.Sink("constant"); }

            namespace System.Threading
            {
                public class Lock
                {
                    public Scope EnterScope() { HomeController.Sink("constant"); return default; }
                    public ref struct Scope { public void Dispose() { } }
                }
            }
            """;
    }
}
