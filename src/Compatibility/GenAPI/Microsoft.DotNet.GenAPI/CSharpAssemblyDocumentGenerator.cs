// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeStyle;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Formatting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Options;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.DotNet.ApiSymbolExtensions;
using Microsoft.DotNet.ApiSymbolExtensions.Logging;
using Microsoft.DotNet.GenAPI.SyntaxRewriter;
using MetadataReader = System.Reflection.Metadata.MetadataReader;

namespace Microsoft.DotNet.GenAPI;

/// <summary>
/// A class that generates the C# document and syntax trees of a specified collection of assemblies.
/// </summary>
public sealed class CSharpAssemblyDocumentGenerator
{
    private readonly ILog _log;
    private readonly CSharpAssemblyDocumentGeneratorOptions _options;
    private readonly AdhocWorkspace _adhocWorkspace;
    private readonly SyntaxGenerator _syntaxGenerator;
    private readonly CSharpCompilationOptions _compilationOptions;

    /// <summary>
    /// Initializes a new instance of the <see cref="CSharpAssemblyDocumentGenerator"/> class.
    /// </summary>
    /// <param name="log">The logger to use.</param>
    /// <param name="options">The options to configure the generator.</param>
    public CSharpAssemblyDocumentGenerator(ILog log, CSharpAssemblyDocumentGeneratorOptions options)
    {
        _log = log;
        _options = options;

        _adhocWorkspace = new AdhocWorkspace();
        _syntaxGenerator = SyntaxGenerator.GetGenerator(_adhocWorkspace, LanguageNames.CSharp);

        _compilationOptions = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable,
            specificDiagnosticOptions: _options.DiagnosticOptions);
    }

    /// <summary>
    /// Returns the configured source code document for the specified assembly symbol.
    /// </summary>
    /// <param name="assemblySymbol">The assembly symbol that represents the loaded assembly.</param>
    /// <returns>The source code document instance of the specified assembly symbol.</returns>
    public async Task<Document> GetDocumentForAssemblyAsync(IAssemblySymbol assemblySymbol)
    {
        Project project = _adhocWorkspace.AddProject(ProjectInfo.Create(
            ProjectId.CreateNewId(), VersionStamp.Create(), assemblySymbol.Name, assemblySymbol.Name, LanguageNames.CSharp,
            compilationOptions: _compilationOptions));
        IEnumerable<MetadataReference> metadataReferences = _options.MetadataReferences ?? _options.Loader.MetadataReferences;

        // A core library such as System.Runtime must not reference itself while the simplifier runs;
        // Roslyn otherwise overflows the stack (https://github.com/dotnet/sdk/issues/54778).
        //
        // The loader's references include the input assembly, so every type exists in both generated
        // source and metadata. In a core library, string literals bind to the metadata System.String,
        // while generated declarations use the source System.String. When the simplifier reduces
        // [IndexerName("Chars")] on System.String, Roslyn searches source System.String for a
        // user-defined conversion from the metadata string literal. That member lookup inspects the
        // indexer's name, which binds [IndexerName("Chars")] again in an infinite loop.
        //
        // Non-core assemblies keep the self-reference. If a symbol filter excludes a type that other
        // public APIs still use, the simplifier needs the metadata definition to shorten its name.
        if (IsCoreLibrary(assemblySymbol))
        {
            metadataReferences = ExcludeReferencesToAssembly(metadataReferences, assemblySymbol.Name);
        }

        project = project.AddMetadataReferences(metadataReferences);

        IEnumerable<INamespaceSymbol> namespaceSymbols = EnumerateNamespaces(assemblySymbol).Where(_options.SymbolFilter.Include);

        List<SyntaxNode> declarationSyntaxNodes = [];
        foreach (INamespaceSymbol namespaceSymbol in namespaceSymbols.Order())
        {
            declarationSyntaxNodes.AddRange(Visit(namespaceSymbol));
        }

        SyntaxNode compilationUnit = _syntaxGenerator.CompilationUnit(declarationSyntaxNodes);

        if (_options.AdditionalAnnotations.Any())
        {
            compilationUnit = compilationUnit.WithAdditionalAnnotations(_options.AdditionalAnnotations);
        }

        if (_options.IncludeAssemblyAttributes)
        {
            compilationUnit = GenerateAssemblyAttributes(assemblySymbol, compilationUnit);
        }

        // This depends on finding attribute by their fully qualified names, so do not rewrite the syntax tree yet.
        compilationUnit = GenerateForwardedTypeAssemblyAttributes(assemblySymbol, compilationUnit);
        compilationUnit = compilationUnit.NormalizeWhitespace(eol: Environment.NewLine);

        // Rewrite after performing all the necessary compilationUnit alterations,
        //  but right before generating the final document.
        foreach (CSharpSyntaxRewriter rewriter in _options.SyntaxRewriters)
        {
            compilationUnit = compilationUnit.Rewrite(rewriter);
        }

        Document document = project.AddDocument(assemblySymbol.Name, compilationUnit);

        if (_options.ShouldReduce)
        {
            document = await Simplifier.ReduceAsync(document).ConfigureAwait(false);
        }
        if (_options.ShouldFormat)
        {
            document = await Formatter.FormatAsync(document, DefineFormattingOptions()).ConfigureAwait(false);
            SyntaxNode root = await document.GetSyntaxRootAsync().ConfigureAwait(false) ?? throw new InvalidOperationException(Resources.SyntaxNodeNotFound);
            root = root.Rewrite(SingleLineStatementCSharpSyntaxRewriter.Singleton);
            document = document.WithSyntaxRoot(root.Rewrite(MemberSpacingCSharpSyntaxRewriter.Singleton));
        }

        return document;
    }

    private static bool IsCoreLibrary(IAssemblySymbol assemblySymbol) =>
        SymbolEqualityComparer.Default.Equals(assemblySymbol.GetTypeByMetadataName("System.Object")?.ContainingAssembly, assemblySymbol);

    private static IEnumerable<MetadataReference> ExcludeReferencesToAssembly(IEnumerable<MetadataReference> references, string assemblyName) =>
        references.Where(reference => !string.Equals(GetAssemblyName(reference), assemblyName, StringComparison.OrdinalIgnoreCase));

    private static string? GetAssemblyName(MetadataReference reference)
    {
        if (reference is CompilationReference compilationReference)
        {
            return compilationReference.Compilation.AssemblyName;
        }

        if (reference is PortableExecutableReference peReference &&
            peReference.GetMetadata() is AssemblyMetadata assemblyMetadata)
        {
            MetadataReader reader = assemblyMetadata.GetModules()[0].GetMetadataReader();
            return reader.IsAssembly ? reader.GetString(reader.GetAssemblyDefinition().Name) : null;
        }

        return null;
    }

    private IEnumerable<SyntaxNode> Visit(INamespaceSymbol namespaceSymbol)
    {
        IEnumerable<INamedTypeSymbol> typeMembers = namespaceSymbol.GetTypeMembers()
            .Where(_options.SymbolFilter.Include)
            .Order();

        if (namespaceSymbol.IsGlobalNamespace)
        {
            foreach (INamedTypeSymbol typeMember in typeMembers)
            {
                yield return CreateTypeDeclaration(typeMember);
            }

            yield break;
        }

        SyntaxNode namespaceNode = _syntaxGenerator.NamespaceDeclaration(namespaceSymbol.ToDisplayString());
        bool hasTypeMembers = false;
        foreach (INamedTypeSymbol typeMember in typeMembers)
        {
            namespaceNode = _syntaxGenerator.AddMembers(namespaceNode, CreateTypeDeclaration(typeMember));
            hasTypeMembers = true;
        }

        if (hasTypeMembers)
        {
            yield return namespaceNode;
        }
    }

    private SyntaxNode CreateTypeDeclaration(INamedTypeSymbol typeMember)
    {
        SyntaxNode typeDeclaration = _syntaxGenerator
            .DeclarationExt(typeMember, _options.SymbolFilter)
            .AddMemberAttributes(_syntaxGenerator, typeMember, _options.AttributeSymbolFilter);

        return Visit(typeDeclaration, typeMember);
    }

    // Name hiding through inheritance occurs when classes or structs redeclare names that were inherited from base classes. This type of name hiding takes one of the following forms:
    // - A constant, field, property, event, or type introduced in a class or struct hides all base class members with the same name.
    // - A method introduced in a class or struct hides all non-method base class members with the same name, and all base class methods with the same signature(§7.6).
    // - An indexer introduced in a class or struct hides all base class indexers with the same signature(§7.6) .
    private bool HidesBaseMember(ISymbol member)
    {
        if (member.IsOverride)
        {
            return false;
        }

        if (member.ContainingType.BaseType is not INamedTypeSymbol baseType)
        {
            return false;
        }

        if (member is IMethodSymbol method)
        {
            if (method.MethodKind == MethodKind.ExplicitInterfaceImplementation)
            {
                return false;
            }

            // If they're methods, compare their names and signatures.
            return baseType.GetMembers(member.Name)
                .Any(baseMember => _options.SymbolFilter.Include(baseMember) &&
                     (baseMember.Kind != SymbolKind.Method ||
                      method.SignatureEquals((IMethodSymbol)baseMember)));
        }
        else if (member is IPropertySymbol prop && prop.IsIndexer)
        {
            // If they're indexers, compare their signatures.
            return baseType.GetMembers(member.Name)
                .Any(baseMember => baseMember is IPropertySymbol baseProperty &&
                     _options.SymbolFilter.Include(baseMember) &&
                     (prop.GetMethod.SignatureEquals(baseProperty.GetMethod) ||
                      prop.SetMethod.SignatureEquals(baseProperty.SetMethod)));
        }
        else
        {
            // For all other kinds of members, compare their names.
            return baseType.GetMembers(member.Name)
                .Any(_options.SymbolFilter.Include);
        }
    }

    private SyntaxNode Visit(SyntaxNode namedTypeNode, INamedTypeSymbol namedType)
    {
        INamedTypeSymbol[] extensionBlocks = [.. namedType.GetTypeMembers().Where(static type => string.IsNullOrEmpty(type.Name))];
        IEnumerable<ISymbol> members = namedType.GetMembers()
            .Where(_options.SymbolFilter.Include)
            .Where(member => !IsExtensionBlockImplementation(member, extensionBlocks));

        // If it's a value type
        if (namedType.TypeKind == TypeKind.Struct)
        {
            namedTypeNode = _syntaxGenerator.AddMembers(namedTypeNode, namedType.SynthesizeDummyFields(_options.SymbolFilter, _options.AttributeSymbolFilter));
        }

        namedTypeNode = _syntaxGenerator.AddMembers(namedTypeNode, namedType.TryGetInternalDefaultConstructor(_options.SymbolFilter));

        foreach (ISymbol member in members.Order())
        {
            if (member is IMethodSymbol method)
            {
                // If the method is ExplicitInterfaceImplementation and is derived from an interface that was filtered out, we must filter it out as well.
                if (method.MethodKind == MethodKind.ExplicitInterfaceImplementation &&
                    method.ExplicitInterfaceImplementations.Any(m => !_options.SymbolFilter.Include(m.ContainingSymbol) ||
                    // if explicit interface implementation method has inaccessible type argument
                    m.ContainingType.HasInaccessibleTypeArgument(_options.SymbolFilter)))
                {
                    continue;
                }

                // Filter out default constructors since these will be added automatically
                if (_options.HideImplicitDefaultConstructors && method.IsImplicitDefaultConstructor(_options.SymbolFilter))
                {
                    continue;
                }
            }

            // If the property is derived from an interface that was filtered out, we must filter it out as well.
            if (member is IPropertySymbol property && !property.ExplicitInterfaceImplementations.IsEmpty &&
                property.ExplicitInterfaceImplementations.Any(m => !_options.SymbolFilter.Include(m.ContainingSymbol) ||
                // if explicit interface implementation property has inaccessible type argument
                m.ContainingType.HasInaccessibleTypeArgument(_options.SymbolFilter)))
            {
                continue;
            }

            // If the event is derived from an interface that was filtered out, we must filter it out as well.
            if (member is IEventSymbol @event && !@event.ExplicitInterfaceImplementations.IsEmpty &&
                @event.ExplicitInterfaceImplementations.Any(m => !_options.SymbolFilter.Include(m.ContainingSymbol) ||
                // if explicit interface implementation event has inaccessible type argument
                m.ContainingType.HasInaccessibleTypeArgument(_options.SymbolFilter)))
            {
                continue;
            }

            SyntaxNode memberDeclaration = _syntaxGenerator
                .DeclarationExt(member, _options.SymbolFilter)
                .AddMemberAttributes(_syntaxGenerator, member, _options.AttributeSymbolFilter);

            if (member is INamedTypeSymbol nestedTypeSymbol)
            {
                memberDeclaration = Visit(memberDeclaration, nestedTypeSymbol);
            }

            if (HidesBaseMember(member))
            {
                DeclarationModifiers mods = _syntaxGenerator.GetModifiers(memberDeclaration);
                memberDeclaration = _syntaxGenerator.WithModifiers(memberDeclaration, mods.WithIsNew(isNew: true));
            }

            try
            {
                namedTypeNode = _syntaxGenerator.AddMembers(namedTypeNode, memberDeclaration);
            }
            catch (InvalidOperationException e)
            {
                // re-throw the InvalidOperationException with the symbol that caused it.
                throw new InvalidOperationException(string.Format(Resources.AddMemberThrowsException,
                    member.ToDisplayString(),
                    namedTypeNode,
                    e.Message));
            }
        }

        return namedTypeNode;
    }

    private bool IsExtensionBlockImplementation(ISymbol member, IEnumerable<INamedTypeSymbol> extensionBlocks)
    {
        if (member is not IMethodSymbol implementation)
        {
            return false;
        }

        foreach (INamedTypeSymbol extensionBlock in extensionBlocks)
        {
            foreach (ISymbol extensionMember in extensionBlock.GetMembers())
            {
                if (extensionMember is IMethodSymbol extensionMethod &&
                    IsMatchingExtensionMethod(implementation, extensionMethod, extensionBlock))
                {
                    return true;
                }

                if (extensionMember is IPropertySymbol extensionProperty &&
                    IsMatchingExtensionPropertyAccessor(implementation, extensionProperty, extensionBlock, isSetter: false))
                {
                    return true;
                }

                if (extensionMember is IPropertySymbol propertyWithSetter &&
                    IsMatchingExtensionPropertyAccessor(implementation, propertyWithSetter, extensionBlock, isSetter: true))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsMatchingExtensionMethod(
        IMethodSymbol implementation,
        IMethodSymbol extensionMethod,
        INamedTypeSymbol extensionBlock)
    {
        int receiverParameterCount = extensionMethod.IsStatic ? 0 : 1;
        if (implementation.Name != extensionMethod.Name ||
            implementation.Arity != extensionBlock.Arity + extensionMethod.Arity ||
            implementation.Parameters.Length != extensionMethod.Parameters.Length + receiverParameterCount ||
        !HasMatchingType(implementation.ReturnType, extensionMethod.ReturnType) ||
        !HasMatchingReceiver(implementation, extensionBlock, receiverParameterCount))
        {
            return false;
        }

        return extensionMethod.Parameters
            .Zip(implementation.Parameters.Skip(receiverParameterCount))
            .All(static parameters => HasMatchingParameter(parameters.First, parameters.Second));
    }

    private bool IsMatchingExtensionPropertyAccessor(
        IMethodSymbol implementation,
        IPropertySymbol extensionProperty,
        INamedTypeSymbol extensionBlock,
        bool isSetter)
    {
        IMethodSymbol? accessor = isSetter ? extensionProperty.SetMethod : extensionProperty.GetMethod;
        int receiverParameterCount = extensionProperty.IsStatic ? 0 : 1;
        if (accessor is null ||
            implementation.Name != accessor.Name ||
            implementation.Arity != extensionBlock.Arity ||
            implementation.Parameters.Length != receiverParameterCount + accessor.Parameters.Length ||
            !HasMatchingReceiver(implementation, extensionBlock, receiverParameterCount))
        {
            return false;
        }

        bool hasMatchingParameters = accessor.Parameters
            .Zip(implementation.Parameters.Skip(receiverParameterCount))
            .All(static parameters => HasMatchingParameter(parameters.First, parameters.Second));

        return hasMatchingParameters && (isSetter
            ? implementation.ReturnsVoid
            : HasMatchingType(implementation.ReturnType, extensionProperty.Type));
    }

    private bool HasMatchingReceiver(
        IMethodSymbol implementation,
        INamedTypeSymbol extensionBlock,
        int receiverParameterCount)
    {
        if (receiverParameterCount == 0)
        {
            return true;
        }

        return _syntaxGenerator.Declaration(extensionBlock) is ExtensionBlockDeclarationSyntax { ParameterList.Parameters: [var receiver] } &&
            receiver.Type is not null &&
            GetRefKind(receiver) == implementation.Parameters[0].RefKind &&
            SyntaxFactory.AreEquivalent(receiver.Type, _syntaxGenerator.TypeExpression(implementation.Parameters[0].Type));
    }

    private static RefKind GetRefKind(ParameterSyntax parameter)
    {
        if (parameter.Modifiers.Any(SyntaxKind.OutKeyword))
        {
            return RefKind.Out;
        }

        if (parameter.Modifiers.Any(SyntaxKind.InKeyword))
        {
            return RefKind.In;
        }

        if (parameter.Modifiers.Any(SyntaxKind.RefKeyword))
        {
            return parameter.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) ? RefKind.RefReadOnly : RefKind.Ref;
        }

        return RefKind.None;
    }

    private static bool HasMatchingParameter(IParameterSymbol first, IParameterSymbol second) =>
        first.RefKind == second.RefKind && HasMatchingType(first.Type, second.Type);

    private static bool HasMatchingType(ITypeSymbol first, ITypeSymbol second) =>
        SymbolEqualityComparer.Default.Equals(first, second) ||
        first.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == second.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private SyntaxNode GenerateAssemblyAttributes(IAssemblySymbol assembly, SyntaxNode compilationUnit)
    {
        // When assembly references aren't available, assembly attributes with foreign types won't be resolved.
        ImmutableArray<AttributeData> attributes = assembly.GetAttributes().ExcludeNonVisibleOutsideOfAssembly(_options.AttributeSymbolFilter);

        // Emit assembly attributes from the IAssemblySymbol
        List<SyntaxNode> attributeSyntaxNodes = [.. attributes
            .Where(attribute => !attribute.IsReserved())
            .Select(attribute => _syntaxGenerator.Attribute(attribute)
            .WithTrailingTrivia(SyntaxFactory.LineFeed))];

        // [assembly: System.Reflection.AssemblyVersion("x.x.x.x")]
        if (attributes.All(attribute => attribute.AttributeClass?.ToDisplayString() != typeof(AssemblyVersionAttribute).FullName))
        {
            attributeSyntaxNodes.Add(_syntaxGenerator.Attribute(typeof(AssemblyVersionAttribute).FullName!,
                SyntaxFactory.AttributeArgument(SyntaxFactory.IdentifierName($"\"{assembly.Identity.Version}\"")))
                .WithTrailingTrivia(SyntaxFactory.LineFeed));
        }

        // [assembly: System.Runtime.CompilerServices.ReferenceAssembly]
        if (attributes.All(attribute => attribute.AttributeClass?.ToDisplayString() != typeof(ReferenceAssemblyAttribute).FullName))
        {
            attributeSyntaxNodes.Add(_syntaxGenerator.Attribute(typeof(ReferenceAssemblyAttribute).FullName!)
                .WithTrailingTrivia(SyntaxFactory.LineFeed));
        }

        // [assembly: System.Reflection.AssemblyFlags((System.Reflection.AssemblyNameFlags)0x70)]
        if (attributes.All(attribute => attribute.AttributeClass?.ToDisplayString() != typeof(AssemblyFlagsAttribute).FullName))
        {
            attributeSyntaxNodes.Add(_syntaxGenerator.Attribute(typeof(AssemblyFlagsAttribute).FullName!,
                SyntaxFactory.AttributeArgument(SyntaxFactory.IdentifierName("(System.Reflection.AssemblyNameFlags)0x70")))
                .WithTrailingTrivia(SyntaxFactory.LineFeed));
        }

        return _syntaxGenerator.AddAttributes(compilationUnit, attributeSyntaxNodes);
    }

    private SyntaxNode GenerateForwardedTypeAssemblyAttributes(IAssemblySymbol assembly, SyntaxNode compilationUnit)
    {
        foreach (INamedTypeSymbol symbol in assembly.GetForwardedTypes().Where(_options.SymbolFilter.Include))
        {
            if (symbol.TypeKind != TypeKind.Error)
            {
                // see https://github.com/dotnet/roslyn/issues/67341
                // GetForwardedTypes returns bound generics, but `typeof` requires unbound
                TypeSyntax typeSyntaxNode = (TypeSyntax)_syntaxGenerator.TypeExpression(symbol.MakeUnboundIfGeneric());
                compilationUnit = _syntaxGenerator.AddAttributes(compilationUnit,
                    _syntaxGenerator.Attribute(typeof(TypeForwardedToAttribute).FullName!,
                        SyntaxFactory.TypeOfExpression(typeSyntaxNode)).WithTrailingTrivia(SyntaxFactory.LineFeed));
            }
            else
            {
                _log.LogWarning(string.Format(
                    Resources.ResolveTypeForwardFailed,
                    symbol.ToDisplayString(),
                    $"{symbol.ContainingAssembly.Name}.dll"));
            }
        }

        return compilationUnit;
    }

    private static IEnumerable<INamespaceSymbol> EnumerateNamespaces(IAssemblySymbol assemblySymbol)
    {
        Stack<INamespaceSymbol> stack = new();
        stack.Push(assemblySymbol.GlobalNamespace);

        while (stack.Count > 0)
        {
            INamespaceSymbol current = stack.Pop();

            yield return current;

            foreach (INamespaceSymbol subNamespace in current.GetNamespaceMembers())
            {
                stack.Push(subNamespace);
            }
        }
    }

    private OptionSet DefineFormattingOptions()
    {
        // TODO: consider to move configuration into file.
        return _adhocWorkspace.Options
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInTypes, true)
            .WithChangedOption(CSharpFormattingOptions.WrappingKeepStatementsOnSingleLine, true)
            .WithChangedOption(CSharpFormattingOptions.WrappingPreserveSingleLine, true)
            .WithChangedOption(CSharpFormattingOptions.IndentBlock, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInMethods, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInProperties, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInAccessors, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInAnonymousMethods, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInControlBlocks, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInAnonymousTypes, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInObjectCollectionArrayInitializers, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInLambdaExpressionBody, false)
            .WithChangedOption(CSharpFormattingOptions.NewLineForMembersInObjectInit, false)
            .WithChangedOption(CSharpFormattingOptions.NewLineForMembersInAnonymousTypes, false)
            .WithChangedOption(CSharpFormattingOptions.NewLineForClausesInQuery, false);
    }
}
