// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using Tinyhand.Formatters;
using Tinyhand.IO;
using Tinyhand.Resolvers;
using Xunit;

namespace Tinyhand.Tests;

public class StaticRegistrationTest
{
    [Fact]
    public void MissingFormatterCanBeRegisteredAfterLookup()
    {
        var resolver = TinyhandSerializerOptions.Standard.Resolver;
        Assert.Null(resolver.TryGetFormatter<ManuallyRegistered>());
        var formatter = new ManualFormatter();
        GeneratedResolver.Instance.SetFormatter(formatter);
        Assert.Same(formatter, resolver.GetFormatter<ManuallyRegistered>());
        Assert.True(TinyhandTypeIdentifier.IsRegistered<ManuallyRegistered>());
        var value = new ManuallyRegistered { Number = 123 };
        var encoded = TinyhandTypeIdentifier.TrySerialize(value);
        Assert.Equal(123, Assert.IsType<ManuallyRegistered>(TinyhandTypeIdentifier.TryDeserialize(encoded.TypeIdentifier, encoded.ByteArray)).Number);
    }

    [Fact]
    public void MissingFormatterExceptionHasTheLineToWrite()
    {
        var resolver = CompositeResolver.Create([], []);
        Check(Assert.Throws<FormatterNotRegisteredException>(() => resolver.GetFormatter<ManuallyRegistered>()), "Tinyhand.Tests.StaticRegistrationTest.ManuallyRegistered");
        Check(Assert.Throws<FormatterNotRegisteredException>(() => resolver.GetFormatter<int[][,]>()), "System.Int32[][,]");
        Check(
            Assert.Throws<FormatterNotRegisteredException>(() => resolver.GetFormatter<Dictionary<Outer<int>.Middle.Inner<long?, string>[], ManuallyRegistered>>()),
            "System.Collections.Generic.Dictionary<Tinyhand.Tests.StaticRegistrationTest.Outer<System.Int32>.Middle.Inner<System.Nullable<System.Int64>, System.String>[], Tinyhand.Tests.StaticRegistrationTest.ManuallyRegistered>");

        void Check(Exception exception, string name)
        {
            Assert.StartsWith($"{name} is not registered in resolver: {resolver.GetType()}. ", exception.Message);
            Assert.EndsWith($"[assembly: Tinyhand.TinyhandRegister(typeof({name}))]", exception.Message);
        }
    }

