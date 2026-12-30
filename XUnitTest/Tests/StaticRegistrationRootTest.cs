// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Xunit;

namespace XUnitTest;

/// <summary>
/// The generator registers the types that are handed to Tinyhand, and not every type that the source names.
/// </summary>
public partial class StaticRegistrationGeneratorTest
{
    private const string RuntimeUse = "the type is known only at run time";

    private static readonly Lazy<ImmutableArray<MetadataReference>> ReferencesWithLibraries = new(CompileLibraries);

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
    [InlineData("static void Run(IBus x) => x.Save(new C()); interface IBus { void Save<T>(T x); } class Saver { public void Save<T>(T x) => TinyhandSerializer.Serialize(new List<T> { x }); } class Bus : Saver, IBus { }")]
    [InlineData("static void Run() => Create(new C()).Save(); static Box<T> Create<T>(T x) => new(); class Box<T> { public void Save() => TinyhandSerializer.Serialize(new List<T>()); }")]
    [InlineData("[Marker<List<C>>] class Marked { } class MarkerAttribute<T> : Attribute { void Save(T x) => TinyhandSerializer.Serialize(x); }")]
    [InlineData("static Type Run() => typeof(List<C>);")]
    [InlineData("static List<Type> Types = new(); static void Run() => Register<List<C>>(); static void Register<T>() => Types.Add(typeof(T));")]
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
    [InlineData("static object Run() => Library.Open<C>();")]
    [InlineData("static void Run() => Library.Configure<C>(x => { });")]
    [InlineData("class Derived : Host { object Run() => new Nested<List<C>>(); }")]
    [InlineData("[LibraryMarker<List<C>>] class Marked { }")]
    [InlineData("static void Run() => ReferenceAssembly.Save(new List<C>());")]
    [InlineData("static void Run() => Middle.Store(new List<C>());")]
    [InlineData("static void Run(IRepository x) => x.Put(new List<C>());")]
    [InlineData("static void Run(Repository x) => x.Put(new List<C>());")]
    [InlineData("static void Run(IRepository<List<C>> x) { }")]
    [InlineData("static void Run(IRepository x) => x.PutNamed(\"\", new List<C>());")]
    [InlineData("static void Run(Repository x) => x.PutChecked(new List<C>());")]
    [InlineData("static void Run(IRepository x) => new Client(x).Send(new List<C>());")]
    [InlineData("static void Run(ClientOptions x) => new OptionsClient(x).Post(new List<C>());")]
    [InlineData("static void Run() => Bus.Post(new List<C>());")]
    [InlineData("static Pair<int, C>? Pair;")]
    [InlineData("static void Run() => Library.OpenAll<int, C>();")]
    [InlineData("static object Run() => new Box<C>().Many().Named(); class Box<T> { public Box<KeyValuePair<int, T>> Many() => new(); public Box<List<T>> Named() => new(); void Save(T x) => TinyhandSerializer.Serialize(x); }")]
    [InlineData("static void Run() => Register<C>(); static void Register<T>() => Library.Register(typeof(List<T>));")]
    [InlineData("[Option] public List<C>? Property { get; set; }")]
    [InlineData("[Option] public List<C>? Field;")]
    [InlineData("[Option] public static void Command(List<C> x) { }")]
    [InlineData("[LocalOption] public List<C>? Field; class LocalOptionAttribute : OptionAttribute { }")]
    [InlineData("[Service] public class S : Base { } public class Base { public List<C>? Values; }")]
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
    [InlineData("static void Run(IOther x) => x.Save(new List<C>()); interface IOther { void Save<T>(T x); } class Saver { public virtual void Save<T>(T x) => TinyhandSerializer.Serialize(x); }")]
    [InlineData("static object Run() => Enumerable.Empty<List<C>>().ToArray();")]
    [InlineData("static Type Run(List<C> x) => typeof(IRepository<>);")]
    [InlineData("static Arc.Collections.OrderedMap<int, List<C>>? Map;")]
    [InlineData("static void Save<T>(T x) => TinyhandSerializer.Serialize(x); static void Run<T>() => Save(new Dictionary<T, List<C>>());")]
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
    [InlineData("static void Run(dynamic x) => TinyhandSerializer.Serialize(x);")]
    [InlineData("static object Run(object x) => System.Linq.Expressions.Expression.Call(typeof(TinyhandSerializer), \"Serialize\", new[] { x.GetType() });")]
    [InlineData("static void Run(System.Reflection.MethodInfo x) => x.MakeGenericMethod(typeof(int));")]
    [InlineData("static void Run(Type x) => x.GetGenericTypeDefinition().MakeGenericType(typeof(int));")]
    [InlineData("static Type Run() => typeof(Box<>); class Box<T> { void Save() => TinyhandSerializer.Serialize(new T[1]); }")]
    [InlineData("static Type Run() => typeof(Box<>).MakeGenericType(typeof(int)); class Box<T> { void Save() => TinyhandSerializer.Serialize(new T[1]); }")]
    [InlineData("static Type Run() => typeof(IBox<>); interface IBox<T> { } class Box<T> : IBox<T> { void Save() => TinyhandSerializer.Serialize(new T[1]); }")]
    [InlineData("static Type Run() => typeof(Store<>);")]
    [InlineData("class Packet : List<int> { public void Add<T>(T x) => TinyhandSerializer.Serialize(x); }")]
    [InlineData("static Packet<int> Run() => [1, 2]; [System.Runtime.CompilerServices.CollectionBuilder(typeof(Packet), \"Create\")] class Packet<T> : List<T> { } static class Packet { public static Packet<T> Create<T>(ReadOnlySpan<T> x) { TinyhandSerializer.Serialize(x.ToArray()); return new(); } }")]
    [InlineData("struct Handler { public void AppendFormatted<T>(T x) => TinyhandSerializer.Serialize(x); }")]
    [InlineData("class Saver : Library.Saver { public override void Save<T>(T x) => TinyhandSerializer.Serialize(new List<T> { x }); }")]
    [InlineData("[Xunit.Theory] public void Save<T>(T x) => TinyhandSerializer.Serialize(x);")]
    [InlineData("abstract class Reader : System.Data.Common.DbDataReader { public override T GetFieldValue<T>(int i) => TinyhandSerializer.Deserialize<T>(null)!; }")]
    [InlineData("class Saver { public byte[] Put<T>(T x) => TinyhandSerializer.Serialize(x); } class Derived : Saver, IRepository { }")]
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
    [InlineData("static void Run() => Missing.Save(new List<C>());")]
    [InlineData("static void Run() { var x = new[] { typeof(Missing<>), typeof(Missing<C>), typeof(Missing) }; TinyhandSerializer.Serialize(new List<C>()); }")]
    [InlineData("class Derived : Missing { void Run() => this.Save<List<C>>(null); }")]
    [InlineData("static void Run(ViewModel x) => TinyhandSerializer.Serialize(x.Items); class ObservableAttribute : Attribute { } partial class ViewModel { [Observable] private List<C>? items; }")]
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

