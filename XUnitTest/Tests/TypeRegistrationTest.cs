// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using Arc;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Resolvers;
using Xunit;

namespace XUnitTest.Tests;

[TinyhandObject]
public partial struct RegistrationItem<T>
{
    [Key(0)]
    public int X;

    [IgnoreMember]
    public T Unused;
}

public enum RegistrationEnum : ushort
{
    A,
    B = 60000,
}

/// <summary>
/// The adapter of a registered type is created when the type is looked up by its identifier for the first time. Registration and the other lookups must not depend on it.
/// </summary>
public class TypeRegistrationTest
{
    [Fact]
    public void AnIdentifierIsEnoughForTheFirstUse()
    {// Every method is the first one that uses its type.
        byte[] bytes = [0x91, 5];
        Assert.Equal(0, Assert.IsType<RegistrationItem<sbyte>>(TinyhandTypeIdentifier.TryReconstruct(Id(typeof(RegistrationItem<sbyte>)))).X);
        Assert.Equal(5, Assert.IsType<RegistrationItem<byte>>(TinyhandTypeIdentifier.TryDeserialize(Id(typeof(RegistrationItem<byte>)), bytes)).X);
        Assert.Equal(5, Assert.IsType<RegistrationItem<short>>(TinyhandTypeIdentifier.TryDeserializeFromString(Id(typeof(RegistrationItem<short>)), "5")).X);
        Assert.Equal(5, Assert.IsType<RegistrationItem<ushort>>(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(Id(typeof(RegistrationItem<ushort>)), "5")).X);

        var reader = new TinyhandReader(bytes);
        Assert.Equal(5, Assert.IsType<RegistrationItem<int>>(TinyhandTypeIdentifier.TryDeserialize(Id(typeof(RegistrationItem<int>)), ref reader)).X);
        Assert.True(reader.End);

        var identifier = Id(typeof(RegistrationItem<uint>));
        var serialized = TinyhandTypeIdentifier.TrySerialize(identifier, new RegistrationItem<uint> { X = 5 });
        Assert.Equal(identifier, serialized.TypeIdentifier);
        Assert.Equal(bytes, serialized.ByteArray);

        identifier = Id(typeof(RegistrationItem<long>));
        var rented = TinyhandTypeIdentifier.TrySerializeRentMemory(identifier, new RegistrationItem<long> { X = 5 });
        Assert.Equal(identifier, rented.TypeIdentifier);
        Assert.Equal(bytes, rented.RentMemory.Span.ToArray());
        rented.RentMemory.Return();

        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            Assert.True(TinyhandTypeIdentifier.TrySerialize(ref writer, Id(typeof(RegistrationItem<ulong>)), new RegistrationItem<ulong> { X = 5 }));
            Assert.Equal(bytes, writer.FlushAndGetArray());
        }
        finally
        {
            writer.Dispose();
        }

        // The adapter of a type does not affect the types which contain it.
        Assert.Equal(5, Assert.IsType<RegistrationItem<char>>(TinyhandTypeIdentifier.TryDeserialize(Id(typeof(RegistrationItem<char>?)), bytes)).X);
        Assert.Equal(5, Assert.Single(Assert.IsType<List<RegistrationItem<char>>>(TinyhandTypeIdentifier.TryDeserialize(Id(typeof(List<RegistrationItem<char>>)), [0x91, .. bytes]))).X);
        Assert.Equal(5, Assert.IsType<RegistrationItem<char>>(TinyhandTypeIdentifier.TryDeserialize(Id(typeof(RegistrationItem<char>)), bytes)).X);

