// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Arc.Crypto;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Tests;
using Xunit;

namespace XUnitTest.Tests;

public class TypeIdentifierTest
{// GetTypeIdentifierCode
    [Theory]
    [InlineData(typeof(int))]
    [InlineData(typeof(int?))]
    [InlineData(typeof(string))]
    [InlineData(typeof(byte[]))]
    [InlineData(typeof(Int128?))]
    [InlineData(typeof(UInt128[]))]
    [InlineData(typeof(System.Collections.Generic.List<Int128>))]
    public void BuiltinTypesAreRegistered(Type type)
    {
        Assert.True(TinyhandTypeIdentifier.IsRegistered(type));
        Assert.True(TinyhandTypeIdentifier.IsRegistered(TinyhandTypeIdentifier.GetTypeIdentifier(type)));
    }

    [Theory]
    [InlineData(typeof(int), "System.Int32", 0xf69e11aeu)]
    [InlineData(typeof(string), "System.String", 0x36190b8eu)]
    [InlineData(typeof(byte[]), "System.Byte[]", 0x9d582c23u)]
    [InlineData(typeof(TestRecord), "Tinyhand.Tests.TestRecord", 0xe7de00f1u)]
    [InlineData(typeof(int?), "System.Nullable`1[System.Int32]", 0xdd5cbe39u)]
    [InlineData(typeof(List<int>), "System.Collections.Generic.List`1[System.Int32]", 0x36475e69u)]
    [InlineData(typeof(List<int>[]), "System.Collections.Generic.List`1[System.Int32][]", 0x60c6808fu)]
    [InlineData(typeof(Dictionary<string, List<int?>>), "System.Collections.Generic.Dictionary`2[System.String,System.Collections.Generic.List`1[System.Nullable`1[System.Int32]]]", 0xfd478173u)]
    [InlineData(typeof((int, string)), "System.ValueTuple`2[System.Int32,System.String]", 0xe08b519eu)]
    [InlineData(typeof(List<TestRecord[]>), "System.Collections.Generic.List`1[Tinyhand.Tests.TestRecord[]]", 0x9dd4d4a0u)]
    [InlineData(typeof(GenericOuter<int>.Inner<string>), "XUnitTest.Tests.TypeIdentifierTest+GenericOuter`1+Inner`1[System.Int32,System.String]", 0xba93131au)]
    public void IdentifiersDependOnlyOnNames(Type type, string name, uint identifier)
    {// Identifiers are persisted, so they must not change: neither with the version of .NET nor with that of an assembly.
        Assert.Equal(identifier, (uint)FarmHash.Hash64(name));
        Assert.Equal(identifier, TinyhandTypeIdentifier.GetTypeIdentifier(type));
    }

    [Fact]
    public void GenericTypesAreDispatchedByIdentifier()
    {
        List<int> list = [1, 2, 3];
        var (identifier, byteArray) = TinyhandTypeIdentifier.TrySerialize(list);
        Assert.Equal(0x36475e69u, identifier);
        Assert.Equal(identifier, TinyhandTypeIdentifier.GetTypeIdentifier<List<int>>());
        Assert.Equal(list, TinyhandTypeIdentifier.TryDeserialize(identifier, byteArray));
        Assert.Equal(5, TinyhandTypeIdentifier.TryDeserializeFromString(TinyhandTypeIdentifier.GetTypeIdentifier<int?>(), "5"));
    }

