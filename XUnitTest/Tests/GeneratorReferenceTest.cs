// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Tinyhand;
using Tinyhand.Generator;
using Xunit;

#pragma warning disable SA1402 // File may only contain a single type

namespace XUnitTest.Tests;

/// <summary>
/// Checks code which depends on types outside of the compilation: base classes of referenced assemblies, and types that another generator adds.
/// </summary>
public class GeneratorReferenceTest
{
    private static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Append(typeof(TinyhandSerializer).Assembly.Location).Distinct()
        .Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToImmutableArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratedSetterOfAReferencedAssemblyIsNotCalled(bool isReferenceAssembly)
    {// The setter enters the lock, which is already held and not reentrant, and adds journal records.
        var name = $"ReferencedLock{isReferenceAssembly}";
        var library = Emit(
            $$"""
            using Tinyhand;
            #nullable enable
            namespace {{name}};
            [TinyhandObject(Structural = true, LockMemberName = "semaphore")] public partial class Base
            {
                protected readonly Arc.Threading.SemaphoreLock semaphore = new();
                [Key(0)] public partial int X { get; private set; } = 1;
                public void Set(int x) => this.X = x;
            }
            """,
            name + "Library",
            isReferenceAssembly,
            out var reference);
        var application = Emit(
            $$"""
            using System;
            using System.Threading.Tasks;
            using Tinyhand;
            #nullable enable
            namespace {{name}};
            [TinyhandObject(Structural = true)] public partial class Derived : Base { [Key(1)] public int Own = 2; }
            public static class Program
            {
                public static string Run()
                {
                    var source = new Derived();
                    source.Set(8);
                    var bytes = TinyhandSerializer.Serialize(source);
                    var task = Task.Run(() =>
                    {
                        Derived? existing = new();
                        TinyhandSerializer.DeserializeObject(bytes, ref existing);
                        return existing!.X + TinyhandSerializer.DeserializeObject<Derived>(bytes)!.X + TinyhandSerializer.CloneObject(source)!.X;
                    });
                    return task.Wait(30_000) ? task.Result.ToString() : "deadlock";
                }
            }
            """,
            name + "Application",
            false,
            out _,
            reference);
        Assert.Equal("24", Run(name + ".Program", library, application));
    }

    [Fact]
    public void ManualSetterOfAReferencedAssemblyIsCalled()
    {// The property has no backing field.
        var library = Emit(
            """
            using Tinyhand;
            #nullable enable
            namespace ReferencedSetter;
            [TinyhandObject] public partial class Base<T>
            {
                private int[] values = new int[1];
                private T value = default!;
                [Key(0)] public int X { get => this.values[0]; private set => this.values[0] = value; }
                [Key(1)] public int Y { get; private set; }
                [Key(2)] public T Z { get => this.value; private set => this.value = value; }
                public void Set(int x, T z) { this.X = x; this.Y = x + 1; this.Z = z; }
            }
            """,
            "ReferencedSetterLibrary",
            false,
            out var reference);
        var application = Emit(
            """
            using Tinyhand;
            #nullable enable
            namespace ReferencedSetter;
            [TinyhandObject] public partial class Derived : Base<string> { [Key(3)] public int Own = 2; }
            public static class Program
            {
                public static string Run()
                {
                    var source = new Derived();
                    source.Set(8, "z");
                    var result = TinyhandSerializer.Deserialize<Derived>(TinyhandSerializer.Serialize(source))!;
                    var clone = TinyhandSerializer.Clone(source)!;
                    return $"{result.X} {result.Y} {result.Z} {clone.X} {clone.Y} {clone.Z}";
                }
            }
            """,
            "ReferencedSetterApplication",
            false,
            out _,
            reference);
        Assert.Equal("8 9 z 8 9 z", Run("ReferencedSetter.Program", library, application));
    }

