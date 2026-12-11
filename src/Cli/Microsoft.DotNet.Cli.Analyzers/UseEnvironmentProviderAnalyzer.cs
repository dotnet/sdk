// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.DotNet.Cli.Analyzers;

/// <summary>Enforces injectable environment reads in SDK command construction.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UseEnvironmentProviderAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "SDKCLI0001";

    private static readonly DiagnosticDescriptor s_rule = new(
        DiagnosticId,
        "Use IEnvironmentProvider during command construction",
        "Use an injected IEnvironmentProvider instead of Environment.GetEnvironmentVariable during command construction",
        "Architecture",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Direct process environment reads make in-process command construction depend on shared state.");

    private static readonly string[] s_commandTypes =
    [
        "System.CommandLine.Command",
        "Microsoft.DotNet.Cli.CommandBase",
        "Microsoft.DotNet.Cli.CommandBase`1",
        "Microsoft.DotNet.Cli.CommandFactory.CommandSpec",
        "Microsoft.DotNet.Cli.Utils.ICommand",
        "Microsoft.DotNet.Cli.ForwardingApp",
        "Microsoft.DotNet.Cli.Utils.ForwardingAppImplementation",
        "Microsoft.DotNet.Cli.Utils.MSBuildForwardingAppWithoutLogging"
    ];

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [s_rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (!start.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(
                "build_property.CliAnalyzerSourceRoot", out string? root) || string.IsNullOrEmpty(root))
            {
                return;
            }

            string sourceRoot = NormalizePath(root).TrimEnd('/') + "/";
            INamedTypeSymbol? environment = start.Compilation.GetTypeByMetadataName("System.Environment");
            ImmutableArray<INamedTypeSymbol>.Builder types = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
            foreach (string name in s_commandTypes)
            {
                if (start.Compilation.GetTypeByMetadataName(name) is { } type)
                {
                    types.Add(type);
                }
            }

            ImmutableArray<INamedTypeSymbol> commandTypes = types.ToImmutable();
            start.RegisterOperationAction(operationContext =>
            {
                IInvocationOperation invocation = (IInvocationOperation)operationContext.Operation;
                IMethodSymbol method = invocation.TargetMethod;
                if (method.Name != "GetEnvironmentVariable" ||
                    !SymbolEqualityComparer.Default.Equals(method.ContainingType, environment))
                {
                    return;
                }

                string path = NormalizePath(invocation.Syntax.SyntaxTree.FilePath);
                if (!path.StartsWith(sourceRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string relativePath = path.Substring(sourceRoot.Length);
                if (relativePath.StartsWith("dotnet/CommandFactory/", StringComparison.OrdinalIgnoreCase) ||
                    IsConstruction(invocation, operationContext, commandTypes))
                {
                    operationContext.ReportDiagnostic(Diagnostic.Create(s_rule, invocation.Syntax.GetLocation()));
                }
            }, OperationKind.Invocation);
        });
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/');

    private static bool IsConstruction(
        IInvocationOperation invocation,
        OperationAnalysisContext context,
        ImmutableArray<INamedTypeSymbol> commandTypes)
    {
        SemanticModel model = invocation.SemanticModel!;
        foreach (SyntaxNode ancestor in invocation.Syntax.Ancestors())
        {
            switch (ancestor)
            {
                case LocalFunctionStatementSyntax localFunction:
                    if (IsCommand(model.GetDeclaredSymbol(localFunction, context.CancellationToken)?.ReturnType, commandTypes))
                    {
                        return true;
                    }
                    break;
                case MethodDeclarationSyntax method:
                    return IsCommand(model.GetDeclaredSymbol(method, context.CancellationToken)?.ReturnType, commandTypes);
                case ConstructorDeclarationSyntax constructor:
                    return IsCommand(model.GetDeclaredSymbol(constructor, context.CancellationToken)?.ContainingType, commandTypes);
                case AccessorDeclarationSyntax:
                case DestructorDeclarationSyntax:
                case OperatorDeclarationSyntax:
                case ConversionOperatorDeclarationSyntax:
                    return false;
                case PropertyDeclarationSyntax property:
                    return property.Initializer?.Span.Contains(invocation.Syntax.Span) == true &&
                        IsCommand(model.GetDeclaredSymbol(property, context.CancellationToken)?.ContainingType, commandTypes);
                case BaseFieldDeclarationSyntax field:
                    return IsCommand(model.GetDeclaredSymbol(field.Declaration.Variables[0], context.CancellationToken)?.ContainingType, commandTypes);
                case PrimaryConstructorBaseTypeSyntax primaryBase:
                    return primaryBase.Parent?.Parent is TypeDeclarationSyntax declaration &&
                        IsCommand(model.GetDeclaredSymbol(declaration, context.CancellationToken), commandTypes);
                case TypeDeclarationSyntax:
                    return false;
            }
        }

        return false;
    }

    private static bool IsCommand(ITypeSymbol? type, ImmutableArray<INamedTypeSymbol> commandTypes)
    {
        if (type is not INamedTypeSymbol namedType)
        {
            return false;
        }

        foreach (INamedTypeSymbol command in commandTypes)
        {
            for (INamedTypeSymbol? current = namedType; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, command))
                {
                    return true;
                }
            }

            foreach (INamedTypeSymbol implemented in namedType.AllInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, command))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
