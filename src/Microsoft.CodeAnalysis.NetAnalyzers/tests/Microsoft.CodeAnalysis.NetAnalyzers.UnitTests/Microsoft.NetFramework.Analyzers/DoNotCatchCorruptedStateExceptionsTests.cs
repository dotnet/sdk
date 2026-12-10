// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetFramework.Analyzers.DoNotCatchCorruptedStateExceptionsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetFramework.Analyzers.DoNotCatchCorruptedStateExceptionsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetFramework.Analyzers.UnitTests
{
    [TestClass]
    public class DoNotCatchCorruptedStateExceptionsTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInMethodWithSecurityCriticalAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                            using System;
                            using System.IO;
                            using System.Security;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [SecurityCritical]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System.IO
                            Imports System.Security

                            Namespace TestNamespace
                                Class TestClass
                                    <SecurityCritical> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System.IO
                            Imports System.Security

                            Namespace TestNamespace
                                Class TestClass
                                    <SecurityCritical> _
                                    Public Shared Function TestMethod() as Boolean
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                        End Try
                                        Return True
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInMethodWithHpcseAttributeAsync()
        {
            // Note this is a change from FxCop's previous behavior since we no longer consider SystemCritical.

            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(17, 25, "TestNamespace.TestClass.TestMethod()", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(11, 25, "Public Shared Sub TestMethod()", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    Public Shared Function TestMethod() As Double
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                        End Try
                                        Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
           GetCA2153BasicResultAt(11, 25, "Public Shared Function TestMethod() As Double", "System.Exception")
           );
        }

        [TestMethod]
        public async Task CA2153TestCatchRethrowExceptionInMethodWithHpcseAndSecurityCriticalAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    [SecurityCritical]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                            throw;
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                            Throw
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Function TestMethod() As Double
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                            Throw
                                        End Try
                                        Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInMethodWithHpcseAndSecurityCriticalAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    [SecurityCritical]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(19, 25, "TestNamespace.TestClass.TestMethod()", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(13, 25, "Public Shared Sub TestMethod()", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    < SecurityCritical > _
                                    Public Shared Function TestMethod() As Double
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                        End Try
                                        Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(13, 25, "Public Shared Function TestMethod() As Double", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System
                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    < SecurityCritical > _
                                    Public Shared Function TestMethod() As Double
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As Exception
                                        End Try
                                        Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(14, 25, "Public Shared Function TestMethod() As Double", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchInMethodWithHpcseAndSecurityCriticalAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    [SecurityCritical]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(19, 25, "TestNamespace.TestClass.TestMethod()", "object")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(13, 25, "Public Shared Sub TestMethod()", "Object")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    < SecurityCritical > _
                                    Public Shared Function TestMethod() As Double
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch
                                        End Try
                                        Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(13, 25, "Public Shared Function TestMethod() As Double", "Object")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchsystemExceptionInMethodWithHpcseAndSecurityCriticalAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    [SecurityCritical]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (SystemException e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(19, 25, "TestNamespace.TestClass.TestMethod()", "System.SystemException")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e as System.SystemException
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(13, 25, "Public Shared Sub TestMethod()", "System.SystemException")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    < SecurityCritical > _
                                    Public Shared Function TestMethod() As Double
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e as System.SystemException
                                        End Try
                                        Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(13, 25, "Public Shared Function TestMethod() As Double", "System.SystemException")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchWithFilterInMethodWithHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch when (true)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(17, 25, "TestNamespace.TestClass.TestMethod()", "System.SystemException"));

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch When True
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(11, 25, "Public Shared Sub TestMethod()", "System.SystemException"));
        }

        [TestMethod]
        public async Task CA2153TestCatchVariableWithFilterInMethodWithHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                            using System;
                            using System.IO;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e) when (true)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System.IO
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception When True
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInMethodWithHpcseAndSecurityCriticalClassScopeEverythingAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                [SecurityCritical(SecurityCriticalScope.Everything)]
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(19, 25, "TestNamespace.TestClass.TestMethod()", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                <SecurityCritical(SecurityCriticalScope.Everything)> _
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(13, 25, "Public Shared Sub TestMethod()", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInMethodWithHpcseAndSecurityCriticalClassAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                [SecurityCritical]
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(19, 25, "TestNamespace.TestClass.TestMethod()", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInMethodWithHpcseAndSecurityCriticalClassScopeExcplicitAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                [SecurityCritical(SecurityCriticalScope.Explicit)]
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(19, 25, "TestNamespace.TestClass.TestMethod()", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInMethodWithHpcseAndSecurityCriticalL1AttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            [assembly:SecurityCritical(SecurityCriticalScope.Everything)]
                            [assembly:SecurityRules(SecurityRuleSet.Level1)]
                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(20, 25, "TestNamespace.TestClass.TestMethod()", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInMethodWithHpcseAndSecurityCriticalL2AttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            [assembly:SecurityCritical(SecurityCriticalScope.Everything)]
                            [assembly:SecurityRules(SecurityRuleSet.Level2)]
                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(20, 25, "TestNamespace.TestClass.TestMethod()", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInNestedClassMethodWithOuterHpcseAndSecurityCriticalScopeEverythingAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                [SecurityCritical(SecurityCriticalScope.Everything)]
                                class TestClass
                                {
                                    class NestedClass
                                    {
                                        [HandleProcessCorruptedStateExceptions]
                                        public static void TestMethod()
                                        {
                                            try
                                            {
                                                FileStream fileStream = new FileStream("name", FileMode.Create);
                                            }
                                            catch (Exception e)
                                            {
                                            }
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(21, 29, "TestNamespace.TestClass.NestedClass.TestMethod()", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInNestedClassMethodWithInnerHpcseAndSecurityCriticalScopeEverythingAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [SecurityCritical(SecurityCriticalScope.Everything)]
                                    class NestedClass
                                    {
                                        [HandleProcessCorruptedStateExceptions]
                                        public static void TestMethod()
                                        {
                                            try
                                            {
                                                FileStream fileStream = new FileStream("name", FileMode.Create);
                                            }
                                            catch (Exception e)
                                            {
                                            }
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(21, 29, "TestNamespace.TestClass.NestedClass.TestMethod()", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInNestedClassMethodwithInnerHpcseAndOuterSecurityCriticalAttributesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [SecurityCritical(SecurityCriticalScope.Everything)]
                                    class NestedClass
                                    {
                                        [HandleProcessCorruptedStateExceptions]
                                        public static void TestMethod()
                                        {
                                            try
                                            {
                                                FileStream fileStream = new FileStream("name", FileMode.Create);
                                            }
                                            catch (Exception e)
                                            {
                                            }
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(21, 29, "TestNamespace.TestClass.NestedClass.TestMethod()", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInGetAccessorWithHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    public string SaveNewFile3
                                    {
                                        [HandleProcessCorruptedStateExceptions]
                                        get
                                        {
                                            try
                                            {
                                                AccessViolation();
                                            }
                                            catch (Exception e)
                                            {
                                                Console.WriteLine("CATCH");
                                            }
                                            return "asdf";
                                        }
                                    }

                                    private static void AccessViolation()
                                    {
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(20, 29, "TestNamespace.TestClass.SaveNewFile3.get", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    private xi As Integer
                                    Public ReadOnly Property X() As Integer
                                        <HandleProcessCorruptedStateExceptions> _
                                        <SecurityCritical> _
                                        Get
                                            Try
                                                Dim fileStream As New FileStream("name", FileMode.Create)
                                            Catch e As System.Exception
                                            End Try
                                            Return x
                                        End Get
                                    End Property
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(15, 29, "Public Property Get X() As Integer", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchInGetAccessorWithHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    public string SaveNewFile3
                                    {
                                        [HandleProcessCorruptedStateExceptions]
                                        get
                                        {
                                            try
                                            {
                                                AccessViolation();
                                            }
                                            catch
                                            {
                                                Console.WriteLine("CATCH");
                                            }
                                            return "asdf";
                                        }
                                    }

                                    private static void AccessViolation()
                                    {
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(20, 29, "TestNamespace.TestClass.SaveNewFile3.get", "object")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchSystemExceptionInGetAccessorWithHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    public string SaveNewFile3
                                    {
                                        [HandleProcessCorruptedStateExceptions]
                                        get
                                        {
                                            try
                                            {
                                                AccessViolation();
                                            }
                                            catch (SystemException ex)
                                            {
                                                Console.WriteLine("CATCH");
                                            }
                                            return "asdf";
                                        }
                                    }

                                    private static void AccessViolation()
                                    {
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(20, 29, "TestNamespace.TestClass.SaveNewFile3.get", "System.SystemException")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchInSetAccessorWithHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    public string SaveNewFile3
                                    {
                                        [HandleProcessCorruptedStateExceptions]
                                        set
                                        {
                                            try
                                            {
                                                AccessViolation();
                                            }
                                            catch
                                            {
                                                Console.WriteLine("CATCH");
                                            }
                                        }
                                    }

                                    private static void AccessViolation()
                                    {
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(20, 29, "TestNamespace.TestClass.SaveNewFile3.set", "object")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInSetAccessorWithHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    private string file;
                                    public string SaveNewFile3
                                    {
                                        [HandleProcessCorruptedStateExceptions]
                                        set
                                        {
                                            try
                                            {
                                                AccessViolation();
                                            }
                                            catch (Exception ex)
                                            {
                                                Console.WriteLine("CATCH");
                                            }
                                            file = value;
                                        }
                                    }

                                    private static void AccessViolation()
                                    {
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(21, 29, "TestNamespace.TestClass.SaveNewFile3.set", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System
                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    private xi As Integer
                                    Public WriteOnly Property X() As Integer
                                        <HandleProcessCorruptedStateExceptions> _
                                        <SecurityCritical> _
                                        Set
                                            Try
                                                Dim fileStream As New FileStream("name", FileMode.Create)
                                            Catch e As System.Exception
                                            End Try
                                        End Set
                                    End Property
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
           GetCA2153BasicResultAt(16, 29, "Public Property Set X(Value As Integer)", "System.Exception")
           );
        }

        [TestMethod]
        public async Task CA2153TestCatchIOExceptionInMethodHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fs = new FileStream("fileName", FileMode.Create);
                                        }
                                        catch (IOException ex)
                                        {
                                            throw ex;
                                        }
                                        catch
                                        {
                                            throw;
                                        }
                                        finally
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchIOExceptionSwallowOtherExceptionInMethodHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fs = new FileStream("fileName", FileMode.Create);
                                        }
                                        catch (IOException ex)
                                        {
                                            throw ex;
                                        }
                                        catch
                                        {
                                        }
                                        finally
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(22, 25, "TestNamespace.TestClass.TestMethod()", "object")
            );
        }

        [TestMethod]
        public async Task CA2153TestSwallowAccessViolationExceptionInMethodHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void SaveNewFile7(string fileName)
                                    {
                                        try
                                        {
                                            unsafe
                                            {
                                                byte b = *(byte*)(8762765876); // some code that causes access violation
                                            }
                                        }
                                        catch (AccessViolationException ex)
                                        {
                                            // the AV is ignored here
                                        }
                                        finally
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2153TestSwallowAccessViolationExceptionThenSwallowOtherExceptionInMethodHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    public static void SaveNewFile7(string fileName)
                                    {
                                        try
                                        {
                                            unsafe
                                            {
                                                byte b = *(byte*)(8762765876); // some code that causes access violation
                                            }
                                        }
                                        catch (AccessViolationException ex)
                                        {
                                            // the AV is ignored here
                                        }
                                        catch
                                        {
                                        }
                                        finally
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(25, 25, "TestNamespace.TestClass.SaveNewFile7(string)", "object")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionThrowNotImplementedExceptionInMethodHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    [SecurityCritical]
                                    public static void TestMethod()
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                            throw new NotImplementedException();
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System
                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Sub TestMethod()
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                            Throw New NotImplementedException()
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System
                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Function TestMethod() As Double
                                        Try
                                            Dim fileStream As New FileStream("name", FileMode.Create)
                                        Catch e As System.Exception
                                            Throw New NotImplementedException()
                                        End Try
                                    Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2153TestCatchExceptionInnerCatchThrowIOExceptionInMethodHpcseAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [HandleProcessCorruptedStateExceptions]
                                    [SecurityCritical]
                                    public static void TestMethod()
                                    {
                                        FileStream fileStream = null;
                                        try
                                        {
                                            fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception)
                                        {
                                            try
                                            {
                                                FileStream  anotherFileStream = new FileStream("newName", FileMode.Create);
                                            }
                                            catch (IOException)
                                            {
                                                throw;
                                            }
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken,
            GetCA2153CSharpResultAt(20, 25, "TestNamespace.TestClass.TestMethod()", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Sub TestMethod()
                                        Dim fileStream As FileStream = Nothing
                                        Try
                                            fileStream = New FileStream("name", FileMode.Create)
                                        Catch outerException As System.Exception
                                            Try
                                                Dim anotherFileStream = New FileStream("newName", FileMode.Create)
                                            Catch innerException As IOException
                                                Throw
                                            End Try
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(14, 25, "Public Shared Sub TestMethod()", "System.Exception")
            );

            await VerifyVB.VerifyAnalyzerAsync("""

                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <HandleProcessCorruptedStateExceptions> _
                                    <SecurityCritical> _
                                    Public Shared Function TestMethod() As Double
                                        Dim fileStream As FileStream = Nothing
                                        Try
                                            fileStream = New FileStream("name", FileMode.Create)
                                        Catch outerException As System.Exception
                                            Try
                                                Dim anotherFileStream = New FileStream("newName", FileMode.Create)
                                            Catch innerException As IOException
                                                Throw
                                            End Try
                                        End Try
                                        Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken,
            GetCA2153BasicResultAt(14, 25, "Public Shared Function TestMethod() As Double", "System.Exception")
            );
        }

        [TestMethod]
        public async Task CA2153TestCatchGeneralExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                            using System;
                            using System.IO;
                            using System.Security;
                            using System.Runtime.ExceptionServices;

                            namespace TestNamespace
                            {
                                class TestClass
                                {
                                    [SecurityCritical]
                                    public static void TestMethod()
                                    {
                                        FileStream fileStream = null;
                                        try
                                        {
                                            fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception)
                                        {
                                        }
                                    }
                                }
                            }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <SecurityCritical> _
                                    Public Shared Sub TestMethod()
                                        Dim fileStream As FileStream = Nothing
                                        Try
                                            fileStream = New FileStream("name", FileMode.Create)
                                        Catch outerException As System.Exception
                                        End Try
                                    End Sub
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System.IO
                            Imports System.Security
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                                Class TestClass
                                    <SecurityCritical> _
                                    Public Shared Function TestMethod() As Double
                                        Dim fileStream As FileStream = Nothing
                                        Try
                                            fileStream = New FileStream("name", FileMode.Create)
                                        Catch outerException As System.Exception
                                        End Try
                                        Return 0
                                    End Function
                                End Class
                            End Namespace

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2153TestCatchInsideLambdaExpressionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                            using System;
                            using System.IO;
                            using System.Runtime.ExceptionServices;

                            class TestClass
                            {
                                [HandleProcessCorruptedStateExceptions]
                                public static void TestMethod()
                                {
                                    Action action = () =>
                                    {
                                        try
                                        {
                                            FileStream fileStream = new FileStream("name", FileMode.Create);
                                        }
                                        catch (Exception e)
                                        {
                                        }
                                    };
                                }
                            }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System
                            Imports System.IO
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                	            Class TestClass
                		            <HandleProcessCorruptedStateExceptions> _
                		            Public Shared Sub TestMethod()
                			            Dim action As Action = Function()
                				            Try
                					            Dim fileStream As New FileStream("name", FileMode.Create)
                				            Catch e As Exception
                				            End Try
                			            End Function
                		            End Sub
                	            End Class
                            End Namespace

                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                            Imports System
                            Imports System.IO
                            Imports System.Runtime.ExceptionServices

                            Namespace TestNamespace
                	            Class TestClass
                		            <HandleProcessCorruptedStateExceptions> _
                		            Public Shared Function TestMethod() As Double
                			            Dim action As Action = Function()
                				            Try
                					            Dim fileStream As New FileStream("name", FileMode.Create)
                				            Catch e As Exception
                				            End Try
                                            Return 0
                			            End Function
                		            End Function
                	            End Class
                            End Namespace

                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCA2153CSharpResultAt(int line, int column, string signature, string typeName)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic().WithLocation(line, column).WithArguments(signature, typeName);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetCA2153BasicResultAt(int line, int column, string signature, string typeName)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic().WithLocation(line, column).WithArguments(signature, typeName);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}
