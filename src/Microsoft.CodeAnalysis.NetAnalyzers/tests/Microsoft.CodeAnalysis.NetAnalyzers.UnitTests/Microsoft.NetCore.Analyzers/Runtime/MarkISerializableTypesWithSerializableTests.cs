// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.SerializationRulesDiagnosticAnalyzer,
    Microsoft.NetCore.Analyzers.Runtime.MarkTypesWithSerializableFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.SerializationRulesDiagnosticAnalyzer,
    Microsoft.NetCore.Analyzers.Runtime.MarkTypesWithSerializableFixer>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public partial class MarkISerializableTypesWithSerializableTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA2237SerializableMissingAttrAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                using System;
                                using System.Runtime.Serialization;
                                public class CA2237SerializableMissingAttr : ISerializable
                                {
                                    public void GetObjectData(SerializationInfo info, StreamingContext context)
                                    {
                                        throw new NotImplementedException();
                                    }
                                }
                """, TestContext.CancellationToken,
                GetCA2237CSharpResultAt(4, 30, "CA2237SerializableMissingAttr"));

            await VerifyVB.VerifyAnalyzerAsync("""

                                Imports System
                                Imports System.Runtime.Serialization
                                Public Class CA2237SerializableMissingAttr
                                    Implements ISerializable

                                    Protected Sub New(context As StreamingContext, info As SerializationInfo)
                                    End Sub

                                    Public Sub GetObjectData(info as SerializationInfo, context as StreamingContext) Implements ISerializable.GetObjectData
                                        throw new NotImplementedException()
                                    End Sub
                                End Class
                """, TestContext.CancellationToken,
                GetCA2237BasicResultAt(4, 30, "CA2237SerializableMissingAttr"));
        }

        [TestMethod]
        public async Task CA2237SerializableInternalAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                using System.Runtime.Serialization;
                                class CA2237SerializableInternal : ISerializable
                                {
                                    public void GetObjectData(SerializationInfo info, StreamingContext context)
                                    {
                                        throw new NotImplementedException();
                                    }
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Imports System.Runtime.Serialization
                                Friend Class CA2237SerializableInternal
                                    Implements ISerializable

                                    Protected Sub New(context As StreamingContext, info As SerializationInfo)
                                    End Sub

                                    Public Sub GetObjectData(info as SerializationInfo, context as StreamingContext) Implements ISerializable.GetObjectData
                                        throw new NotImplementedException()
                                    End Sub
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2237SerializableWithBaseAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                using System.Runtime.Serialization;
                                public class CA2237SerializableWithBase : Base, ISerializable
                                {
                                    public void GetObjectData(SerializationInfo info, StreamingContext context)
                                    {
                                        throw new NotImplementedException();
                                    }
                                }
                                public class Base { }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Imports System.Runtime.Serialization
                                Public Class CA2237SerializableWithBase
                                    Inherits Base
                                    Implements ISerializable

                                    Protected Sub New(context As StreamingContext, info As SerializationInfo)
                                    End Sub

                                    Public Sub GetObjectData(info as SerializationInfo, context as StreamingContext) Implements ISerializable.GetObjectData
                                        throw new NotImplementedException()
                                    End Sub
                                End Class
                                Public Class Base
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2237SerializableWithBaseAttrAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                using System;
                                using System.Runtime.Serialization;
                                public class CA2237SerializableWithBaseAttr : BaseAttr, ISerializable
                                {
                                    public void GetObjectData(SerializationInfo info, StreamingContext context)
                                    {
                                        throw new NotImplementedException();
                                    }
                                }
                                [Serializable]
                                public class BaseAttr { }
                """, TestContext.CancellationToken,
                GetCA2237CSharpResultAt(4, 30, "CA2237SerializableWithBaseAttr"));

            await VerifyVB.VerifyAnalyzerAsync("""

                                Imports System
                                Imports System.Runtime.Serialization
                                Public Class CA2237SerializableWithBaseAttr
                                    Inherits BaseWithAttr
                                    Implements ISerializable

                                    Protected Sub New(context As StreamingContext, info As SerializationInfo)
                                    End Sub

                                    Public Sub GetObjectData(info as SerializationInfo, context as StreamingContext) Implements ISerializable.GetObjectData
                                        throw new NotImplementedException()
                                    End Sub
                                End Class
                                <Serializable>
                                Public Class BaseWithAttr
                                End Class
                """, TestContext.CancellationToken,
                GetCA2237BasicResultAt(4, 30, "CA2237SerializableWithBaseAttr"));
        }

        [TestMethod]
        public async Task CA2237_CA2229_NoDiagnosticForInterfaceAndDelegateAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Runtime.Serialization;

                class A
                {
                    [Serializable]
                    public delegate void B();
                }

                public interface I : ISerializable
                {
                    string Name { get; }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Runtime.Serialization

                Class A
                    <Serializable> _
                    Public Delegate Sub B()
                End Class

                Public Interface I
                    Inherits ISerializable
                    ReadOnly Property Name() As String
                End Interface
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(6916, "https://github.com/dotnet/roslyn-analyzers/issues/6916")]
        public async Task CA2237_NoDiagnosticForSerializableImplementedOnBaseClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Runtime.Serialization;

                public class B : A { }

                [Serializable]
                public class A : ISerializable
                {
                    public void GetObjectData(SerializationInfo info, StreamingContext context)
                    {
                        throw new NotImplementedException();
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Runtime.Serialization

                Class B
                    Inherits A
                End Class

                <Serializable>
                Public Class A
                    Implements ISerializable

                    Public Sub GetObjectData(info as SerializationInfo, context as StreamingContext) Implements ISerializable.GetObjectData
                        throw new NotImplementedException()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCA2237CSharpResultAt(int line, int column, string objectName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyCS.Diagnostic(SerializationRulesDiagnosticAnalyzer.RuleCA2237)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(objectName);

        private static DiagnosticResult GetCA2237BasicResultAt(int line, int column, string objectName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyVB.Diagnostic(SerializationRulesDiagnosticAnalyzer.RuleCA2237)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(objectName);
    }
}
