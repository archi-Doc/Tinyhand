// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Arc.IO;
using MessagePack.LZ4;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

public class Lz4BoundaryTest
{
    private unsafe delegate int Decoder(byte* input, int inputLength, byte* output, int outputLength);

    private unsafe delegate int Encoder(uint* hashTable, byte* input, byte* output, int inputLength, int outputLimit);

    private unsafe delegate int Encoder64k(ushort* hashTable, byte* input, byte* output, int inputLength, int outputLimit);

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public unsafe void ShortMatchNearOutputEndDoesNotOverwriteGuardBytes(int bits)
    {
        var decode = typeof(LZ4Codec).GetMethod($"LZ4_uncompress_{bits}", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Decoder>();
        byte[] input = [0x10, (byte)'x', 1, 0, 0x50, 1, 2, 3, 4, 5];
        const int outputLength = 10;
        // Keep the guard inside the actual allocation so a regression cannot corrupt the test process.
        var output = new byte[outputLength + 16];
        Array.Fill(output, (byte)0xcc);
        fixed (byte* source = input)
        {
            fixed (byte* target = output)
            {
                Assert.Equal(input.Length, decode(source, input.Length, target, outputLength));
            }
        }

        Assert.Equal(new byte[] { (byte)'x', (byte)'x', (byte)'x', (byte)'x', (byte)'x', 1, 2, 3, 4, 5 }, output.AsSpan(0, outputLength).ToArray());
        foreach (var value in output.AsSpan(outputLength))
        {
            Assert.Equal((byte)0xcc, value);
        }
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public unsafe void BothDecoderImplementationsRespectInputBoundaries(int bits)
    {
        // Exercise both implementations even on a 64-bit test host.
        var decode = typeof(LZ4Codec).GetMethod($"LZ4_uncompress_{bits}", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Decoder>();
        foreach (var size in new[] { 1, 15, 256, 4096, 65536 })
        {
            foreach (var random in new[] { false, true })
            {
                var input = new byte[size];
                if (random)
                {
                    new Random(size).NextBytes(input);
                }

                var compressed = new byte[LZ4Codec.MaximumOutputLength(size)];
                var length = LZ4Codec.Encode(input, compressed);
                var output = new byte[size];
                fixed (byte* source = compressed)
                {
                    fixed (byte* target = output)
                    {
                        Assert.Equal(length, decode(source, length, target, size));
                        Assert.Equal(input, output);
                        foreach (var prefix in new[] { 0, 1, length / 2, length - 1 })
                        {
                            Assert.True(decode(source, prefix, target, size) <= 0);
                        }
                    }
                }
            }
        }

        byte[] malformed = [0x10, (byte)'x', 0, 0, 0x50, 1, 2, 3, 4, 5];
        fixed (byte* source = malformed)
        {
            fixed (byte* target = new byte[10])
            {
                Assert.True(decode(source, malformed.Length, target, 10) < 0);
            }
        }
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public unsafe void BothEncoderImplementationsFollowTheFormat(int bits)
    {
        var encode = typeof(LZ4Codec).GetMethod($"LZ4_compressCtx_{bits}", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Encoder>();
        var encode64k = typeof(LZ4Codec).GetMethod($"LZ4_compress64kCtx_{bits}", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Encoder64k>();
        var decode = typeof(LZ4Codec).GetMethod($"LZ4_uncompress_{bits}", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Decoder>();
        foreach (var input in Runs())
        {
            Check(input, false);
            if (input.Length <= 65_536)
            {
                Check(input, true);
            }
        }

        // Nothing is returned if the limit of the output is too small (a margin of some bytes is required), and the limit is respected otherwise.
        var limited = Runs().First().AsSpan(0, 3_000).ToArray();
        foreach (var small in new[] { false, true })
        {
            var size = Encode(limited, small, LZ4Codec.MaximumOutputLength(limited.Length)).Length;
            for (var limit = 0; limit < size + 20; limit++)
            {
                var encoded = Encode(limited, small, limit);
                Assert.True(encoded.Length == 0 ? limit < size + 8 : (encoded.Length == size && size <= limit));
            }
        }

        void Check(byte[] input, bool small)
        {
            var encoded = Encode(input, small, LZ4Codec.MaximumOutputLength(input.Length));
            Assert.NotEmpty(encoded);
            var output = new byte[input.Length];
            Assert.True(TryDecodeReference(encoded, output));
            Assert.True(input.AsSpan().SequenceEqual(output));
            if (input.Length > 0)
            {
                output.AsSpan().Clear();
                fixed (byte* source = encoded, target = output)
                {
                    Assert.Equal(encoded.Length, decode(source, encoded.Length, target, output.Length));
                }

                Assert.True(input.AsSpan().SequenceEqual(output));
            }
        }

        byte[] Encode(byte[] input, bool small, int limit)
        {
            const int Guard = 32;
            var source = new byte[input.Length + 1]; // A pointer to an empty array would be null.
            input.CopyTo(source, 0);
            var output = new byte[LZ4Codec.MaximumOutputLength(input.Length) + Guard];
            output.AsSpan().Fill(0xcc);
            int length;
            fixed (byte* sourcePointer = source, outputPointer = output)
            {
                if (small)
                {
                    fixed (ushort* table = new ushort[1 << 16])
                    {
                        length = encode64k(table, sourcePointer, outputPointer, input.Length, limit);
                    }
                }
                else
                {
                    fixed (uint* table = new uint[1 << 16])
                    {
                        length = encode(table, sourcePointer, outputPointer, input.Length, limit);
                    }
                }
            }

            Assert.True(output.AsSpan(output.Length - Guard).IndexOfAnyExcept((byte)0xcc) < 0);
            return output.AsSpan(0, length).ToArray();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public void ExtensionLengthMustMatchTheBlockLengthMetadata(byte extensionLength)
    {
        // [Ext8(Lz4BlockArray, 1), bin(0x10, 42)] contains one length byte.
        byte[] message = [0x92, 0xc7, extensionLength, 98, 1, 0xc4, 2, 0x10, 42];
        Assert.False(TinyhandSerializer.TryDeserialize<int>(message, out _, TinyhandSerializerOptions.Lz4));
        message[2] = 1;
        Assert.Equal(42, TinyhandSerializer.Deserialize<int>(message, TinyhandSerializerOptions.Lz4));
    }

    [Fact]
    public void RawDataIsSplitIntoBlocksOfTheDefaultSize()
    {
        // The strings are written to another writer first and copied as raw data. A large block would be rejected by a receiver that limits the size of binary data.
        var random = new Random(1);
        var strings = Enumerable.Range(0, 8).Select(_ => string.Create(60_000, random, static (span, x) =>
        {
            foreach (ref var c in span)
            {
                c = (char)x.Next(33, 127);
            }
        })).ToArray();

        var bytes = TinyhandSerializer.Serialize(strings.Where(static x => x.Length > 0), TinyhandSerializerOptions.Lz4);
        var lengths = ReadBlockLengths(bytes);
        Assert.Equal(TinyhandSerializer.Serialize(strings).Length, lengths.Sum());
        Assert.All(lengths, static x => Assert.InRange(x, 1, ByteSequence.DefaultVaultSize));

        var limits = TinyhandDeserializationLimits.UntrustedData with { MaximumBinaryBytes = 40_000 };
        Assert.Equal(strings, TinyhandSerializer.Deserialize<string[]>(bytes, TinyhandSerializerOptions.Lz4 with { Security = TinyhandSecurity.UntrustedData.WithLimits(limits) }));
    }

    [Fact]
    public void MaximumOutputLengthDoesNotOverflow()
    {
        Assert.Equal(16, LZ4Codec.MaximumOutputLength(0));
        Assert.InRange(LZ4Codec.MaximumOutputLength(Array.MaxLength / 256 * 254), Array.MaxLength / 256 * 254, int.MaxValue);
        Assert.Throws<OverflowException>(() => LZ4Codec.MaximumOutputLength(Array.MaxLength));
        Assert.Throws<OverflowException>(() => LZ4Codec.MaximumOutputLength(int.MaxValue));
    }

    [Fact]
    public void ZeroMatchOffsetIsRejected()
    {
        byte[] input = [0x10, (byte)'x', 0, 0, 0x50, 1, 2, 3, 4, 5];
        Assert.Throws<LZ4Exception>(() => LZ4Codec.Decode(input, new byte[10]));
    }

    [Fact]
    public void TruncatedLiteralDoesNotCopyBytesOutsideTheInputSpan()
    {
        byte[] input = [0x50, 1, 2, 3, 4, 5];
        var output = new byte[5];
        Assert.Throws<LZ4Exception>(() => LZ4Codec.Decode(input.AsSpan(0, 1), output));
        Assert.Equal(new byte[5], output);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(256)]
    [InlineData(4096)]
    public void EveryTruncatedPrefixIsRejected(int length)
    {
        var input = new byte[length];
        new Random(length).NextBytes(input);
        var compressed = new byte[LZ4Codec.MaximumOutputLength(length)];
        var size = LZ4Codec.Encode(input, compressed);
        var output = new byte[length];
        Assert.Equal(length, LZ4Codec.Decode(compressed.AsSpan(0, size), output));
        Assert.Equal(input, output);
        for (var prefix = 0; prefix < size; prefix++)
        {
            Assert.Throws<LZ4Exception>(() => LZ4Codec.Decode(compressed.AsSpan(0, prefix), output));
        }
    }

    private static List<int> ReadBlockLengths(byte[] bytes)
    {
        // [Ext(98: int, int, ...), bin, bin, ...]
        var reader = new TinyhandReader(bytes);
        var count = reader.ReadArrayHeader() - 1;
        Assert.Equal(98, reader.ReadExtensionFormatHeader().TypeCode);
        var lengths = new List<int>(count);
        for (var i = 0; i < count; i++)
        {
            lengths.Add(reader.ReadInt32());
        }

        return lengths;
    }

    [Theory]
    [InlineData(new byte[] { 0xf0, 255 })]
    [InlineData(new byte[] { 0x10, 1 })]
    [InlineData(new byte[] { 0x1f, 1, 1, 0, 255 })]
    public void IncompleteLengthOrOffsetIsRejected(byte[] input)
        => Assert.Throws<LZ4Exception>(() => LZ4Codec.Decode(input, new byte[1024]));

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public unsafe void BoundedMalformedCorpusRespectsCanariesAndDeclaredInput(int bits)
    {
        var decode = typeof(LZ4Codec).GetMethod($"LZ4_uncompress_{bits}", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Decoder>();
        // Both logical spans are surrounded by actual allocated memory. This bounds the maximum
        // ushort back-reference and the length extensions possible in this small corpus.
        const int padding = 128 * 1024;
        var firstSource = new byte[(padding * 2) + 1024];
        var secondSource = new byte[firstSource.Length];
        var firstOutput = new byte[(padding * 2) + 256];
        var secondOutput = new byte[firstOutput.Length];
        firstSource.AsSpan().Fill(0x11);
        secondSource.AsSpan().Fill(0xee);

        foreach (var (input, outputLength) in MalformedCorpus())
        {
            firstSource.AsSpan(padding, 1024).Fill(0x11);
            secondSource.AsSpan(padding, 1024).Fill(0xee);
            input.CopyTo(firstSource, padding);
            input.CopyTo(secondSource, padding);
            firstOutput.AsSpan().Fill(0xcc);
            secondOutput.AsSpan().Fill(0xcc);
            int firstResult;
            int secondResult;
            fixed (byte* firstInput = firstSource, secondInput = secondSource, firstTarget = firstOutput, secondTarget = secondOutput)
            {
                firstResult = decode(firstInput + padding, input.Length, firstTarget + padding, outputLength);
                secondResult = decode(secondInput + padding, input.Length, secondTarget + padding, outputLength);
            }

            Assert.True(firstOutput.AsSpan(0, padding).IndexOfAnyExcept((byte)0xcc) < 0);
            Assert.True(firstOutput.AsSpan(padding + outputLength).IndexOfAnyExcept((byte)0xcc) < 0);
            Assert.True(secondOutput.AsSpan(0, padding).IndexOfAnyExcept((byte)0xcc) < 0);
            Assert.True(secondOutput.AsSpan(padding + outputLength).IndexOfAnyExcept((byte)0xcc) < 0);
            // Changing only bytes outside the declared source span must not affect decoding.
            Assert.Equal(firstResult, secondResult);
            Assert.Equal(firstOutput.AsSpan(padding, outputLength).ToArray(), secondOutput.AsSpan(padding, outputLength).ToArray());
            if (firstResult == input.Length)
            {
                var expected = new byte[outputLength];
                Assert.True(TryDecodeReference(input, expected));
                Assert.Equal(expected, firstOutput.AsSpan(padding, outputLength).ToArray());
            }
        }
    }

    /// <summary>
    /// Literals and matches whose lengths are around every boundary of the length encoding (15, 15 + 255, 15 + 510, ...).
    /// </summary>
    private static IEnumerable<byte[]> Runs()
    {
        int[] literals = [0, 1, 14, 15, 16, 269, 270, 271, 524, 525, 526];
        int[] matches = [4, 5, 18, 19, 20, 273, 274, 275, 528, 529, 783, 784];
        var random = new Random(0x4c5a34);
        foreach (var distance in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 1_000, 65_535, 65_536, 70_000 })
        {
            var data = new List<byte>();
            AddRandom(data, Math.Max(distance, 16));
            foreach (var match in matches)
            {
                foreach (var literal in literals)
                {
                    AddRandom(data, literal);
                    for (var i = 0; i < match; i++)
                    {
                        data.Add(data[^distance]);
                    }
                }
            }

            AddRandom(data, 20);
            var array = data.ToArray();
            yield return array;
            if (array.Length > 65_536)
            {
                yield return array[^65_536..];
            }
        }

        // The end of the data after a match and after literals.
        var text = new byte[600];
        for (var length = 0; length <= text.Length; length += length < 40 ? 1 : 37)
        {
            yield return text[..length];
            var noise = new byte[length];
            random.NextBytes(noise);
            yield return noise;
            yield return [.. noise, .. noise];
            yield return [.. noise, .. text[..length]];
        }

        void AddRandom(List<byte> data, int count)
        {
            for (var i = 0; i < count; i++)
            {
                data.Add((byte)random.Next(256));
            }
        }
    }

    private static IEnumerable<(byte[] Input, int OutputLength)> MalformedCorpus()
    {
        foreach (var size in new[] { 1, 16, 64, 256 })
        {
            foreach (var random in new[] { false, true })
            {
                var plain = new byte[size];
                if (random)
                {
                    new Random(size).NextBytes(plain);
                }

                var buffer = new byte[LZ4Codec.MaximumOutputLength(size)];
                var length = LZ4Codec.Encode(plain, buffer);
                var encoded = buffer.AsSpan(0, length).ToArray();
                yield return (encoded, size);
                for (var position = 0; position < length; position += Math.Max(1, length / 8))
                {
                    foreach (var replacement in new byte[] { 0, 0xff, 0xf0 })
                    {
                        var mutated = (byte[])encoded.Clone();
                        mutated[position] = replacement;
                        yield return (mutated, size);
                    }
                }
            }
        }

        var generator = new Random(0x54696e79);
        for (var i = 0; i < 256; i++)
        {
            var input = new byte[generator.Next(1, 65)];
            generator.NextBytes(input);
            yield return (input, generator.Next(1, 257));
        }
    }

    private static bool TryDecodeReference(ReadOnlySpan<byte> input, Span<byte> output)
    {
        var source = 0;
        var written = 0;
        while (source < input.Length)
        {
            var token = input[source++];
            if (!TryReadLength(input, ref source, token >> 4, out var literals) || literals > input.Length - source || literals > output.Length - written)
            {
                return false;
            }

            input.Slice(source, literals).CopyTo(output.Slice(written));
            source += literals;
            written += literals;
            if (source == input.Length)
            {
                return written == output.Length;
            }

            if (input.Length - source < 2)
            {
                return false;
            }

            var offset = input[source] | (input[source + 1] << 8);
            source += 2;
            if (offset == 0 || offset > written || !TryReadLength(input, ref source, token & 0xf, out var match) || match + 4 > output.Length - written)
            {
                return false;
            }

            for (var i = 0; i < match + 4; i++)
            {
                output[written] = output[written - offset];
                written++;
            }
        }

        return false;
    }

    private static bool TryReadLength(ReadOnlySpan<byte> input, ref int source, int initial, out int length)
    {
        length = initial;
        if (initial != 15)
        {
            return true;
        }

        while (source < input.Length)
        {
            var next = input[source++];
            length += next;
            if (next != 255)
            {
                return true;
            }
        }

        return false;
    }
}
