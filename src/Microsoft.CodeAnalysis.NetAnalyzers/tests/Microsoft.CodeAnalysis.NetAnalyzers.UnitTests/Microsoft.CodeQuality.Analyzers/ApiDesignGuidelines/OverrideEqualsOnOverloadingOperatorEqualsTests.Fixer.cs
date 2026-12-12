// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeAnalysis.Testing.EmptyDiagnosticAnalyzer, // Diagnostic is from the compiler
    Microsoft.CodeQuality.CSharp.Analyzers.ApiDesignGuidelines.CSharpOverrideEqualsOnOverloadingOperatorEqualsFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.VisualBasic.Analyzers.ApiDesignGuidelines.BasicOverrideEqualsOnOverloadingOperatorEqualsAnalyzer,
    Microsoft.CodeQuality.VisualBasic.Analyzers.ApiDesignGuidelines.BasicOverrideEqualsOnOverloadingOperatorEqualsFixer>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class OverrideEqualsOnOverloadingOperatorEqualsFixerTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CS0660Async()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            class {|CS0660:{|CS0661:C|}|}
                            {
                                public static bool operator ==(C c1, C c2) => true;
                                public static bool operator !=(C c1, C c2) => false;
                            }
                            """,
                    },
                },
                FixedState =
                {
                    Sources =
                    {
                        """
                            class {|CS0659:{|CS0661:C|}|}
                            {
                                public static bool operator ==(C c1, C c2) => true;
                                public static bool operator !=(C c1, C c2) => false;

                                public override bool Equals(object obj)
                                {
                                    if (ReferenceEquals(this, obj))
                                    {
                                        return true;
                                    }

                                    if (ReferenceEquals(obj, null))
                                    {
                                        return false;
                                    }

                                    throw new System.NotImplementedException();
                                }
                            }
                            """,
                    },
                },
                SolutionTransforms =
                {
                    (solution, projectId) =>
                    {
                        var compilationOptions = solution.GetProject(projectId).CompilationOptions;
                        compilationOptions = compilationOptions.WithGeneralDiagnosticOption(ReportDiagnostic.Error);
                        return solution.WithProjectCompilationOptions(projectId, compilationOptions);
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS0660_SimplifiedAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            using System;

                            class {|CS0660:{|CS0661:C|}|}
                            {
                                public static bool operator ==(C c1, C c2) => true;
                                public static bool operator !=(C c1, C c2) => false;
                            }
                            """,
                    },
                },
                FixedState =
                {
                    Sources =
                    {
                        """
                            using System;

                            class {|CS0659:{|CS0661:C|}|}
                            {
                                public static bool operator ==(C c1, C c2) => true;
                                public static bool operator !=(C c1, C c2) => false;

                                public override bool Equals(object obj)
                                {
                                    if (ReferenceEquals(this, obj))
                                    {
                                        return true;
                                    }

                                    if (ReferenceEquals(obj, null))
                                    {
                                        return false;
                                    }

                                    throw new NotImplementedException();
                                }
                            }
                            """,
                    },
                },
                SolutionTransforms =
                {
                    (solution, projectId) =>
                    {
                        var compilationOptions = solution.GetProject(projectId).CompilationOptions;
                        compilationOptions = compilationOptions.WithGeneralDiagnosticOption(ReportDiagnostic.Error);
                        return solution.WithProjectCompilationOptions(projectId, compilationOptions);
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2224Async()
        {
            await new VerifyVB.Test
            {
                TestCode = """
                    Class [|C|]
                        Public Shared Operator =(c1 As C, c2 As C) As Boolean
                            Return True
                        End Operator

                        Public Shared Operator <>(c1 As C, c2 As C) As Boolean
                            Return False
                        End Operator
                    End Class
                    """,
                FixedCode = """
                    Class C
                        Public Shared Operator =(c1 As C, c2 As C) As Boolean
                            Return True
                        End Operator

                        Public Shared Operator <>(c1 As C, c2 As C) As Boolean
                            Return False
                        End Operator

                        Public Overrides Function Equals(obj As Object) As Boolean
                            If ReferenceEquals(Me, obj) Then
                                Return True
                            End If

                            If ReferenceEquals(obj, Nothing) Then
                                Return False
                            End If

                            Throw New System.NotImplementedException()
                        End Function
                    End Class
                    """,
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2224_SimplifiedAsync()
        {
            await new VerifyVB.Test
            {
                TestCode = """
                    Imports System

                    Class [|C|]
                        Public Shared Operator =(c1 As C, c2 As C) As Boolean
                            Return True
                        End Operator

                        Public Shared Operator <>(c1 As C, c2 As C) As Boolean
                            Return False
                        End Operator
                    End Class
                    """,
                FixedCode = """
                    Imports System

                    Class C
                        Public Shared Operator =(c1 As C, c2 As C) As Boolean
                            Return True
                        End Operator

                        Public Shared Operator <>(c1 As C, c2 As C) As Boolean
                            Return False
                        End Operator

                        Public Overrides Function Equals(obj As Object) As Boolean
                            If ReferenceEquals(Me, obj) Then
                                Return True
                            End If

                            If ReferenceEquals(obj, Nothing) Then
                                Return False
                            End If

                            Throw New NotImplementedException()
                        End Function
                    End Class
                    """,
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_NestedTypes_FixAllOverridesEqualsOnBothAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            class {|CS0660:{|CS0661:C|}|}
                            {
                                public static bool operator ==(C c1, C c2) => true;
                                public static bool operator !=(C c1, C c2) => false;

                                class {|CS0660:{|CS0661:Nested|}|}
                                {
                                    public static bool operator ==(Nested n1, Nested n2) => true;
                                    public static bool operator !=(Nested n1, Nested n2) => false;
                                }
                            }
                            """,
                    },
                },
                FixedState =
                {
                    Sources =
                    {
                        """
                            class {|CS0659:{|CS0661:C|}|}
                            {
                                public static bool operator ==(C c1, C c2) => true;
                                public static bool operator !=(C c1, C c2) => false;

                                class {|CS0659:{|CS0661:Nested|}|}
                                {
                                    public static bool operator ==(Nested n1, Nested n2) => true;
                                    public static bool operator !=(Nested n1, Nested n2) => false;

                                    public override bool Equals(object obj)
                                    {
                                        if (ReferenceEquals(this, obj))
                                        {
                                            return true;
                                        }

                                        if (ReferenceEquals(obj, null))
                                        {
                                            return false;
                                        }

                                        throw new System.NotImplementedException();
                                    }
                                }

                                public override bool Equals(object obj)
                                {
                                    if (ReferenceEquals(this, obj))
                                    {
                                        return true;
                                    }

                                    if (ReferenceEquals(obj, null))
                                    {
                                        return false;
                                    }

                                    throw new System.NotImplementedException();
                                }
                            }
                            """,
                    },
                },
                SolutionTransforms =
                {
                    (solution, projectId) =>
                    {
                        var compilationOptions = solution.GetProject(projectId).CompilationOptions;
                        compilationOptions = compilationOptions.WithGeneralDiagnosticOption(ReportDiagnostic.Error);
                        return solution.WithProjectCompilationOptions(projectId, compilationOptions);
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Basic_NestedTypes_FixAllOverridesEqualsOnBothAsync()
        {
            await new VerifyVB.Test
            {
                TestCode = """
                    Imports System

                    Class [|C|]
                        Public Shared Operator =(c1 As C, c2 As C) As Boolean
                            Return True
                        End Operator

                        Public Shared Operator <>(c1 As C, c2 As C) As Boolean
                            Return False
                        End Operator

                        Class [|Nested|]
                            Public Shared Operator =(n1 As Nested, n2 As Nested) As Boolean
                                Return True
                            End Operator

                            Public Shared Operator <>(n1 As Nested, n2 As Nested) As Boolean
                                Return False
                            End Operator
                        End Class
                    End Class
                    """,
                FixedCode = """
                    Imports System

                    Class C
                        Public Shared Operator =(c1 As C, c2 As C) As Boolean
                            Return True
                        End Operator

                        Public Shared Operator <>(c1 As C, c2 As C) As Boolean
                            Return False
                        End Operator

                        Class Nested
                            Public Shared Operator =(n1 As Nested, n2 As Nested) As Boolean
                                Return True
                            End Operator

                            Public Shared Operator <>(n1 As Nested, n2 As Nested) As Boolean
                                Return False
                            End Operator

                            Public Overrides Function Equals(obj As Object) As Boolean
                                If ReferenceEquals(Me, obj) Then
                                    Return True
                                End If

                                If ReferenceEquals(obj, Nothing) Then
                                    Return False
                                End If

                                Throw New NotImplementedException()
                            End Function
                        End Class

                        Public Overrides Function Equals(obj As Object) As Boolean
                            If ReferenceEquals(Me, obj) Then
                                Return True
                            End If

                            If ReferenceEquals(obj, Nothing) Then
                                Return False
                            End If

                            Throw New NotImplementedException()
                        End Function
                    End Class
                    """,
            }.RunAsync(TestContext.CancellationToken);
        }
    }
}