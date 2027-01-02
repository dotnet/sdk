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

        ' A single-line Sub lambda or If keeps its statements on its own line, where none can be removed and the
        ' multi-line check does not fit. Both fixes take the statement out, and a directive on it would go with it.
        Protected Overrides Function CanRewrite(statement As SyntaxNode) As Boolean
            Return Not statement.ContainsDirectives AndAlso
                TypeOf statement.Parent IsNot SingleLineLambdaExpressionSyntax AndAlso
                TypeOf statement.Parent IsNot SingleLineIfStatementSyntax AndAlso
                TypeOf statement.Parent IsNot SingleLineElseClauseSyntax
        End Function
    End Class
End Namespace