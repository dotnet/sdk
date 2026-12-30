// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// A prediction for the shadow experiment, never a compiler cache key.
internal sealed class LookupIndex : OperationWalker
{
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private readonly HashSet<string> _calls = new(StringComparer.Ordinal);

    public LookupIndex(CSharpCompilation consumer)
    {
        foreach (var tree in consumer.SyntaxTrees)
        {
            var root = tree.GetRoot();
            foreach (var token in root.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.IdentifierToken))
                {
                    _names.Add(token.ValueText);
                }
            }

            var model = consumer.GetSemanticModel(tree);
            foreach (var method in root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
            {
                Visit(model.GetOperation(method));
            }
        }
    }

    public override void VisitInvocation(IInvocationOperation operation)
    {
        _calls.Add(operation.TargetMethod.Name);
        base.VisitInvocation(operation);
    }

    public bool Mentions(HashSet<string> changes) => _names.Overlaps(changes);
    public bool Predict(HashSet<string> changes) => Mentions(changes) || _calls.Overlaps(changes);

    // Compare declared overloads and *evaluated* constants, including indirect changes.
    // The fixture varies only these dimensions. Other symbol changes need a richer key.
    internal static HashSet<string> Changes(CSharpCompilation before, CSharpCompilation after)
    {
        var changes = Describe(before.Assembly.GlobalNamespace).ToHashSet();
        changes.SymmetricExceptWith(Describe(after.Assembly.GlobalNamespace));
        return changes.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);

        static IEnumerable<(string Name, string? Id, object? Value)> Describe(INamespaceOrTypeSymbol scope)
        {
            foreach (var symbol in scope.GetMembers())
            {
                if (symbol is INamespaceOrTypeSymbol child)
                {
                    foreach (var entry in Describe(child))
                    {
                        yield return entry;
                    }
                }
                else if (symbol is IMethodSymbol or IFieldSymbol)
                {
                    yield return (symbol.Name, symbol.GetDocumentationCommentId(), (symbol as IFieldSymbol)?.ConstantValue);
                }
            }
        }
    }
}
