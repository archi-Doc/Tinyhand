// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace XUnitTest;

/// <summary>
/// The generator registers the types that are handed to Tinyhand, and not every type that the source names.
/// </summary>
public partial class StaticRegistrationGeneratorTest
{
    private const string RuntimeUse = "the type is known only at run time";

    private static readonly Lazy<ImmutableArray<MetadataReference>> ReferencesWithLibrary = new(() => References.Add(CompileLibrary()));

    [Fact]
    public void NamedTypesAreNotRegistered()
    {
        var result = Generate("""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            public enum E { A }
            public class C { }
            public class Names : List<E>
            {
                public E[] Array = new E[1];
                public E[,]? Array2;
                public Dictionary<E, List<C>> Map { get; } = new();
                public event Action<HashSet<E>>? Event;
                public (E, int?)? Tuple(IEnumerable<KeyValuePair<E, C>> x) => null;
                public object Run() => Helper(this.Array).Select(x => new { x }).ToDictionary(x => x.x);
                public static T[] Helper<T>(T[] x) => new List<T>(x).ToArray();
            }
            """, out var output);
        AssertNoErrors(result, output);
        Assert.DoesNotContain("GeneratedResolver", RegistrationSource(result));
    }

    [Theory]
    [InlineData("static void Run() => TinyhandSerializer.Serialize(new List<C>());")]
    [InlineData("static void Run() => TinyhandSerializer.Deserialize<Dictionary<int, List<C>>>(null);")]
    [InlineData("static void Run(TinyhandSerializerOptions x) => x.Resolver.TryGetFormatter<List<C>>();")]
    [InlineData("static ITinyhandFormatter<List<C>>? Formatter;")]
    [InlineData("static void Run() => A(new C()); static void A<T>(T x) => B(new List<T> { x }); static void B<T>(T x) => TinyhandSerializer.Serialize(x);")]
    [InlineData("static void Run() => A(1, new C()); static void A<T, U>(T x, U y) => A(y, x, 0); static void A<T, U>(T x, U y, int z) => TinyhandSerializer.Serialize(new List<T> { x });")]
    [InlineData("static void Run() => Save(new C()); static void Save<T>(T x, int depth = 0) { if (depth < 2) { Save(x, depth + 1); } TinyhandSerializer.Serialize(new List<T> { x }); }")]
    [InlineData("static Action<C> Run() => Save; static void Save<T>(T x) => TinyhandSerializer.Serialize(new List<T> { x });")]
    [InlineData("static void Run() { Save(new C()); void Save<T>(T x) => TinyhandSerializer.Serialize(new List<T> { x }); }")]
    [InlineData("static object Run() => new Box<C>(); class Box<T> { void Save() => TinyhandSerializer.Serialize(new List<T>()); }")]
    [InlineData("class Derived : Middle<C> { } class Middle<T> : Box<T> { } class Box<T> { void Save() => TinyhandSerializer.Serialize(new List<T>()); }")]
    [InlineData("static object Run() => Create(new C()); static Box<T> Create<T>(T x) => new(); class Box<T> { void Save() => TinyhandSerializer.Serialize(new List<T>()); }")]
    [InlineData("static object Run() => new Outer<C>.Inner(); class Outer<T> { public class Inner { void Save() => TinyhandSerializer.Serialize(new List<T>()); } }")]
    [InlineData("static void Run() => new Outer<List<C>>().Save(1); class Outer<T> { public void Save<U>(U x) => TinyhandSerializer.Serialize(new Dictionary<U, T>()); }")]
    [InlineData("static void Run(ISaver x) => x.Save(new C()); interface ISaver { void Save<T>(T x); } class Saver : ISaver { public void Save<T>(T x) => TinyhandSerializer.Serialize(new List<T> { x }); }")]
    [InlineData("static void Run(ISaver x) => x.Save(new C()); interface ISaver { void Save<T>(T x); } class Saver : ISaver { void ISaver.Save<T>(T x) => TinyhandSerializer.Serialize(new List<T> { x }); }")]
    [InlineData("static void Run(Base x) => x.Save(new C()); abstract class Base { public abstract void Save<T>(T x); } class Saver : Base { public override void Save<T>(T x) => TinyhandSerializer.Serialize(new List<T> { x }); }")]
    [InlineData("static Type Run() => typeof(List<C>);")]
    [InlineData("static void Run() => Register<C>(); static void Register<T>() => Register(typeof(List<T>)); static void Register(Type x) { }")]
    [InlineData("static Type Run() => GetListType<C>(); static Type GetListType<T>() => typeof(List<T>);")]
    [InlineData("static void Run() => Library.Save(new List<C>());")]
    [InlineData("static void Run() => new List<C>().SaveExtension();")]
    [InlineData("static void Run() => new List<C>().SaveExtensionBlock();")]
    [InlineData("static void Run() => Library.SaveAll(new C());")]
    [InlineData("static void Run() => Library.Load<C>();")]
    [InlineData("static void Run() => Save(new C()); static void Save<T>(T x) => Library.SaveAll(x);")]
    [InlineData("static Store<C>? Store;")]
    [InlineData("class Derived : Store<C> { }")]
    [InlineData("static void Run() => Register<C>(); static void Register<T>() => Library.Register(typeof(List<T>));")]
    [InlineData("[Option] public List<C>? Property { get; set; }")]
    [InlineData("[Option] public List<C>? Field;")]
    [InlineData("[Option] public static void Command(List<C> x) { }")]
    [InlineData("[Service] public interface IService { Task<List<C>> Get(); }")]
    [InlineData("[Service] public interface IService : IBase { } public interface IBase { void Put(List<C> x); }")]
    public void TypesHandedToTinyhandAreRegistered(string member)
    {
        var result = GenerateMember(member, out var output);
        AssertNoErrors(result, output);
        var registration = RegistrationSource(result);
        Assert.Contains("RegisterListFormatter<global::C>()", registration);
        Assert.DoesNotContain("RegisterArray<global::Unused>()", registration);
        Assert.DoesNotContain(RuntimeUse, registration);
    }