    // Table<T> has members of the types Table<List<T>> and Table<T[]>. All of them together never end, so only two steps and the types that the source uses are registered.
    [Theory]
    [InlineData("static void Run() => new Table<int>().Save();", 0)]
    [InlineData("static void Run() => new Table<int>().Chunk().Chunk().Chunk().Save();", 3)]
    [InlineData("static void Run<T>(Table<T> x) => x.Chunk().Chunk().Save(); static void Run() => Run(new Table<int>());", 2)]
    public void GrowingTypesEnd(string member, int used)
    {
        var result = GenerateMember("class Table<T> { List<T> rows = new(); public Table<List<T>> Chunk() => new(); public Table<T[]> Split() => new(); public void Save() => TinyhandSerializer.Serialize(this.rows); }" + member, out var output);
        AssertNoErrors(result, output);
        Assert.Contains($"RegisterListFormatter<{Nest(used + 2)}>()", RegistrationSource(result));
        Assert.DoesNotContain($"RegisterListFormatter<{Nest(used + 3)}>()", RegistrationSource(result));
        Assert.InRange(RegistrationSource(result).Split("Register").Length, 1, 100);

        static string Nest(int depth) => depth == 0 ? "int" : $"global::System.Collections.Generic.List<{Nest(depth - 1)}>";
    }

