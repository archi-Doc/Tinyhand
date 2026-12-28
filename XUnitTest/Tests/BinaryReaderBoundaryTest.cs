// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

public class BinaryReaderBoundaryTest
{
    [Fact]
    public void ForeignExtensionAndEmptyBinHeader()
    {
        // A 16-byte extension of another type is not an integer.
        var data = new byte[18];
        data[0] = MessagePackCode.FixExt16;
        data[1] = MessagePackExtensionCodes.DateTime;
        var exception = Assert.Throws<TinyhandUnexpectedCodeException>(() => new TinyhandReader(data).ReadInt128());
        Assert.Equal((MessagePackType.Extension, MessagePackType.Integer), (exception.ActualType, exception.ExpectedType));
        exception = Assert.Throws<TinyhandUnexpectedCodeException>(() => new TinyhandReader(data).ReadUInt128());
        Assert.Equal((MessagePackType.Extension, MessagePackType.Integer), (exception.ActualType, exception.ExpectedType));

        Assert.Throws<EndOfStreamException>(() => new TinyhandReader(Array.Empty<byte>()).ReadBinHeader());
    }

    [Fact]
    public void TruncatedFloatsAreReported()
    {
        byte[] single = [MessagePackCode.Float32, 0x3f, 0x80, 0, 0];
        byte[] @double = [MessagePackCode.Float64, 0x3f, 0xf0, 0, 0, 0, 0, 0, 0];
        for (var i = 0; i < single.Length; i++)
        {
            var truncated = single[..i];
            Assert.Throws<EndOfStreamException>(() => new TinyhandReader(truncated).ReadSingle());
            Assert.Throws<EndOfStreamException>(() => new TinyhandReader(truncated).ReadDouble());
        }

        for (var i = 0; i < @double.Length; i++)
        {
            var truncated = @double[..i];
            Assert.Throws<EndOfStreamException>(() => new TinyhandReader(truncated).ReadDouble());
            Assert.Throws<EndOfStreamException>(() => new TinyhandReader(truncated).ReadSingle());
        }

        // A complete value is read, also by the reader of the other width.
        Assert.Equal(1f, new TinyhandReader(single).ReadSingle());
        Assert.Equal(1d, new TinyhandReader(@double).ReadDouble());
        Assert.Equal(1d, new TinyhandReader(single).ReadDouble());
        Assert.Equal(1f, new TinyhandReader(@double).ReadSingle());
    }
}
