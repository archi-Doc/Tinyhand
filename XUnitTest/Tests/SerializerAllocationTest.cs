// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Tests;
using Xunit;

namespace XUnitTest.Tests;

[Trait("Category", "Allocation")]
public class SerializerAllocationTest
{
    public static TheoryData<bool, bool> Policies => new() { { false, false }, { false, true }, { true, false }, { true, true } };

    [Theory]
    [MemberData(nameof(Policies))]
    public void DeserializationAllocatesNothingButItsResult(bool untrusted, bool lz4)
    {
        // The deserialization budget is kept on the stack, and only compressed data needs a (pooled) buffer.
        var options = Options(untrusted, lz4);
        var binary = TinyhandSerializer.Serialize(new AllocationStruct(1, 2));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.Deserialize<AllocationStruct>(binary, options))));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.Deserialize<AllocationStruct>(binary, out _, options))));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.DeserializeExact<AllocationStruct>(binary, options))));

        // The null check of a structure is boxed until the method is optimized, so the Try methods are measured with a class.
        var instance = TestHelper.MeasureAllocation(() => GC.KeepAlive(new AllocationClass()));
        Assert.Equal(instance, TestHelper.MeasureAllocation(() => Assert.True(TinyhandSerializer.TryDeserialize<AllocationClass>(binary, out _, options))));
        Assert.Equal(instance, TestHelper.MeasureAllocation(() => Assert.True(TinyhandSerializer.TryDeserialize<AllocationClass>(binary, out _, out _, options))));

        var compressed = TinyhandSerializer.Serialize(new AllocationStruct(1, 2), TinyhandSerializerOptions.Lz4);
        Assert.NotEqual(binary, compressed);
        if (lz4)
        {
            Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.Deserialize<AllocationStruct>(compressed, options))));
            Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.DeserializeExact<AllocationStruct>(compressed, options))));
        }
    }

    [Fact]
    public void DefaultOptionsAndObjectApisAllocateNothingButTheirResult()
    {
        var binary = TinyhandSerializer.Serialize(new AllocationStruct(1, 2));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.Deserialize<AllocationStruct>(binary))));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.DeserializeObject<AllocationStruct>(binary))));
        Assert.Equal(0, TestHelper.MeasureAllocation(() =>
        {
            var value = default(AllocationStruct);
            TinyhandSerializer.DeserializeObject(binary, ref value);
            Check(value);
        }));

        var instance = new AllocationClass();
        Assert.Equal(TestHelper.MeasureAllocation(() => GC.KeepAlive(new AllocationClass())), TestHelper.MeasureAllocation(() => Assert.True(TinyhandSerializer.TryDeserializeObject<AllocationClass>(binary, out _))));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Assert.True(instance.TryDeserialize(binary))));
        Assert.Equal(1, instance.X);
    }

    [Fact]
    public void TextConversionAllocatesNothingButItsResult()
    {
        var value = new AllocationStruct(1, 2);
        var utf8 = TinyhandSerializer.SerializeToUtf8(value);
        var text = TinyhandSerializer.SerializeToString(value);
        Assert.Equal(Encoding.UTF8.GetString(utf8), text);

        Assert.Equal(TestHelper.MeasureAllocation(() => GC.KeepAlive(new string('a', text.Length))), TestHelper.MeasureAllocation(() => GC.KeepAlive(TinyhandSerializer.SerializeToString(value))));
        Assert.Equal(TestHelper.MeasureAllocation(() => GC.KeepAlive(new byte[utf8.Length])), TestHelper.MeasureAllocation(() => GC.KeepAlive(TinyhandSerializer.SerializeToUtf8(value))));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.DeserializeFromUtf8<AllocationStruct>(utf8))));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.DeserializeFromString<AllocationStruct>(text))));
        Assert.Equal(0, TestHelper.MeasureAllocation(() => Check(TinyhandSerializer.DeserializeObjectFromUtf8<AllocationStruct>(utf8))));
    }

    [Fact]
    public void SeekableStreamIsReadIntoOneBuffer()
    {
        var value = new byte[1024 * 1024];
        Random.Shared.NextBytes(value);
        using var stream = new ForwardingStream(TinyhandSerializer.Serialize(value), true, int.MaxValue);
        var cancellationToken = TestContext.Current.CancellationToken;
        Assert.Equal(value, TinyhandSerializer.Deserialize<byte[]>(stream, null, cancellationToken));
        var minimum = long.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            stream.Position = 0;
            var start = GC.GetAllocatedBytesForCurrentThread();
            TinyhandSerializer.Deserialize<byte[]>(stream, null, cancellationToken);
            minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - start);
        }

        Assert.True(minimum < value.Length + 1024, $"Only the result should be allocated, but {minimum} bytes were allocated.");
    }

    private static TinyhandSerializerOptions Options(bool untrusted, bool lz4)
        => (lz4 ? TinyhandSerializerOptions.Lz4 : TinyhandSerializerOptions.Standard) with
        {
            Security = untrusted ? TinyhandSecurity.UntrustedData : TinyhandSecurity.TrustedData,
        };

    private static void Check(AllocationStruct value)
    {
        if (value.X != 1 || value.Y != 2)
        {
            throw new InvalidOperationException("Unexpected value.");
        }
    }
}

[TinyhandObject]
public partial struct AllocationStruct
{
    public AllocationStruct(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }

    [Key(0)]
    public int X { get; set; }

    [Key(1)]
    public int Y { get; set; }
}

[TinyhandObject]
public partial class AllocationClass
{
    [Key(0)]
    public int X { get; set; }

    [Key(1)]
    public int Y { get; set; }
}

/// <summary>
/// A read-only stream over an array that returns at most the specified number of bytes per read and records the requests.
/// </summary>
internal sealed class ForwardingStream(byte[] data, bool seekable, int maximumRead) : Stream
{
    private readonly MemoryStream stream = new(data);

    public int LargestRequest { get; private set; }

    public long? ReportedLength { get; init; }

    public override bool CanRead => true;

    public override bool CanSeek => seekable;

    public override bool CanWrite => false;

    public override long Length => seekable ? this.ReportedLength ?? this.stream.Length : throw new NotSupportedException();

    public override long Position
    {
        get => seekable ? this.stream.Position : throw new NotSupportedException();
        set => this.stream.Position = seekable ? value : throw new NotSupportedException();
    }

    public override int Read(Span<byte> buffer)
    {
        this.LargestRequest = Math.Max(this.LargestRequest, buffer.Length);
        return this.stream.Read(buffer.Length > maximumRead ? buffer[..maximumRead] : buffer);
    }

    public override int Read(byte[] buffer, int offset, int count) => this.Read(buffer.AsSpan(offset, count));

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(this.Read(buffer.Span));

    public override long Seek(long offset, SeekOrigin origin) => seekable ? this.stream.Seek(offset, origin) : throw new NotSupportedException();

    public override void Flush() => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
