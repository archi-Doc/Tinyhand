// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Arc;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Resolvers;
using Xunit;

namespace XUnitTest.Tests;

[TinyhandObject]
public partial class FailingClass : IStringConvertible<FailingClass>
{
    public const int FailsWhenRead = 13;
    public const int FailsWhenWritten = 14;

    private int value;

    public FailingClass()
    {
    }

    public FailingClass(int value)
    {
        this.value = value;
    }

    [Key(0)]
    public int Value
    {
        get => this.value == FailsWhenRead ? throw new InvalidOperationException("Getter") : this.value;
        set => this.value = value == FailsWhenWritten ? throw new InvalidOperationException("Setter") : value;
    }

    public static int MaxStringLength => 10;

    public static bool TryParse(ReadOnlySpan<char> source, out FailingClass? instance, out int charsRead, IConversionOptions? conversionOptions = default)
    {
        if (source is "throw")
        {
            throw new InvalidOperationException("Parser");
        }

        instance = source is "13" ? new(FailsWhenRead) : null;
        charsRead = source.Length;
        return instance is not null;
    }

    public int GetStringLength() => 2;

    public bool TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions = default)
        => throw new InvalidOperationException("Format");
}

/// <summary>
/// Exceptions of the values, the streams, and the data are reported as documented by every overload of the serializer.
/// </summary>
public class SerializerErrorTest
{
    private static readonly byte[] Valid = [0x91, 5];
    private static readonly byte[] Invalid = [0x91, FailingClass.FailsWhenWritten];
    private static readonly TinyhandSerializerOptions Untrusted = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData, };
    private static readonly TinyhandSerializerOptions UntrustedLz4 = TinyhandSerializerOptions.Lz4 with { Security = TinyhandSecurity.UntrustedData, };

    private delegate void WriterAction(ref TinyhandWriter writer);

    private delegate T ReaderFunction<T>(ref TinyhandReader reader);

    [Fact]
    public async Task SerializationErrorsAreWrapped()
    {
        var value = new FailingClass(FailingClass.FailsWhenRead);
        ITinyhandSerializable serializable = value;
        CheckWrapped(() => TinyhandSerializer.SerializeObject(value));
        CheckWrapped(() => TinyhandSerializer.SerializeObjectToRentMemory(value));
        CheckWrapped(() => TinyhandSerializer.SerializeSignature(value, 0));
        CheckWrapped(() => serializable.SerializeSignature(0));
        CheckWrapped(() => serializable.SerializeSignatureToRentMemory(0));
        foreach (var options in new[] { null, TinyhandSerializerOptions.Standard, TinyhandSerializerOptions.Lz4 })
        {
            CheckWrapped(() => TinyhandSerializer.Serialize(value, options));
            CheckWrapped(() => TinyhandSerializer.SerializeObject(value, options));
            CheckWrapped(() => TinyhandSerializer.SerializeToRentMemory(value, options));
            CheckWrapped(() => TinyhandSerializer.Serialize(new System.Buffers.ArrayBufferWriter<byte>(), value, options));
            CheckWrapped(() => TinyhandSerializer.Serialize(new MemoryStream(), value, options));
            CheckWrapped(() => Write((ref w) => TinyhandSerializer.Serialize(ref w, value, options)));
            CheckWrapped(() => serializable.Serialize(options));
            CheckWrapped(() => serializable.SerializeToRentMemory(options));
            CheckWrapped(await Record.ExceptionAsync(() => TinyhandSerializer.SerializeAsync(new MemoryStream(), value, options)));
        }

        // The hash of a value that cannot be serialized is zero.
        Assert.Equal(0UL, TinyhandSerializer.GetXxHash3(value));
        Assert.Equal(0UL, serializable.GetXxHash3());
        Assert.NotEqual(0UL, new FailingClass(5).GetXxHash3());
    }

    [Fact]
    public async Task DeserializationErrorsAreWrapped()
    {
        var value = new FailingClass(5);
        CheckWrapped(() => TinyhandSerializer.DeserializeObject<FailingClass>(Invalid));
        CheckWrapped(() => TinyhandSerializer.DeserializeObject(Invalid, ref value));
        foreach (var options in new[] { null, TinyhandSerializerOptions.Standard, TinyhandSerializerOptions.Lz4, Untrusted, UntrustedLz4 })
        {
            CheckWrapped(() => TinyhandSerializer.Deserialize<FailingClass>(Invalid, options));
            CheckWrapped(() => TinyhandSerializer.Deserialize<FailingClass>(new MemoryStream(Invalid, 0, 2, false, true), options));
            CheckWrapped(() => TinyhandSerializer.Deserialize<FailingClass>(new MemoryStream(Invalid), options));
            CheckWrapped(await Record.ExceptionAsync(async () => await TinyhandSerializer.DeserializeAsync<FailingClass>(new MemoryStream(Invalid), options, TestContext.Current.CancellationToken)));
            Assert.False(TinyhandSerializer.TryDeserialize<FailingClass>(Invalid, out _, options));
            Assert.False(new FailingClass().TryDeserialize(Invalid, options));
        }

        Assert.False(TinyhandSerializer.TryDeserializeObject<FailingClass>(Invalid, out _));
        Assert.Equal((false, true), Read(Invalid, static (ref r) =>
        {
            var x = new FailingClass(1);
            return (TinyhandSerializer.TryDeserializeObject(ref r, ref x), x is null);
        }));
        Assert.Equal((true, 5), Read(Valid, static (ref r) =>
        {
            var x = default(FailingClass);
            return (TinyhandSerializer.TryDeserializeObject(ref r, ref x), x!.Value);
        }));
        Assert.False(Read([0xC0], static (ref r) =>
        {
            var x = default(FailingClass);
            return TinyhandSerializer.TryDeserializeObject(ref r, ref x);
        }));
    }

    [Fact]
    public async Task InvalidDataInAStreamIsNotAReadError()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        foreach (var options in new[] { null, TinyhandSerializerOptions.Standard, TinyhandSerializerOptions.Lz4, Untrusted, UntrustedLz4 })
        {
            Check(Record.Exception(() => TinyhandSerializer.Deserialize<FailingClass>(new MemoryStream(Invalid, 0, 2, false, true), options, cancellationToken)));
            Check(Record.Exception(() => TinyhandSerializer.Deserialize<FailingClass>(new MemoryStream(Invalid), options, cancellationToken))); // No public buffer: read like any other stream.
            Check(await Record.ExceptionAsync(async () => await TinyhandSerializer.DeserializeAsync<FailingClass>(new MemoryStream(Invalid), options, cancellationToken)));
        }

        static void Check(Exception? exception)
        {
            var outer = Assert.IsType<TinyhandException>(exception);
            Assert.StartsWith("Failed to deserialize", outer.Message, StringComparison.Ordinal);
            Assert.IsType<InvalidOperationException>(outer.InnerException); // The cause, not another wrapper.
        }
    }

    [Fact]
    public async Task FailedSeekAfterTheValueIsAStreamError()
    {
        // The stream is moved back to the end of the value, which is one of the two bytes here.
        var cancellationToken = TestContext.Current.CancellationToken;
        Check(Record.Exception(() => TinyhandSerializer.Deserialize<int>(new SeekFailingStream([1, 2]), null, cancellationToken)));
        Check(await Record.ExceptionAsync(async () => await TinyhandSerializer.DeserializeAsync<int>(new SeekFailingStream([1, 2]), null, cancellationToken)));

        static void Check(Exception? exception)
        {
            var outer = Assert.IsType<TinyhandException>(exception);
            Assert.StartsWith("Error occurred while reading", outer.Message, StringComparison.Ordinal);
            Assert.IsType<IOException>(outer.InnerException);
        }
    }

    [Fact]
    public void TextErrorsAreWrapped()
    {
        var value = new FailingClass(FailingClass.FailsWhenRead);
        CheckWrapped(() => TinyhandSerializer.SerializeToString(value, TinyhandSerializerOptions.Standard));
        CheckWrapped(() => TinyhandSerializer.SerializeToUtf8(value, TinyhandSerializerOptions.Standard));
        CheckWrapped(() => TinyhandSerializer.SerializeObjectToUtf8RentMemory(value, TinyhandSerializerOptions.Standard));

        CheckWrapped(() => TinyhandSerializer.DeserializeFromUtf8<FailingClass>("14"u8.ToArray()));
        CheckWrapped(() => TinyhandSerializer.DeserializeFromUtf8<FailingClass>("14"u8.ToArray().AsMemory()));
        CheckWrapped(() => TinyhandSerializer.DeserializeFromString<FailingClass>("14"));
        CheckWrapped(() => TinyhandSerializer.DeserializeObjectFromUtf8<FailingClass>("14"u8));
        CheckWrapped(() => TinyhandSerializer.DeserializeFromElement<FailingClass>(TinyhandParser.Parse("{ 14 }")));
        Assert.Null(TinyhandSerializer.DeserializeFromStringOrDefault<FailingClass>("14"));
        Assert.Equal(5, TinyhandSerializer.DeserializeFromStringOrDefault<FailingClass>("5")!.Value);

        // Text in braces is deserialized, and other text is parsed.
        Assert.Equal(5, TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<FailingClass>("{5}")!.Value);
        Assert.Null(TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<FailingClass>("{14}"));
        Assert.Null(TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<FailingClass>("5"));
        Assert.NotNull(TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<FailingClass>("13"));
    }

    [Theory]
    [InlineData("true", 1, 1)]
    [InlineData("// Comment\n\ntrue", 3, 1)]
    [InlineData("/* Comment */ \"text\"", 1, 15)]
    [InlineData("\n  5", 2, 3)] // A group that is opened by the indentation.
    [InlineData("\n  // Comment\n  5", 3, 3)]
    [InlineData("\n{ 5 }", 2, 1)]
    public void UnexpectedElementsAreReportedWithTheirPosition(string text, int line, int position)
    {
        var expected = $"(Line:{line} BytePosition:{position})";
        var utf8 = Encoding.UTF8.GetBytes(text);
        foreach (var exception in new[]
        {
            Record.Exception(() => TinyhandSerializer.DeserializeFromUtf8<FailingClass>(utf8)),
            Record.Exception(() => TinyhandSerializer.DeserializeFromString<FailingClass>(text)),
            Record.Exception(() => TinyhandSerializer.DeserializeObjectFromUtf8<FailingClass>(utf8)),
        })
        {
            Assert.IsAssignableFrom<TinyhandException>(exception);
            Assert.Contains(Flatten(exception), x => x.Message.Contains(expected, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void UnexpectedElementsOfATreeAreReportedWithTheirPosition()
    {
        var exception = Record.Exception(() => TinyhandSerializer.DeserializeFromElement<int[]>(TinyhandParser.Parse("1, 2\n3, true")));
        Assert.IsAssignableFrom<TinyhandException>(exception);
        Assert.Contains(Flatten(exception), static x => x.Message.Contains("(Line:2 BytePosition:4)", StringComparison.Ordinal));

        exception = Record.Exception(() => TinyhandSerializer.DeserializeFromElement<Dictionary<string, int>>(TinyhandParser.Parse("a =\n  b = 2")));
        Assert.IsAssignableFrom<TinyhandException>(exception);
        Assert.Contains(Flatten(exception), static x => x.Message.Contains("(Line:2 BytePosition:3)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StreamErrorsAreWrapped()
    {
        foreach (var options in new[] { TinyhandSerializerOptions.Standard, TinyhandSerializerOptions.Lz4 })
        {
            CheckWrapped<IOException>(Record.Exception(() => TinyhandSerializer.Serialize(new TestStream(), "text", options)));
            CheckWrapped<IOException>(await Record.ExceptionAsync(() => TinyhandSerializer.SerializeAsync(new TestStream(), "text", options)));
            CheckWrapped<IOException>(Record.Exception(() => TinyhandSerializer.Deserialize<string>(new TestStream(), options, CancellationToken.None)));
            CheckWrapped<IOException>(await Record.ExceptionAsync(async () => await TinyhandSerializer.DeserializeAsync<string>(new TestStream(), options, TestContext.Current.CancellationToken)));
        }
    }

    [Fact]
    public async Task CancellationIsNotWrapped()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => TinyhandSerializer.Deserialize<int>(new MemoryStream([1]), null, canceled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await TinyhandSerializer.DeserializeAsync<int>(new MemoryStream([1]), null, canceled.Token));

        // Canceled while the stream is read.
        using var source = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => TinyhandSerializer.Deserialize<int>(new TestStream(source.Cancel), null, source.Token));
        using var source2 = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await TinyhandSerializer.DeserializeAsync<int>(new TestStream(source2.Cancel), null, source2.Token));

        // Without the token it is an error like any other.
        CheckWrapped<OperationCanceledException>(Record.Exception(() => TinyhandSerializer.Deserialize<int>(new TestStream(static () => throw new OperationCanceledException()), null, CancellationToken.None)));
    }

    [Theory]
    [InlineData("93C7016201C4021005C4021005", "Invalid LZ4 block length metadata.")] // Two blocks with one byte of lengths.
    [InlineData("92C702620101C4021005", "Invalid LZ4 block length metadata.")] // Two lengths with one block.
    [InlineData("93C702620101C4021005C0", "Invalid LZ4 block.")]
    [InlineData("92C7016200C4021005", "Invalid LZ4 block length.")]
    [InlineData("92C70162FFC4021005", "Invalid LZ4 block length.")] // -1
    [InlineData("92C70362CD01FFC4021005", "Invalid LZ4 block length.")] // 511 bytes from 2 bytes.
    [InlineData("92C70962CF0000000100000000C40100", "Invalid LZ4 block length.")] // 4,294,967,296
    [InlineData("92C70562CE80000000C40100", "Invalid LZ4 block length.")] // 2,147,483,648
    [InlineData("92C70162C0C4021005", "")] // The length is nil.
    [InlineData("92C7016202C4021005", "")] // The block has one byte only.
    public void InvalidCompressedDataIsRejected(string hex, string message)
    {
        var bytes = Convert.FromHexString(hex);
        foreach (var options in new[] { TinyhandSerializerOptions.Lz4, UntrustedLz4 })
        {
            var exception = Record.Exception(() => TinyhandSerializer.Deserialize<FailingClass>(bytes, options));
            Assert.IsAssignableFrom<TinyhandException>(exception);
            Assert.Contains(Flatten(exception), x => x.Message.Contains(message, StringComparison.Ordinal));
            Assert.False(new FailingClass().TryDeserialize(bytes, options));
            Assert.False(Read(bytes, (ref r) => new FailingClass().TryDeserialize(ref r, options)));
        }
    }

    [Fact]
    public void InstancesAreDeserializedLikeTheirType()
    {
        var source = new FailingClass(5);
        foreach (var options in new[] { null, TinyhandSerializerOptions.Standard, TinyhandSerializerOptions.Lz4, Untrusted, UntrustedLz4 })
        {
            var bytes = TinyhandSerializer.Serialize(source, options);
            Assert.Equal(bytes, ((ITinyhandSerializable)source).Serialize(options));
            var memory = ((ITinyhandSerializable)source).SerializeToRentMemory(options);
            Assert.Equal(bytes, memory.Span.ToArray());
            memory.Return();

            var value = new FailingClass();
            Assert.True(value.TryDeserialize(bytes, options));
            Assert.Equal(5, value.Value);

            var security = options?.Security ?? TinyhandSecurity.TrustedData;
            Assert.Equal((true, 1), Read([.. bytes, 0xC0], (ref r) => (new FailingClass().TryDeserialize(ref r, options), r.Remaining)));
            Assert.Equal(!security.RequireCompleteInput, new FailingClass().TryDeserialize([.. bytes, 0xC0], options));
            Assert.False(new FailingClass().TryDeserialize(bytes.AsSpan(0, bytes.Length - 1), options));

            // Data that is not compressed is read whether or not the option is set.
            Assert.True(value.TryDeserialize([0x91, 7], options));
            Assert.Equal(7, value.Value);
        }

        var signature = TinyhandSerializer.SerializeSignature(source, 3);
        Assert.Equal(signature, ((ITinyhandSerializable)source).SerializeSignature(3));
        var signatureMemory = ((ITinyhandSerializable)source).SerializeSignatureToRentMemory(3);
        Assert.Equal(signature, signatureMemory.Span.ToArray());
        signatureMemory.Return();
    }

    [Fact]
    public void TypeIdentifiersReturnTheDefaultOnFailure()
    {
        TinyhandTypeIdentifier.RegisterStringConvertible<FailingClass>();
        TinyhandTypeIdentifier.RegisterStringConvertible<FailingClass>(); // It is harmless.
        var identifier = TinyhandTypeIdentifier.GetTypeIdentifier<FailingClass>();
        var value = new FailingClass(5);
        var failing = new FailingClass(FailingClass.FailsWhenRead);

        Assert.True(TinyhandTypeIdentifier.IsRegistered<FailingClass>() && TinyhandTypeIdentifier.IsRegistered(typeof(FailingClass)) && TinyhandTypeIdentifier.IsRegistered(identifier));
        Assert.Equal((identifier, "{5}"), Strip(TinyhandTypeIdentifier.TrySerializeToString(value, TinyhandSerializerOptions.Standard)));
        Assert.Equal(5, ((FailingClass)TinyhandTypeIdentifier.TryDeserializeFromString(identifier, "5")!).Value);
        Assert.Equal(5, ((FailingClass)TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "{5}")!).Value);
        Assert.Equal(Valid, TinyhandTypeIdentifier.TrySerialize(value).ByteArray);
        Assert.IsType<FailingClass>(TinyhandTypeIdentifier.TryReconstruct(identifier));

        // The value, the text, or the data is invalid.
        Assert.Equal(default, TinyhandTypeIdentifier.TrySerializeToString(failing, TinyhandSerializerOptions.Standard));
        Assert.Equal(default, TinyhandTypeIdentifier.TrySerialize(failing));
        Assert.Equal(default, TinyhandTypeIdentifier.TrySerialize(identifier, failing));
        Assert.Equal(default, TinyhandTypeIdentifier.TrySerialize(identifier, "another type"));
        Assert.Equal(0u, TinyhandTypeIdentifier.TrySerializeRentMemory(failing).TypeIdentifier);
        Assert.Equal(0u, TinyhandTypeIdentifier.TrySerializeRentMemory(identifier, failing).TypeIdentifier);
        Assert.False(TrySerialize(identifier, failing));
        Assert.Null(TinyhandTypeIdentifier.TryDeserializeFromString(identifier, "14"));
        Assert.Null(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "throw"));
        Assert.Null(TinyhandTypeIdentifier.TryDeserialize(identifier, Invalid));
        Assert.Null(Read(Invalid, (ref r) => TinyhandTypeIdentifier.TryDeserialize(identifier, ref r)));
        Assert.Null(TinyhandTypeIdentifier.TryReconstruct(identifier, TinyhandSerializerOptions.Standard with { Resolver = new EmptyResolver(), })); // The value cannot be created.

        // The type is not registered.
        const uint Unknown = 1;
        Assert.False(TinyhandTypeIdentifier.IsRegistered(Unknown));
        Assert.False(TinyhandTypeIdentifier.IsRegistered<SerializerErrorTest>());
        Assert.False(TinyhandTypeIdentifier.IsRegistered(typeof(SerializerErrorTest)));
        Assert.Equal(default, TinyhandTypeIdentifier.TrySerializeToString(this));
        Assert.Equal(default, TinyhandTypeIdentifier.TrySerialize(this));
        Assert.Equal(default, TinyhandTypeIdentifier.TrySerialize(Unknown, value));
        Assert.Equal(0u, TinyhandTypeIdentifier.TrySerializeRentMemory(this).TypeIdentifier);
        Assert.Equal(0u, TinyhandTypeIdentifier.TrySerializeRentMemory(Unknown, value).TypeIdentifier);
        Assert.False(TrySerialize(Unknown, value));
        Assert.Null(TinyhandTypeIdentifier.TryDeserializeFromString(Unknown, "5"));
        Assert.Null(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(Unknown, "5"));
        Assert.Null(TinyhandTypeIdentifier.TryDeserialize(Unknown, Valid));
        Assert.Null(Read(Valid, static (ref r) => TinyhandTypeIdentifier.TryDeserialize(Unknown, ref r)));
        Assert.Null(TinyhandTypeIdentifier.TryReconstruct(Unknown));

        static (uint, string?) Strip((uint TypeIdentifier, string? Utf16) x)
            => (x.TypeIdentifier, x.Utf16 is null ? null : "{" + string.Concat(x.Utf16.Where(static c => char.IsAsciiDigit(c))) + "}");

        static bool TrySerialize(uint identifier, object value)
        {
            var writer = TinyhandWriter.CreateFromBytePool();
            try
            {
                return TinyhandTypeIdentifier.TrySerialize(ref writer, identifier, value);
            }
            finally
            {
                writer.Dispose();
            }
        }
    }

    [Fact]
    public void MissingFormattersAreReported()
    {
        var options = TinyhandSerializerOptions.Standard with { Resolver = new EmptyResolver(), };
        Assert.False(TinyhandSerializer.IsRegistered<int>(options));
        Assert.True(TinyhandSerializer.IsRegistered<int>());
        Assert.False(TinyhandSerializer.IsRegistered<SerializerErrorTest>());
        Assert.Throws<FormatterNotRegisteredException>(() => Read([1], (ref r) => options.DeserializeAndReconstruct<int>(ref r)));
        Assert.Throws<FormatterNotRegisteredException>(() => Read([1], (ref r) =>
        {
            var value = 0;
            options.DeserializeAndReconstruct(ref r, ref value);
            return value;
        }));
        CheckWrapped<FormatterNotRegisteredException>(Record.Exception(() => TinyhandSerializer.Serialize(1, options)));
        CheckWrapped<FormatterNotRegisteredException>(Record.Exception(() => TinyhandSerializer.Deserialize<int>([1], options)));

        Assert.False(options.UsesStandardResolver);
        Assert.True(TinyhandSerializerOptions.Standard.UsesStandardResolver);
        Assert.Equal((true, false, false), (TinyhandSerializerOptions.Special.IsSpecialMode, TinyhandSerializerOptions.Special.IsDefaultMode, TinyhandSerializerOptions.Standard.IsSpecialMode));
        Assert.Throws<ArgumentNullException>(() => TinyhandSerializerOptions.Standard with { Resolver = null!, });
        Assert.Throws<ArgumentNullException>(() => CompositeResolver.Create(null!, []));
        Assert.Throws<ArgumentNullException>(() => CompositeResolver.Create([], null!));
    }

    [Fact]
    public void DeserializeAndReconstructUsesTheResolverOfTheOptions()
    {
        var resolver = new ForwardingResolver();
        var custom = TinyhandSerializerOptions.Standard with { Resolver = resolver, };
        foreach (var options in new[] { TinyhandSerializerOptions.Standard, custom })
        {
            Assert.Equal([1, 2], Read([0x92, 1, 2], (ref r) => options.DeserializeAndReconstruct<List<int>>(ref r)));
            Assert.Empty(Read([0xC0], (ref r) => options.DeserializeAndReconstruct<List<int>>(ref r))); // Nil becomes a new list.
            Assert.Equal([3], Read([0x91, 3], (ref r) =>
            {
                List<int> value = null!;
                options.DeserializeAndReconstruct(ref r, ref value);
                return value;
            }));
        }

        Assert.Equal(3, resolver.Lists); // The standard options do not call it, the other options do for every value.

        var empty = TinyhandSerializerOptions.Standard with { Resolver = new EmptyResolver(), };
        var message = $"System.Int32 is not registered in resolver: {typeof(EmptyResolver)}. ";
        var exception = Assert.Throws<FormatterNotRegisteredException>(() => Read([1], (ref r) => empty.DeserializeAndReconstruct<int>(ref r)));
        Assert.StartsWith(message, exception.Message);
        exception = Assert.Throws<FormatterNotRegisteredException>(() => Read([1], (ref r) =>
        {
            var value = 0;
            empty.DeserializeAndReconstruct(ref r, ref value);
            return value;
        }));
        Assert.StartsWith(message, exception.Message);
    }

    [Fact]
    public void ObjectsAreReconstructed()
    {
        Assert.Equal(1, TinyhandSerializer.ReconstructObject<ObjectApiClass>().Number);
        var value = default(ObjectApiClass);
        TinyhandSerializer.ReconstructObject(ref value);
        Assert.Equal("text", value.Text);

        // Nil and text are replaced by an instance.
        foreach (var (hex, expected) in new[] { ("C0", 0), ("9105", 5), ("A3616263", 0) })
        {
            Assert.Equal(expected, Read(Convert.FromHexString(hex), static (ref r) =>
            {
                FailingClass x = null!;
                TinyhandSerializer.ReadStringConvertibleOrDeserializeAndReconstructObject(ref r, ref x);
                return x.Value;
            }));
        }

        var thrown = Record.Exception(() => TinyhandHelper.ThrowNoServiceException(typeof(int)));
        Assert.Contains("System.Int32", Assert.IsType<TinyhandException>(thrown).Message, StringComparison.Ordinal);
    }

    private static void CheckWrapped(Action action) => CheckWrapped(Record.Exception(action));

    private static void CheckWrapped(Func<object?> function) => CheckWrapped(Record.Exception(function));

    private static void CheckWrapped(Exception? exception) => CheckWrapped<InvalidOperationException>(exception);

    private static void CheckWrapped<T>(Exception? exception)
        where T : Exception
    {
        Assert.IsAssignableFrom<TinyhandException>(exception);
        Assert.Contains(Flatten(exception), static x => x is T);
    }

    private static IEnumerable<Exception> Flatten(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            yield return exception;
        }
    }

    private static byte[] Write(WriterAction action)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            action(ref writer);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static T Read<T>(byte[] bytes, ReaderFunction<T> function)
    {
        var reader = new TinyhandReader(bytes);
        return function(ref reader);
    }

    private sealed class EmptyResolver : IFormatterResolver
    {
        public ITinyhandFormatter<T>? TryGetFormatter<T>() => null;

        public void RegisterInstantiableTypes()
        {
        }
    }

    /// <summary>
    /// Returns the formatters of the standard resolver and counts the requests for a list.
    /// </summary>
    private sealed class ForwardingResolver : IFormatterResolver
    {
        public int Lists { get; private set; }

        public ITinyhandFormatter<T>? TryGetFormatter<T>()
        {
            this.Lists += typeof(T) == typeof(List<int>) ? 1 : 0;
            return TinyhandSerializerOptions.Standard.Resolver.TryGetFormatter<T>();
        }

        public void RegisterInstantiableTypes()
        {
        }
    }

    /// <summary>
    /// A stream that can be read, but not moved.
    /// </summary>
    private sealed class SeekFailingStream(byte[] data) : MemoryStream(data)
    {
        public override long Seek(long offset, SeekOrigin loc) => throw new IOException("Seek");
    }

    /// <summary>
    /// A stream that fails, or that executes the action and returns one byte.
    /// </summary>
    private sealed class TestStream(Action? read = null) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (read is null)
            {
                throw new IOException("Read");
            }

            read();
            buffer[offset] = 1;
            return 1;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Write");
    }
}