    [Theory]
    [InlineData("static void Run() => Grow(1); static void Grow<T>(T x) { TinyhandSerializer.Serialize(x); Grow(new List<T>()); Grow(new[] { x }); }")]
    [InlineData("class Parser<T> { static readonly Type Type = typeof(T); Parser<List<T>> Many() => new(); Parser<(T, U)> Then<U>(Parser<U> x) => new(); }")]
    [InlineData("interface ISaver { void Save<T>(T x); } class A(ISaver x) : ISaver { public void Save<T>(T y) => x.Save(new List<T>()); } class B(ISaver x) : ISaver { public void Save<T>(T y) => x.Save(new[] { y }); } class Saver : ISaver { public void Save<T>(T x) => TinyhandSerializer.Serialize(x); }")]
    [InlineData("class Writer { public virtual void Write<T>(T x) => TinyhandSerializer.Serialize(x); public virtual void Write<T>(IEnumerable<T> x) => this.Write<List<T>>(new List<T>()); public virtual void Write<T>(T[] x) => this.Write<T[,]>(new T[1, 1]); static void Run() => new Writer().Write(1); }")]
    [InlineData("static Table<int>? Table; static Table<int>.Row? Row;")]
    public void GrowingHelpersEnd(string member)
    {
        var result = GenerateMember(member, out var output);
        AssertNoErrors(result, output);
        Assert.InRange(RegistrationSource(result).Split("Register").Length, 1, 100);
    }

    [Fact]
    public void MembersOfLibraryTypesAreFollowed()
    {
        var result = GenerateMember("static Relation<C>? Relation;", out var output);
        AssertNoErrors(result, output);
        Assert.Contains("RegisterListFormatter<global::C[][]>()", RegistrationSource(result));
        Assert.Contains("RegisterListFormatter<global::System.Collections.Generic.HashSet<global::C[]>>()", RegistrationSource(result));
    }

    // Every helper calls the next one with two types, so the last one gets 2^30 types.
    [Fact]
    public void HelpersWithoutUsesAreNotFollowed()
    {
        var result = GenerateMember("static void F30<T>(T x) => TinyhandSerializer.Serialize(x);" + string.Concat(Enumerable.Range(0, 30).Select(x => $"static void F{x}<T>(T x) {{ F{x + 1}(new List<T>()); F{x + 1}(new T[1]); }}")), out var output);
        AssertNoErrors(result, output);
        Assert.DoesNotContain("GeneratedResolver", RegistrationSource(result));
    }

    // Each type argument of the repository has its own entities.
    [Theory]
    [InlineData("static void Run() { new Repository<int>().Save(new A()); new Repository<string>().Save(new B()); } class Repository<K> { public void Save<T>(T x) where T : IEntity<K> => TinyhandSerializer.Serialize(new Entry<K, T>()); }")]
    [InlineData("static void Run() { new Repository<int>.Set<A>().Save(); new Repository<string>.Set<B>().Save(); } class Repository<K> { public class Set<T> where T : IEntity<K> { public void Save() => TinyhandSerializer.Serialize(new Entry<K, T>()); } }")]
    [InlineData("static void Run(IRepository<int> x, IRepository<string> y) { x.Save(new A()); y.Save(new B()); new Repository<int>(); new Repository<string>(); } interface IRepository<K> { void Save<T>(T x) where T : IEntity<K>; } class Repository<K> : IRepository<K> { public void Save<T>(T x) where T : IEntity<K> => TinyhandSerializer.Serialize(new Entry<K, T>()); }")]
    public void TypeArgumentsStayTogether(string member)
    {
        var result = GenerateMember("public interface IEntity<K> { } public class A : IEntity<int> { } public partial class B : IEntity<string> { } public class Entry<K, T> : List<T> where T : IEntity<K> { }" + member, out var output);
        AssertNoErrors(result, output);
        Assert.Contains("global::Consumer.Entry<int, global::Consumer.A>>()", RegistrationSource(result));
        Assert.Contains("global::Consumer.Entry<string, global::Consumer.B>>()", RegistrationSource(result));
        Assert.DoesNotContain("Entry<int, global::Consumer.B>", RegistrationSource(result));
        Assert.DoesNotContain("Entry<string, global::Consumer.A>", RegistrationSource(result));
    }

