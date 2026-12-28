// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Written by hand and not registered in a resolver, so only a direct call can serialize it.
/// </summary>
public class HandWrittenSerializable : ITinyhandSerializable<HandWrittenSerializable>
{
    public int X { get; set; }

    public static void Serialize(ref TinyhandWriter writer, scoped ref HandWrittenSerializable? value, TinyhandSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNil();
        }
        else
        {
            writer.Write(value.X);
        }
    }

    public static void Deserialize(ref TinyhandReader reader, scoped ref HandWrittenSerializable? value, TinyhandSerializerOptions options)
    {
        if (!reader.TryReadNil())
        {
            value ??= new();
            value.X = reader.ReadInt32();
        }
    }
}

/// <summary>
/// The methods that compress on request write the same data as <see cref="TinyhandSerializer.Serialize{T}(T, TinyhandSerializerOptions)"/>, and the lengths in compressed data are checked before a buffer is requested.
/// </summary>
public class SerializerCompressionTest
{
    [Fact]
    public void SerializeObjectCallsTheTypeDirectlyWithCompression()
    {
        var value = new HandWrittenSerializable { X = 5, };
        Assert.False(TinyhandSerializer.IsRegistered<HandWrittenSerializable>());
        Assert.Equal(new byte[] { 5 }, TinyhandSerializer.SerializeObject(value, TinyhandSerializerOptions.Standard));

        // [array, ext (Lz4BlockArray: 1 byte), bin 32 (the literal 5)]
        var compressed = TinyhandSerializer.SerializeObject(value, TinyhandSerializerOptions.Lz4);
        Assert.Equal(Convert.FromHexString("92D46201C6000000021005"), compressed);
        Assert.Equal(5, TinyhandSerializer.Deserialize<int>(compressed, TinyhandSerializerOptions.Lz4));
        Assert.Equal(Convert.FromHexString("92D46201C60000000210C0"), TinyhandSerializer.SerializeObject<HandWrittenSerializable>(null, TinyhandSerializerOptions.Lz4));
    }

    [Fact]
    public void CompressedDataOfTheObjectApiMatchesSerialize()
    {
        var c = new ObjectApiClass { Number = 42, Text = "abc", Array = new int[10_000], };
        var expected = TinyhandSerializer.Serialize(c, TinyhandSerializerOptions.Lz4);
        Assert.True(expected.Length < TinyhandSerializer.Serialize(c).Length); // It is compressed.
        Assert.Equal(expected, TinyhandSerializer.SerializeObject(c, TinyhandSerializerOptions.Lz4));

        var rentMemory = TinyhandSerializer.SerializeToRentMemory(c, TinyhandSerializerOptions.Lz4);
        try
        {
            Assert.Equal(expected, rentMemory.Span.ToArray());
            Assert.Equal(c, TinyhandSerializer.Deserialize<ObjectApiClass>(rentMemory.Span, TinyhandSerializerOptions.Lz4));
        }
        finally
        {
            rentMemory.Return();
        }
    }

    [Theory]
    [InlineData(1, int.MaxValue, 8_421_505)] // One block: 255 times its size reaches the declared length, which is beyond the array limit.
    [InlineData(2, 1 << 30, 4_210_753)] // Two blocks: each length is valid, the sum does not fit in an int.
    public void TotalLengthBeyondTheArrayLimitIsRejected(int blocks, int declaredLength, int blockLength)
    {
        Assert.True((long)blockLength * 255 >= declaredLength); // Each block passes the ratio check.
        Assert.True((long)blocks * declaredLength > Array.MaxLength);

        // [array, ext 8 (Lz4BlockArray: int 32 per block), bin 32 per block]. The blocks are zeros: nothing is decompressed.
        var data = new byte[4 + (5 * blocks) + (blocks * (5 + blockLength))];
        data[0] = (byte)(0x90 | (blocks + 1));
        data[1] = 0xC7;
        data[2] = (byte)(5 * blocks);
        data[3] = MessagePackExtensionCodes.Lz4BlockArray;
        var position = 4;
        for (var i = 0; i < blocks; i++)
        {
            data[position] = 0xD2;
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(position + 1), declaredLength);
            position += 5;
        }

        for (var i = 0; i < blocks; i++)
        {
            data[position] = 0xC6;
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(position + 1), blockLength);
            position += 5 + blockLength;
        }

        // Without limits, this check is all that prevents a request for a buffer of this size.
        var unrestricted = TinyhandSerializerOptions.Lz4 with { Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandDeserializationLimits.Unrestricted), };
        foreach (var options in new[] { TinyhandSerializerOptions.Lz4, unrestricted })
        {
            var exception = Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<int>(data, options));
            Assert.Equal("Invalid LZ4 block length.", exception.InnerException!.Message);
        }
    }
}