    [Fact]
    public void IdentifierUsesRegisteredStaticStringParser()
    {
        var value = new StringConvertibleTestClass { Byte16 = new byte[16] };
        var identifier = TinyhandTypeIdentifier.GetTypeIdentifier<StringConvertibleTestClass>();
        var parsed = TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "@AAAAAAAAAAAAAAAAAAAAAA");
        Assert.Equal(value, Assert.IsType<StringConvertibleTestClass>(parsed));
        var serialized = "{" + TinyhandSerializer.SerializeToString(value) + "}";
        Assert.Equal(value, Assert.IsType<StringConvertibleTestClass>(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, serialized)));
    }

    [Fact]
    public void UnknownIdentifiersDoNotAllocateOrCacheMisses()
    {
        uint identifier = uint.MaxValue;
        while (TinyhandTypeIdentifier.IsRegistered(identifier))
        {
            identifier--;
        }

        Assert.Equal(0, TestHelper.MeasureAllocation(() =>
        {
            _ = TinyhandTypeIdentifier.TryDeserialize(identifier, ReadOnlySpan<byte>.Empty);
            _ = TinyhandTypeIdentifier.TryDeserializeFromString(identifier, "");
            _ = TinyhandTypeIdentifier.TryReconstruct(identifier);
        }));
    }

    [Fact]
    public void TypedIdentifierSerializationDoesNotBoxValues()
    {
        var direct = TestHelper.MeasureAllocation(() => GC.KeepAlive(TinyhandSerializer.Serialize(123)));
        var byIdentifier = TestHelper.MeasureAllocation(() => GC.KeepAlive(TinyhandTypeIdentifier.TrySerialize(123).ByteArray));
        Assert.Equal(direct, byIdentifier);
    }

    [Fact]
    public void MemoryCloningAllocatesOnlyTheResultArray()
    {
        var source = new int[64];
        var memory = new Memory<int>(source);
        var readOnly = new ReadOnlyMemory<int>(source);
        var sequence = new ReadOnlySequence<int>(source);
        var segment = new ArraySegment<int>(source);
        var baseline = TestHelper.MeasureAllocation(() => GC.KeepAlive(TinyhandSerializer.Clone(source)));
        Assert.Equal(baseline, TestHelper.MeasureAllocation(() => CheckLength(source.Length, TinyhandSerializer.Clone(memory).Length)));
        Assert.Equal(baseline, TestHelper.MeasureAllocation(() => CheckLength(source.Length, TinyhandSerializer.Clone(readOnly).Length)));
        Assert.Equal(baseline, TestHelper.MeasureAllocation(() => CheckLength(source.Length, TinyhandSerializer.Clone(sequence).Length)));
        Assert.Equal(baseline, TestHelper.MeasureAllocation(() => CheckLength(source.Length, TinyhandSerializer.Clone(segment).Count)));
    }

    [Fact]
    public void MemoryCloningUsesElementFormatterAndCopiesOnlyTheSlice()
    {
        var original = new ManuallyRegistered { Number = 4 };
        var formatter = new ManualFormatter();
        var options = new TinyhandSerializerOptions(CompositeResolver.Create(formatter, new MemoryFormatter<ManuallyRegistered>(), new ReadOnlySequenceFormatter<ManuallyRegistered>()));
        var memory = new Memory<ManuallyRegistered>([new(), original, new()], 1, 1);
        var clone = TinyhandSerializer.Clone(memory, options);
        Assert.Single(clone.ToArray());
        Assert.Equal(4, clone.Span[0].Number);
        Assert.NotSame(original, clone.Span[0]);

        var first = new Segment<ManuallyRegistered>(new[] { original });
        var last = first.Append(new[] { original });
        var sequence = new ReadOnlySequence<ManuallyRegistered>(first, 0, last, 1);
        var cloned = TinyhandSerializer.Clone(sequence, options).ToArray();
        Assert.Equal(2, cloned.Length);
        Assert.NotSame(original, cloned[0]);
        Assert.NotSame(cloned[0], cloned[1]);
    }

    [Fact]
    public void DictionaryFactoryHasNoReflectionArgumentAllocations()
    {
        var comparer = TinyhandSecurity.TrustedData.GetEqualityComparer<long>();
        var baseline = TestHelper.MeasureAllocation(() => GC.KeepAlive(new GenericDictionaryFormatterTest.ComparerDictionary<long>(0, comparer)));
        var actual = TestHelper.MeasureAllocation(() => GC.KeepAlive(TinyhandSerializer.Reconstruct<GenericDictionaryFormatterTest.ComparerDictionary<long>>()));
        Assert.Equal(baseline, actual);
    }

    private static void CheckLength(long expected, long actual)
    {
        if (expected != actual)
        {
            throw new InvalidOperationException("Unexpected clone length.");
        }
    }

    public sealed class ManuallyRegistered
    {
        public int Number { get; set; }
    }

    public sealed class Outer<T>
    {
        public sealed class Middle
        {
            public sealed class Inner<T1, T2>
            {
            }
        }
    }

    private sealed class ManualFormatter : ITinyhandFormatter<ManuallyRegistered>
    {
        public void Serialize(ref TinyhandWriter writer, ManuallyRegistered? value, TinyhandSerializerOptions options) => writer.Write(value!.Number);

        public void Deserialize(ref TinyhandReader reader, ref ManuallyRegistered? value, TinyhandSerializerOptions options) => value = new() { Number = reader.ReadInt32() };

        public ManuallyRegistered Reconstruct(TinyhandSerializerOptions options) => new();

        public ManuallyRegistered? Clone(ManuallyRegistered? value, TinyhandSerializerOptions options) => value is null ? null : new() { Number = value.Number };
    }

    private sealed class Segment<T> : ReadOnlySequenceSegment<T>
    {
        public Segment(ReadOnlyMemory<T> memory) => this.Memory = memory;

        public Segment<T> Append(ReadOnlyMemory<T> memory)
        {
            var next = new Segment<T>(memory) { RunningIndex = this.RunningIndex + this.Memory.Length };
            this.Next = next;
            return next;
        }
    }
}