    [Fact]
    public void TypeArgumentsOfInterfacesStayTogether()
    {// Another generator adds IEntity<int> to A and IEntity<string> to B, so the constraint does not separate them.
        var result = GenerateMember("public interface IEntity<K> { } public partial class A { } public partial class B { } public class Entry<K, T> : List<T> where T : IEntity<K> { } static void Run(IRepository<int> x, IRepository<string> y) { x.Save(new A()); y.Save(new B()); new Repository<int>(); new Repository<string>(); } interface IRepository<K> { void Save<T>(T x) where T : IEntity<K>; } class Repository<K> : IRepository<K> { public void Save<T>(T x) where T : IEntity<K> => TinyhandSerializer.Serialize(new Entry<K, T>()); }", out _);
        Assert.Contains("global::Consumer.Entry<int, global::Consumer.A>>()", RegistrationSource(result));
        Assert.Contains("global::Consumer.Entry<string, global::Consumer.B>>()", RegistrationSource(result));
        Assert.DoesNotContain("Entry<int, global::Consumer.B>", RegistrationSource(result));
        Assert.DoesNotContain("Entry<string, global::Consumer.A>", RegistrationSource(result));
    }

    [Fact]
    public void PrivateTypesInGenericTypesAreNoErrors()
    {
        var result = GenerateMember("class Setting<T> { public T? Value; public void Save() => TinyhandSerializer.Serialize(this.Value); } class Door { private enum State { Open } Setting<State> state = new(); }", out var output);
        AssertNoErrors(result, output);
        Assert.DoesNotContain("State", RegistrationSource(result));
    }

    // The type of an unresolved argument is unknown, so every overload is a candidate.
    [Theory]
    [InlineData("int", "where T : class")]
    [InlineData("int", "where T : ITinyhandSerializable<T>")]
    [InlineData("int?", "where T : struct")]
    [InlineData("KeyValuePair<int, string>", "where T : unmanaged")]
    [InlineData("Consumer", "where T : ICloneable")]
    [InlineData("Consumer", "where T : new()")]
    public void CandidatesObeyTheirConstraints(string type, string constraint)
    {
        var result = GenerateMember($"private Consumer(int x) {{ }} static void Run({type} x) => Save<{type}>(x, Missing.Id); static void Save<T>(T x, string y) {constraint} => TinyhandSerializer.Serialize(new Envelope<T>()); static void Save<T>(T x, long y) => TinyhandSerializer.Serialize(new List<T>()); class Envelope<T> : List<T> {constraint} {{ }}", out _);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("RegisterListFormatter<", RegistrationSource(result));
        Assert.DoesNotContain("Envelope", RegistrationSource(result));
    }

