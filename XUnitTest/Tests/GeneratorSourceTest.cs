// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Tinyhand;
using Tinyhand.Generator;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Runs the generators on the sources of this project, which are embedded as resources.
/// </summary>
public class GeneratorSourceTest
{
    private const string ResourcePrefix = "Source/";

    private static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Append(typeof(TinyhandSerializer).Assembly.Location).Distinct()
        .Where(x => Path.GetFileName(x) != "XUnitTest.dll")
        .Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToImmutableArray();

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    [Fact]
    public void SourcesOfThisProjectCompile()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sources = GetSources().Where(x => x.Name != "HashedStringTest.cs"); // This test loads files from its own folder.
        var result = Generate(sources.Select(x => CSharpSyntaxTree.ParseText(x.Text, ParseOptions, x.Name, cancellationToken: cancellationToken)), out var output);
        Assert.DoesNotContain(result.Diagnostics, x => x.Severity == DiagnosticSeverity.Error);

        // The sources may have warnings, but the generated code has none.
        var generated = result.GeneratedTrees.ToHashSet();
        Assert.NotEmpty(generated);
        Assert.Empty(output.GetDiagnostics(cancellationToken)
            .Where(x => x.Severity == DiagnosticSeverity.Error || (x.Severity == DiagnosticSeverity.Warning && x.Location.SourceTree is { } tree && generated.Contains(tree)))
            .Select(x => x.ToString()).Take(20));
    }

    [Fact]
    public void IncompleteSourcesAreHandled()
    {// An editor runs the generators after each key press, so the source is often incomplete.
        var text = GetSources().Single(x => x.Name == "GeneratorShapeTest.cs").Text;
        var random = new Random(1);
        var variants = Enumerable.Range(0, 48).Select(x =>
        {
            var position = random.Next(text.Length);
            return (x % 3) switch
            {
                0 => text[..position], // The rest is missing.
                1 => text.Remove(position, Math.Min(random.Next(1, 200), text.Length - position)),
                _ => string.Join('\n', text.Split('\n').Where(_ => random.Next(40) != 0)),
            };
        }).ToArray();

        Parallel.ForEach(variants, new ParallelOptions() { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken }, x =>
        {
            Generate([CSharpSyntaxTree.ParseText(x, ParseOptions)], out _);
        });
    }

    private static IEnumerable<(string Name, string Text)> GetSources()
    {
        var assembly = typeof(GeneratorSourceTest).Assembly;
        foreach (var x in assembly.GetManifestResourceNames().Where(x => x.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(x)!);
            yield return (x[ResourcePrefix.Length..], reader.ReadToEnd());
        }
    }

    private static GeneratorDriverRunResult Generate(IEnumerable<SyntaxTree> trees, out Compilation output)
    {
        var compilation = CSharpCompilation.Create("XUnitTest", trees, References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        var result = CSharpGeneratorDriver.Create([new TinyhandGenerator().AsSourceGenerator(), new StaticRegistrationGenerator().AsSourceGenerator()], parseOptions: ParseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out output, out _, TestContext.Current.CancellationToken).GetRunResult();
        Assert.All(result.Results, x => Assert.Null(x.Exception));
        return result;
    }
}
