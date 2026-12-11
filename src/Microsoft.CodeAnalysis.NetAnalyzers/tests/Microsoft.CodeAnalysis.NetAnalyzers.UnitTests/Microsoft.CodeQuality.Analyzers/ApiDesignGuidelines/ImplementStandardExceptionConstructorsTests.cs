// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.CSharp.Analyzers.ApiDesignGuidelines.CSharpImplementStandardExceptionConstructorsAnalyzer,
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.ImplementStandardExceptionConstructorsFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.VisualBasic.Analyzers.ApiDesignGuidelines.BasicImplementStandardExceptionConstructorsAnalyzer,
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.ImplementStandardExceptionConstructorsFixer>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class ImplementStandardExceptionConstructorsTests
    {
        public TestContext TestContext { get; set; }

        #region CSharp Unit Tests

        [TestMethod]
        public async Task CSharp_CA1032_NoDiagnostic_NotDerivingFromExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                //example of a class that doesn't derive from Exception type
                public class NotDerivingFromException
                {
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_CA1032_NoDiagnostic_GoodException1Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                //example of a class that derives from Exception type with all the minimum needed constructors
                public class GoodException1 : Exception
                {
                    public GoodException1()
                    {
                    }
                    public GoodException1(string message): base(message)
                    {
                    }
                    public GoodException1(string message, Exception innerException) : base(message, innerException)
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_CA1032_NoDiagnostic_GoodException2Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                //example of a class that derives from Exception type with all the minimum needed constructors plus an extra constructor
                public class GoodException2 : Exception
                {
                    public GoodException2()
                    {
                    }
                    public GoodException2(string message): base(message)
                    {
                    }
                    public GoodException2(int i, string message)
                    {
                    }
                    public GoodException2(string message, Exception innerException) : base(message, innerException)
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_CA1032_Diagnostic_MissingAllConstructorsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                //example of a class that derives from Exception type and missing all minimum required constructors - in this case system creates a default parameterless constructor
                public class BadException1 : Exception
                {
                }

                """, TestContext.CancellationToken,
            GetCA1032CSharpMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException1", constructor: "public BadException1(string message)"),
            GetCA1032CSharpMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException1", constructor: "public BadException1(string message, Exception innerException)"));
        }

        [TestMethod]
        public async Task CSharp_CA1032_Diagnostic_MissingTwoConstructorsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                //example of a class that derives from Exception type and missing 2 minimum required constructors
                public class BadException2 : Exception
                {
                    public BadException2()
                    {
                    }
                }

                """, TestContext.CancellationToken,
            GetCA1032CSharpMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException2", constructor: "public BadException2(string message)"),
            GetCA1032CSharpMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException2", constructor: "public BadException2(string message, Exception innerException)"));
        }

        [TestMethod]
        public async Task CSharp_CA1032_Diagnostic_MissingDefaultConstructorAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                //example of a class that derives from Exception type with missing default constructor
                public class BadException3 : Exception
                {
                    public BadException3(string message): base(message)
                    {
                    }
                    public BadException3(string message, Exception innerException) : base(message, innerException)
                    {
                    }
                }

                """, TestContext.CancellationToken,
            GetCA1032CSharpMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException3", constructor: "public BadException3()"));
        }

        [TestMethod]
        public async Task CSharp_CA1032_Diagnostic_MissingConstructor2Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                //example of a class that derives from Exception type with missing constructor containing string type parameter
                public class BadException4 : Exception
                {
                    public BadException4()
                    {
                    }
                    public BadException4(string message, Exception innerException) : base(message, innerException)
                    {
                    }
                }

                """, TestContext.CancellationToken,
            GetCA1032CSharpMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException4", constructor: "public BadException4(string message)"));
        }

        [TestMethod]
        public async Task CSharp_CA1032_Diagnostic_MissingConstructor3Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                //example of a class that derives from Exception type with missing constructor containing string type and exception type parameter
                public class BadException5 : Exception
                {
                    public BadException5()
                    {
                    }
                    public BadException5(string message): base(message)
                    {
                    }
                }

                """, TestContext.CancellationToken,
            GetCA1032CSharpMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException5", constructor: "public BadException5(string message, Exception innerException)"));
        }

        [TestMethod]
        public async Task CSharp_CA1032_Diagnostic_SurplusButMissingConstructor3Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                //example of a class that derives from Exception type, and has 3 constructors but missing constructor containing string type parameter only
                public class BadException6 : Exception
                {
                    public BadException6()
                    {
                    }
                    public BadException6(int i, string message)
                    {
                    }
                    public BadException6(string message, Exception innerException) : base(message, innerException)
                    {
                    }
                }

                """, TestContext.CancellationToken,
            GetCA1032CSharpMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException6", constructor: "public BadException6(string message)"));
        }

        #endregion

        #region VB Unit Test

        [TestMethod]
        public async Task Basic_CA1032_NoDiagnostic_NotDerivingFromExceptionAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                'example of a class that doesn't derive from Exception type
                Public Class NotDerivingFromException
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Basic_CA1032_NoDiagnostic_GoodException1Async()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                'example of a class that derives from Exception type with all the minimum needed constructors
                Public Class GoodException1 : Inherits Exception
                    Sub New()
                    End Sub
                    Sub New(message As String)
                    End Sub
                    Sub New(message As String, innerException As Exception)
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Basic_CA1032_NoDiagnostic_GoodException2Async()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                'example of a class that derives from Exception type with all the minimum needed constructors plus an extra constructor
                Public Class GoodException2 : Inherits Exception
                    Sub New()
                    End Sub
                    Sub New(message As String)
                    End Sub
                    Sub New(message As String, innerException As Exception)
                    End Sub
                    Sub New(i As Integer, message As String)
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Basic_CA1032_Diagnostic_MissingAllConstructorsAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                'example of a class that derives from Exception type and missing all minimum required constructors - in this case system creates a default parameterless constructor
                Public Class BadException1 : Inherits Exception
                End Class

                """, TestContext.CancellationToken,
            GetCA1032BasicMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException1", constructor: "Public Sub New(message As String)"),
            GetCA1032BasicMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException1", constructor: "Public Sub New(message As String, innerException As Exception)"));
        }

        [TestMethod]
        public async Task Basic_CA1032_Diagnostic_MissingTwoConstructorsAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                'example of a class that derives from Exception type and missing 2 minimum required constructors
                Public Class BadException2 : Inherits Exception
                    Sub New()
                    End Sub
                End Class

                """, TestContext.CancellationToken,
            GetCA1032BasicMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException2", constructor: "Public Sub New(message As String)"),
            GetCA1032BasicMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException2", constructor: "Public Sub New(message As String, innerException As Exception)"));
        }

        [TestMethod]
        public async Task Basic_CA1032_Diagnostic_MissingDefaultConstructorAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                'example of a class that derives from Exception type with missing default constructor
                Public Class BadException3 : Inherits Exception
                    Sub New(message As String)
                    End Sub
                    Sub New(message As String, innerException As Exception)
                    End Sub
                End Class

                """, TestContext.CancellationToken,
            GetCA1032BasicMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException3", constructor: "Public Sub New()"));
        }

        [TestMethod]
        public async Task Basic_CA1032_Diagnostic_MissingConstructor2Async()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                'example of a class that derives from Exception type with missing constructor containing string type parameter
                Public Class BadException4 : Inherits Exception
                    Sub New()
                    End Sub
                    Sub New(message As String, innerException As Exception)
                    End Sub
                End Class

                """, TestContext.CancellationToken,
            GetCA1032BasicMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException4", constructor: "Public Sub New(message As String)"));
        }

        [TestMethod]
        public async Task Basic_CA1032_Diagnostic_MissingConstructor3Async()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                'example of a class that derives from Exception type with missing constructor containing string type and exception type parameter
                Public Class BadException5 : Inherits Exception
                    Sub New()
                    End Sub
                    Sub New(message As String)
                    End Sub
                End Class

                """, TestContext.CancellationToken,
            GetCA1032BasicMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException5", constructor: "Public Sub New(message As String, innerException As Exception)"));
        }

        [TestMethod]
        public async Task Basic_CA1032_Diagnostic_SurplusButMissingConstructor3Async()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                'example of a class that derives from Exception type, and has 3 constructors but missing constructor containing string type parameter only
                Public Class BadException6 : Inherits Exception
                    Sub New()
                    End Sub
                    Sub New(message As String, innerException As Exception)
                    End Sub
                    Sub New(i As Integer, message As String)
                    End Sub
                End Class

                """, TestContext.CancellationToken,
            GetCA1032BasicMissingConstructorResultAt(line: 4, column: 14, typeName: "BadException6", constructor: "Public Sub New(message As String)"));
        }
        #endregion

        #region Helpers

        private static DiagnosticResult GetCA1032CSharpMissingConstructorResultAt(int line, int column, string typeName, string constructor)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(typeName, constructor);

        private static DiagnosticResult GetCA1032BasicMissingConstructorResultAt(int line, int column, string typeName, string constructor)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(typeName, constructor);

        #endregion
    }
}