    // Another generator adds the interface.
    [Theory]
    [InlineData("static void Run() => TinyhandSerializer.Serialize(new Envelope<Consumer>());")]
    [InlineData("static void Run() => Save(new Consumer()); static void Save<T>(T x) where T : ICloneable => TinyhandSerializer.Serialize(new Envelope<T>());")]
    public void MissingInterfacesAreAccepted(string member)
    {
        var result = GenerateMember("class Envelope<T> : List<T> where T : ICloneable { }" + member, out _);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("global::Consumer.Envelope<global::Consumer>>()", RegistrationSource(result));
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
        """, ReferencesWithLibraries.Value, out output);

    private static ImmutableArray<MetadataReference> CompileLibraries()
    {
        // An assembly without a reference to Tinyhand, whose interfaces a library implements.
        var abstractions = Compile("Abstractions", References, isReferenceAssembly: false, """
            public interface IRepository { byte[] Put<T>(T x); }
            public interface IRepository<T> { }
            public abstract class Repository { public virtual byte[] Put<T>(T x) => null!; public byte[] PutChecked<T>(T x) => x is null ? null! : this.Put(x); }
            public static class RepositoryExtensions { public static byte[] PutNamed<T>(this IRepository repository, string name, T x) => repository.Put(x); }
            public class Client(IRepository repository) { public byte[] Send<T>(T x) => repository.Put(x); }
            public class ClientOptions { public IRepository? Repository { get; set; } }
            public class OptionsClient(ClientOptions options) { public byte[] Post<T>(T x) => options.Repository!.Put(x); }
            public static class Bus { internal static IRepository? repository; public static byte[] Post<T>(T x) => repository!.Put(x); }
            """);

        // The assembly that the compiler gets for another project of the solution. Its code uses Tinyhand, but it has no reference to it.
        var referenceAssembly = Compile("ReferenceAssembly", References, isReferenceAssembly: true, """
            public static class ReferenceAssembly { public static byte[] Save<T>(T x) => Tinyhand.TinyhandSerializer.Serialize(x); }
            """);

        // An assembly that uses Tinyhand, but does not have the types of its callers.
        var library = Compile("Library", References.Add(abstractions), isReferenceAssembly: false, """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Tinyhand;
            public class OptionAttribute : Attribute { }
            public class ServiceAttribute : Attribute { }
            public class LibraryMarkerAttribute<T> : Attribute { }
            public class Store<T> : StoreBase<T> { }
            public class StoreBase<T> { public List<T>? Values { get; set; } }
            public class Pair<T, U> { public Store<T>? First; public Store<U>? Second; }
            public class Group<T> { public Store<T[]>? First; public Store<HashSet<T>>? Second; }
            public class Relation<T> { public Group<T?[]>? Group; }
            public class Table<T> { public Table<List<T>>? Lists; public Row? First; public class Row { public Table<T[]>.Row? Next; } }
            public class Host { protected class Nested<T> { } }
            public class TinyRepository : IRepository { public byte[] Put<T>(T x) => TinyhandSerializer.Serialize(x); }
            public static class Library
            {
                public static string Name => "Library";
                public static void Register(Type type) { }
                public static void Save<T>(T x) => TinyhandSerializer.Serialize(x);
                public static List<T> SaveAll<T>(T x) => new();
                public static Dictionary<string, List<T>> Load<T>() => new();
                public static Store<T> Open<T>() => new();
                public static (Store<T>, Store<U>) OpenAll<T, U>() => default;
                public static void Configure<T>(Action<Store<T>> x) { }
                public static void SaveExtension<T>(this T x) => Save(x);
                extension<T>(T x)
                {
                    public void SaveExtensionBlock() => Save(x);
                }
                public abstract class Saver { public abstract void Save<T>(T x); }
            }
            """);

        // An assembly that uses Tinyhand through a library, which the compiler does not get (PrivateAssets="compile").
        var hidden = Compile("Hidden", References, isReferenceAssembly: false, "public static class Hidden { public static byte[] Save<T>(T x) => Tinyhand.TinyhandSerializer.Serialize(x); }");
        var middle = Compile("Middle", References.Add(hidden), isReferenceAssembly: false, "public static class Middle { public static byte[] Store<T>(T x) => Hidden.Save(x); }");
        return References.Add(abstractions).Add(referenceAssembly).Add(library).Add(middle);
    }

    private static MetadataReference Compile(string name, ImmutableArray<MetadataReference> references, bool isReferenceAssembly, string source)
    {
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream, options: isReferenceAssembly ? new EmitOptions(metadataOnly: true, includePrivateMembers: false) : null);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }
}
