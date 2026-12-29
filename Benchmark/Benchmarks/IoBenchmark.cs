// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using BenchmarkDotNet.Attributes;
using Tinyhand.IO;

namespace Benchmark;

[Config(typeof(BenchmarkConfig))]
public class IoBenchmark
{
    private const int Count = 16_384;
    private readonly byte[] buffer = new byte[Count * 9];
    private readonly byte[] bytes = new byte[Count];
    private readonly byte[] fixints = new byte[Count];
    private readonly byte[] mixed = new byte[Count * 5];
    private readonly byte[] full = new byte[Count * 5];
    private readonly byte[] unsigned = new byte[Count * 9];
    private readonly string ascii = new('a', 256);
    private readonly string japanese = new('日', 128);

    // Strings of 4 kinds: ASCII text of 40 and 100 characters, a Japanese sentence, and a French sentence (ASCII with a few other characters).
    private readonly string[] texts =
    [
        new('a', 40),
        new('b', 100),
        "これは日本語のテキストです。Tinyhand を使用しています。",
        "Voilà une phrase en français, avec des caractères accentués.",
    ];

    private readonly byte[][] encodedTexts = new byte[4][];

    [GlobalSetup]
    public void Setup()
    {
        for (var i = 0; i < this.texts.Length; i++)
        {
            var textWriter = new TinyhandWriter(new byte[1024]);
            textWriter.Write(this.texts[i]);
            this.encodedTexts[i] = textWriter.FlushAndGetArray();
            textWriter.Dispose();
        }

        var random = new Random(523);
        random.NextBytes(this.bytes);
        var smallWriter = new TinyhandWriter(this.fixints);
        var mixedWriter = new TinyhandWriter(this.mixed);
        var fullWriter = new TinyhandWriter(this.full);
        var unsignedWriter = new TinyhandWriter(this.unsigned);
        for (var i = 0; i < Count; i++)
        {
            var value = random.Next(6) switch
            {
                0 => random.Next(-32, 128),
                1 => random.Next(128, 256),
                2 => random.Next(256, 65536),
                3 => random.Next(-32768, -32),
                4 => random.Next(),
                _ => -random.Next(),
            };
            smallWriter.Write(random.Next(-32, 128));
            mixedWriter.Write(value);
            fullWriter.Write(random.Next(int.MinValue, int.MaxValue));
            unsignedWriter.Write((ulong)Math.Abs(value));
        }
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public long WriteBytes()
    {
        var writer = new TinyhandWriter(this.buffer);
        foreach (var value in this.bytes)
        {
            writer.Write(value);
        }

        return writer.Written;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public long ReadFixints() => ReadIntegers(this.fixints);

    [Benchmark(OperationsPerInvoke = Count)]
    public long ReadMixed() => ReadIntegers(this.mixed);

    [Benchmark(OperationsPerInvoke = Count)]
    public long ReadFullWidth() => ReadIntegers(this.full);

    [Benchmark(OperationsPerInvoke = Count)]
    public ulong TryReadUnsigned()
    {
        var reader = new TinyhandReader(this.unsigned);
        ulong sum = 0;
        for (var i = 0; i < Count; i++)
        {
            if (reader.TryReadUInt64(out var value))
            {
                sum += value;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int SkipMixed()
    {
        var reader = new TinyhandReader(this.mixed);
        for (var i = 0; i < Count; i++)
        {
            reader.Skip();
        }

        return reader.Consumed;
    }

    [Benchmark]
    public long WriteAscii() => this.WriteString(this.ascii);

    [Benchmark]
    public long WriteJapanese() => this.WriteString(this.japanese);

    [Benchmark]
    public long WriteFrench() => this.WriteString(this.texts[3]);

    [Benchmark]
    public string? ReadAscii40() => this.ReadString(0);

    [Benchmark]
    public string? ReadAscii100() => this.ReadString(1);

    [Benchmark]
    public string? ReadJapanese() => this.ReadString(2);

    [Benchmark]
    public string? ReadFrench() => this.ReadString(3);

    private static long ReadIntegers(byte[] data)
    {
        var reader = new TinyhandReader(data);
        long sum = 0;
        for (var i = 0; i < Count; i++)
        {
            sum += reader.ReadInt32();
        }

        return sum;
    }

    private string? ReadString(int index)
    {
        var reader = new TinyhandReader(this.encodedTexts[index]);
        return reader.ReadString();
    }

    private long WriteString(string value)
    {
        var writer = new TinyhandWriter(this.buffer);
        writer.Write(value);
        return writer.Written;
    }
}
