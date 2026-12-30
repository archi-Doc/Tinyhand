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
        "THAOT002", "Static registration graph is too large", "Type '{0}' exceeds the static registration limit (64 levels or 4096 type nodes); check for recursively expanding generic types or helpers", "Tinyhand", DiagnosticSeverity.Error, true);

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

        private readonly Compilation compilation;
        private readonly SourceProductionContext context;
        private readonly HashSet<ITypeSymbol> types = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> requiredTypes = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeSymbol, HashSet<ITypeSymbol>> dependencies = new(SymbolEqualityComparer.Default);
        private readonly Queue<ITypeSymbol> pending = new();
        private readonly List<(ITypeSymbol Type, string Code)> registrations = new();
        private readonly SyntaxTree[] trees;
        private readonly SemanticModel?[] models;
        private readonly HashSet<IAssemblySymbol> libraries = new(SymbolEqualityComparer.Default); // The referenced assemblies that use Tinyhand, and Tinyhand itself.
        private readonly Dictionary<string, HashSet<ISymbol>> uses = new(); // The symbols to which the source binds a name.
        private readonly HashSet<(ISymbol Owner, ITypeSymbol Type, bool IsRequired)> relays = new(); // The methods and types that hand a type with their type parameters to Tinyhand, such as List<T> in Save<T>().
        private List<(ISymbol Owner, ITypeSymbol Type, bool IsRequired)> pendingRelays = new();
        private ISymbol? runtimeUse; // A use whose type is known only at run time, so it can be any type that the source names.
        private bool reportedDepth;
        private ITypeSymbol? currentType;

        internal Emitter(Compilation compilation, SourceProductionContext context)
        {
            this.compilation = compilation;
            this.context = context;
            this.trees = compilation.SyntaxTrees.ToArray();
            this.models = new SemanticModel?[this.trees.Length];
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

        private static bool IsWithinLimit(ITypeSymbol type)
        {
            // A node budget also bounds repeated branches such as Grow<Pair<T,T>>.
            // A depth-only check can take exponential time on these type graphs.
            var nodesRemaining = 4096;
            return WithinLimit(type, 64, ref nodesRemaining);
        }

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

        private static IEnumerable<ITypeParameterSymbol> GetTypeParameters(ITypeSymbol type) => type switch
        {
            ITypeParameterSymbol parameter => new[] { parameter },
            IArrayTypeSymbol array => GetTypeParameters(array.ElementType),
            INamedTypeSymbol named => (named.ContainingType is { } containing ? named.TypeArguments.Add(containing) : named.TypeArguments).SelectMany(GetTypeParameters),
            _ => Enumerable.Empty<ITypeParameterSymbol>(),
        };

        // The types of a field, a property or a method.
        private static ImmutableArray<ITypeSymbol> GetSignature(ISymbol member) => member switch
        {
            IFieldSymbol field => ImmutableArray.Create(field.Type),
            IPropertySymbol property => property.Parameters.Select(x => x.Type).Append(property.Type).ToImmutableArray(),
            IMethodSymbol method => method.Parameters.Select(x => x.Type).Append(method.ReturnType).ToImmutableArray(),
            _ => ImmutableArray<ITypeSymbol>.Empty,
        };

        // value.Method<T>() -> Class.Method<T>(value), the type parameters of the reduced method are not those of its declaration.
        private static ISymbol Unreduce(ISymbol symbol) => symbol is IMethodSymbol { ReducedFrom: { } reducedFrom } method
            ? (reducedFrom.IsGenericMethod ? reducedFrom.Construct(method.TypeArguments.ToArray()) : reducedFrom)
            : symbol;

        // The type that a node names or creates.
        private static ITypeSymbol? GetNamedType(SemanticModel model, SyntaxNode node)
            => node is TypeSyntax or InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or TupleExpressionSyntax ? model.GetTypeInfo(node).Type : null;

        // The names in the source that lead to the callers of a method or the uses of a type.
        private static IEnumerable<string> GetNames(ISymbol owner) => owner is INamedTypeSymbol { IsExtension: true } extension
            ? extension.GetMembers().Select(x => x.Name) // An extension block has no name.
            : new[] { owner.Name.Substring(owner.Name.LastIndexOf('.') + 1) }; // Interface.Method

        /// <summary>
        /// Gets the type arguments which a use gives to the type parameters of a method or a type.
        /// </summary>
        /// <param name="owner">The method or the type that declares the type parameters.</param>
        /// <param name="use">The symbol which has the name of the owner.</param>
        /// <param name="isExact">Indicates whether the use certainly leads to the owner.</param>
        /// <returns>The substitutions, or null if the use does not lead to the owner.</returns>
        private static Dictionary<ITypeParameterSymbol, ITypeSymbol>? GetSubstitutions(ISymbol owner, ISymbol use, out bool isExact)
        {
            var substitutions = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
            isExact = false;
            if (owner is IMethodSymbol method)
            {
                if (use is not IMethodSymbol used || used.Arity != method.Arity)
                {
                    return null;
                }

                isExact = SymbolEqualityComparer.Default.Equals(Declaration(used), Declaration(method));
                if (!isExact && !used.IsAbstract && !used.IsVirtual && !used.IsOverride)
                {// A call through an interface or a base class can lead to every method with the name.
                    return null;
                }

                for (var i = 0; i < used.TypeArguments.Length; i++)
                {
                    substitutions[method.TypeParameters[i]] = used.TypeArguments[i];
                }
            }

            for (var type = use as INamedTypeSymbol ?? use.ContainingType; type is not null; type = type.ContainingType)
            {
                isExact |= SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, owner);
                for (var i = 0; i < type.TypeArguments.Length; i++)
                {
                    substitutions[type.OriginalDefinition.TypeParameters[i]] = type.TypeArguments[i];
                }
            }

            return isExact || owner is IMethodSymbol ? substitutions : null;

            // The two parts of a partial method have their own type parameters.
            static IMethodSymbol Declaration(IMethodSymbol x) => x.OriginalDefinition.PartialDefinitionPart ?? x.OriginalDefinition;
        }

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
            var declarations = GetTypes(this.compilation.Assembly.GlobalNamespace).ToArray();
            foreach (var type in declarations)
            {
                this.context.CancellationToken.ThrowIfCancellationRequested();
                if (IsObject(type))
                {
                    this.AddRoot(type);
                }

                if (this.libraries.Count > 1)
                {
                    var isMarked = IsMarked(type);
                    foreach (var member in isMarked ? type.AllInterfaces.Prepend(type).SelectMany(x => x.GetMembers()) : type.GetMembers())
                    {
                        if (!member.IsImplicitlyDeclared && ((isMarked && member.DeclaredAccessibility == Accessibility.Public) || IsMarked(member)))
                        {
                            this.AddRoots(GetSignature(member));
                        }
                    }
                }
            }

            // typeof(List<int>) can reach a parameter of the type System.Type. typeof(T) stands for every type argument, so it is skipped where it cannot reach Tinyhand.
            this.AddRoots(this.Bind<ITypeSymbol>((model, node, result) =>
            {
                if (node is TypeOfExpressionSyntax expression && model.GetTypeInfo(expression.Type).Type is { } type && (!GetTypeParameters(type).Any() || CanReachTinyhand(model, expression)))
                {
                    result.Add(type);
                }
            }));

            // The type arguments of the generic methods and types of Tinyhand and the libraries.
            var names = new HashSet<string> { MakeGenericMethodName };
            foreach (var type in this.libraries.SelectMany(x => GetTypes(x.GlobalNamespace)).Where(x => this.compilation.IsSymbolAccessibleWithin(x, this.compilation.Assembly)))
            {
                if (type.IsGenericType)
                {
                    names.Add(type.Name);
                }

                var isTypeIdentifier = type.ToDisplayString() == TypeIdentifierName;
                names.UnionWith(type.GetMembers().Where(x => type.IsExtension || (x is IMethodSymbol method && (method.IsGenericMethod || isTypeIdentifier))).Select(x => x.Name));
            }

            this.BindNames(names);
            foreach (var symbol in names.SelectMany(x => this.uses[x]))
            {
                this.AddLibraryUse(symbol);
            }

            this.FollowRelays();
            if (this.runtimeUse is not null)
            {
                this.AddRoots(declarations);
                this.AddRoots(this.Bind<ITypeSymbol?>(static (model, node, result) => result.Add(GetNamedType(model, node))));
                this.FollowRelays();
            }

            // typeof(T) == typeof(int), typeof(T).Name and Activator.CreateInstance(typeof(T)) do not.
            bool CanReachTinyhand(SemanticModel model, TypeOfExpressionSyntax expression) => expression.Parent switch
            {
                BinaryExpressionSyntax or MemberAccessExpressionSyntax => false,
                ArgumentSyntax { Parent.Parent: { } call } => model.GetSymbolInfo(call).Symbol?.ContainingAssembly is not { } assembly ||
                    this.libraries.Contains(assembly) || SymbolEqualityComparer.Default.Equals(assembly, this.compilation.Assembly),
                _ => true,
            };

            bool IsMarked(ISymbol symbol) => symbol.GetAttributes().Any(x => x.AttributeClass?.ContainingAssembly is { } assembly &&
                this.libraries.Contains(assembly) && !SymbolEqualityComparer.Default.Equals(assembly, tinyhand));
        }

        private void CollectLibraries(IAssemblySymbol tinyhand)
        {
            var visited = new Dictionary<IAssemblySymbol, bool>(SymbolEqualityComparer.Default) { { tinyhand, true } };
            this.libraries.UnionWith(this.compilation.SourceModule.ReferencedAssemblySymbols.Where(UsesTinyhand));

            bool UsesTinyhand(IAssemblySymbol assembly)
            {
                if (!visited.TryGetValue(assembly, out var result))
                {
                    visited[assembly] = false; // Framework assemblies can refer to each other.
                    visited[assembly] = result = assembly.Modules.Any(x => x.ReferencedAssemblySymbols.Any(UsesTinyhand));
                }

                return result;
            }
        }

        private void AddLibraryUse(ISymbol symbol)
        {
            if (symbol.Name == MakeGenericMethodName && symbol.ContainingType?.ToDisplayString() == "System.Reflection.MethodInfo")
            {
                this.runtimeUse ??= symbol;
            }

            if (symbol.ContainingAssembly is null || !this.libraries.Contains(symbol.ContainingAssembly))
            {
                return;
            }

            if (symbol is INamedTypeSymbol type)
            {
                if (type.IsUnboundGenericType)
                {// typeof(Store<>)
                    this.runtimeUse ??= type;
                }

                this.AddRoot(type);
                foreach (var member in type.GetMembers())
                {
                    AddSignature(member);
                }
            }
            else if (symbol is IMethodSymbol method)
            {
                var container = method.ContainingType.ToDisplayString();
                if (container == TypeIdentifierName && !method.IsGenericMethod)
                {// TryDeserialize(identifier, source)
                    this.runtimeUse ??= method;
                }

                foreach (var argument in method.TypeArguments)
                {
                    this.AddRoot(argument, container is SerializerName or TypeIdentifierName);
                }

                AddSignature(method);
            }

            this.AddRoots(symbol.ContainingType?.TypeArguments ?? ImmutableArray<ITypeSymbol>.Empty);

            // SaveAll<T>(List<T> values) or Task<T[]> Load(): the library does not know the types that contain a type argument, so it cannot register them.
            void AddSignature(ISymbol member)
            {
                var definitions = GetSignature(member.OriginalDefinition);
                this.AddRoots(GetSignature(member).Where((_, i) => GetTypeParameters(definitions[i]).Any()));
            }
        }

        private void AddRoots(IEnumerable<ITypeSymbol?> types)
        {
            foreach (var type in types)
            {
                this.AddRoot(type);
            }
        }

        /// <summary>
        /// Adds a type that is handed to Tinyhand. If it contains type parameters, the methods and the types that declare them are relays, and their uses give the closed types.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="isRequired">Indicates whether it is an error if the type cannot be registered.</param>
        private void AddRoot(ITypeSymbol? type, bool isRequired = false)
        {
            if (type is null)
            {
                return;
            }

            var isClosed = true;
            foreach (var parameter in GetTypeParameters(type))
            {
                isClosed = false;
                var relay = (Owner: (ISymbol?)parameter.DeclaringMethod ?? parameter.DeclaringType!, type, isRequired);
                if (SymbolEqualityComparer.Default.Equals(relay.Owner.ContainingAssembly, this.compilation.Assembly) && this.relays.Add(relay))
                {
                    this.pendingRelays.Add(relay);
                }
            }

            if (isClosed)
            {
                if (isRequired)
                {
                    this.requiredTypes.Add(type);
                }

                this.Add(type);
            }
        }

        // Follows the type parameters backward, from the calls of Tinyhand to the uses of the generic helpers (e.g. Serialize<T[]> in a helper invoked as Helper<MyStruct>).
        private void FollowRelays()
        {
            while (this.pendingRelays.Count > 0)
            {
                var round = this.pendingRelays;
                this.pendingRelays = new();
                this.BindNames(round.SelectMany(x => GetNames(x.Owner)));
                foreach (var relay in round)
                {
                    this.context.CancellationToken.ThrowIfCancellationRequested();
                    if (relay.Owner is IMethodSymbol method && this.IsCalledByOthers(method))
                    {
                        this.runtimeUse ??= method;
                    }

                    var isWithinLimit = IsWithinLimit(relay.Type);
                    foreach (var use in GetNames(relay.Owner).SelectMany(x => this.uses[x]))
                    {
                        if (GetSubstitutions(relay.Owner, use, out var isExact) is not { } substitutions)
                        {
                            continue;
                        }

                        if (use is INamedTypeSymbol { IsUnboundGenericType: true })
                        {
                            this.runtimeUse ??= use;
                        }

                        var type = this.Substitute(relay.Type, substitutions)!;
                        var isRequired = relay.IsRequired && isExact;
                        if (isWithinLimit || (isRequired && IsClosed(type)))
                        {// A type that grows in a recursive helper ends here, and is an error if the helper is used.
                            this.AddRoot(type, isRequired);
                        }
                    }
                }
            }
        }

        // The callers of the method are not visible: it implements an interface or overrides a method of another assembly, or it is marked for another assembly, such as a generic [Theory] of xUnit.
        // The libraries of Tinyhand are no such assemblies, because the types that they receive are roots.
        private bool IsCalledByOthers(IMethodSymbol method)
        {
            for (var overridden = method.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod)
            {
                if (IsOther(overridden))
                {
                    return true;
                }
            }

            return method.GetAttributes().Any(x => x.AttributeClass is { } attribute && IsOther(attribute) && !MetadataName(attribute).StartsWith("System.", StringComparison.Ordinal)) ||
                method.ContainingType.AllInterfaces.Any(x => IsOther(x) && GetNames(method).SelectMany(y => x.GetMembers(y)).Any(y => y is IMethodSymbol { IsGenericMethod: true }));

            bool IsOther(ISymbol symbol) => !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, this.compilation.Assembly) && !this.libraries.Contains(symbol.ContainingAssembly);
        }

        /// <summary>
        /// Binds the nodes with the names, unless they are already bound.
        /// </summary>
        /// <param name="names">The names of methods and types.</param>
        private void BindNames(IEnumerable<string> names)
        {
            var added = new HashSet<string>(names.Where(x => !this.uses.ContainsKey(x)));
            if (added.Count == 0)
            {
                return;
            }

            foreach (var name in added)
            {
                this.uses.Add(name, new(SymbolEqualityComparer.Default));
            }

            var symbols = this.Bind<(string? Name, ISymbol? Symbol)>((model, node, result) =>
            {
                if (node is not SimpleNameSyntax name || !added.Contains(name.Identifier.ValueText))
                {
                    return;
                }

                var info = model.GetSymbolInfo(name, this.context.CancellationToken);
                if (info.Symbol is not null)
                {
                    result.Add((name.Identifier.ValueText, Unreduce(info.Symbol)));
                    return;
                }

                // The code of the other generators is missing: an argument can have an unknown type, and a type argument does not implement ITinyhandSerializable<T> yet.
                result.AddRange(info.CandidateSymbols.Select(x => ((string?)name.Identifier.ValueText, (ISymbol?)Unreduce(x))));
                if (info.CandidateSymbols.Any(x => x is IMethodSymbol { IsGenericMethod: true } method && method.TypeArguments.Any(y => y is ITypeParameterSymbol)))
                {// The type arguments are unknown, but the member probably names the type.
                    SyntaxNode? scope = name.FirstAncestorOrSelf<MemberDeclarationSyntax>();
                    scope = scope is GlobalStatementSyntax ? scope.Parent : scope;
                    result.AddRange((scope ?? name).DescendantNodesAndSelf().Select(x => ((string?)null, (ISymbol?)GetNamedType(model, x))));
                }
            });
            foreach (var (name, symbol) in symbols)
            {
                if (name is null)
                {
                    this.AddRoot((ITypeSymbol?)symbol);
                }
                else
                {
                    this.uses[name].Add(symbol!);
                }
            }
        }

        // The syntax trees are bound concurrently (unless the compilation disables concurrent builds),
        // and the results have the order of the trees and nodes, so the output does not depend on the scheduling.
        private IEnumerable<T> Bind<T>(Action<SemanticModel, SyntaxNode, List<T>> bind)
        {
            var results = new List<T>[this.trees.Length];
            var options = new ParallelOptions { CancellationToken = this.context.CancellationToken, MaxDegreeOfParallelism = this.compilation.Options.ConcurrentBuild ? -1 : 1 };
            Parallel.For(0, this.trees.Length, options, i =>
            {
                results[i] = new();
                var model = this.models[i] ??= this.compilation.GetSemanticModel(this.trees[i]); // It keeps the bound nodes.
                foreach (var node in this.trees[i].GetRoot(options.CancellationToken).DescendantNodes())
                {
                    bind(model, node, results[i]);
                }
            });
            return results.SelectMany(x => x);
        }

        private bool CheckDepth(ITypeSymbol type)
        {
            if (IsWithinLimit(type))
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
                    if (current.DeclaringSyntaxReferences.Length == 0 || !current.DeclaringSyntaxReferences.All(r => r.GetSyntax() is TypeDeclarationSyntax d && d.Modifiers.Any(SyntaxKind.PartialKeyword)))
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
    }
}