    [Theory]
    [InlineData("static void Run() => A(new List<C>()); static void A<T>(T x) => TinyhandSerializer.Serialize(1);")]
    [InlineData("static void Run() => A<List<C>>(); static bool A<T>() => typeof(T) == typeof(int);")]
    [InlineData("static void Run() => A<List<C>>(); static string A<T>() => typeof(T).Name;")]
    [InlineData("static void Run() => A<List<C>>(); static object? A<T>() => Activator.CreateInstance(typeof(T));")]
    [InlineData("static void Run(Other x) => x.Save(new List<C>()); class Other { public void Save<T>(T x) { } } class Saver { public void Save<T>(T x) => TinyhandSerializer.Serialize(x); }")]
    [InlineData("static object Run() => new Box<List<C>>(); class Box<T> { } class Box<T, U> { void Save() => TinyhandSerializer.Serialize(new Dictionary<T, U>()); }")]
    [InlineData("[Service] public class S { private List<C>? Field; }")]
    [InlineData("[Local] public List<C>? Field; class LocalAttribute : Attribute { }")]
    [InlineData("static object Run() => Library.Name; static List<C>? Field;")]
    public void OtherUsesAreNotRegistered(string member)
    {
        var result = GenerateMember(member, out var output);
        AssertNoErrors(result, output);
        var registration = RegistrationSource(result);
        Assert.DoesNotContain("global::C", registration);
        Assert.DoesNotContain(RuntimeUse, registration);
    }

    [Theory]
    [InlineData("static void Run(object x) => TinyhandTypeIdentifier.GetTypeIdentifier(x.GetType());")]
    [InlineData("static object? Run(uint id, byte[] x) => TinyhandTypeIdentifier.TryDeserialize(id, x);")]
    [InlineData("static void Run(System.Reflection.MethodInfo x) => x.MakeGenericMethod(typeof(int));")]
    [InlineData("static Type Run() => typeof(Box<>); class Box<T> { void Save() => TinyhandSerializer.Serialize(new T[1]); }")]
    [InlineData("static Type Run() => typeof(Store<>);")]
    [InlineData("[Xunit.Theory] public void Save<T>(T x) => TinyhandSerializer.Serialize(x);")]
    [InlineData("abstract class Reader : System.Data.Common.DbDataReader { public override T GetFieldValue<T>(int i) => TinyhandSerializer.Deserialize<T>(null)!; }")]
    [InlineData("abstract class Provider : IQueryProvider { public TResult Execute<TResult>(System.Linq.Expressions.Expression x) => TinyhandSerializer.Deserialize<TResult>(null)!; public abstract object? Execute(System.Linq.Expressions.Expression x); public abstract IQueryable CreateQuery(System.Linq.Expressions.Expression x); public abstract IQueryable<T> CreateQuery<T>(System.Linq.Expressions.Expression x); }")]
    public void EveryNamedTypeIsRegisteredIfTheTypeIsKnownOnlyAtRunTime(string member)
    {
        var result = GenerateMember(member + " public List<C>? Values; public E Value;", out var output);
        AssertNoErrors(result, output);
        var registration = RegistrationSource(result);
        Assert.Contains(RuntimeUse, registration);
        Assert.Contains("RegisterListFormatter<global::C>()", registration);
        Assert.Contains("RegisterEnum<global::E>()", registration);
        Assert.Contains("RegisterNullableFormatter<global::E>()", registration); // Save<T>(T? x)
    }

