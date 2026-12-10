// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.CollectionsShouldImplementGenericInterfaceAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.CollectionsShouldImplementGenericInterfaceAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class CollectionsShouldImplementGenericInterfaceTests
    {
        public TestContext TestContext { get; set; }

        private static DiagnosticResult GetCA1010CSharpResultAt(int markupKey, string typeName, string interfaceName, string genericInterfaceName)
            => VerifyCS.Diagnostic(CollectionsShouldImplementGenericInterfaceAnalyzer.Rule)
                .WithLocation(markupKey)
                .WithArguments(typeName, interfaceName, genericInterfaceName);

        private static DiagnosticResult GetCA1010MultipleCSharpResultAt(int markupKey, string typeName, string interfaceName, params string[] genericInterfaceNames)
            => VerifyCS.Diagnostic(CollectionsShouldImplementGenericInterfaceAnalyzer.RuleMultiple)
                .WithLocation(markupKey)
                .WithArguments(typeName, interfaceName, string.Join("', '", genericInterfaceNames));

        private static DiagnosticResult GetCA1010BasicResultAt(int markupKey, string typeName, string interfaceName, string genericInterfaceName)
            => VerifyVB.Diagnostic(CollectionsShouldImplementGenericInterfaceAnalyzer.Rule)
                .WithLocation(markupKey)
                .WithArguments(typeName, interfaceName, genericInterfaceName);

        private static DiagnosticResult GetCA1010MultipleBasicResultAt(int markupKey, string typeName, string interfaceName, params string[] genericInterfaceNames)
            => VerifyVB.Diagnostic(CollectionsShouldImplementGenericInterfaceAnalyzer.RuleMultiple)
                .WithLocation(markupKey)
                .WithArguments(typeName, interfaceName, string.Join("', '", genericInterfaceNames));

        [TestMethod]
        public async Task Test_WithCollectionBaseAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Collections;

                public class {|#0:TestClass|} : CollectionBase { }
                """, TestContext.CancellationToken,
                GetCA1010MultipleCSharpResultAt(0, "TestClass", "IList", "IList<T>", "IReadOnlyList<T>"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Collections

                Public Class {|#0:TestClass|}
                    Inherits CollectionBase
                End Class
                """, TestContext.CancellationToken,
                GetCA1010MultipleBasicResultAt(0, "TestClass", "IList", "IList(Of T)", "IReadOnlyList(Of T)"));
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task Test_WithCollectionBase_InternalAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Collections;

                internal class TestClass : CollectionBase { }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Collections

                Friend Class TestClass
                    Inherits CollectionBase
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithCollectionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;

                public class {|#0:TestClass|} : ICollection
                {
                    public int Count => 0;
                    public object SyncRoot => null;
                    public bool IsSynchronized => false;

                    public IEnumerator GetEnumerator() { throw new NotImplementedException(); }
                    public void CopyTo(Array array, int index) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken,
                GetCA1010MultipleCSharpResultAt(0, "TestClass", "ICollection", "ICollection<T>", "IReadOnlyCollection<T>"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections

                Public Class {|#0:TestClass|}
                	Implements ICollection

                    Public ReadOnly Property Count As Integer Implements ICollection.Count
                    Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                    Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                        Throw New NotImplementedException
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                GetCA1010MultipleBasicResultAt(0, "TestClass", "ICollection", "ICollection(Of T)", "IReadOnlyCollection(Of T)"));
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task Test_WithCollection_InternalAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;

                internal class TestClass : ICollection
                {
                    public int Count => 0;
                    public object SyncRoot => null;
                    public bool IsSynchronized => false;

                    public IEnumerator GetEnumerator() { throw new NotImplementedException(); }
                    public void CopyTo(Array array, int index) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections

                Friend Class TestClass
                	Implements ICollection

                    Public ReadOnly Property Count As Integer Implements ICollection.Count
                    Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                    Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                        Throw New NotImplementedException
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithEnumerableAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;

                public class {|#0:TestClass|} : IEnumerable
                {
                    public IEnumerator GetEnumerator() { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken,
                GetCA1010CSharpResultAt(0, "TestClass", "IEnumerable", "IEnumerable<T>"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections

                Public Class {|#0:TestClass|}
                    Implements IEnumerable

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function
                End Class
                """, TestContext.CancellationToken,
                GetCA1010BasicResultAt(0, "TestClass", "IEnumerable", "IEnumerable(Of T)"));
        }

        [TestMethod]
        public async Task Test_WithListAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;

                public class {|#0:TestClass|} : IList
                {
                    public int Count => 0;
                    public object SyncRoot => null;
                    public bool IsSynchronized => false;
                    public bool IsReadOnly => false;
                    public bool IsFixedSize => false;

                    public object this[int index]
                    {
                        get { throw new NotImplementedException(); }
                        set { throw new NotImplementedException(); }
                    }

                    public IEnumerator GetEnumerator() { throw new NotImplementedException(); }
                    public void CopyTo(Array array, int index) { throw new NotImplementedException(); }
                    public int Add(object value) { throw new NotImplementedException(); }
                    public bool Contains(object value) { throw new NotImplementedException(); }
                    public void Clear() { throw new NotImplementedException(); }
                    public int IndexOf(object value) { throw new NotImplementedException(); }
                    public void Insert(int index, object value) { throw new NotImplementedException(); }
                    public void Remove(object value) { throw new NotImplementedException(); }
                    public void RemoveAt(int index) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken,
                GetCA1010MultipleCSharpResultAt(0, "TestClass", "IList", "IList<T>", "IReadOnlyList<T>"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections

                Public Class {|#0:TestClass|}
                	Implements IList

                    Default Public Property Item(index As Integer) As Object Implements IList.Item
                        Get
                            Throw New NotImplementedException
                        End Get
                        Set
                            Throw New NotImplementedException
                        End Set
                    End Property

                    Public ReadOnly Property Count As Integer Implements ICollection.Count
                    Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                    Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized
                    Public ReadOnly Property IsReadOnly As Boolean Implements IList.IsReadOnly
                    Public ReadOnly Property IsFixedSize As Boolean Implements IList.IsFixedSize

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                        Throw New NotImplementedException
                    End Sub

                    Public Function Add(value As Object) As Integer Implements IList.Add
                        Throw New NotImplementedException
                    End Function

                    Public Function Contains(value As Object) As Boolean Implements IList.Contains
                        Throw New NotImplementedException
                    End Function

                    Public Sub Clear() Implements IList.Clear
                        Throw New NotImplementedException
                    End Sub

                    Public Function IndexOf(value As Object) As Integer Implements IList.IndexOf
                        Throw New NotImplementedException
                    End Function

                    Public Sub Insert(index As Integer, value As Object) Implements IList.Insert
                        Throw New NotImplementedException
                    End Sub

                    Public Sub Remove(value As Object) Implements IList.Remove
                        Throw New NotImplementedException
                    End Sub

                    Public Sub RemoveAt(index As Integer) Implements IList.RemoveAt
                        Throw New NotImplementedException
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                GetCA1010MultipleBasicResultAt(0, "TestClass", "IList", "IList(Of T)", "IReadOnlyList(Of T)"));
        }

        [TestMethod]
        public async Task Test_WithGenericCollectionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;
                using System.Collections.Generic;

                public class TestClass : ICollection<int>
                {
                    public int Count => 0;
                    public bool IsReadOnly => false;

                    public IEnumerator<int> GetEnumerator() { throw new NotImplementedException(); }
                    IEnumerator IEnumerable.GetEnumerator() { throw new NotImplementedException(); }
                    public void Add(int item) { throw new NotImplementedException(); }
                    public void Clear() { throw new NotImplementedException(); }
                    public bool Contains(int item) { throw new NotImplementedException(); }
                    public void CopyTo(int[] array, int arrayIndex) { throw new NotImplementedException(); }
                    public bool Remove(int item) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Class TestClass
                	Implements ICollection(Of Integer)

                    Public ReadOnly Property Count As Integer Implements ICollection(Of Integer).Count
                    Public ReadOnly Property IsReadOnly As Boolean Implements ICollection(Of Integer).IsReadOnly

                    Public Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub Add(item As Integer) Implements ICollection(Of Integer).Add
                        Throw New NotImplementedException
                    End Sub

                    Public Sub Clear() Implements ICollection(Of Integer).Clear
                        Throw New NotImplementedException
                    End Sub

                    Public Function Contains(item As Integer) As Boolean Implements ICollection(Of Integer).Contains
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Integer(), arrayIndex As Integer) Implements ICollection(Of Integer).CopyTo
                        Throw New NotImplementedException
                    End Sub

                    Public Function Remove(item As Integer) As Boolean Implements ICollection(Of Integer).Remove
                        Throw New NotImplementedException
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithGenericEnumerableAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;
                using System.Collections.Generic;

                public class TestClass : IEnumerable<int>
                {
                    public IEnumerator<int> GetEnumerator() { throw new NotImplementedException(); }
                    IEnumerator IEnumerable.GetEnumerator() { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Class TestClass
                	Implements IEnumerable(Of Integer)

                    Public Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithGenericListAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;
                using System.Collections.Generic;

                public class TestClass : IList<int>
                {
                    public int this[int index]
                    {
                        get { throw new NotImplementedException(); }
                        set { throw new NotImplementedException(); }
                    }

                    public int Count => 0;
                    public bool IsReadOnly => false;

                    public IEnumerator<int> GetEnumerator() { throw new NotImplementedException(); }
                    IEnumerator IEnumerable.GetEnumerator() { throw new NotImplementedException(); }
                    public void Add(int item) { throw new NotImplementedException(); }
                    public void Clear() { throw new NotImplementedException(); }
                    public bool Contains(int item) { throw new NotImplementedException(); }
                    public void CopyTo(int[] array, int arrayIndex) { throw new NotImplementedException(); }
                    public bool Remove(int item) { throw new NotImplementedException(); }
                    public int IndexOf(int item) { throw new NotImplementedException(); }
                    public void Insert(int index, int item) { throw new NotImplementedException(); }
                    public void RemoveAt(int index) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Class TestClass
                	Implements IList(Of Integer)

                    Default Public Property Item(index As Integer) As Integer Implements IList(Of Integer).Item
                        Get
                            Throw New NotImplementedException
                        End Get
                        Set
                            Throw New NotImplementedException
                        End Set
                    End Property

                    Public ReadOnly Property Count As Integer Implements ICollection(Of Integer).Count
                    Public ReadOnly Property IsReadOnly As Boolean Implements ICollection(Of Integer).IsReadOnly

                    Public Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub Add(item As Integer) Implements ICollection(Of Integer).Add
                        Throw New NotImplementedException
                    End Sub

                    Public Sub Clear() Implements ICollection(Of Integer).Clear
                        Throw New NotImplementedException
                    End Sub

                    Public Function Contains(item As Integer) As Boolean Implements ICollection(Of Integer).Contains
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Integer(), arrayIndex As Integer) Implements ICollection(Of Integer).CopyTo
                        Throw New NotImplementedException
                    End Sub

                    Public Function Remove(item As Integer) As Boolean Implements ICollection(Of Integer).Remove
                        Throw New NotImplementedException
                    End Function

                    Public Function IndexOf(item As Integer) As Integer Implements IList(Of Integer).IndexOf
                        Throw New NotImplementedException
                    End Function

                    Public Sub Insert(index As Integer, item As Integer) Implements IList(Of Integer).Insert
                        Throw New NotImplementedException
                    End Sub

                    Public Sub RemoveAt(index As Integer) Implements IList(Of Integer).RemoveAt
                        Throw New NotImplementedException
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithCollectionBaseAndGenericsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;
                using System.Collections.Generic;

                public class TestClass : CollectionBase, ICollection<int>, IEnumerable<int>, IList<int>
                {
                    public int this[int index]
                    {
                        get { throw new NotImplementedException(); }
                        set { throw new NotImplementedException(); }
                    }

                    public bool IsReadOnly => false;

                    public IEnumerator<int> GetEnumerator() { throw new NotImplementedException(); }

                    public void Add(int item) { throw new NotImplementedException(); }

                    public bool Contains(int item) { throw new NotImplementedException(); }

                    public void CopyTo(int[] array, int arrayIndex) { throw new NotImplementedException(); }

                    public bool Remove(int item) { throw new NotImplementedException(); }

                    public int IndexOf(int item) { throw new NotImplementedException(); }

                    public void Insert(int index, int item) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Class TestClass
                	Inherits CollectionBase
                    Implements ICollection(Of Integer)
                	Implements IEnumerable(Of Integer)
                	Implements IList(Of Integer)

                    Default Public Property Item(index As Integer) As Integer Implements IList(Of Integer).Item
                        Get
                            Throw New NotImplementedException
                        End Get
                        Set
                            Throw New NotImplementedException
                        End Set
                    End Property

                    Public ReadOnly Property Count As Integer Implements ICollection(Of Integer).Count
                    Public ReadOnly Property IsReadOnly As Boolean Implements ICollection(Of Integer).IsReadOnly

                    Public Function GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub Add(item As Integer) Implements ICollection(Of Integer).Add
                        Throw New NotImplementedException
                    End Sub

                    Public Sub Clear() Implements ICollection(Of Integer).Clear
                        Throw New NotImplementedException
                    End Sub

                    Public Function Contains(item As Integer) As Boolean Implements ICollection(Of Integer).Contains
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Integer(), arrayIndex As Integer) Implements ICollection(Of Integer).CopyTo
                        Throw New NotImplementedException
                    End Sub

                    Public Function Remove(item As Integer) As Boolean Implements ICollection(Of Integer).Remove
                        Throw New NotImplementedException
                    End Function

                    Public Function IndexOf(item As Integer) As Integer Implements IList(Of Integer).IndexOf
                        Throw New NotImplementedException
                    End Function

                    Public Sub Insert(index As Integer, item As Integer) Implements IList(Of Integer).Insert
                        Throw New NotImplementedException
                    End Sub

                    Public Sub RemoveAt(index As Integer) Implements IList(Of Integer).RemoveAt
                        Throw New NotImplementedException
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithCollectionAndGenericCollectionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;
                using System.Collections.Generic;

                public class TestClass : ICollection, ICollection<int>
                {
                    int ICollection<int>.Count
                    {
                        get { throw new NotImplementedException(); }
                    }

                    int ICollection.Count
                    {
                        get { throw new NotImplementedException(); }
                    }

                    public bool IsReadOnly => false;
                    public object SyncRoot => null;
                    public bool IsSynchronized => false;

                    public IEnumerator<int> GetEnumerator() { throw new NotImplementedException(); }
                    IEnumerator IEnumerable.GetEnumerator() { throw new NotImplementedException(); }
                    public void CopyTo(Array array, int index) { throw new NotImplementedException(); }
                    public void Add(int item) { throw new NotImplementedException(); }
                    public void Clear() { throw new NotImplementedException(); }
                    public bool Contains(int item) { throw new NotImplementedException(); }
                    public void CopyTo(int[] array, int arrayIndex) { throw new NotImplementedException(); }
                    public bool Remove(int item) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Class TestClass
                	Implements ICollection
                	Implements ICollection(Of Integer)

                    Public ReadOnly Property ICollection_Count As Integer Implements ICollection(Of Integer).Count

                    Public ReadOnly Property Count As Integer Implements ICollection.Count
                    Public ReadOnly Property IsReadOnly As Boolean Implements ICollection(Of Integer).IsReadOnly
                    Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                    Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized

                    Public Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                        Throw New NotImplementedException
                    End Sub

                    Public Sub Add(item As Integer) Implements ICollection(Of Integer).Add
                        Throw New NotImplementedException
                    End Sub

                    Public Sub Clear() Implements ICollection(Of Integer).Clear
                        Throw New NotImplementedException
                    End Sub

                    Public Function Contains(item As Integer) As Boolean Implements ICollection(Of Integer).Contains
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Integer(), arrayIndex As Integer) Implements ICollection(Of Integer).CopyTo
                        Throw New NotImplementedException
                    End Sub

                    Public Function Remove(item As Integer) As Boolean Implements ICollection(Of Integer).Remove
                        Throw New NotImplementedException
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithBaseAndDerivedClassFailureCaseAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;

                public class {|#0:BaseClass|} : ICollection
                {
                    public int Count => 0;
                    public object SyncRoot => null;
                    public bool IsSynchronized => false;

                    public IEnumerator GetEnumerator() { throw new NotImplementedException(); }
                    public void CopyTo(Array array, int index) { throw new NotImplementedException(); }
                }

                public class {|#1:IntCollection|} : BaseClass
                {
                }
                """, TestContext.CancellationToken,
                GetCA1010MultipleCSharpResultAt(0, "BaseClass", "ICollection", "ICollection<T>", "IReadOnlyCollection<T>"),
                GetCA1010MultipleCSharpResultAt(1, "IntCollection", "ICollection", "ICollection<T>", "IReadOnlyCollection<T>"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections

                Public Class {|#0:BaseClass|}
                	Implements ICollection

                    Public ReadOnly Property Count As Integer Implements ICollection.Count
                    Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                    Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                        Throw New NotImplementedException
                    End Sub
                End Class

                Public Class {|#1:IntCollection|}
                	Inherits BaseClass
                End Class
                """, TestContext.CancellationToken,
                GetCA1010MultipleBasicResultAt(0, "BaseClass", "ICollection", "ICollection(Of T)", "IReadOnlyCollection(Of T)"),
                GetCA1010MultipleBasicResultAt(1, "IntCollection", "ICollection", "ICollection(Of T)", "IReadOnlyCollection(Of T)"));
        }

        [TestMethod]
        public async Task Test_InheritsCollectionBaseAndReadOnlyCollectionBaseAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Collections;

                public class {|#0:C|} : CollectionBase { }

                public class {|#1:R|} : ReadOnlyCollectionBase { }
                """, TestContext.CancellationToken,
                GetCA1010MultipleCSharpResultAt(0, "C", "IList", "IList<T>", "IReadOnlyList<T>"),
                GetCA1010MultipleCSharpResultAt(1, "R", "ICollection", "ICollection<T>", "IReadOnlyCollection<T>"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Collections

                Public Class {|#0:C|}
                    Inherits CollectionBase
                End Class

                Public Class {|#1:R|}
                    Inherits ReadOnlyCollectionBase
                End Class
                """, TestContext.CancellationToken,
                GetCA1010MultipleBasicResultAt(0, "C", "IList", "IList(Of T)", "IReadOnlyList(Of T)"),
                GetCA1010MultipleBasicResultAt(1, "R", "ICollection", "ICollection(Of T)", "IReadOnlyCollection(Of T)"));
        }

        [TestMethod]
        public async Task Test_InheritsCollectionBaseAndReadOnlyCollectionBase_DoesFullyImplementGenericsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;
                using System.Collections.Generic;

                public class {|#0:C|} : CollectionBase, ICollection<int>
                {
                    public object SyncRoot => null;
                    public bool IsSynchronized => false;

                    public bool IsReadOnly => throw new NotImplementedException();

                    public void CopyTo(int[] array, int index) { throw new NotImplementedException(); }
                    public void CopyTo(Array array, int index) { throw new NotImplementedException(); }

                    public void Add(int item)
                    {
                        throw new NotImplementedException();
                    }

                    public bool Contains(int item)
                    {
                        throw new NotImplementedException();
                    }

                    public bool Remove(int item)
                    {
                        throw new NotImplementedException();
                    }

                    IEnumerator<int> IEnumerable<int>.GetEnumerator()
                    {
                        throw new NotImplementedException();
                    }
                }

                public class {|#1:R|} : ReadOnlyCollectionBase, IEnumerable<int>
                {
                    IEnumerator<int> IEnumerable<int>.GetEnumerator()
                    {
                        throw new NotImplementedException();
                    }
                }
                """, TestContext.CancellationToken,
                GetCA1010MultipleCSharpResultAt(0, "C", "IList", "IList<T>", "IReadOnlyList<T>"),
                GetCA1010MultipleCSharpResultAt(1, "R", "ICollection", "ICollection<T>", "IReadOnlyCollection<T>"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Class {|#0:C|}
                    Inherits CollectionBase
                    Implements ICollection(Of Integer)

                    Public ReadOnly Property IsReadOnly As Boolean Implements ICollection(Of Integer).IsReadOnly
                        Get
                            Throw New NotImplementedException()
                        End Get
                    End Property

                    Private ReadOnly Property ICollection_Count As Integer Implements ICollection(Of Integer).Count
                        Get
                            Throw New NotImplementedException()
                        End Get
                    End Property

                    Public Sub Add(item As Integer) Implements ICollection(Of Integer).Add
                        Throw New NotImplementedException()
                    End Sub

                    Public Sub CopyTo(array() As Integer, arrayIndex As Integer) Implements ICollection(Of Integer).CopyTo
                        Throw New NotImplementedException()
                    End Sub

                    Private Sub ICollection_Clear() Implements ICollection(Of Integer).Clear
                        Throw New NotImplementedException()
                    End Sub

                    Public Function Contains(item As Integer) As Boolean Implements ICollection(Of Integer).Contains
                        Throw New NotImplementedException()
                    End Function

                    Public Function Remove(item As Integer) As Boolean Implements ICollection(Of Integer).Remove
                        Throw New NotImplementedException()
                    End Function

                    Private Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New NotImplementedException()
                    End Function
                End Class

                Public Class {|#1:R|}
                    Inherits ReadOnlyCollectionBase
                    Implements IEnumerable(Of Integer)

                    Private Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New NotImplementedException()
                    End Function
                End Class
                """, TestContext.CancellationToken,
                GetCA1010MultipleBasicResultAt(0, "C", "IList", "IList(Of T)", "IReadOnlyList(Of T)"),
                GetCA1010MultipleBasicResultAt(1, "R", "ICollection", "ICollection(Of T)", "IReadOnlyCollection(Of T)"));
        }

        [TestMethod]
        public async Task Test_InheritsCollectionBaseAndReadOnlyCollectionBaseAndGenericIEnumerable_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Collections;
                using System.Collections.Generic;

                class C : CollectionBase, IEnumerable<int>
                {
                    IEnumerator<int> IEnumerable<int>.GetEnumerator()
                    {
                        throw new System.NotImplementedException();
                    }
                }

                class R : ReadOnlyCollectionBase, IEnumerable<int>
                {
                    IEnumerator<int> IEnumerable<int>.GetEnumerator()
                    {
                        throw new System.NotImplementedException();
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Collections
                Imports System.Collections.Generic

                Class C
                    Inherits CollectionBase
                    Implements IEnumerable(Of Integer)

                    Private Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New System.NotImplementedException()
                    End Function
                End Class

                Class R
                    Inherits ReadOnlyCollectionBase
                    Implements IEnumerable(Of Integer)

                    Private Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New System.NotImplementedException()
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1490, "https://github.com/dotnet/roslyn-analyzers/issues/1490")]
        [DataRow("")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = invalid")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary->")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary->System.Collections.Generic.IDictionary`2->System.Collections.Generic.IDictionary`2")]
        // Not fully qualified
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary->IDictionary`2")]
        // Not an interface
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary->N:System.Collections")]
        // Not a generic interface
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary->System.Collections.IDictionary")]
        // Cannot use <T>
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary->System.Collections.Generic.IDictionary<TKey, TValue>")]
        public async Task AdditionalGenericInterfaces_InvalidSyntax_NoDiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            using System;
                            using System.Collections;

                            public class {|#0:C|} : IDictionary
                            {
                                public object this[object key] { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }

                                public ICollection Keys => throw new NotImplementedException();

                                public ICollection Values => throw new NotImplementedException();

                                public bool IsReadOnly => throw new NotImplementedException();

                                public bool IsFixedSize => throw new NotImplementedException();

                                public int Count => throw new NotImplementedException();

                                public object SyncRoot => throw new NotImplementedException();

                                public bool IsSynchronized => throw new NotImplementedException();

                                public void Add(object key, object value) => throw new NotImplementedException();
                                public void Clear() => throw new NotImplementedException();
                                public bool Contains(object key) => throw new NotImplementedException();
                                public void CopyTo(Array array, int index) => throw new NotImplementedException();
                                public IDictionaryEnumerator GetEnumerator() => throw new NotImplementedException();
                                public void Remove(object key) => throw new NotImplementedException();
                                IEnumerator IEnumerable.GetEnumerator() => throw new NotImplementedException();
                            }
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                    ExpectedDiagnostics = { GetCA1010MultipleCSharpResultAt(0, "C", "ICollection", "ICollection<T>", "IReadOnlyCollection<T>") },
                }
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            Imports System
                            Imports System.Collections

                            Public Class {|#0:C|}
                                Implements System.Collections.IDictionary

                                Public ReadOnly Property IsFixedSize As Boolean Implements IDictionary.IsFixedSize
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property IsReadOnly As Boolean Implements IDictionary.IsReadOnly
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Default Public Property Item(key As Object) As Object Implements IDictionary.Item
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                    Set(value As Object)
                                        Throw New NotImplementedException()
                                    End Set
                                End Property

                                Public ReadOnly Property Keys As ICollection Implements IDictionary.Keys
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property Values As ICollection Implements IDictionary.Values
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property Count As Integer Implements ICollection.Count
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public Sub Add(key As Object, value As Object) Implements IDictionary.Add
                                    Throw New NotImplementedException()
                                End Sub

                                Public Sub Clear() Implements IDictionary.Clear
                                    Throw New NotImplementedException()
                                End Sub

                                Public Sub Remove(key As Object) Implements IDictionary.Remove
                                    Throw New NotImplementedException()
                                End Sub

                                Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                                    Throw New NotImplementedException()
                                End Sub

                                Public Function Contains(key As Object) As Boolean Implements IDictionary.Contains
                                    Throw New NotImplementedException()
                                End Function

                                Public Function GetEnumerator() As IDictionaryEnumerator Implements IDictionary.GetEnumerator
                                    Throw New NotImplementedException()
                                End Function

                                Private Function IEnumerable_GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                                    Throw New NotImplementedException()
                                End Function
                            End Class
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                    ExpectedDiagnostics = { GetCA1010MultipleBasicResultAt(0, "C", "ICollection", "ICollection(Of T)", "IReadOnlyCollection(Of T)") },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1490, "https://github.com/dotnet/roslyn-analyzers/issues/1490")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary->System.Collections.Generic.IDictionary`2")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary ->System.Collections.Generic.IDictionary`2")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary-> System.Collections.Generic.IDictionary`2")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary -> System.Collections.Generic.IDictionary`2")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = IDictionary->T:System.Collections.Generic.IDictionary`2")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = T:System.Collections.IDictionary->System.Collections.Generic.IDictionary`2")]
        [DataRow("dotnet_code_quality.CA1010.additional_required_generic_interfaces = T:System.Collections.IDictionary->T:System.Collections.Generic.IDictionary`2")]
        public async Task AdditionalGenericInterfaces_DiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            using System;
                            using System.Collections;

                            public class {|#0:C|} : IDictionary
                            {
                                public object this[object key] { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }

                                public ICollection Keys => throw new NotImplementedException();

                                public ICollection Values => throw new NotImplementedException();

                                public bool IsReadOnly => throw new NotImplementedException();

                                public bool IsFixedSize => throw new NotImplementedException();

                                public int Count => throw new NotImplementedException();

                                public object SyncRoot => throw new NotImplementedException();

                                public bool IsSynchronized => throw new NotImplementedException();

                                public void Add(object key, object value) => throw new NotImplementedException();
                                public void Clear() => throw new NotImplementedException();
                                public bool Contains(object key) => throw new NotImplementedException();
                                public void CopyTo(Array array, int index) => throw new NotImplementedException();
                                public IDictionaryEnumerator GetEnumerator() => throw new NotImplementedException();
                                public void Remove(object key) => throw new NotImplementedException();
                                IEnumerator IEnumerable.GetEnumerator() => throw new NotImplementedException();
                            }
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                    ExpectedDiagnostics = { GetCA1010CSharpResultAt(0, "C", "IDictionary", "IDictionary<TKey, TValue>") },
                }
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            Imports System
                            Imports System.Collections

                            Public Class {|#0:C|}
                                Implements System.Collections.IDictionary

                                Public ReadOnly Property IsFixedSize As Boolean Implements IDictionary.IsFixedSize
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property IsReadOnly As Boolean Implements IDictionary.IsReadOnly
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Default Public Property Item(key As Object) As Object Implements IDictionary.Item
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                    Set(value As Object)
                                        Throw New NotImplementedException()
                                    End Set
                                End Property

                                Public ReadOnly Property Keys As ICollection Implements IDictionary.Keys
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property Values As ICollection Implements IDictionary.Values
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property Count As Integer Implements ICollection.Count
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                                    Get
                                        Throw New NotImplementedException()
                                    End Get
                                End Property

                                Public Sub Add(key As Object, value As Object) Implements IDictionary.Add
                                    Throw New NotImplementedException()
                                End Sub

                                Public Sub Clear() Implements IDictionary.Clear
                                    Throw New NotImplementedException()
                                End Sub

                                Public Sub Remove(key As Object) Implements IDictionary.Remove
                                    Throw New NotImplementedException()
                                End Sub

                                Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                                    Throw New NotImplementedException()
                                End Sub

                                Public Function Contains(key As Object) As Boolean Implements IDictionary.Contains
                                    Throw New NotImplementedException()
                                End Function

                                Public Function GetEnumerator() As IDictionaryEnumerator Implements IDictionary.GetEnumerator
                                    Throw New NotImplementedException()
                                End Function

                                Private Function IEnumerable_GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                                    Throw New NotImplementedException()
                                End Function
                            End Class
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                    ExpectedDiagnostics = { GetCA1010BasicResultAt(0, "C", "IDictionary", "IDictionary(Of TKey, TValue)") },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task UserMappingWinsOverHardcoded_NoDiagnosticAsync()
        {
            const string editorConfigText = "dotnet_code_quality.CA1010.additional_required_generic_interfaces = T:System.Collections.IList->T:System.Collections.Generic.IDictionary`2";

            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            using System.Collections;

                            public class {|#0:TestClass|} : CollectionBase { }
                            """
},
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                    ExpectedDiagnostics = { GetCA1010CSharpResultAt(0, "TestClass", "IList", "IDictionary<TKey, TValue>") },
                }
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            Imports System.Collections

                            Public Class {|#0:TestClass|}
                                Inherits CollectionBase
                            End Class
                            """
    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                    ExpectedDiagnostics = { GetCA1010BasicResultAt(0, "TestClass", "IList", "IDictionary(Of TKey, TValue)") },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithCollectionAndGenericReadOnlyCollection()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;
                using System.Collections.Generic;

                public class TestClass : ICollection, IReadOnlyCollection<int>
                {
                    int IReadOnlyCollection<int>.Count
                    {
                        get { throw new NotImplementedException(); }
                    }

                    int ICollection.Count
                    {
                        get { throw new NotImplementedException(); }
                    }

                    public bool IsReadOnly => false;
                    public object SyncRoot => null;
                    public bool IsSynchronized => false;

                    public IEnumerator<int> GetEnumerator() { throw new NotImplementedException(); }
                    IEnumerator IEnumerable.GetEnumerator() { throw new NotImplementedException(); }

                    public void CopyTo(Array array, int index) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Class TestClass
                	Implements ICollection
                	Implements IReadOnlyCollection(Of Integer)

                    Public ReadOnly Property IReadOnlyCollection_Count As Integer Implements IReadOnlyCollection(Of Integer).Count

                    Public ReadOnly Property Count As Integer Implements ICollection.Count
                    Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                    Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized

                    Public Function IEnumerable_GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Function GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                        Throw New NotImplementedException
                    End Function

                    Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                        Throw New NotImplementedException
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WithListAndReadOnlyList()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;
                using System.Collections.Generic;

                public class TestClass : IList, IReadOnlyList<int>
                {
                    public object this[int index]
                    {
                        get { throw new NotImplementedException(); }
                        set { throw new NotImplementedException(); }
                    }

                    int IReadOnlyList<int>.this[int index]
                    {
                        get { throw new NotImplementedException(); }
                    }

                    public int Count => 0;
                    public bool IsReadOnly => false;
                    public bool IsFixedSize => false;
                    public object SyncRoot => null;
                    public bool IsSynchronized => false;

                    public IEnumerator<int> GetEnumerator() { throw new NotImplementedException(); }
                    IEnumerator IEnumerable.GetEnumerator() { throw new NotImplementedException(); }
                    public int Add(object item) { throw new NotImplementedException(); }
                    public void Clear() { throw new NotImplementedException(); }
                    public bool Contains(object item) { throw new NotImplementedException(); }
                    public void CopyTo(Array array, int arrayIndex) { throw new NotImplementedException(); }
                    public void Remove(object item) { throw new NotImplementedException(); }
                    public int IndexOf(object item) { throw new NotImplementedException(); }
                    public void Insert(int index, object item) { throw new NotImplementedException(); }
                    public void RemoveAt(int index) { throw new NotImplementedException(); }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Class TestClass
                        Implements IList
                        Implements IReadOnlyList(Of Integer)

                        Default Public ReadOnly Property Item(index As Integer) As Integer Implements IReadOnlyList(Of Integer).Item
                            Get
                                Throw New NotImplementedException()
                            End Get
                        End Property

                        Public ReadOnly Property Count As Integer Implements IReadOnlyCollection(Of Integer).Count
                            Get
                                Throw New NotImplementedException()
                            End Get
                        End Property

                        Public ReadOnly Property IsFixedSize As Boolean Implements IList.IsFixedSize
                            Get
                                Throw New NotImplementedException()
                            End Get
                        End Property

                        Public ReadOnly Property IsReadOnly As Boolean Implements IList.IsReadOnly
                            Get
                                Throw New NotImplementedException()
                            End Get
                        End Property

                        Public ReadOnly Property IsSynchronized As Boolean Implements ICollection.IsSynchronized
                            Get
                                Throw New NotImplementedException()
                            End Get
                        End Property

                        Public ReadOnly Property SyncRoot As Object Implements ICollection.SyncRoot
                            Get
                                Throw New NotImplementedException()
                            End Get
                        End Property

                        Private Property IList_Item(index As Integer) As Object Implements IList.Item
                            Get
                                Throw New NotImplementedException()
                            End Get
                            Set(value As Object)
                                Throw New NotImplementedException()
                            End Set
                        End Property

                        Private ReadOnly Property ICollection_Count As Integer Implements ICollection.Count
                            Get
                                Throw New NotImplementedException()
                            End Get
                        End Property

                        Public Sub Clear() Implements IList.Clear
                            Throw New NotImplementedException()
                        End Sub

                        Public Sub Insert(index As Integer, value As Object) Implements IList.Insert
                            Throw New NotImplementedException()
                        End Sub

                        Public Sub Remove(value As Object) Implements IList.Remove
                            Throw New NotImplementedException()
                        End Sub

                        Public Sub RemoveAt(index As Integer) Implements IList.RemoveAt
                            Throw New NotImplementedException()
                        End Sub

                        Public Sub CopyTo(array As Array, index As Integer) Implements ICollection.CopyTo
                            Throw New NotImplementedException()
                        End Sub

                        Public Function GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
                            Throw New NotImplementedException()
                        End Function

                        Public Function Add(value As Object) As Integer Implements IList.Add
                            Throw New NotImplementedException()
                        End Function

                        Public Function Contains(value As Object) As Boolean Implements IList.Contains
                            Throw New NotImplementedException()
                        End Function

                        Public Function IndexOf(value As Object) As Integer Implements IList.IndexOf
                            Throw New NotImplementedException()
                        End Function

                        Private Function IEnumerable_GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
                            Throw New NotImplementedException()
                        End Function
                    End Class
                """, TestContext.CancellationToken);
        }
    }
}