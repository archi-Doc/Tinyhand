// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

#pragma warning disable RS1036 // Follow the analyzer configuration of the existing generator.
#pragma warning disable RS2008 // Diagnostics are shipped with Tinyhand's generator.

namespace Tinyhand.Generator;

/// <summary>
/// Emits registrations with concrete type arguments, including formatter dependencies.<br/>
/// Only the types which are handed to Tinyhand are registered: they are found from the declared objects and the uses of Tinyhand, not from every type that the source names.
/// </summary>
[Generator]
public sealed class StaticRegistrationGenerator : IIncrementalGenerator
{
    private const string Resolver = "global::Tinyhand.Resolvers.GeneratedResolver";
    private static readonly DiagnosticDescriptor InaccessibleType = new(
        "THAOT001", "Cannot generate static registration", "The containing types of '{0}' must be partial to generate its NativeAOT registration", "Tinyhand", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnboundedType = new(
        "THAOT002", "Static registration graph is too large", "Type '{0}' exceeds the static registration limit (64 levels or 4096 type nodes); check for recursively expanding generic types", "Tinyhand", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor OpenRoot = new(
        "THAOT003", "Registration requires a closed type", "TinyhandRegister requires a closed type, but '{0}' contains unspecified type arguments", "Tinyhand", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor ExternalRoot = new(
        "THAOT004", "External registration is delegated", "TinyhandRegister explores dependencies of external type '{0}'; its implementation provider must register the type or supply a custom formatter because the three self-type interfaces are not visible", "Tinyhand", DiagnosticSeverity.Info, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // The output depends on the whole compilation, so a syntax provider would bind the nodes one by one on every change; the output step binds the syntax trees in parallel.
        context.RegisterSourceOutput(context.CompilationProvider, static (ctx, compilation) =>
        {
            try
            {
                new Emitter(compilation, ctx).Emit();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                ctx.ReportDiagnostic(Diagnostic.Create(new DiagnosticDescriptor("THAOT999", "Static registration failed", "{0}", "Tinyhand", DiagnosticSeverity.Error, true), null, exception.ToString().Replace('\r', ' ').Replace('\n', ' ')));
            }
        });
    }

    private sealed class Emitter
    {
        private const string SerializerName = "Tinyhand.TinyhandSerializer";
        private const string TypeIdentifierName = "Tinyhand.TinyhandTypeIdentifier";
        private const string MakeGenericMethodName = "MakeGenericMethod";
        private const string MakeGenericTypeName = "MakeGenericType";
        private const int MaxGrowth = 2; // The steps that are followed if a type becomes larger in every step.
        private const string ExtensionsKey = "adb9793829ddae60"; // Microsoft.Extensions and ASP.NET Core

        // The assemblies of .NET. Their generic methods and types are used everywhere, and never call Tinyhand.
        private static readonly HashSet<string> FrameworkKeys = new() { "b03f5f7f11d50a3a", "b77a5c561934e089", "7cec85d7bea7798e", "cc7b13ffcd2ddd51", "31bf3856ad364e35" };

        // The methods that the compiler calls although the source does not contain their names.
        private static readonly HashSet<string> ImplicitNames = new()
        {
            "Add", "AppendFormatted", "Deconstruct", "GetEnumerator", "GetAsyncEnumerator", "GetAwaiter",
            "Cast", "GroupBy", "GroupJoin", "Join", "OrderBy", "OrderByDescending", "Select", "SelectMany", "ThenBy", "ThenByDescending", "Where",
        };

        private readonly Compilation compilation;
        private readonly SourceProductionContext context;
        private readonly HashSet<ITypeSymbol> types = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> requiredTypes = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeSymbol, HashSet<ITypeSymbol>> dependencies = new(SymbolEqualityComparer.Default);
        private readonly Queue<ITypeSymbol> pending = new();
        private readonly List<(ITypeSymbol Type, string Code)> registrations = new();
        private readonly SyntaxTree[] trees;
        private readonly SemanticModel?[] models;
        private readonly ILookup<string, SyntaxNode>[] names; // The names in the syntax trees.
        private readonly INamedTypeSymbol[] declarations;
        private readonly HashSet<IAssemblySymbol> libraries = new(SymbolEqualityComparer.Default); // Tinyhand, and the referenced assemblies that use it or can use it.
        private readonly Dictionary<IAssemblySymbol, bool> assemblies = new(SymbolEqualityComparer.Default); // The assemblies whose generic methods and types can lead to Tinyhand, and whether only the abstract types do.
        private readonly Dictionary<ISymbol, HashSet<ITypeSymbol>> memberTypes = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ISymbol, ITypeSymbol[]> ownMemberTypes = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ISymbol> unboundTypes = new(SymbolEqualityComparer.Default); // typeof(Store<>)
        private readonly HashSet<ISymbol> collectionBuilders = new(SymbolEqualityComparer.Default); // The methods that a collection expression calls.
        private readonly Dictionary<string, HashSet<ISymbol>> symbols = new(); // The symbols to which the source binds a name.
        private readonly HashSet<SyntaxNode> unresolvedScopes = new(); // The members with calls that need the code of another generator.
        private readonly Dictionary<ISymbol, Owner> owners = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeParameterSymbol, HashSet<ITypeParameterSymbol>> sources = new(SymbolEqualityComparer.Default); // The type parameters from which a type parameter gets its types, directly.
        private readonly HashSet<ITypeParameterSymbol> givenParameters = new(SymbolEqualityComparer.Default); // The type parameters which get a closed type.
        private readonly Dictionary<ITypeParameterSymbol, HashSet<ITypeParameterSymbol>> allSources = new(SymbolEqualityComparer.Default);
        private readonly HashSet<(ISymbol Owner, ITypeSymbol Type, bool IsRequired, int Growth)> relays = new(); // The methods and types that hand a type with their type parameters to Tinyhand, such as List<T> in Save<T>().
        private List<(ISymbol Owner, ITypeSymbol Type, bool IsRequired, int Growth)> pendingRelays = new();
        private ISymbol? runtimeUse; // A use whose type is known only at run time, so it can be any type that the source names.
        private bool reportedDepth;
        private ITypeSymbol? currentType;

        internal Emitter(Compilation compilation, SourceProductionContext context)
        {
            this.compilation = compilation;
            this.context = context;
            this.trees = compilation.SyntaxTrees.ToArray();
            this.models = new SemanticModel?[this.trees.Length];
            this.names = new ILookup<string, SyntaxNode>[this.trees.Length];
            this.declarations = GetTypes(compilation.Assembly.GlobalNamespace).ToArray();
        }

        internal void Emit()
        {
            if (this.compilation.GetTypeByMetadataName("Tinyhand.Resolvers.GeneratedResolver") is not { } resolver)
            {
                return;
            }

            this.CollectRoots(resolver.ContainingAssembly);

            // Explicit roots cover the types that reach Tinyhand where the generator cannot see it.
            foreach (var attribute in this.compilation.Assembly.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() == "Tinyhand.TinyhandRegisterAttribute")
                {
                    foreach (var argument in attribute.ConstructorArguments)
                    {
                        if (argument.Value is ITypeSymbol root)
                        {
                            if (!IsClosed(root))
                            {
                                this.context.ReportDiagnostic(Diagnostic.Create(OpenRoot, attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(), Name(root)));
                            }
                            else
                            {
                                this.requiredTypes.Add(root);
                                this.Add(root);
                                if (root is INamedTypeSymbol named && IsExternal(named) && !HasObjectInterfaces(named))
                                {
                                    this.context.ReportDiagnostic(Diagnostic.Create(ExternalRoot, attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(), Name(root)));
                                }
                            }
                        }
                    }
                }
            }

            while (this.pending.Count > 0)
            {
                this.context.CancellationToken.ThrowIfCancellationRequested();
                this.currentType = this.pending.Dequeue();
                this.Process(this.currentType);
                this.currentType = null;
            }

            var required = new Queue<ITypeSymbol>(this.requiredTypes);
            while (required.Count > 0)
            {
                if (this.dependencies.TryGetValue(required.Dequeue(), out var children))
                {
                    foreach (var child in children)
                    {
                        if (this.requiredTypes.Add(child))
                        {
                            required.Enqueue(child);
                        }
                    }
                }
            }

            var initializer = new StringBuilder();
            var bridges = new StringBuilder();
            var index = 0;
            foreach (var registration in this.registrations.OrderBy(x => Name(x.Type), StringComparer.Ordinal))
            {
                var code = registration.Code;
                if (!this.compilation.IsSymbolAccessibleWithin(registration.Type, this.compilation.Assembly))
                {
                    var scope = this.FindScope(registration.Type);
                    if (scope is null)
                    {
                        if (this.requiredTypes.Contains(registration.Type))
                        {
                            this.context.ReportDiagnostic(Diagnostic.Create(InaccessibleType, registration.Type.Locations.FirstOrDefault(), Name(registration.Type)));
                        }

                        continue;
                    }

                    var methodName = "__TinyhandRegister" + index++;
                    code = this.Bridge(scope, code, methodName, bridges);
                }

                initializer.AppendLine(code);
            }

            var assembly = new string((this.compilation.AssemblyName ?? "Assembly").Select(x => char.IsLetterOrDigit(x) ? x : '_').ToArray());
            var source = "// <auto-generated/>\n#nullable enable\n#pragma warning disable\n" +
                (this.runtimeUse is null ? string.Empty : $"// Every type that the source names is registered, because the type is known only at run time: {this.runtimeUse.ToDisplayString()}\n") +
                "internal static class TinyhandStaticRegistration_" + assembly + "\n{\nprivate static int initialized;\n[global::System.Runtime.CompilerServices.ModuleInitializer]\ninternal static void Initialize()\n{\nif (global::System.Threading.Interlocked.Exchange(ref initialized, 1) != 0) return;\n" + initializer + "}\n}\n" + bridges;
            this.context.AddSource("Tinyhand.StaticRegistration.g.cs", source);
        }

        private static string Name(ITypeSymbol type) => type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        // Other generators' output is not visible here. Error symbols can become valid types
        // later, and anonymous types cannot be named in registration source.
        private static bool IsClosed(ITypeSymbol type)
        {
            switch (type)
            {
                case ITypeParameterSymbol:
                    return false;
                case IArrayTypeSymbol array:
                    return IsClosed(array.ElementType);
                case INamedTypeSymbol named:
                    if (named.TypeKind == TypeKind.Error || named.IsExtension || named.IsAnonymousType || named.IsUnboundGenericType || named.IsFileLocal ||
                        (named.ContainingType is { } containing && !IsClosed(containing)))
                    {
                        return false;
                    }

                    foreach (var argument in named.TypeArguments)
                    {
                        if (!IsClosed(argument))
                        {
                            return false;
                        }
                    }

                    return true;
                default:
                    return type.TypeKind is not (TypeKind.Error or TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Dynamic);
            }
        }

        private static bool IsObject(INamedTypeSymbol type) =>
            type.GetAttributes().Any(x => x.AttributeClass?.ToDisplayString() is "Tinyhand.TinyhandObjectAttribute" or "Tinyhand.TinyhandUnionAttribute") ||
            type.AllInterfaces.Any(x => MetadataName(x) == "Tinyhand.ITinyhandSerializable`1");

        private static IEnumerable<INamedTypeSymbol> GetTypes(INamespaceOrTypeSymbol container)
        {
            foreach (var type in container.GetTypeMembers().SelectMany(x => GetTypes(x).Prepend(x)))
            {
                yield return type;
            }

            if (container is INamespaceSymbol ns)
            {
                foreach (var type in ns.GetNamespaceMembers().SelectMany(GetTypes))
                {
                    yield return type;
                }
            }
        }

        // The type and every type inside it: Dictionary<int, T[]>, int, T[], T
        private static IEnumerable<ITypeSymbol> GetParts(ITypeSymbol type) => (type switch
        {
            IArrayTypeSymbol array => GetParts(array.ElementType),
            INamedTypeSymbol named => (named.ContainingType is { } containing ? named.TypeArguments.Add(containing) : named.TypeArguments).SelectMany(GetParts),
            _ => Enumerable.Empty<ITypeSymbol>(),
        }).Prepend(type);

        private static IEnumerable<ITypeParameterSymbol> GetTypeParameters(ITypeSymbol type) => GetParts(type).OfType<ITypeParameterSymbol>();

        // The method or the type that declares a type parameter.
        private static ISymbol GetOwner(ITypeParameterSymbol parameter) => (ISymbol?)parameter.DeclaringMethod ?? parameter.DeclaringType!;

        private static IEnumerable<INamedTypeSymbol> GetTypeAndBaseTypes(INamedTypeSymbol? type)
        {
            for (; type is not null; type = type.BaseType)
            {
                yield return type;
            }
        }

        private static string GetKey(IAssemblySymbol assembly) => string.Concat(assembly.Identity.PublicKeyToken.Select(x => x.ToString("x2")));

        // The types of a field, a property or a method.
        private static ImmutableArray<ITypeSymbol> GetSignature(ISymbol member) => member switch
        {
            IFieldSymbol field => ImmutableArray.Create(field.Type),
            IPropertySymbol property => property.Parameters.Select(x => x.Type).Append(property.Type).ToImmutableArray(),
            IMethodSymbol method => method.Parameters.Select(x => x.Type).Append(method.ReturnType).ToImmutableArray(),
            _ => ImmutableArray<ITypeSymbol>.Empty,
        };

        // The two parts of a partial method have their own type parameters.
        private static IMethodSymbol GetDeclaration(IMethodSymbol method) => method.OriginalDefinition.PartialDefinitionPart ?? method.OriginalDefinition;

        // Gets the symbol in the form of its declaration.
        private static ISymbol Normalize(ISymbol symbol)
        {
            if (symbol is not IMethodSymbol method)
            {
                return symbol;
            }

            if (method.MethodKind == MethodKind.Constructor)
            {// [Attribute<T>]
                return method.ContainingType;
            }

            if (method.ReducedFrom is { } reducedFrom)
            {// value.Method<T>() -> Class.Method<T>(value), the type parameters of the reduced method are not those of its declaration.
                return reducedFrom.IsGenericMethod ? reducedFrom.Construct(method.TypeArguments.ToArray()) : reducedFrom;
            }

            if (method.IsStatic && method.IsGenericMethod)
            {// Class.Method(value) -> value.Method(), a method of an extension block. The type parameters of the block come first.
                foreach (var extension in method.ContainingType.GetTypeMembers().Where(x => x.IsExtension && x.Arity <= method.Arity))
                {
                    var arguments = method.TypeArguments.ToArray();
                    var type = extension.Arity == 0 ? extension : extension.Construct(arguments.Take(extension.Arity).ToArray());
                    foreach (var member in type.GetMembers(method.Name).OfType<IMethodSymbol>())
                    {
                        if (SymbolEqualityComparer.Default.Equals(member.AssociatedExtensionImplementation?.OriginalDefinition, method.OriginalDefinition))
                        {
                            return member.IsGenericMethod ? member.Construct(arguments.Skip(extension.Arity).ToArray()) : member;
                        }
                    }
                }
            }

            return symbol;
        }

        // The type arguments of a method or a type, and of the types that contain it.
        private static Dictionary<ITypeParameterSymbol, ITypeSymbol> GetArguments(ISymbol symbol)
        {
            var arguments = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
            if (symbol is IMethodSymbol method)
            {
                Add(method.OriginalDefinition.TypeParameters, method.TypeArguments);
            }

            for (var type = symbol as INamedTypeSymbol ?? symbol.ContainingType; type is { IsUnboundGenericType: false }; type = type.ContainingType)
            {
                Add(type.OriginalDefinition.TypeParameters, type.TypeArguments);
            }

            return arguments;

            void Add(ImmutableArray<ITypeParameterSymbol> parameters, ImmutableArray<ITypeSymbol> values)
            {
                for (var i = 0; i < parameters.Length; i++)
                {
                    arguments[parameters[i]] = values[i];
                }
            }
        }

        private static bool IsPartial(INamedTypeSymbol type) => type.DeclaringSyntaxReferences.Length > 0 &&
            type.DeclaringSyntaxReferences.All(x => x.GetSyntax() is TypeDeclarationSyntax declaration && declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

        private static bool IsInvoked(SimpleNameSyntax name) =>
            (name.Parent is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax ? name.Parent : name).Parent is InvocationExpressionSyntax;

        // The type that a node names or creates.
        private static ITypeSymbol? GetNamedType(SemanticModel model, SyntaxNode node)
            => node is TypeSyntax or InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or TupleExpressionSyntax ? model.GetTypeInfo(node).Type : null;

        // The names of a type in the source: [Marker] is a MarkerAttribute.
        private static IEnumerable<string> GetTypeNames(INamedTypeSymbol type) => type.Name.EndsWith("Attribute", StringComparison.Ordinal)
            ? new[] { type.Name, type.Name.Substring(0, type.Name.Length - "Attribute".Length) }
            : new[] { type.Name };

        // The names in the source that lead to the callers of a method or the uses of a type. The type of an expression has no name, but its members have: Create(value).Save()
        private static IEnumerable<string> GetNames(ISymbol owner) => owner is INamedTypeSymbol type
            ? GetTypeNames(type).Concat(type.GetMembers().Where(x => x.CanBeReferencedByName).Select(x => x.Name)).Where(x => x.Length > 0) // An extension block has no name.
            : new[] { owner.Name.Substring(owner.Name.LastIndexOf('.') + 1) }; // Interface.Method

        private static bool HasPublicDefaultConstructor(INamedTypeSymbol type)
        {
            var constructor = type.InstanceConstructors.FirstOrDefault(x => x.Parameters.Length == 0 && x.DeclaredAccessibility == Accessibility.Public);
            if (constructor is null || constructor.GetAttributes().Any(x => x.AttributeClass?.Name == "SetsRequiredMembersAttribute"))
            {
                return constructor is not null;
            }

            for (var x = type; x is not null; x = x.BaseType)
            {
                if (x.GetMembers().Any(y => y is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }))
                {// new() needs an object initializer.
                    return false;
                }
            }

            return true;
        }

        private static string MetadataName(INamedTypeSymbol type) => type.OriginalDefinition.ContainingNamespace.ToDisplayString() + "." + type.OriginalDefinition.MetadataName;

        private static bool IsExternal(INamedTypeSymbol type) => type.GetAttributes().Any(x =>
            x.AttributeClass?.ToDisplayString() == "Tinyhand.TinyhandObjectAttribute" &&
            x.NamedArguments.Any(x => x.Key == "External" && x.Value.Value is true));

        private static bool HasObjectInterfaces(INamedTypeSymbol type)
        {
            bool Implements(string metadataName) => type.AllInterfaces.Any(x =>
                MetadataName(x) == metadataName && SymbolEqualityComparer.Default.Equals(x.TypeArguments[0], type));

            return Implements("Tinyhand.ITinyhandSerializable`1") &&
                Implements("Tinyhand.ITinyhandReconstructable`1") &&
                Implements("Tinyhand.ITinyhandCloneable`1");
        }

        private static bool WithinLimit(ITypeSymbol type, int remaining, ref int nodesRemaining)
        {
            if (remaining <= 0 || --nodesRemaining < 0)
            {
                return false;
            }

            if (type is IArrayTypeSymbol array)
            {
                return WithinLimit(array.ElementType, remaining - 1, ref nodesRemaining);
            }

            if (type is INamedTypeSymbol named)
            {
                if (named.ContainingType is { } containing && !WithinLimit(containing, remaining - 1, ref nodesRemaining))
                {
                    return false;
                }

                foreach (var argument in named.TypeArguments)
                {
                    if (!WithinLimit(argument, remaining - 1, ref nodesRemaining))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Finds the types that are handed to Tinyhand.
        /// </summary>
        /// <param name="tinyhand">The assembly of Tinyhand.</param>
        private void CollectRoots(IAssemblySymbol tinyhand)
        {
            this.CollectLibraries(tinyhand);

            // The objects, and the members whose types a library or its generator hands to Tinyhand: [SimpleOption] public List<int> Values, or the methods of a [NetService] interface.
            this.AddRoots(this.Run<ITypeSymbol>(this.declarations.Length, (i, result) =>
            {
                var type = this.declarations[i];
                if (IsObject(type))
                {
                    result.Add(type);
                }

                var isMarked = IsMarked(type);
                foreach (var member in isMarked ? GetTypeAndBaseTypes(type).Concat(type.AllInterfaces).SelectMany(x => x.GetMembers()) : type.GetMembers())
                {
                    if (!member.IsImplicitlyDeclared && ((isMarked && member.DeclaredAccessibility == Accessibility.Public) || IsMarked(member)))
                    {
                        result.AddRange(GetSignature(member));
                    }
                }
            }));

            foreach (var type in this.declarations)
            {
                foreach (var attribute in type.GetAttributes().Where(x => x.AttributeClass?.Name == "CollectionBuilderAttribute" && x.ConstructorArguments.Length == 2))
                {
                    if (attribute.ConstructorArguments[0].Value is INamedTypeSymbol builder && attribute.ConstructorArguments[1].Value is string method)
                    {
                        this.collectionBuilders.UnionWith(builder.GetMembers(method));
                    }
                }
            }

            // typeof(List<int>) can reach a parameter of the type System.Type. typeof(T) stands for every type argument, so it is skipped where it cannot reach Tinyhand.
            foreach (var (type, isArgument) in this.Bind<(ITypeSymbol Type, bool IsArgument)>(null, (model, node, result) =>
            {
                if (node is TypeOfExpressionSyntax expression && model.GetTypeInfo(expression.Type).Type is { } type && (IsClosed(type) || CanReachTinyhand(model, expression)))
                {
                    result.Add((type, expression.Parent is ArgumentSyntax));
                }
            }))
            {
                this.AddRoot(type);
                if (type is not INamedTypeSymbol named)
                {
                    continue;
                }

                if (named.IsUnboundGenericType && named.ContainingAssembly is { } assembly && !FrameworkKeys.Contains(GetKey(assembly)))
                {// typeof(Store<>)
                    for (var unbound = named; unbound is not null; unbound = unbound.ContainingType)
                    {
                        this.unboundTypes.Add(unbound.OriginalDefinition);
                    }
                }

                if (named.ContainingAssembly is { } container && this.libraries.Contains(container) && (named.IsUnboundGenericType || (named.IsStatic && isArgument)))
                {// Expression.Call(typeof(TinyhandSerializer), name, types, value)
                    this.runtimeUse ??= named;
                }
            }

            // The type arguments of the generic methods and types of Tinyhand and the libraries. The methods of a static class need its name or, as extensions, its namespace.
            var sourceNames = new HashSet<string>(this.names.SelectMany(x => x).Select(x => x.Key));
            var names = new HashSet<string> { MakeGenericMethodName, MakeGenericTypeName };
            foreach (var type in this.assemblies.SelectMany(x => GetTypes(x.Key.GlobalNamespace)).Where(this.CanLeadToTinyhand))
            {
                if ((!this.compilation.IsSymbolAccessibleWithin(type, this.compilation.Assembly) && type.DeclaredAccessibility is not (Accessibility.Protected or Accessibility.ProtectedOrInternal)) ||
                    (type.IsStatic && !sourceNames.Contains(type.Name) && !type.ContainingNamespace.IsGlobalNamespace && !sourceNames.Contains(type.ContainingNamespace.Name)))
                {
                    continue;
                }

                if (type.IsGenericType)
                {
                    names.UnionWith(GetTypeNames(type));
                }

                var isTypeIdentifier = type.ToDisplayString() == TypeIdentifierName;
                names.UnionWith(type.GetMembers().Where(x => type.IsExtension || (x is IMethodSymbol method && (method.IsGenericMethod || isTypeIdentifier))).Select(x => x.Name));
            }

            this.BindNames(names);
            foreach (var symbol in names.SelectMany(x => this.symbols[x]))
            {
                this.AddLibraryUse(symbol);
            }

            this.FollowRelays();
            if (this.runtimeUse is not null)
            {
                this.AddRoots(this.declarations);
                this.AddRoots(this.Bind<ITypeSymbol?>(null, static (model, node, result) => result.Add(GetNamedType(model, node))));
                this.FollowRelays();
            }

            // typeof(T) == typeof(int), typeof(T).Name and Activator.CreateInstance(typeof(T)) do not. List<Type>.Add(typeof(T)) keeps the type.
            bool CanReachTinyhand(SemanticModel model, TypeOfExpressionSyntax expression) => expression.Parent switch
            {
                BinaryExpressionSyntax => false,
                MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == MakeGenericTypeName,
                ArgumentSyntax { Parent.Parent: { } call } => model.GetSymbolInfo(call).Symbol is not { IsStatic: true, ContainingAssembly: { } assembly } ||
                    this.libraries.Contains(assembly) || SymbolEqualityComparer.Default.Equals(assembly, this.compilation.Assembly),
                _ => true,
            };

            bool IsMarked(ISymbol symbol) => this.libraries.Count > 1 && symbol.GetAttributes().Any(x => GetTypeAndBaseTypes(x.AttributeClass).Any(y => y.ContainingAssembly is { } assembly &&
                this.libraries.Contains(assembly) && !SymbolEqualityComparer.Default.Equals(assembly, tinyhand)));
        }

        private void CollectLibraries(IAssemblySymbol tinyhand)
        {
            var visited = new Dictionary<IAssemblySymbol, bool>(SymbolEqualityComparer.Default) { { tinyhand, true } };
            var foundations = new HashSet<IAssemblySymbol>(tinyhand.Modules.SelectMany(x => x.ReferencedAssemblySymbols), SymbolEqualityComparer.Default);
            foreach (var assembly in this.compilation.SourceModule.ReferencedAssemblySymbols.Where(x => !FrameworkKeys.Contains(GetKey(x)) && !foundations.Contains(x)))
            {
                if (UsesTinyhand(assembly))
                {
                    this.libraries.Add(assembly);
                }

                // An assembly that does not know Tinyhand can call a library which implements one of its interfaces.
                this.assemblies.Add(assembly, GetKey(assembly) == ExtensionsKey);
            }

            bool UsesTinyhand(IAssemblySymbol assembly)
            {
                if (!visited.TryGetValue(assembly, out var result))
                {
                    visited[assembly] = false;
                    var key = GetKey(assembly);
                    // A reference assembly, such as that of another project of the solution, has no method bodies and no references that only these use.
                    visited[assembly] = result = !FrameworkKeys.Contains(key) && (assembly.Modules.Any(x => x.ReferencedAssemblySymbols.Any(UsesTinyhand)) ||
                        (key != ExtensionsKey && assembly.GetAttributes().Any(x => x.AttributeClass?.Name == "ReferenceAssemblyAttribute")));
                }

                return result;
            }
        }

        private bool CanLeadToTinyhand(ISymbol symbol) => symbol.ContainingAssembly is { } assembly && this.assemblies.TryGetValue(assembly, out var isAbstractOnly) &&
            (!isAbstractOnly || (symbol as INamedTypeSymbol ?? symbol.ContainingType) is { IsAbstract: true });

        private void AddLibraryUse(ISymbol symbol)
        {
            if (symbol.Name is MakeGenericMethodName or MakeGenericTypeName && symbol.ContainingType?.ToDisplayString() is "System.Reflection.MethodInfo" or "System.Type")
            {
                this.runtimeUse ??= symbol;
            }

            if (!this.CanLeadToTinyhand(symbol))
            {
                return;
            }

            var container = symbol.ContainingType?.ToDisplayString();
            if (container == TypeIdentifierName && symbol is IMethodSymbol { IsGenericMethod: false })
            {// TryDeserialize(identifier, source)
                this.runtimeUse ??= symbol;
            }

            var arguments = GetArguments(symbol);
            foreach (var argument in arguments.Values)
            {
                this.AddRoot(argument, container is SerializerName or TypeIdentifierName);
            }

            this.AddRoot(symbol as INamedTypeSymbol);

            // SaveAll<T>(List<T> values) or Task<T[]> Load(): the library does not know the types that contain a type argument, so it cannot register them.
            foreach (var type in this.GetMemberTypes(symbol.OriginalDefinition))
            {
                this.AddRoot(type, arguments);
            }
        }

        // Gets the types with a type parameter in the declaration of a library method or in the members of a library type, and in the members of the library types among them: Store<T> GetStore<T>()
        private HashSet<ITypeSymbol> GetMemberTypes(ISymbol definition)
        {
            if (this.memberTypes.TryGetValue(definition, out var result))
            {
                return result;
            }

            this.memberTypes.Add(definition, result = new(SymbolEqualityComparer.Default));
            var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { definition };
            var definitions = new HashSet<ISymbol>(visited, SymbolEqualityComparer.Default);
            var pending = new Queue<(ISymbol Symbol, int Growth)>();
            pending.Enqueue((definition, 0));
            while (pending.Count > 0 && result.Count < 500)
            {// Types that refer to each other can be too many. The nearest ones come first.
                this.context.CancellationToken.ThrowIfCancellationRequested();
                var (current, growth) = pending.Dequeue();
                var arguments = GetArguments(current);
                foreach (var type in this.GetOwnMemberTypes(current.OriginalDefinition).Select(x => this.Substitute(x, arguments)!).Where(result.Add))
                {
                    foreach (var part in GetParts(type).OfType<INamedTypeSymbol>().Where(x => x.IsGenericType && this.CanLeadToTinyhand(x)))
                    {// Table<T> can have a member of the type Table<List<T>>, which never ends.
                        var next = GetArguments(part).Values.All(x => x is ITypeParameterSymbol) || definitions.Add(part.OriginalDefinition) ? growth : growth + 1;
                        if (next <= MaxGrowth && visited.Add(part))
                        {
                            pending.Enqueue((part, next));
                        }
                    }
                }
            }

            return result;
        }

        private ITypeSymbol[] GetOwnMemberTypes(ISymbol definition)
        {
            if (!this.ownMemberTypes.TryGetValue(definition, out var result))
            {
                var arguments = GetArguments(definition);
                var members = definition is INamedTypeSymbol type
                    ? GetTypeAndBaseTypes(type).Concat(type.AllInterfaces).Where(this.CanLeadToTinyhand).SelectMany(x => x.GetMembers())
                    : new[] { definition };
                result = members.SelectMany(x => GetSignature(x)).Where(x => GetTypeParameters(x).Any() && GetTypeParameters(x).All(arguments.ContainsKey)).ToArray();
                this.ownMemberTypes.Add(definition, result);
            }

            return result;
        }

        private void AddRoots(IEnumerable<ITypeSymbol?> types)
        {
            foreach (var type in types)
            {
                this.AddRoot(type);
            }
        }

        /// <summary>
        /// Adds a type that is handed to Tinyhand. If it contains type parameters, the innermost method or type that declares one of them is a relay, and its uses give the types.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="isRequired">Indicates whether it is an error if the type cannot be registered.</param>
        /// <param name="growth">The number of the uses on the way which make the type larger in every round.</param>
        private void AddRoot(ITypeSymbol? type, bool isRequired = false, int growth = 0)
        {
            if (type is null)
            {
                return;
            }

            var parameters = GetTypeParameters(type).ToArray();
            if (parameters.Length > 0)
            {
                var relay = (parameters.Select(GetOwner).OrderByDescending(GetDepth).First(), type, isRequired, growth);
                if (parameters.All(this.IsDeclaredHere) && this.relays.Add(relay))
                {
                    this.pendingRelays.Add(relay);
                }

                return;
            }

            if (isRequired)
            {
                this.requiredTypes.Add(type);
            }

            this.Add(type);

            static int GetDepth(ISymbol? symbol) => symbol is null ? 0 : GetDepth(symbol.ContainingSymbol) + 1;
        }

        private void AddRoot(ITypeSymbol type, Dictionary<ITypeParameterSymbol, ITypeSymbol> arguments, bool isRequired = false, int growth = 0)
        {
            type = this.Substitute(type, arguments)!;
            if (GetTypeParameters(type).Any() || GetParts(type).OfType<INamedTypeSymbol>().All(x => this.MeetsConstraints(x, isCertain: false)))
            {// A use through an interface can give type arguments that the compiler would never accept.
                this.AddRoot(type, isRequired, growth);
            }
        }

        private bool IsDeclaredHere(ISymbol symbol) => SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, this.compilation.Assembly);

        // Follows the type parameters backward, from the calls of Tinyhand to the uses of the generic helpers (e.g. Serialize<T[]> in a helper invoked as Helper<MyStruct>).
        private void FollowRelays()
        {
            while (this.pendingRelays.Count > 0)
            {
                var round = this.pendingRelays;
                this.pendingRelays = new();
                this.FindSources(round.SelectMany(x => GetTypeParameters(x.Type)));
                foreach (var relay in round)
                {
                    this.context.CancellationToken.ThrowIfCancellationRequested();
                    var owner = this.owners[relay.Owner];
                    if (owner.IsCalledByLibrary && relay.Type is not ITypeParameterSymbol)
                    {// The type arguments of the library are roots, but not a List<T> that the method makes from them.
                        this.runtimeUse ??= relay.Owner;
                    }

                    if (!GetTypeParameters(relay.Type).All(x => this.GetAllSources(x).Overlaps(this.givenParameters)))
                    {// Nothing uses it with a closed type.
                        continue;
                    }

                    foreach (var (arguments, isExact) in owner.Uses)
                    {
                        // Table<T> has a member of the type Table<List<T>>, which never ends. If there are too many such uses, only the first step is followed.
                        var isGrowing = GetTypeParameters(relay.Type).Any(x => arguments.TryGetValue(x, out var argument) && argument is not ITypeParameterSymbol && GetTypeParameters(argument).Any(y => this.GetAllSources(y).Contains(x)));
                        if (!isGrowing || relay.Growth == 0 || (relay.Growth < MaxGrowth && owner.RemainingGrowth-- > 0))
                        {
                            this.AddRoot(relay.Type, arguments, relay.IsRequired && isExact && !isGrowing, relay.Growth + (isGrowing ? 1 : 0));
                        }
                    }
                }
            }
        }

        // Finds the uses of the methods and types which declare the type parameters, and of those from which they get their types.
        private void FindSources(IEnumerable<ITypeParameterSymbol> parameters)
        {
            var pending = parameters.Where(IsNew).ToList();
            while (pending.Count > 0)
            {
                var added = pending.Select(GetOwner).Where(x => !this.owners.ContainsKey(x)).Distinct<ISymbol>(SymbolEqualityComparer.Default).ToArray();
                this.BindNames(added.SelectMany(GetNames));
                foreach (var owner in added)
                {
                    this.owners.Add(owner, this.CreateOwner(owner));
                }

                var next = new List<ITypeParameterSymbol>();
                foreach (var parameter in pending)
                {
                    var direct = this.sources[parameter];
                    var owner = this.owners[GetOwner(parameter)];
                    var isGiven = owner.IsCalledByLibrary;
                    foreach (var (arguments, _) in owner.Uses)
                    {
                        if (arguments.TryGetValue(parameter, out var argument))
                        {
                            direct.UnionWith(GetTypeParameters(argument));
                            isGiven |= !GetTypeParameters(argument).Any();
                        }
                    }

                    if (isGiven)
                    {
                        this.givenParameters.Add(parameter);
                    }

                    next.AddRange(direct.Where(IsNew));
                }

                pending = next;
            }

            bool IsNew(ITypeParameterSymbol parameter)
            {
                if (!this.IsDeclaredHere(parameter) || this.sources.ContainsKey(parameter))
                {
                    return false;
                }

                this.sources.Add(parameter, new(SymbolEqualityComparer.Default));
                return true;
            }
        }

        // Gets the type parameter itself and those from which it gets its types, directly or indirectly.
        private HashSet<ITypeParameterSymbol> GetAllSources(ITypeParameterSymbol parameter)
        {
            if (!this.allSources.TryGetValue(parameter, out var result))
            {
                this.allSources.Add(parameter, result = new(SymbolEqualityComparer.Default) { parameter });
                var pending = new Queue<ITypeParameterSymbol>(result);
                while (pending.Count > 0)
                {
                    if (this.sources.TryGetValue(pending.Dequeue(), out var direct))
                    {
                        foreach (var x in direct.Where(result.Add))
                        {
                            pending.Enqueue(x);
                        }
                    }
                }
            }

            return result;
        }

        private Owner CreateOwner(ISymbol owner)
        {
            var result = new Owner();
            var entries = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            if (owner is IMethodSymbol method)
            {
                entries.UnionWith(this.GetEntries(method));
                result.IsCalledByLibrary = entries.Any(x => this.libraries.Contains(x.ContainingAssembly));
                if (entries.Any(IsOther) || method.GetAttributes().Any(x => x.AttributeClass is { } attribute && IsOther(attribute) && !MetadataName(attribute).StartsWith("System.", StringComparison.Ordinal)))
                {// The callers are not visible: it implements an interface or overrides a method of another assembly, or it is marked for another assembly, such as a generic [Theory] of xUnit.
                    this.runtimeUse ??= owner;
                }
            }
            else if (owner is INamedTypeSymbol type && GetTypeAndBaseTypes(type).Concat(type.AllInterfaces).Any(x => this.unboundTypes.Contains(x.OriginalDefinition)))
            {// AddSingleton(typeof(IStore<>), typeof(Store<>))
                this.runtimeUse ??= owner;
            }

            if (owner is INamedTypeSymbol { IsExtension: true } extension ? extension.GetMembers().Any(IsCalledWithoutName) : IsCalledWithoutName(owner))
            {// The source has no name that leads to the callers.
                this.runtimeUse ??= owner;
            }

            foreach (var use in GetNames(owner).Distinct().SelectMany(x => this.symbols[x]))
            {
                var isExact = owner is IMethodSymbol definition && use is IMethodSymbol called && SymbolEqualityComparer.Default.Equals(GetDeclaration(called), GetDeclaration(definition));
                if (isExact || owner is INamedTypeSymbol || (use is IMethodSymbol entry && entries.Contains(GetDeclaration(entry))))
                {
                    AddUse(use, isExact);
                }
            }

            return result;

            bool IsOther(ISymbol symbol) => !this.IsDeclaredHere(symbol) && !this.libraries.Contains(symbol.ContainingAssembly);

            // new Values { 1, 2 } calls Add<T>(T value).
            bool IsCalledWithoutName(ISymbol symbol) => symbol is IMethodSymbol method && (method.MethodKind == MethodKind.UserDefinedOperator || this.collectionBuilders.Contains(method) || (ImplicitNames.Contains(method.Name) &&
                (method.Name != "Add" || method.IsExtensionMethod || method.ContainingType.IsExtension || method.ContainingType.AllInterfaces.Any(x => x.SpecialType == SpecialType.System_Collections_IEnumerable))));

            void AddUse(ISymbol use, bool isExact)
            {
                var arguments = GetArguments(use);
                if (owner is IMethodSymbol definition)
                {// The called method can be the method of an interface, which has its own type parameters.
                    for (var i = 0; i < definition.Arity; i++)
                    {
                        arguments[definition.TypeParameters[i]] = ((IMethodSymbol)use).TypeArguments[i];
                    }

                    var called = use.ContainingType;
                    if (!SymbolEqualityComparer.Default.Equals(called.OriginalDefinition, definition.ContainingType))
                    {// IRepository<int>.Save(value) calls Repository<int>.Save(value) if Repository<K> implements IRepository<K>.
                        var implemented = GetTypeAndBaseTypes(definition.ContainingType).Concat(definition.ContainingType.AllInterfaces).Where(x => SymbolEqualityComparer.Default.Equals(x.OriginalDefinition, called.OriginalDefinition)).ToArray();
                        for (var i = 0; implemented.Length == 1 && i < called.Arity; i++)
                        {
                            if (implemented[0].TypeArguments[i] is ITypeParameterSymbol parameter)
                            {
                                arguments[parameter] = called.TypeArguments[i];
                            }
                        }
                    }
                }
                else if (!((INamedTypeSymbol)owner).TypeParameters.All(arguments.ContainsKey))
                {// It has the name of one of the members, but belongs to another type.
                    return;
                }

                result.Uses.Add((arguments, isExact));
            }
        }

        // The methods through which a method can be called: itself, the methods that it overrides, and the interface methods that it implements, also for a derived type.
        private IEnumerable<IMethodSymbol> GetEntries(IMethodSymbol method)
        {
            var entries = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            for (var x = method; x is not null; x = x.OverriddenMethod)
            {
                entries.Add(GetDeclaration(x));
            }

            var implemented = this.declarations
                .Where(x => GetTypeAndBaseTypes(x).Any(y => SymbolEqualityComparer.Default.Equals(y.OriginalDefinition, method.ContainingType.OriginalDefinition)))
                .SelectMany(x => x.AllInterfaces.SelectMany(y => y.GetMembers()).OfType<IMethodSymbol>()
                    .Where(y => y.IsGenericMethod && y.Arity == method.Arity && x.FindImplementationForInterfaceMember(y) is IMethodSymbol z && entries.Contains(GetDeclaration(z))));
            return entries.Cast<IMethodSymbol>().Concat(method.ExplicitInterfaceImplementations).Concat(implemented).Select(GetDeclaration).ToArray();
        }

        /// <summary>
        /// Binds the nodes with the names, unless they are already bound.
        /// </summary>
        /// <param name="names">The names of methods and types.</param>
        private void BindNames(IEnumerable<string> names)
        {
            var added = new HashSet<string>(names.Where(x => !this.symbols.ContainsKey(x)));
            if (added.Count == 0)
            {
                return;
            }

            foreach (var name in added)
            {
                this.symbols.Add(name, new(SymbolEqualityComparer.Default));
            }

            var scopes = new HashSet<SyntaxNode>();
            foreach (var (name, symbol, scope) in this.Bind<(string? Name, ISymbol? Symbol, SyntaxNode? Scope)>(added, (model, node, result) =>
            {
                if (node.Parent is MemberAccessExpressionSyntax { Expression: TypeOfExpressionSyntax })
                {// typeof(Store<>).MakeGenericType(type) is a use of Store<>.
                    return;
                }

                var name = (SimpleNameSyntax)node;
                var info = model.GetSymbolInfo(name, this.context.CancellationToken);
                if (info.Symbol is not null)
                {
                    result.Add((info.CandidateReason == CandidateReason.LateBound ? null : name.Identifier.ValueText, Normalize(info.Symbol), null));
                    return;
                }

                // The code of the other generators is missing: an argument can have an unknown type, and a type argument does not implement ITinyhandSerializable<T> yet.
                var candidates = info.CandidateSymbols.Where(x => this.MeetsConstraints(x, isCertain: true)).ToArray();
                result.AddRange((candidates.Length > 0 ? candidates : info.CandidateSymbols.ToArray()).Select(x => ((string?)name.Identifier.ValueText, (ISymbol?)Normalize(x), (SyntaxNode?)null)));
                if (info.CandidateSymbols.Length == 0 ? IsInvoked(name) : info.CandidateSymbols.Any(x => x is IMethodSymbol { IsGenericMethod: true } method && method.TypeArguments.Any(y => y is ITypeParameterSymbol)))
                {// The type arguments are unknown, but the member probably names the type.
                    SyntaxNode? member = name.FirstAncestorOrSelf<MemberDeclarationSyntax>();
                    result.Add((name.Identifier.ValueText, null, (member is GlobalStatementSyntax ? member.Parent : member) ?? name));
                }
            }))
            {
                if (symbol is not null && name is not null)
                {
                    this.symbols[name].Add(symbol);
                }
                else if (symbol is not null)
                {// Serialize(value) with a dynamic value
                    this.runtimeUse ??= symbol is IMethodSymbol { IsGenericMethod: true } && (this.CanLeadToTinyhand(symbol) || this.IsDeclaredHere(symbol)) ? symbol : null;
                }
                else if (this.unresolvedScopes.Add(scope!))
                {
                    scopes.Add(scope!);
                }
            }

            if (scopes.Count == 0)
            {
                return;
            }

            if (scopes.Count == this.unresolvedScopes.Count)
            {// The unknown type can also come from a member that another generator completes: [ObservableProperty] private List<int> values;
                this.AddRoots(this.declarations.SelectMany(x => x.GetMembers()).Where(x => x is IFieldSymbol or IPropertySymbol && !x.IsImplicitlyDeclared &&
                    x.GetAttributes().Any(y => y.AttributeClass is { } attribute && !MetadataName(attribute).StartsWith("System.", StringComparison.Ordinal))).SelectMany(x => GetSignature(x)));
            }

            this.AddRoots(this.Bind<ITypeSymbol?>(null, (model, node, result) =>
            {
                if (scopes.Contains(node))
                {
                    result.AddRange(node.DescendantNodesAndSelf().Select(x => GetNamedType(model, x)));
                }
            }));
        }

        // The work is done concurrently (unless the compilation disables concurrent builds),
        // and the results have a fixed order, so the output does not depend on the scheduling.
        private IEnumerable<T> Run<T>(int count, Action<int, List<T>> action)
        {
            var results = new List<T>[count];
            var options = new ParallelOptions { CancellationToken = this.context.CancellationToken, MaxDegreeOfParallelism = this.compilation.Options.ConcurrentBuild ? -1 : 1 };
            Parallel.For(0, count, options, i => action(i, results[i] = new()));
            return results.SelectMany(x => x);
        }

        // Binds the nodes with the names, or all nodes.
        private IEnumerable<T> Bind<T>(HashSet<string>? names, Action<SemanticModel, SyntaxNode, List<T>> bind)
        {
            return this.Run<T>(this.trees.Length, (i, result) =>
            {
                this.names[i] ??= GetNodes(i).Where(x => x is SimpleNameSyntax).ToLookup(x => ((SimpleNameSyntax)x).Identifier.ValueText);
                var model = this.models[i] ??= this.compilation.GetSemanticModel(this.trees[i]); // It keeps the bound nodes.
                foreach (var node in names is null ? GetNodes(i) : FindNodes(this.names[i]))
                {
                    bind(model, node, result);
                }
            });

            IEnumerable<SyntaxNode> GetNodes(int index) => this.trees[index].GetRoot(this.context.CancellationToken).DescendantNodesAndSelf();

            IEnumerable<SyntaxNode> FindNodes(ILookup<string, SyntaxNode> lookup) => names.Count < lookup.Count ? names.SelectMany(x => lookup[x]) : lookup.Where(x => names.Contains(x.Key)).SelectMany(x => x);
        }

        // Checks the type arguments of a method or a type. Another generator can add an interface to a partial type, so it is not certain that the type does not have it.
        private bool MeetsConstraints(ISymbol symbol, bool isCertain)
        {
            var arguments = GetArguments(symbol);
            return (symbol.OriginalDefinition switch
            {
                IMethodSymbol method => method.TypeParameters,
                INamedTypeSymbol type => type.TypeParameters,
                _ => ImmutableArray<ITypeParameterSymbol>.Empty,
            }).All(x => !arguments.TryGetValue(x, out var argument) || SymbolEqualityComparer.Default.Equals(x, argument) || Meets(x, argument));

            bool Meets(ITypeParameterSymbol parameter, ITypeSymbol argument)
            {
                if ((argument.IsValueType ? parameter.HasReferenceTypeConstraint : parameter.HasValueTypeConstraint) ||
                    (parameter.HasUnmanagedTypeConstraint && !argument.IsUnmanagedType) ||
                    (argument.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T && (parameter.HasValueTypeConstraint || !parameter.ConstraintTypes.IsEmpty)) ||
                    (parameter.HasConstructorConstraint && !HasConstructor(argument)))
                {
                    return false;
                }

                foreach (var constraint in parameter.ConstraintTypes.Select(x => this.Substitute(x, arguments)!).Where(x => GetParts(x).All(y => y.TypeKind != TypeKind.Error)))
                {
                    var conversion = this.compilation.ClassifyConversion(argument, constraint);
                    if (!(conversion.IsImplicit && (conversion.IsIdentity || conversion.IsReference || conversion.IsBoxing)) && !CanBeAdded(constraint, argument))
                    {
                        return false;
                    }
                }

                return true;
            }

            bool CanBeAdded(ITypeSymbol constraint, ITypeSymbol argument)
            {
                if (isCertain)
                {// Tinyhand's generator adds ITinyhandSerializable<T>.
                    return argument is INamedTypeSymbol type && IsObject(type) && constraint.ContainingNamespace?.ToDisplayString() == "Tinyhand";
                }

                // User : IEntity<int> is not an IEntity<string>, but a derived type gets its own ITinyhandSerializable<Derived>.
                return CanBeCompleted(argument) && (GetParts(constraint).Contains(argument, SymbolEqualityComparer.Default) ||
                    !argument.AllInterfaces.Any(x => SymbolEqualityComparer.Default.Equals(x.OriginalDefinition, constraint.OriginalDefinition)));
            }

            bool HasConstructor(ITypeSymbol type) => type.IsValueType || type switch
            {
                ITypeParameterSymbol parameter => parameter.HasConstructorConstraint,
                INamedTypeSymbol named => !named.IsAbstract && ((!isCertain && CanBeCompleted(named)) || HasPublicDefaultConstructor(named)),
                _ => false,
            };

            static bool CanBeCompleted(ITypeSymbol type) => GetParts(type).OfType<INamedTypeSymbol>().SelectMany(x => GetTypeAndBaseTypes(x).Concat(x.AllInterfaces)).Any(x => x.TypeKind == TypeKind.Error || IsPartial(x));
        }

        private bool CheckDepth(ITypeSymbol type)
        {
            // A node budget also bounds repeated branches such as Grow<Pair<T,T>>.
            // A depth-only check can take exponential time on these type graphs.
            var nodesRemaining = 4096;
            if (WithinLimit(type, 64, ref nodesRemaining))
            {
                return true;
            }

            if (!this.reportedDepth)
            {
                this.reportedDepth = true;
                this.context.ReportDiagnostic(Diagnostic.Create(UnboundedType, type.Locations.FirstOrDefault(), type.Name));
            }

            return false;
        }

        private void Add(ITypeSymbol? type)
        {
            if (type is null || type.SpecialType == SpecialType.System_Void || type.IsRefLikeType || !this.CheckDepth(type) || !IsClosed(type))
            {
                return;
            }

            if (type is INamedTypeSymbol { IsTupleType: true, TupleUnderlyingType: { } underlying })
            {
                type = underlying;
            }

            type = type.WithNullableAnnotation(NullableAnnotation.None);
            if (this.currentType is { } parent)
            {
                if (!this.dependencies.TryGetValue(parent, out var children))
                {
                    children = new(SymbolEqualityComparer.Default);
                    this.dependencies.Add(parent, children);
                }

                children.Add(type);
            }

            if (this.types.Add(type))
            {
                this.pending.Enqueue(type);
            }
        }

        private ITypeSymbol? Substitute(ITypeSymbol? type, Dictionary<ITypeParameterSymbol, ITypeSymbol> substitutions)
        {
            if (type is ITypeParameterSymbol parameter)
            {
                return substitutions.TryGetValue(parameter, out var argument) ? argument : type;
            }

            if (type is IArrayTypeSymbol array)
            {
                return this.compilation.CreateArrayTypeSymbol(this.Substitute(array.ElementType, substitutions)!, array.Rank);
            }

            // A nested type supplied by another generator has no declaration to substitute yet.
            if (type is INamedTypeSymbol named && named.TypeKind != TypeKind.Error && named.IsGenericType && !named.IsUnboundGenericType)
            {
                var definition = named.OriginalDefinition;
                if (named.ContainingType is { } containing)
                {
                    var parent = (INamedTypeSymbol)this.Substitute(containing, substitutions)!;
                    definition = parent.GetTypeMembers(named.Name, named.Arity).First();
                }

                return named.Arity == 0 ? definition : definition.Construct(named.TypeArguments.Select(x => this.Substitute(x, substitutions)!).ToArray());
            }

            return type;
        }

        private void AddAttributeTypes(TypedConstant argument)
        {
            if (argument.Kind == TypedConstantKind.Array)
            {
                if (!argument.IsNull)
                {
                    foreach (var element in argument.Values)
                    {
                        this.AddAttributeTypes(element);
                    }
                }
            }
            else if (argument.Value is ITypeSymbol type)
            {
                this.Add(type);
            }
        }

        private void Process(ITypeSymbol type)
        {
            var name = Name(type);
            if (type is IArrayTypeSymbol array)
            {
                this.Add(array.ElementType);
                if (array.Rank <= 4)
                {
                    var method = array.Rank switch
                    {
                        1 => "RegisterArray",
                        2 => "RegisterTwoDimensionalArray",
                        3 => "RegisterThreeDimensionalArray",
                        _ => "RegisterFourDimensionalArray",
                    };

                    this.registrations.Add((type, $"{Resolver}.{method}<{Name(array.ElementType)}>();"));
                }

                return;
            }

            if (type is not INamedTypeSymbol named)
            {
                return;
            }

            foreach (var argument in named.TypeArguments)
            {
                this.Add(argument);
            }

            if (named.ContainingType is { } parent)
            {
                this.Add(parent);
            }

            var metadata = MetadataName(named);
            var registered = this.registrations.Count;
            if (named.TypeKind == TypeKind.Enum)
            {
                this.registrations.Add((type, $"{Resolver}.RegisterEnum<{name}>();"));
            }
            else if (FormatterCatalog.Registrations.TryGetValue(metadata, out var registration))
            {
                this.registrations.Add((type, $"{Resolver}.{registration}<{string.Join(", ", named.TypeArguments.Select(Name))}>();"));
                if (metadata is "System.Memory`1" or "System.ReadOnlyMemory`1" or "System.Buffers.ReadOnlySequence`1" or "System.ArraySegment`1")
                {
                    this.Add(this.compilation.CreateArrayTypeSymbol(named.TypeArguments[0]));
                }

                if (metadata == "System.ArraySegment`1")
                {
                    this.Add(this.compilation.GetTypeByMetadataName("System.Memory`1")!.Construct(named.TypeArguments[0]));
                }

                if (metadata == "System.Memory`1")
                {
                    this.Add(this.compilation.GetTypeByMetadataName("System.ReadOnlyMemory`1")!.Construct(named.TypeArguments[0]));
                }

                if (metadata == "System.Linq.ILookup`2")
                {
                    this.Add(this.compilation.GetTypeByMetadataName("System.Linq.IGrouping`2")!.Construct(named.TypeArguments.ToArray()));
                }

                if (metadata == "System.Linq.IGrouping`2")
                {
                    this.Add(this.compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1")!.Construct(named.TypeArguments[1]));
                }
            }
            else if (IsObject(named))
            {
                var attributes = named.GetAttributes();
                var objectAttribute = attributes.FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == "Tinyhand.TinyhandObjectAttribute");
                var hasUnion = attributes.Any(x => x.AttributeClass?.ToDisplayString() == "Tinyhand.TinyhandUnionAttribute");
                // Match TinyhandObject.Generate: External takes precedence over Union,
                // and abstract types without a union receive no implementation.
                // Other generators register their own implementations; their output is
                // not visible in this compilation's AllInterfaces.
                var generatesImplementation = !IsExternal(named) && (objectAttribute is not null || hasUnion) &&
                    (!(named.IsAbstract || named.TypeKind == TypeKind.Interface) || hasUnion) &&
                    SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, this.compilation.Assembly);
                if (generatesImplementation || HasObjectInterfaces(named))
                {
                    var code = $"{Resolver}.RegisterObject<{name}>();";
                    if (named.AllInterfaces.Any(x => MetadataName(x) == "Arc.IStringConvertible`1" && SymbolEqualityComparer.Default.Equals(x.TypeArguments[0], named)))
                    {
                        code += $"\nglobal::Tinyhand.TinyhandTypeIdentifier.RegisterStringConvertible<{name}>();";
                    }

                    if (generatesImplementation && objectAttribute?.NamedArguments.Any(x => x.Key == "AddImmutable" && x.Value.Value is true) == true)
                    {
                        code += $"\n{Resolver}.RegisterObject<{name}.Immutable>();";
                    }
                    else if (objectAttribute?.NamedArguments.Any(x => x.Key == "AddImmutable" && x.Value.Value is true) == true)
                    {
                        // An implementation from a referenced assembly may already contain Immutable.
                        foreach (var immutable in named.GetTypeMembers("Immutable", 0))
                        {
                            this.Add(immutable);
                        }
                    }

                    this.registrations.Add((type, code));
                }

                // Dependency discovery is needed even when object registration is delegated.
                foreach (var attribute in attributes)
                {
                    foreach (var argument in attribute.ConstructorArguments)
                    {
                        this.AddAttributeTypes(argument);
                    }
                }

                for (var current = named; current is not null; current = current.BaseType)
                {
                    foreach (var member in current.GetMembers())
                    {
                        if (member.IsStatic || member.IsImplicitlyDeclared || member.GetAttributes().Any(x => x.AttributeClass?.Name == "IgnoreMemberAttribute"))
                        {
                            continue;
                        }

                        this.Add(member switch { IFieldSymbol f => f.Type, IPropertySymbol p => p.Type, _ => null });
                    }
                }
            }
            else if (metadata != "System.Dynamic.ExpandoObject" && !named.IsAbstract && named.TypeKind == TypeKind.Class && HasPublicDefaultConstructor(named))
            {
                var dictionary = named.AllInterfaces.FirstOrDefault(x => MetadataName(x) == "System.Collections.Generic.IDictionary`2");
                if (dictionary is not null)
                {
                    var key = dictionary.TypeArguments[0];
                    var value = dictionary.TypeArguments[1];
                    this.Add(key);
                    this.Add(value);
                    var comparer = this.compilation.GetTypeByMetadataName("System.Collections.Generic.IEqualityComparer`1")!.Construct(key);
                    var capacityConstructor = named.InstanceConstructors.Any(x => x.DeclaredAccessibility == Accessibility.Public && x.Parameters.Length == 2 &&
                        x.Parameters[0].Type.SpecialType == SpecialType.System_Int32 && SymbolEqualityComparer.Default.Equals(x.Parameters[1].Type, comparer));
                    var constructor = capacityConstructor ? $"new {name}(count, comparer)" : $"new {name}()";
                    this.registrations.Add((type, $"{Resolver}.RegisterDictionary<{Name(key)}, {Name(value)}, {name}>(static (count, comparer) => {constructor}, supportsComparer: {(capacityConstructor ? "true" : "false")});"));
                }
                else if (named.AllInterfaces.FirstOrDefault(x => MetadataName(x) == "System.Collections.Generic.ICollection`1") is { } collection)
                {
                    this.Add(collection.TypeArguments[0]);
                    this.registrations.Add((type, $"{Resolver}.RegisterCollection<{Name(collection.TypeArguments[0])}, {name}>();"));
                }
            }

            if (this.runtimeUse is not null && named.IsValueType && metadata != "System.Nullable`1" && this.registrations.Count > registered)
            {// Save<T>(T? value) with a type argument that is known only at run time.
                this.Add(this.compilation.GetSpecialType(SpecialType.System_Nullable_T).Construct(named));
            }
        }

        private INamedTypeSymbol? FindScope(ITypeSymbol type)
        {
            IEnumerable<INamedTypeSymbol> Candidates(ITypeSymbol target)
            {
                if (target is IArrayTypeSymbol array)
                {
                    return Candidates(array.ElementType);
                }

                if (target is not INamedTypeSymbol named)
                {
                    return Enumerable.Empty<INamedTypeSymbol>();
                }

                return (named.ContainingType is { } parent ? new[] { parent }.Concat(Candidates(parent)) : Enumerable.Empty<INamedTypeSymbol>()).Concat(named.TypeArguments.SelectMany(Candidates));
            }

            return Candidates(type).FirstOrDefault(x => this.compilation.IsSymbolAccessibleWithin(type, x) &&
                SymbolEqualityComparer.Default.Equals(x.ContainingAssembly, this.compilation.Assembly) &&
                CanGenerateBridge(x));

            static bool CanGenerateBridge(INamedTypeSymbol scope)
            {
                for (var current = scope; current is not null; current = current.ContainingType)
                {
                    if (!IsPartial(current))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        private string Bridge(INamedTypeSymbol scope, string code, string methodName, StringBuilder output)
        {
            var ancestors = new Stack<INamedTypeSymbol>();
            for (var type = scope; type is not null; type = type.ContainingType)
            {
                ancestors.Push(type);
            }

            var ns = scope.ContainingNamespace;
            if (!ns.IsGlobalNamespace)
            {
                output.Append("namespace ").Append(ns.ToDisplayString()).AppendLine(" {");
            }

            foreach (var type in ancestors)
            {
                var kind = type.IsRecord ? (type.IsValueType ? "record struct" : "record class") : type.TypeKind switch { TypeKind.Struct => "struct", TypeKind.Interface => "interface", _ => "class" };
                output.Append("partial ").Append(kind).Append(" @").Append(type.Name);
                if (type.Arity > 0)
                {
                    output.Append('<').Append(string.Join(", ", type.TypeParameters.Select(x => "@" + x.Name))).Append('>');
                }

                output.AppendLine(" {");
            }

            output.Append("internal static void ").Append(methodName).AppendLine("() {").AppendLine(code).AppendLine("}");
            for (var i = 0; i < ancestors.Count; i++)
            {
                output.AppendLine("}");
            }

            if (!ns.IsGlobalNamespace)
            {
                output.AppendLine("}");
            }

            var call = $"{Name(scope)}.{methodName}();";
            return this.compilation.IsSymbolAccessibleWithin(scope, this.compilation.Assembly) ? call : this.Bridge(scope.ContainingType!, call, methodName, output);
        }

        // A method or a type that declares type parameters.
        private sealed class Owner
        {
            // The types which the uses give to the type parameters, and whether the use is certainly a call of the method.
            internal List<(Dictionary<ITypeParameterSymbol, ITypeSymbol> Arguments, bool IsExact)> Uses { get; } = new();

            internal bool IsCalledByLibrary { get; set; }

            internal int RemainingGrowth { get; set; } = 50;
        }
    }
}
