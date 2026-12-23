// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Tinyhand;
using Tinyhand.Generator;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Checks the diagnostics of the generator and those of the generated code.
/// </summary>
public class GeneratorDiagnosticTest
{
    private static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Append(typeof(TinyhandSerializer).Assembly.Location).Distinct()
        .Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToImmutableArray();

    [Theory]
    [InlineData("""[Key("a")] public int A { get; set; } [Key("b")] public int B { get; set; }""", null)]
    [InlineData("""[Key("a")] public int A { get; set; } [Key("a")] public int B { get; set; }""", "TG010")]
    [InlineData("""[Key("a\0b")] public int A { get; set; }""", "TG011")]
    [InlineData("""[Key(0)] public int A { get; set; } [Key(0)] public int B { get; set; }""", "TG012")]
    [InlineData("""[Key(0)] public int A { get; }""", "TG004")]
    public void InvalidKeyIsReported(string members, string? diagnosticId)
    {
        var diagnostics = Generate($$"""[TinyhandObject] public partial class A1 { {{members}} }""", out var output);
        if (diagnosticId is null)
        {
            Assert.Empty(diagnostics);
            Assert.Empty(GetWarnings(output));
        }
        else
        {
            Assert.NotEmpty(diagnostics);
            Assert.All(diagnostics, x => Assert.Equal(diagnosticId, x.Id));
        }
    }

    [Theory]
    [InlineData(512, false)]
    [InlineData(513, true)]
    public void LongKeyIsReported(int length, bool isReported)
    {
        var diagnostics = Generate($$"""[TinyhandObject] public partial class A1 { [Key("{{new string('a', length)}}")] public int A { get; set; } }""", out var output);
        Assert.Empty(GetWarnings(output));
        Assert.Equal(isReported ? ["TG009"] : [], diagnostics.Select(x => x.Id));
        Assert.All(diagnostics, x => Assert.Equal(DiagnosticSeverity.Warning, x.Severity));
    }

    [Fact]
    public void GeneratedCodeHasNoWarnings()
    {
        // Interfaces, nullable elements, inherited private members and multi-dimensional arrays.
        var diagnostics = Generate(
            """
            [TinyhandUnion(0, typeof(Item))] public partial interface IItem { }
            [TinyhandObject] public partial class Item : IItem { [Key(0)] public int Id { get; set; } }

            [TinyhandObject(Structural = true)]
            public partial class Members
            {
                [Key(0)] public partial IItem? Item { get; set; }
                [Key(1)] public partial IList<int>? List { get; set; }
                [Key(2)] public IItem?[] Items { get; set; } = [];
                [Key(3)] public string?[,]? Matrix { get; set; }
                [Key(4)] public List<Item?>?[]? Lists { get; set; }
                [Key(5)] public Stack<Item?>? Stack { get; init; }
            }

            [TinyhandObject]
            public partial class Base<T>
            {
                [Key(0)] public T[] Array { get; set; } = [];
                [Key(1)] public T?[] NullableArray { get; set; } = [];
                [Key(2)] private List<int>? List { get; set; }
                [Key(3)] public Dictionary<int, T?>? Map { get; init; }
                [Key(4)] public T? Value { get; private set; }
            }

            [TinyhandObject]
            public partial class Derived<T> : Base<T>
            {
                [Key(5)] public required T Required { get; set; }

                [TinyhandObject]
                private partial class Nested : Base<Item>
                {
                }
            }

            [TinyhandObject]
            public partial class Derived2 : Derived<string>
            {
            }
            """,
            out var output);
        Assert.Empty(diagnostics);
        Assert.Empty(GetWarnings(output));
    }

    private static ImmutableArray<Diagnostic> Generate(string text, out Compilation output)
    {
        var source = $$"""
            using System.Collections.Generic;
            using Tinyhand;
            #nullable enable
            namespace DiagnosticTest;
            {{text}}
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create("DiagnosticTest", [CSharpSyntaxTree.ParseText(source, options, cancellationToken: cancellationToken)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new TinyhandGenerator().AsSourceGenerator(), new StaticRegistrationGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out output, out var diagnostics, cancellationToken);
        return diagnostics;
    }

    private static string[] GetWarnings(Compilation compilation)
        => compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(x => x.Severity >= DiagnosticSeverity.Warning).Select(x => x.ToString()).ToArray();
}
