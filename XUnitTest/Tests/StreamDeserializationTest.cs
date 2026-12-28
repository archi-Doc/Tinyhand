// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tinyhand;
using Xunit;

namespace XUnitTest.Tests;

public class StreamDeserializationTest
{
    private static readonly TinyhandSerializerOptions Unrestricted = TinyhandSerializerOptions.Standard with
    {
        Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandDeserializationLimits.Unrestricted),
    };

    public static TheoryData<int, int, bool, bool> ShortReads
    {
        get
        {
            var data = new TheoryData<int, int, bool, bool>();
            foreach (var (length, maximumRead) in new[] { (100, 1), (100_000, 1_400), (100_000, int.MaxValue) })
            {
                data.Add(length, maximumRead, true, false);
                data.Add(length, maximumRead, true, true);
                data.Add(length, maximumRead, false, false);
                data.Add(length, maximumRead, false, true);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(ShortReads))]
    public async Task ShortReadsAreCollected(int length, int maximumRead, bool seekable, bool unrestricted)
    {
        var value = Enumerable.Range(0, length).ToArray();
        var data = TinyhandSerializer.Serialize(value);
        var options = unrestricted ? Unrestricted : TinyhandSerializerOptions.Standard;
        var stream = new ForwardingStream(data, seekable, maximumRead);
        Assert.Equal(value, TinyhandSerializer.Deserialize<int[]>(stream, options, TestContext.Current.CancellationToken));
        Assert.True(stream.LargestRequest <= Math.Max(2 * data.Length, 32 * 1024), $"The buffer ({stream.LargestRequest}) should be proportional to the data ({data.Length}).");
        stream = new ForwardingStream(data, seekable, maximumRead);
        Assert.Equal(value, await TinyhandSerializer.DeserializeAsync<int[]>(stream, options, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(1_000_000)]
    public async Task ReportedLengthIsOnlyAHint(int reportedLength)
    {
        // For example, a file can grow while it is read, and some virtual files report zero.
        var value = Enumerable.Range(0, 50_000).ToArray();
        var data = TinyhandSerializer.Serialize(value);
        Assert.Equal(value, TinyhandSerializer.Deserialize<int[]>(new ForwardingStream(data, true, 5_000) { ReportedLength = reportedLength }, null, TestContext.Current.CancellationToken));
        Assert.Equal(value, await TinyhandSerializer.DeserializeAsync<int[]>(new ForwardingStream(data, true, 5_000) { ReportedLength = reportedLength }, null, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task ConsecutiveValuesAreReadFromASeekableStream(int maximumRead)
    {
        var data = new List<byte>();
        for (var i = 0; i < 5; i++)
        {
            data.AddRange(TinyhandSerializer.Serialize(new string((char)('a' + i), i * 20), i % 2 == 0 ? TinyhandSerializerOptions.Standard : TinyhandSerializerOptions.Lz4));
        }

        var stream = new ForwardingStream([.. data], true, maximumRead);
        for (var i = 0; i < 5; i++)
        {
            var value = i < 3
                ? TinyhandSerializer.Deserialize<string>(stream, TinyhandSerializerOptions.Lz4, TestContext.Current.CancellationToken)
                : await TinyhandSerializer.DeserializeAsync<string>(stream, TinyhandSerializerOptions.Lz4, TestContext.Current.CancellationToken);
            Assert.Equal(new string((char)('a' + i), i * 20), value);
        }

        Assert.Equal(data.Count, stream.Position);
    }

    [Theory]
    [InlineData(31, false)]
    [InlineData(32, false)]
    [InlineData(33, true)]
    public async Task LimitAppliesToTheTotalOfShortReads(int length, bool rejected)
    {
        var options = TinyhandSerializerOptions.Standard with
        {
            Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandDeserializationLimits.TrustedData with { MaximumInputBytes = 32 }),
        };
        byte[] data = [MessagePackCode.Str8, (byte)(length - 2), .. new byte[length - 2]];
        foreach (var seekable in new[] { true, false })
        {
            if (rejected)
            {
                Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<string>(new ForwardingStream(data, seekable, 7), options, TestContext.Current.CancellationToken));
                await Assert.ThrowsAsync<TinyhandException>(async () => await TinyhandSerializer.DeserializeAsync<string>(new ForwardingStream(data, seekable, 7), options, TestContext.Current.CancellationToken));
            }
            else
            {
                Assert.NotNull(TinyhandSerializer.Deserialize<string>(new ForwardingStream(data, seekable, 7), options, TestContext.Current.CancellationToken));
                Assert.NotNull(await TinyhandSerializer.DeserializeAsync<string>(new ForwardingStream(data, seekable, 7), options, TestContext.Current.CancellationToken));
            }
        }
    }

    [Fact]
    public async Task InvalidStreamsAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => TinyhandSerializer.Deserialize<int>((Stream)null!, null, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await TinyhandSerializer.DeserializeAsync<int>(null!, null, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>(() => TinyhandSerializer.Serialize((Stream)null!, 1));
        await Assert.ThrowsAsync<ArgumentNullException>(() => TinyhandSerializer.SerializeAsync(null!, 1));
        foreach (var options in new[] { TinyhandSerializerOptions.Standard, Unrestricted })
        {
            var stream = new ForwardingStream([1, 2, 3], true, int.MaxValue) { Position = 5 };
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<int>(stream, options, TestContext.Current.CancellationToken));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<int>(new ForwardingStream([], true, 1), options, TestContext.Current.CancellationToken));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<int>(new ForwardingStream([], false, 1), options, TestContext.Current.CancellationToken));
        }
    }
}