        // The same for a built-in type.
        identifier = Id(typeof(Guid?));
        Assert.Equal(Guid.Empty, TinyhandTypeIdentifier.TryDeserialize(identifier, TinyhandTypeIdentifier.TrySerialize(identifier, Guid.Empty).ByteArray));
    }

    [Fact]
    public void TypedLookupsFindEveryRegisteredType()
    {
        Assert.True(TinyhandTypeIdentifier.IsRegistered<int>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered<Guid?>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered<RegistrationItem<bool>>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered<RegistrationItem<bool>?>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered<RegistrationEnum>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered(typeof(RegistrationEnum?)));
        Assert.True(TinyhandTypeIdentifier.IsRegistered(TinyhandTypeIdentifier.GetTypeIdentifier<List<RegistrationItem<bool>>>()));
        Assert.Equal((Id(typeof(RegistrationEnum)), "60000"), TinyhandTypeIdentifier.TrySerializeToString(RegistrationEnum.B));

        for (var i = 0; i < 2; i++)
        {
            Assert.False(TinyhandTypeIdentifier.IsRegistered<LateType<Guid>>());
            Assert.False(TinyhandTypeIdentifier.IsRegistered(typeof(LateType<Guid>)));
            Assert.Equal(default, TinyhandTypeIdentifier.TrySerialize(new LateType<Guid>()));
        }

        // The negative answer is not kept.
        GeneratedResolver.Instance.SetFormatter(new LateFormatter<Guid>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered<LateType<Guid>>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered(typeof(LateType<Guid>)));
        Assert.Equal([5], TinyhandTypeIdentifier.TrySerialize(new LateType<Guid> { Number = 5 }).ByteArray);
    }

    [Fact]
    public void TheParserCanBeAddedAfterTheFirstLookup()
    {
        var identifier = Id(typeof(LateParser));
        TinyhandTypeIdentifier.Register<LateParser>();
        Assert.Null(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "5")); // The adapter exists now, but it has neither a parser nor a formatter.

        TinyhandTypeIdentifier.RegisterStringConvertible<LateParser>();
        Assert.Equal(5, Assert.IsType<LateParser>(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "5")).Number);

        TinyhandTypeIdentifier.Register<LateParser>(); // It must not replace the adapter.
        Assert.Equal(6, Assert.IsType<LateParser>(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "6")).Number);
    }

    [Fact]
    public async Task ManyThreadsCanRegisterAndUseTheSameTypes()
    {
        const int Threads = 8;
        using var barrier = new Barrier(Threads);
        var cancellationToken = TestContext.Current.CancellationToken;
        var results = await Task.WhenAll(Enumerable.Range(0, Threads).Select(i => Task.Factory.StartNew(
            () =>
            {
                var list = new List<object?>();
                Step<int>(i, list);
                Step<string>(i, list);

                // The first use of a type which generated code has registered.
                Wait();
                list.Add((TinyhandTypeIdentifier.TryDeserialize(Id(typeof(RegistrationItem<double>)), [0x91, 5]) as RegistrationItem<double>?)?.X);
                return list;
            },
            cancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)));

        Assert.All(results, static x => Assert.Equal([true, true, 5, true, true, 5, 5], x));

        void Wait() => Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(30), cancellationToken)); // If a thread fails, the others must not wait for it forever.

        void Step<T>(int i, List<object?> list)
        {
            var identifier = Id(typeof(LateType<T>));
            Wait();
            GeneratedResolver.Instance.SetFormatter(new LateFormatter<T>());
            list.Add(i % 2 == 0 ? TinyhandTypeIdentifier.IsRegistered<LateType<T>>() : TinyhandTypeIdentifier.IsRegistered(typeof(LateType<T>)));
            list.Add(TinyhandTypeIdentifier.IsRegistered(identifier));
            list.Add((TinyhandTypeIdentifier.TryDeserialize(identifier, [5]) as LateType<T>)?.Number);
        }
    }

    [Fact]
    public void CollisionsAreReportedByTheRegistration()
    {// The type of another assembly has the same name, and it is registered first.
        const string AnotherAssembly = "AnotherRegistrationAssembly";
        var module = AssemblyBuilder.DefineDynamicAssembly(new(AnotherAssembly), AssemblyBuilderAccess.Run).DefineDynamicModule(AnotherAssembly);
        var another = module.DefineType(typeof(RegistrationSameName).FullName!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout, typeof(ValueType)).CreateType();
        var identifier = Id(typeof(RegistrationSameName));
        Assert.Equal(identifier, Id(another));
        Assert.False(TinyhandTypeIdentifier.IsRegistered(identifier));

        typeof(TinyhandTypeIdentifier).GetMethod(nameof(TinyhandTypeIdentifier.Register))!.MakeGenericMethod(another).CreateDelegate<Action>()();
        for (var i = 0; i < 2; i++)
        {
            var message = Assert.Throws<InvalidOperationException>(TinyhandTypeIdentifier.Register<RegistrationSameName>).Message;
            Assert.Equal($"Type identifier collision: {typeof(RegistrationSameName).AssemblyQualifiedName} and {another.AssemblyQualifiedName}.", message);
            Assert.False(TinyhandTypeIdentifier.IsRegistered<RegistrationSameName>());
            Assert.False(TinyhandTypeIdentifier.IsRegistered(typeof(RegistrationSameName)));
            Assert.Equal(default, TinyhandTypeIdentifier.TrySerializeToString(default(RegistrationSameName)));
        }

        Assert.True(TinyhandTypeIdentifier.IsRegistered(another));
        Assert.True(TinyhandTypeIdentifier.IsRegistered(identifier));
    }

    [Fact]
    public void RegisterInstantiableTypesCanBeCalledOnEveryResolver()
    {// Tinyhand calls it only for the built-in resolver, once. Calling it again must be harmless.
        IFormatterResolver[] resolvers =
        [
            TinyhandSerializerOptions.Standard.Resolver,
            GeneratedResolver.Instance,
            PrimitiveObjectResolver.Instance,
            CompositeResolver.Create(BuiltinResolver.Instance),
        ];

        foreach (var x in resolvers)
        {
            x.RegisterInstantiableTypes();
        }

        Assert.True(TinyhandTypeIdentifier.IsRegistered<int>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered<Guid?>());
        Assert.Equal(TinyhandTypeIdentifier.GetTypeIdentifier<int>(), TinyhandTypeIdentifier.TrySerialize(1).TypeIdentifier);
    }

    private static uint Id(Type type) => TinyhandTypeIdentifier.GetTypeIdentifier(type);

    // Generated code does not register the following types.
    private sealed class LateType<T>
    {
        public int Number { get; set; }
    }

    private sealed class LateFormatter<T> : ITinyhandFormatter<LateType<T>>
    {
        public void Serialize(ref TinyhandWriter writer, LateType<T>? value, TinyhandSerializerOptions options) => writer.Write(value!.Number);

        public void Deserialize(ref TinyhandReader reader, ref LateType<T>? value, TinyhandSerializerOptions options) => value = new() { Number = reader.ReadInt32() };

        public LateType<T> Reconstruct(TinyhandSerializerOptions options) => new();

        public LateType<T>? Clone(LateType<T>? value, TinyhandSerializerOptions options) => value is null ? null : new() { Number = value.Number };
    }

    private sealed class LateParser : ITinyhandSerializable<LateParser>, IStringConvertible<LateParser>
    {
        public static int MaxStringLength => 11;

        public int Number { get; private set; }

        public static void Serialize(ref TinyhandWriter writer, scoped ref LateParser? value, TinyhandSerializerOptions options) => writer.Write(value!.Number);

        public static void Deserialize(ref TinyhandReader reader, scoped ref LateParser? value, TinyhandSerializerOptions options) => value = new() { Number = reader.ReadInt32() };

        public static ulong GetTypeIdentifier() => 0;

        public static bool TryParse(ReadOnlySpan<char> source, out LateParser? instance, out int charsRead, IConversionOptions? conversionOptions = default)
        {
            instance = int.TryParse(source, CultureInfo.InvariantCulture, out var number) ? new() { Number = number } : null;
            charsRead = instance is null ? 0 : source.Length;
            return instance is not null;
        }

        public int GetStringLength() => MaxStringLength;

        public bool TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions = default)
            => this.Number.TryFormat(destination, out charsWritten, default, CultureInfo.InvariantCulture);
    }
}

public struct RegistrationSameName;
