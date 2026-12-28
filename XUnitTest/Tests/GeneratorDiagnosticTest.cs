// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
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

    [Theory]
    [InlineData("void A()", true)]
    [InlineData("void A<T>()", false)]
    [InlineData("void A(int x)", false)]
    [InlineData("static void A()", false)]
    [InlineData("void ICallback.A()", false)]
    public void InvalidCallbackIsReported(string method, bool isValid)
    {
        foreach (var attribute in new[] { "OnSerializing", "OnSerialized", "OnDeserializing", "OnDeserialized", "OnReconstructed" })
        {
            var diagnostics = Generate(
                $$"""
                public interface ICallback { void A(); }
                [TinyhandObject] public partial class A1{{(method.Contains("ICallback") ? " : ICallback" : string.Empty)}}
                { [Key(0)] public int X { get; set; } [Tinyhand{{attribute}}] {{method}} { } }
                """,
                out var output);
            Assert.Equal(isValid ? [] : ["TG053"], diagnostics.Select(x => x.Id));
            if (isValid)
            {
                Assert.Empty(GetWarnings(output));
            }
        }
    }

    [Theory]
    [InlineData("private readonly object lockObject = new();", null)]
    [InlineData("private static readonly object lockObject = new();", "TG051")]
    public void StaticLockObjectIsReported(string field, string? diagnosticId)
    {
        var diagnostics = Generate($$"""[TinyhandObject(LockMemberName = "lockObject")] public partial class A1 { {{field}} [Key(0)] public partial int X { get; set; } }""", out _);
        Assert.Equal(diagnosticId is null ? [] : [diagnosticId], diagnostics.Select(x => x.Id));
    }

    [Fact]
    public void SynchronousLockOfAStructuralObjectIsReportedOnce()
    {
        var diagnostics = Generate(
            """
            [TinyhandObject(Structural = true)] public partial class Child { [Key(0)] public partial int X { get; set; } }
            [TinyhandObject(Structural = true, LockMemberName = "lockObject")]
            public partial class A1 { private readonly System.Threading.Lock lockObject = new(); [Key(0)] public partial Child? X { get; set; } }
            """,
            out var output);
        Assert.Equal(["TG057"], diagnostics.Select(x => x.Id));
        Assert.Empty(GetWarnings(output));
    }

    [Fact]
    public void ObsoleteMembersAreUsedWithoutWarnings()
    {
        var diagnostics = Generate("""[TinyhandObject] public partial class A1 { [System.Obsolete] [Key(0)] public int X { get; set; } [System.Obsolete("text")] [Key(1)] public string? Y { get; init; } }""", out var output);
        Assert.Empty(diagnostics);
        Assert.Empty(GetWarnings(output));
    }

    [Fact]
    public void SharedMemberTypesAreCheckedOnce()
    {
        // The number of paths doubles with every type, so this took hours.
        var types = string.Join("\n", Enumerable.Range(0, 40).Select(x => $"[TinyhandObject] public partial class T{x} {{ [Key(0)] public T{x + 1} A {{ get; set; }} = new(); [Key(1)] public T{x + 1} B {{ get; set; }} = new(); }}"));
        var diagnostics = Generate(types + "\n[TinyhandObject] public partial class T40 { [Key(0)] public int X { get; set; } }", out var output);
        Assert.Empty(diagnostics);
        Assert.Empty(GetWarnings(output));

        // A circular dependency is still found.
        diagnostics = Generate(types + "\n[TinyhandObject] public partial class T40 { [Key(0)] [Reconstruct(true)] public T38? X { get; set; } }", out _);
        Assert.Equal(["TG019"], diagnostics.Select(x => x.Id));
    }

    [Theory]
    [InlineData("partial class A : A")]
    [InlineData("partial class A : A.B { [TinyhandObject] public partial class B : A { } }\n[TinyhandObject] public partial class C")]
    [InlineData("partial class A : B { }\n[TinyhandObject] public partial class B : A")]
    [InlineData("partial record A(int Y) : A(Y)")]
    public void CircularBaseClassIsAnErrorOfTheCompiler(string type)
    {
        Generate($$"""[TinyhandObject] public {{type}} { [Key(0)] public int X { get; set; } }""", out var output);
        Assert.Contains(output.GetDiagnostics(TestContext.Current.CancellationToken), x => x.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("[Key(0)] public dynamic? A { get; set; }", "TG004")]
    [InlineData("[Key(0)] public int* A;", "TG004")]
    [InlineData("[Key(0)] public unsafe delegate*<int, void> A;", "TG004")]
    [InlineData("[Key(0)] public fixed int A[4];", "TG004")]
    [InlineData("[Key(0)] public List<dynamic>? A { get; set; }", "TG016")]
    [InlineData("[IgnoreMember] public List<dynamic>? A { get; set; }", null)]
    [InlineData("[IgnoreMember] public dynamic? A { get; set; }", null)]
    [InlineData("private dynamic? a;", null)]
    public void TypesWhichCannotBeSerialized(string member, string? diagnosticId)
    {
        var diagnostics = Generate($$"""[TinyhandObject] public unsafe partial class A1 { {{member}} [Key(1)] public int B { get; set; } }""", out _);
        Assert.Equal(diagnosticId is null ? [] : [diagnosticId], diagnostics.Select(x => x.Id));
    }

    [Fact]
    public void AttributeWithAnAlias()
    {
        var diagnostics = Generate("""[Serializable1] public partial class A1 { [Key(0)] public int X { get; set; } public static byte[] Run() => TinyhandSerializer.SerializeObject(new A1()); }""", out var output, "using Serializable1 = Tinyhand.TinyhandObjectAttribute;");
        Assert.Empty(diagnostics);
        Assert.Empty(GetWarnings(output));
    }

    [Theory]
    [InlineData("""
        namespace Model
        {
            [TinyhandObject] public partial class Item { [Key(0)] public int X { get; set; } }
            public enum Kind { A, B }
            [TinyhandObject(Structural = true, LockMemberName = "lockObject")] public partial class Model
            {
                private readonly object lockObject = new();
                [Key(0)] public Item? X { get; set; }
                [Key(1)] public List<Item> Y { get; set; } = [];
                [Key(2)] public partial Item[] Z { get; set; } = [];
                [Key(3)] public Kind K { get; set; } = Kind.B;
                [Key(4)] public Dictionary<Kind, Item?>? D { get; init; }
            }
            [TinyhandUnion(0, typeof(Derived))] [TinyhandObject] public abstract partial class Base<T> { [Key(0)] protected T? t; [Key(1)] private Item i = new(); }
            [TinyhandObject] public partial class Derived : Base<Item> { [Key(2)] public (Item, int?) W { get; init; } }
        }
        """)]
    [InlineData("""
        namespace Common { [TinyhandObject] public partial class Shared { [Key(0)] public int X { get; set; } } public enum Kind { A, B } }
        namespace App.Common { public class Other { } }
        namespace App
        {
            [TinyhandObject(EnumAsString = true)] public partial class A
            {
                [Key(0)] public global::Common.Shared? X { get; set; }
                [Key(1)] public List<global::Common.Shared?> Y { get; set; } = [];
                [Key(2)] public global::Common.Kind? Z { get; set; }
            }
        }
        """)]
    [InlineData("""
        namespace App { [TinyhandObject] public partial struct A { [Key(0)] public int X { get; set; } } }
        namespace Lib { public class App { } [TinyhandObject] public partial class B { [Key(0)] public global::App.A X { get; set; } [Key(1)] public global::App.A[]? Y { get; set; } [Key(2)] public global::App.A? Z { get; set; } } }
        """)]
    [InlineData("""
        namespace App.System
        {
            [TinyhandObject(Structural = true, LockMemberName = "lockObject")] public partial class A
            {
                private readonly object lockObject = new();
                [Key(0)] public partial global::System.Guid X { get; set; }
                [Key(1)] public List<global::System.DayOfWeek> Y { get; set; } = [];
                [Key(2)] public Dictionary<int, global::System.Guid[]> Z { get; set; } = [];
                [Key(3)] public global::System.DateTime? D { get; init; }
            }
        }
        """)]
    public void NamesOfOtherNamespacesAreNotUsed(string namespaces)
    {
        var diagnostics = GenerateSource($$"""
            using System.Collections.Generic;
            using Tinyhand;
            #nullable enable
            {{namespaces}}
            """, out var output);
        Assert.Empty(diagnostics);
        Assert.Empty(GetWarnings(output));
    }

    [Theory]
    [InlineData("""[TinyhandObject] public class A { [Key(0)] public int X { get; set; } }""", "TG001")]
    [InlineData("""public class P { [TinyhandObject] public partial class A { [Key(0)] public int X { get; set; } } }""", "TG002")]
    [InlineData("""[TinyhandObject] public partial class A { public int X { get; set; } }""", "TG007")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0)] public int X { get; set; } [Key("y")] public int Y { get; set; } }""", "TG008")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0)] public int X { get; set; } [Key(40)] public int Y { get; set; } }""", "TG013")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(-1)] public int X { get; set; } }""", "TG014")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(5001)] public int X { get; set; } }""", "TG014")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0)] [IgnoreMember] public int X { get; set; } }""", "TG015")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(null!)] public int X { get; set; } }""", "TG018")]
    [InlineData("""[TinyhandUnion(0, typeof(C))] public partial interface IB { } [TinyhandObject] public partial class C : IB { } [TinyhandObject] public partial class A { [Key(0)] [Reconstruct(true)] public IB? X { get; set; } }""", "TG020")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0)] [Reuse(true)] public int[] X { get; set; } = []; }""", "TG027")]
    [InlineData("""[TinyhandUnion(0, typeof(Item))] public class A { }""", "TG029")]
    [InlineData("""[TinyhandUnion(0, typeof(Item))] [TinyhandUnion(1, typeof(Item))] public partial interface IA { }""", "TG030")]
    [InlineData("""public class C : IA { } [TinyhandUnion(0, typeof(C))] public partial interface IA { }""", "TG031")]
    [InlineData("""[TinyhandUnion(0, typeof(Item))] [TinyhandObject] public abstract partial class A { }""", "TG032")]
    [InlineData("""[TinyhandUnion(0, typeof(Item))] public partial interface IA { }""", "TG033")]
    [InlineData("""[TinyhandUnion(0, typeof(A))] [TinyhandObject] public abstract partial class A { }""", "TG034")]
    [InlineData("""[TinyhandUnion(0, typeof(Item))] [TinyhandUnion("a", typeof(Item))] public partial interface IA { }""", "TG008,TG030")]
    [InlineData("""[TinyhandUnion("a", typeof(Item))] [TinyhandUnion(0, typeof(Item))] public partial interface IA { }""", "TG008,TG030")]
    [InlineData("""[TinyhandUnion("a", typeof(Item))] [TinyhandUnion("a", typeof(Item))] public partial interface IA { }""", "TG010,TG030")]
    [InlineData("""[TinyhandUnion(0, typeof(Item))] [TinyhandUnion(0, typeof(Item))] public partial interface IA { }""", "TG012,TG030")]
    [InlineData("""[TinyhandUnion(0, null!)] public partial interface IA { }""", "TG028")]
    [InlineData("""[TinyhandUnion(0, typeof(G<>))] public partial interface IA { } [TinyhandObject] public partial class G<T> : IA { [Key(0)] public T X { get; set; } = default!; }""", "TG055")]
    [InlineData("""[TinyhandObject] public partial class A { [Key("")] public int X { get; set; } }""", "TG035")]
    [InlineData("""[TinyhandObject] public partial class A { [Key("x")] [MemberNameAsKey] public int X { get; set; } }""", "TG036")]
    [InlineData("""[TinyhandObject(ImplicitMemberNameAsKey = true, ExplicitKeysOnly = true)] public partial class A { public int X { get; set; } }""", "TG037")]
    [InlineData("""[TinyhandObject(ReservedKeyCount = 2)] public partial class B { } [TinyhandObject] public partial class A : B { [Key(1)] public int X { get; set; } }""", "TG039")]
    [InlineData("""[TinyhandGenerateMember("a.tinyhand")] public partial class A<T> { }""", "TG041")]
    [InlineData("""[TinyhandGenerateHash("a.tinyhand")] public partial class A { }""", "TG042")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0, PropertyName = "Y")] [MaxLength(3)] private int x; }""", "TG045")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0, PropertyName = "Y")] public int X { get; set; } }""", "TG046")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0, PropertyName = "Y")] private int x; [IgnoreMember] public int Y { get; set; } }""", "TG047")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0)] [MaxLength(3)] public string X { get; set; } = string.Empty; }""", "TG048")]
    [InlineData("""[TinyhandObject(LockMemberName = "a")] public partial class A { [Key(0)] public int X { get; set; } }""", "TG049")]
    [InlineData("""[TinyhandObject(LockMemberName = "a")] public partial class A { private readonly int a = 0; [Key(0)] public int X { get; set; } }""", "TG050")]
    [InlineData("""[TinyhandObject] public partial class A { [Key(0)] public int X { get; set; } [TinyhandOnSerializing] [TinyhandOnSerialized] private void M() { } }""", "TG054")]
    [InlineData("""[TinyhandObject(Structural = true)] public partial class S { [Key(0)] public int X { get; set; } } [TinyhandObject] public partial class A { [Key(0)] public S X { get; set; } = new(); }""", "TG056")]
    [InlineData("""[TinyhandObject(AddImmutable = true)] public partial struct A { [Key(0)] public int X { get; set; } }""", "TG058")]
    [InlineData("""[TinyhandObject(AddAlternateKey = true)] public partial class A { [Key("x")] public int X { get; set; } }""", "TG060")]
    public void MistakesAreReported(string text, string ids)
    {
        var diagnostics = Generate($"{text} public interface IItem {{ }} [TinyhandObject] public partial class Item : IItem {{ [Key(0)] public int Value {{ get; set; }} }}", out _);
        Assert.Equal(ids.Split(','), diagnostics.Select(x => x.Id).Distinct());
    }

    [Fact]
    public void UnsafeCodeMustBeAllowed()
    {
        const string Text = "[TinyhandObject] public partial class A { [Key(0)] public readonly int X; }";
        Assert.Empty(Generate(Text, out var output));
        Assert.Empty(GetWarnings(output));
        Assert.Equal("TG059", Assert.Single(Generate(Text, out _, allowUnsafe: false)).Id);
    }

    [Fact]
    public void ConstantDefaultValues()
    {
        var diagnostics = Generate(
            """
            [TinyhandObject] public partial class A
            {
                [Key(0)] public float X0 { get; set; } = float.NaN;
                [Key(1)] public float X1 { get; set; } = float.PositiveInfinity;
                [Key(2)] public float X2 { get; set; } = float.NegativeInfinity;
                [Key(3)] public double X3 { get; set; } = double.NaN;
                [Key(4)] public double X4 { get; set; } = double.PositiveInfinity;
                [Key(5)] public double X5 { get; set; } = double.NegativeInfinity;
                [Key(6)] public uint X6 { get; set; } = 4_000_000_000u;
                [Key(7)] public long X7 { get; set; } = long.MinValue;
                [Key(8)] public ulong X8 { get; set; } = ulong.MaxValue;
                [Key(9)] public sbyte X9 { get; set; } = (sbyte)-1;
                [Key(10)] public bool X10 { get; set; } = true;
                [Key(11)] public string X11 { get; set; } = "\"\n\0";
                [Key(12)] public char X12 { get; set; } = '\'';
                public static string Run()
                {
                    var binary = TinyhandSerializer.Serialize(new A());
                    var a = TinyhandSerializer.Deserialize<A>(binary)!;
                    return System.FormattableString.Invariant($"{System.Convert.ToHexString(binary)} {a.X0} {a.X1} {a.X2} {a.X3} {a.X4} {a.X5} {a.X6} {a.X7} {a.X8} {a.X9} {a.X10} {a.X11 == "\"\n\0"} {a.X12}");
                }
            }
            """,
            out var output);
        Assert.Empty(diagnostics);
        Assert.Empty(GetWarnings(output));

        // All values are written as nil except NaN, which is not equal to itself, and true.
        Assert.Equal("9DCAFFC00000C0C0CBFFF8000000000000C0C0C0C0C0C0C3C0C0 NaN Infinity -Infinity NaN Infinity -Infinity 4000000000 -9223372036854775808 18446744073709551615 -1 True True '", Run(output, "DiagnosticTest.A"));
    }

    [Fact]
    public void ObjectsOfValueLink()
    {// The generator of ValueLink adds the methods that are declared here by hand.
        var diagnostics = GenerateSource(
            """
            using System;
            using Tinyhand;
            using ValueLink;
            #nullable enable
            namespace ValueLink
            {
                public enum IsolationLevel { None, Serializable, RepeatableRead }
                public class ValueLinkObjectAttribute : Attribute { public IsolationLevel Isolation { get; set; } public bool Integrality { get; set; } }
                public class LinkAttribute : Attribute { }
            }

            namespace ValueLink.Integrality { public interface IIntegralityObject { void ClearIntegralityHash(); } }

            [ValueLinkObject(Integrality = true)] [TinyhandObject(Structural = true)] public partial class A : ValueLink.Integrality.IIntegralityObject
            {
                private string log = string.Empty;
                [Link] [Key(0)] public partial int X { get; set; }
                [Key(1)] public partial int Y { get; set; }
                void ValueLink.Integrality.IIntegralityObject.ClearIntegralityHash() => this.log += "clear ";
                private void __gen_cl_update_X() => this.log += $"X={this.X} ";
                public static string Run() { var a = new A(); a.X = 2; a.Y = 3; a.X = 2; return a.log + B.Run(); }
            }

            [ValueLinkObject(Isolation = IsolationLevel.RepeatableRead)] [TinyhandObject(Structural = true)] public partial record B
            {
                [Key(0, PropertyName = "X")] [MaxLength(2)] private string x = string.Empty;
                public static string Run() { var a = new B(); a.X = "abc"; return a.X; }
            }
            """,
            out var output);
        Assert.Empty(diagnostics);
        Assert.Empty(GetWarnings(output));
        Assert.Equal("X=2 clear clear ab", Run(output, "A"));
    }

    private static string? Run(Compilation compilation, string typeName)
    {
        using var stream = new MemoryStream();
        Assert.True(compilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success);
        var context = new AssemblyLoadContext(null, true);
        try
        {
            stream.Position = 0;
            return context.LoadFromStream(stream).GetType(typeName)!.GetMethod("Run")!.Invoke(null, null)!.ToString();
        }
        finally
        {
            context.Unload();
        }
    }

    private static ImmutableArray<Diagnostic> Generate(string text, out Compilation output, string usings = "", bool allowUnsafe = true)
        => GenerateSource(
            $$"""
            using System.Collections.Generic;
            using Tinyhand;
            {{usings}}
            #nullable enable
            namespace DiagnosticTest;
            {{text}}
            """,
            out output,
            allowUnsafe);

    private static ImmutableArray<Diagnostic> GenerateSource(string source, out Compilation output, bool allowUnsafe = true)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create("DiagnosticTest", [CSharpSyntaxTree.ParseText(source, options, cancellationToken: cancellationToken)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: allowUnsafe, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new TinyhandGenerator().AsSourceGenerator(), new StaticRegistrationGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out output, out var diagnostics, cancellationToken);
        return diagnostics;
    }

    private static string[] GetWarnings(Compilation compilation)
        => compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(x => x.Severity >= DiagnosticSeverity.Warning).Select(x => x.ToString()).ToArray();
}