    [Fact]
    public void TypesOfAnotherGeneratorAreUsed()
    {// The generator does not see the types, so their namespaces and containing types are unknown.
        const string Members = """
                static void ITinyhandSerializable<@>.Serialize(ref TinyhandWriter writer, scoped ref @? v, TinyhandSerializerOptions options) { if (v is null) { writer.WriteNil(); } else { writer.Write(v.Value); } }
                static void ITinyhandSerializable<@>.Deserialize(ref TinyhandReader reader, scoped ref @? v, TinyhandSerializerOptions options) { if (reader.TryReadNil()) { return; } v ??= new(); v.Value = reader.ReadInt32(); }
                static void ITinyhandReconstructable<@>.Reconstruct([System.Diagnostics.CodeAnalysis.NotNull] scoped ref @? v, TinyhandSerializerOptions options) => v ??= new();
                static @? ITinyhandCloneable<@>.Clone(scoped ref @? v, TinyhandSerializerOptions options) => v is null ? null : new() { Value = v.Value };
                public int Value { get; set; }
            """;
        var added = $$"""
            using Tinyhand;
            using Tinyhand.IO;
            #nullable enable
            namespace AddedTypes;
            public partial class Item
            {
                public partial class Goshujin : ITinyhandSerializable<Goshujin>, ITinyhandReconstructable<Goshujin>, ITinyhandCloneable<Goshujin>
                {
                    {{Members.Replace("@", "Goshujin")}}
                }
            }

            public partial class Added : ITinyhandSerializable<Added>, ITinyhandReconstructable<Added>, ITinyhandCloneable<Added>
            {
                {{Members.Replace("@", "Added")}}
            }
            """;
        var application = Emit(
            """
            using Tinyhand;
            #nullable enable
            namespace AddedTypes;
            [TinyhandObject] public partial class Item
            {
                [Key(0)] public int Id = 3;
                [Key(1)] public Goshujin Children = new();
                [Key(2)] public Added Other { get; private set; } = new();
                public void Set(int value) { this.Children.Value = value; this.Other.Value = value + 1; }
            }
            public static class Program
            {
                public static string Run()
                {
                    var source = new Item();
                    source.Set(5);
                    var result = TinyhandSerializer.Deserialize<Item>(TinyhandSerializer.Serialize(source))!;
                    var clone = TinyhandSerializer.Clone(source)!;
                    return $"{result.Id} {result.Children.Value} {result.Other.Value} {clone.Children.Value} {clone.Other.Value}";
                }
            }
            """,
            "AddedTypes",
            false,
            out _,
            null,
            added);
        Assert.Equal("3 5 6 5 6", Run("AddedTypes.Program", application));
    }

    [Fact]
    public void HelpersInFileLocalTypesAreFollowed()
    {// The generic types are registered although the class which uses them cannot be named.
        Assert.Equal([0x81, 0x01, 0x91, 0x91, 0x05], ReferenceFileLocalHelper.Serialize(new ReferenceFileLocalItem() { X = 5 }));
        Assert.Equal([0x91, 0x92, 0x91, 0x05, 0xC0], ReferenceFileLocalHelper<ReferenceFileLocalItem>.Serialize(new() { X = 5 }));
    }

    private static byte[] Emit(string source, string assemblyName, bool isReferenceAssembly, out MetadataReference reference, MetadataReference? library = null, string? addedSource = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create(assemblyName, [CSharpSyntaxTree.ParseText(source, options, cancellationToken: cancellationToken)], library is null ? References : References.Add(library),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new TinyhandGenerator().AsSourceGenerator(), new StaticRegistrationGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics, cancellationToken);
        Assert.Empty(diagnostics);
        if (addedSource is not null)
        {
            output = output.AddSyntaxTrees(CSharpSyntaxTree.ParseText(addedSource, options, cancellationToken: cancellationToken));
        }

        using var stream = new MemoryStream();
        var result = output.Emit(stream, cancellationToken: cancellationToken);
        Assert.True(result.Success, string.Join('\n', result.Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error)));
        var image = stream.ToArray();
        if (isReferenceAssembly)
        {
            using var referenceStream = new MemoryStream();
            Assert.True(output.Emit(referenceStream, options: new EmitOptions(metadataOnly: true, includePrivateMembers: false), cancellationToken: cancellationToken).Success);
            reference = MetadataReference.CreateFromImage(referenceStream.ToArray());
        }
        else
        {
            reference = MetadataReference.CreateFromImage(image);
        }

        return image;
    }

    private static string? Run(string typeName, params byte[][] images)
    {
        var context = new AssemblyLoadContext(null, true);
        try
        {
            var assemblies = images.Select(x => context.LoadFromStream(new MemoryStream(x))).ToArray();
            return (string?)assemblies[^1].GetType(typeName)!.GetMethod("Run")!.Invoke(null, null);
        }
        finally
        {
            context.Unload();
        }
    }
}

[TinyhandObject]
public partial struct ReferenceFileLocalItem
{
    [Key(0)]
    public int X { get; set; }
}

file static class ReferenceFileLocalHelper
{
    public static byte[] Serialize<T>(T value)
        => TinyhandSerializer.Serialize(new Dictionary<sbyte, T[]> { [1] = [value] });
}

file static class ReferenceFileLocalHelper<T>
    where T : struct
{
    public static byte[] Serialize(T value)
        => TinyhandSerializer.Serialize(new Stack<T?[]>([[value, null]]));
}