    [Theory]
    [InlineData("static void Run() => TinyhandSerializer.Serialize(Missing.Load(new List<C>()));")]
    [InlineData("static void Run() { List<C>? x = Missing.Load(); Save(Missing.Convert(x)); } static void Save<T>(T x) => TinyhandSerializer.Serialize(x);")]
    [InlineData("static void Run() => Save(new C()); static void Save<T>(T x) where T : ITinyhandSerializable<T> => TinyhandSerializer.Serialize(new List<T> { x });")]
    [InlineData("static void Run() => Save(new C()); [Missing] static void Save<T>(T x) => TinyhandSerializer.Serialize(new List<T> { x });")]
    public void CallsThatNeedAnotherGeneratorAreFollowed(string member)
    {
        var result = GenerateMember(member, out _);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("RegisterListFormatter<global::C>()", RegistrationSource(result));
    }

    [Theory]
    [InlineData("static void Run() => TinyhandSerializer.Serialize(new E[1]);", false)]
    [InlineData("static void Run() => TinyhandSerializer.Serialize<E?>(null);", true)]
    [InlineData("static void Run() => Save<E>(E.A); static void Save<T>(T? x) where T : struct => TinyhandSerializer.Serialize(x);", true)]
    public void NullableTypesAreRegisteredIfTheyAreSerialized(string member, bool isRegistered)
    {
        var result = GenerateMember(member, out var output);
        AssertNoErrors(result, output);
        Assert.Contains("RegisterEnum<global::E>()", RegistrationSource(result));
        Assert.Equal(isRegistered, RegistrationSource(result).Contains("RegisterNullableFormatter<global::E>()"));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("static void Run() => Grow(1);", true)]
    public void GrowingHelpersAreErrorsIfTheyAreUsed(string member, bool isError)
    {
        var result = GenerateMember("static void Grow<T>(T x) { TinyhandSerializer.Serialize(x); Grow(new[] { x }); }" + member, out _);
        Assert.Equal(isError ? ["THAOT002"] : [], result.Diagnostics.Select(x => x.Id));
    }

    private static GeneratorDriverRunResult GenerateMember(string member, out Compilation output) => Generate($$"""
        #nullable enable
        #pragma warning disable
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Tinyhand;
        public enum E { A }
        public class C { }
        public class Unused { public static Unused[]? Values; }
        public partial class Consumer
        {
            {{member}}
        }
        """, ReferencesWithLibrary.Value, out output);

    // An assembly that uses Tinyhand, but does not have the types of its callers.
    private static MetadataReference CompileLibrary()
    {
        var compilation = CSharpCompilation.Create(
            "Library",
            [CSharpSyntaxTree.ParseText(
                """
                #nullable enable
                using System;
                using System.Collections.Generic;
                using Tinyhand;
                public class OptionAttribute : Attribute { }
                public class ServiceAttribute : Attribute { }
                public class Store<T> { public List<T>? Values { get; set; } }
                public static class Library
                {
                    public static string Name => "Library";
                    public static void Register(Type type) { }
                    public static void Save<T>(T x) => TinyhandSerializer.Serialize(x);
                    public static List<T> SaveAll<T>(T x) => new();
                    public static Dictionary<string, List<T>> Load<T>() => new();
                    public static void SaveExtension<T>(this T x) => Save(x);
                    extension<T>(T x)
                    {
                        public void SaveExtensionBlock() => Save(x);
                    }
                }
                """,
                new CSharpParseOptions(LanguageVersion.Preview))],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }
}
