' Licensed to the .NET Foundation under one or more agreements.
' The .NET Foundation licenses this file to you under the MIT license.

Imports System.Collections.Immutable
Imports System.Composition
Imports Microsoft.CodeAnalysis
Imports Microsoft.CodeAnalysis.CodeFixes
Imports Microsoft.CodeAnalysis.Editing
Imports Microsoft.CodeAnalysis.Formatting
Imports Microsoft.CodeAnalysis.VisualBasic
Imports Microsoft.CodeAnalysis.VisualBasic.Syntax
Imports Microsoft.CodeQuality.Analyzers.QualityGuidelines

Namespace Microsoft.CodeQuality.VisualBasic.Analyzers.QualityGuidelines
    <ExportCodeFixProvider(LanguageNames.VisualBasic), [Shared]>
    Public NotInheritable Class BasicSealMethodsThatSatisfyPrivateInterfacesFixer
        Inherits SealMethodsThatSatisfyPrivateInterfacesFixer

        Protected Overrides Function WithMethodBody(declaration As SyntaxNode, generator As SyntaxGenerator, statements As ImmutableArray(Of SyntaxNode)) As SyntaxNode
            Dim header = DirectCast(declaration, MethodStatementSyntax)
            Dim isSub = header.IsKind(SyntaxKind.SubStatement)
            Dim endStatement = If(isSub, SyntaxFactory.EndSubStatement(), SyntaxFactory.EndFunctionStatement())

            ' Reuse the declaration's line ending so the fix doesn't mix CRLF and LF.
            Dim newLine = header.GetTrailingTrivia().LastOrDefault(Function(t) t.IsKind(SyntaxKind.EndOfLineTrivia))
            If newLine.IsKind(SyntaxKind.None) Then
                newLine = SyntaxFactory.ElasticCarriageReturnLineFeed
            End If

            Return SyntaxFactory.MethodBlock(
                If(isSub, SyntaxKind.SubBlock, SyntaxKind.FunctionBlock),
                header,
                SyntaxFactory.List(statements.Cast(Of StatementSyntax)()),
                endStatement.WithTrailingTrivia(newLine)).
                WithAdditionalAnnotations(Formatter.Annotation)
        End Function
    End Class
End Namespace