    [Fact]
    public void TypesWithTheSameNameCannotBothBeRegistered()
    {// The assembly is not part of the identifier, so a type can be moved to another assembly.
        const string AnotherAssembly = "AnotherAssembly";
        var module = AssemblyBuilder.DefineDynamicAssembly(new(AnotherAssembly), AssemblyBuilderAccess.Run).DefineDynamicModule(AnotherAssembly);
        var type = typeof(List<TypeIdentifierSameName>);
        var another = typeof(List<>).MakeGenericType(module.DefineType(typeof(TypeIdentifierSameName).FullName!, TypeAttributes.Public).CreateType());
        Assert.Equal(TinyhandTypeIdentifier.GetTypeIdentifier(type), TinyhandTypeIdentifier.GetTypeIdentifier(another));

        Register(type);
        Register(type); // It is harmless.
        var message = Assert.Throws<InvalidOperationException>(() => Register(another)).Message;
        Assert.Contains(type.AssemblyQualifiedName!, message);
        Assert.Contains(another.AssemblyQualifiedName!, message);
        Assert.True(TinyhandTypeIdentifier.IsRegistered(type));
        Assert.False(TinyhandTypeIdentifier.IsRegistered(another));

        static void Register(Type type)
            => typeof(TinyhandTypeIdentifier).GetMethod(nameof(TinyhandTypeIdentifier.Register))!.MakeGenericMethod(type).CreateDelegate<Action>()();
    }

    [Fact]
    public void Test()
    {
        var typeIdentifier = TinyhandTypeIdentifier.GetTypeIdentifier<TestRecord>();
        typeIdentifier.IsNot(0u);

        var tc = new TestRecord(1, 2, "a", "x");
        var r = TinyhandTypeIdentifier.TrySerializeRentMemory(tc);
        r.RentMemory.IsEmpty.IsFalse();
        TinyhandSerializer.Deserialize<TestRecord>(r.RentMemory.Span).Equals(tc).IsTrue();
        TinyhandTypeIdentifier.TryDeserialize(typeIdentifier, r.RentMemory.Span).Equals(tc).IsTrue();

        var reader = new TinyhandReader(r.RentMemory.Span);
        TinyhandTypeIdentifier.TryDeserialize(typeIdentifier, ref reader).Equals(tc).IsTrue();

        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        TinyhandTypeIdentifier.TrySerialize(ref writer, typeIdentifier, tc).IsTrue();
        var bin = writer.FlushAndGetArray();
        bin.AsSpan().SequenceEqual(r.RentMemory.Span).IsTrue();

        r = TinyhandTypeIdentifier.TrySerializeRentMemory(new TypeIdentifierTest());
        r.RentMemory.IsEmpty.IsTrue();
        r = TinyhandTypeIdentifier.TrySerializeRentMemory(typeIdentifier, (object)tc);
        r.RentMemory.IsEmpty.IsFalse();

        var r2 = TinyhandTypeIdentifier.TrySerialize(tc);
        r2.ByteArray!.Length.IsNot(0);
        TinyhandSerializer.Deserialize<TestRecord>(r2.ByteArray).Equals(tc).IsTrue();
        TinyhandTypeIdentifier.TryDeserialize(typeIdentifier, r2.ByteArray).Equals(tc).IsTrue();
        r2 = TinyhandTypeIdentifier.TrySerialize(new TypeIdentifierTest());
        r2.ByteArray.IsNull();

        r2 = TinyhandTypeIdentifier.TrySerialize(typeIdentifier, (object)tc);
        r2.ByteArray.Length.IsNot(0);

        var obj = TinyhandTypeIdentifier.TryReconstruct(typeIdentifier);
    }

    [Fact]
    public void Test1()
    {
        var typeIdentifier = TinyhandTypeIdentifier.GetTypeIdentifier<TestRecord>();
        typeIdentifier.IsNot(0u);

        typeIdentifier = TinyhandTypeIdentifier.GetTypeIdentifier<byte[]>();
        typeIdentifier.IsNot(0u);

        var byteArray = new byte[100];
        var r = TinyhandTypeIdentifier.TrySerializeRentMemory(typeIdentifier, byteArray);
        r.TypeIdentifier.IsNot(0u);
        r.RentMemory.IsEmpty.IsFalse();
    }

    public class GenericOuter<T>
    {
        public class Inner<U>;
    }
}

public class TypeIdentifierSameName;
