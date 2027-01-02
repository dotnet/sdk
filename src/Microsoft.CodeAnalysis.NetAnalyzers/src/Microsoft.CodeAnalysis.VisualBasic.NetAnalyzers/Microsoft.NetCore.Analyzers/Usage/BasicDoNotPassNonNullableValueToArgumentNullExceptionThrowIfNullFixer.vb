' Copyright (c) Microsoft.  All Rights Reserved.  Licensed under the MIT license.  See License.txt in the project root for license information.
Imports System.Composition
Imports Microsoft.CodeAnalysis
Imports Microsoft.CodeAnalysis.CodeFixes
Imports Microsoft.CodeAnalysis.VisualBasic.Syntax
Imports Microsoft.NetCore.Analyzers.Usage

Namespace Microsoft.NetCore.VisualBasic.Analyzers.Usage
    <ExportCodeFixProvider(LanguageNames.VisualBasic), [Shared]>
    Public NotInheritable Class BasicDoNotPassNonNullableValueToArgumentNullExceptionThrowIfNullFixer
        Inherits DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNullFixer(Of InvocationExpressionSyntax)

        ' The statement that is the whole body of a single-line Sub lambda cannot be removed or replaced. Both fixes take
        ' the statement out, and a directive on it would go with it.
        Protected Overrides Function CanRewrite(statement As SyntaxNode) As Boolean
            Return Not statement.ContainsDirectives AndAlso TypeOf statement.Parent IsNot SingleLineLambdaExpressionSyntax
        End Function
    End Class
End Namespace