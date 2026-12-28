// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Text;
using Arc.Collections;
using Tinyhand;
using Tinyhand.IO;

namespace Arc.IO;

/// <summary>
/// Writes UTF-8 text and raw bytes without headers. The methods that create text use this type. To write binary data of Tinyhand, use <see cref="TinyhandWriter"/>.
/// </summary>
/// <remarks>
/// Dispose every writer that you create, on the same thread and before an <c>await</c>. Do not copy a writer, and pass it by reference.
/// </remarks>
public ref struct TinyhandRawWriter
{
    /// <summary>
    /// The bytes that are escaped in a quoted string.
    /// </summary>
    private static readonly SearchValues<byte> EscapedBytes = SearchValues.Create("\"\\\u0000\u0001\u0002\u0003\u0004\u0005\u0006\u0007\b\t\n\u000b\f\r\u000e\u000f\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\u001b\u001c\u001d\u001e\u001f"u8);

    /// <summary>
    /// Creates a writer that uses pooled memory. Dispose it after use.
    /// </summary>
    /// <param name="initialBufferSize">The initial size of the buffer, in bytes. More memory is rented if necessary.</param>
    /// <returns>The new writer.</returns>
    public static TinyhandRawWriter CreateFromBytePool(int initialBufferSize = TinyhandSerializer.InitialBufferSize)
        => new(BytePool.Default.Rent(initialBufferSize));

    private ByteBufferWriter writer;

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandRawWriter"/> struct that writes to a buffer writer. Call <see cref="Flush"/> after the last byte.
    /// </summary>
    /// <param name="writer">The buffer writer that receives the data.</param>
    public TinyhandRawWriter(IBufferWriter<byte> writer)
    {
        this.writer = new ByteBufferWriter(writer);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandRawWriter"/> struct that writes to your array first, and to pooled memory if the array is too small.
    /// </summary>
    /// <param name="initialBuffer">The array.</param>
    public TinyhandRawWriter(byte[] initialBuffer)
    {
        this.writer = new ByteBufferWriter(initialBuffer);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandRawWriter"/> struct that writes to a rented array first, and to more pooled memory if the array is too small.
    /// </summary>
    /// <param name="array">The rented array. The writer returns it to the pool.</param>
    public TinyhandRawWriter(BytePool.RentedArray array)
    {
        this.writer = new ByteBufferWriter(array);
    }

    /// <summary>
    /// Returns the buffers of the writer. Spans and memory of the writer are then not valid. It does not call <see cref="Flush"/>.
    /// </summary>
    public void Dispose()
    {
        this.writer.Dispose();
    }

    /// <summary>
    /// Gets a copy of the written data.
    /// </summary>
    /// <returns>A new array with the exact size.</returns>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public byte[] FlushAndGetArray()
        => this.writer.FlushAndGetArray();

    /// <summary>
    /// Gets the written data as pooled memory that you own. Do not write to the writer after this call, but dispose it.
    /// </summary>
    /// <returns>The data. It stays valid after the writer is disposed. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public BytePool.RentedMemory FlushAndGetRentMemory()
        => this.writer.FlushAndGetRentMemory();

    /// <summary>
    /// Gets the written data. It is not copied if it is in one buffer.
    /// </summary>
    /// <param name="span">The data. It is valid until the writer is used again or disposed.</param>
    /// <param name="isInitialBuffer"><see langword="true"/> if the data is in the initial buffer.</param>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public void FlushAndGetReadOnlySpan(out ReadOnlySpan<byte> span, out bool isInitialBuffer)
        => this.writer.FlushAndGetReadOnlySpan(out span, out isInitialBuffer);

    /// <summary>
    /// Commits the written data to the <see cref="IBufferWriter{T}"/> that the writer was created with. Call it after the last byte. Other writers do not need it.
    /// </summary>
    public void Flush()
        => this.writer.Flush();

    /// <summary>
    /// Gets memory to write to directly. Call <see cref="Advance(int)"/> after writing.
    /// </summary>
    /// <param name="length">The minimum size, in bytes.</param>
    /// <returns>The memory. It can be larger than requested.</returns>
    public Span<byte> GetSpan(int length)
        => this.writer.GetSpan(length);

    /// <summary>
    /// Adds bytes that were written to the memory of <see cref="GetSpan(int)"/>.
    /// </summary>
    /// <param name="count">The number of bytes.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative, or larger than the memory.</exception>
    public void Advance(int count)
        => this.writer.Advance(count);

    /// <summary>
    /// Makes sure that the next bytes can be written to one buffer.
    /// </summary>
    /// <param name="sizeHint">The number of bytes.</param>
    public void Ensure(int sizeHint)
        => this.writer.Ensure(sizeHint);

    /// <summary>
    /// Writes bytes as they are.
    /// </summary>
    /// <param name="span">The bytes.</param>
    public void WriteRaw(scoped ReadOnlySpan<byte> span)
        => this.writer.Write(span);

    /// <summary>
    /// Writes the content of a string in double quotation marks. Double quotation marks, backslashes, and control characters below U+0020 are escaped, but single quotation marks are not. The quotation marks around the string are not written.
    /// </summary>
    /// <param name="utf8">The UTF-8 text.</param>
    public void WriteEscapedUtf8(ReadOnlySpan<byte> utf8)
    {
        var from = 0;
        // for JIT Optimization, for-loop i < str.Length
        for (int i = 0; i < utf8.Length; i++)
        {
            var next = utf8.Slice(i).IndexOfAny(EscapedBytes);
            if (next < 0)
            {
                break;
            }

            i += next;
            byte escapeChar;
            switch (utf8[i])
            {
                case (byte)'"': // 0x22
                    escapeChar = (byte)'"';
                    break;
                case (byte)'\\': // 0x5C
                    escapeChar = (byte)'\\';
                    break;
                case (byte)'\b': // 0x08
                    escapeChar = (byte)'b';
                    break;
                case (byte)'\f': // 0xC
                    escapeChar = (byte)'f';
                    break;
                case (byte)'\n': // 0x0A
                    escapeChar = (byte)'n';
                    break;
                case (byte)'\r': // 0x0D
                    escapeChar = (byte)'r';
                    break;
                case (byte)'\t': // 0x09
                    escapeChar = (byte)'t';
                    break;

                default:
                    if (utf8[i] < 0x20)
                    {
                        this.WriteRaw(utf8.Slice(from, i - from));
                        from = i + 1;
                        var escaped = this.writer.GetSpan(6);
                        "\\u00"u8.CopyTo(escaped);
                        escaped[4] = "0123456789abcdef"u8[utf8[i] >> 4];
                        escaped[5] = "0123456789abcdef"u8[utf8[i] & 0xf];
                        this.writer.Advance(6);
                    }

                    continue;
            }

            this.WriteRaw(utf8.Slice(from, i - from));
            from = i + 1;
            this.WriteUInt8((byte)'\\');
            this.WriteUInt8(escapeChar);
        }

        if (from != utf8.Length)
        {
            this.WriteRaw(utf8.Slice(from, utf8.Length - from));
        }
    }

    /// <summary>
    /// Writes one byte.
    /// </summary>
    /// <param name="value">The byte.</param>
    public void WriteInt8(sbyte value)
    {
        Span<byte> span = this.writer.GetSpan(1);
        span[0] = unchecked((byte)value);
        this.writer.Advance(1);
    }

    /// <summary>
    /// Writes one byte.
    /// </summary>
    /// <param name="value">The byte.</param>
    public void WriteUInt8(byte value)
    {
        Span<byte> span = this.writer.GetSpan(1);
        span[0] = value;
        this.writer.Advance(1);
    }

    /// <summary>
    /// Writes a <see cref="short"/> as bytes, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteInt16(short value)
    {
        Span<byte> span = this.writer.GetSpan(2);
        WriteBigEndian(value, span);
        this.writer.Advance(2);
    }

    /// <summary>
    /// Writes a <see cref="ushort"/> as bytes, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt16(ushort value)
    {
        Span<byte> span = this.writer.GetSpan(2);
        WriteBigEndian(value, span);
        this.writer.Advance(2);
    }

    /// <summary>
    /// Writes an <see cref="int"/> as bytes, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteInt32(int value)
    {
        Span<byte> span = this.writer.GetSpan(4);
        WriteBigEndian(value, span);
        this.writer.Advance(4);
    }

    /// <summary>
    /// Writes a <see cref="uint"/> as bytes, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt32(uint value)
    {
        Span<byte> span = this.writer.GetSpan(4);
        WriteBigEndian(value, span);
        this.writer.Advance(4);
    }

    /// <summary>
    /// Writes a <see cref="long"/> as bytes, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteInt64(long value)
    {
        Span<byte> span = this.writer.GetSpan(8);
        WriteBigEndian(value, span);
        this.writer.Advance(8);
    }

    /// <summary>
    /// Writes a <see cref="ulong"/> as bytes, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt64(ulong value)
    {
        Span<byte> span = this.writer.GetSpan(8);
        WriteBigEndian(value, span);
        this.writer.Advance(8);
    }

    /// <summary>
    /// Writes a line feed (<c>\n</c>).
    /// </summary>
    public void WriteLineFeed() => this.WriteUInt8(0x0A);

    /// <summary>
    /// Writes an integer as decimal text.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>Always <see langword="true"/>: the text of every value is written.</returns>
    public bool TryWriteInt64Text(long value)
    {
        Span<byte> span = this.writer.GetSpan(20);
        var result = Utf8Formatter.TryFormat(value, span, out var written); // Always true: the span is long enough for every value.

        // TryFormat wrote directly into the writer buffer, so just commit it.
        this.writer.Advance(written);
        return result;
    }

    /// <summary>
    /// Writes an integer as decimal text.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>Always <see langword="true"/>: the text of every value is written.</returns>
    public bool TryWriteUInt64Text(ulong value)
    {
        Span<byte> span = this.writer.GetSpan(20);
        var result = Utf8Formatter.TryFormat(value, span, out var written); // Always true: the span is long enough for every value.

        // TryFormat wrote directly into the writer buffer, so just commit it.
        this.writer.Advance(written);
        return result;
    }

    /// <summary>
    /// Writes a floating-point number as text that Tinyhand can read. NaN and infinity are written as <c>double.NaN</c>, <c>double.PositiveInfinity</c>, and <c>double.NegativeInfinity</c>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>Always <see langword="true"/>: the text of every value is written.</returns>
    /// <remarks>
    /// A whole number can be written without a decimal point or an exponent (<c>1</c>). Tinyhand reads such text as an integer.
    /// </remarks>
    public bool TryWriteSingleText(float value)
    {
        if (float.IsNaN(value))
        {
            this.WriteRaw(TinyhandConstants.DoubleNaNSpan);
            return true;
        }
        else if (float.IsPositiveInfinity(value))
        {
            this.WriteRaw(TinyhandConstants.DoublePositiveInfinitySpan);
            return true;
        }
        else if (float.IsNegativeInfinity(value))
        {
            this.WriteRaw(TinyhandConstants.DoubleNegativeInfinitySpan);
            return true;
        }
        else if (value == 0 && float.IsNegative(value))
        {// "-0" would be read back as the integer 0.
            this.WriteRaw(TinyhandConstants.NegativeZeroSpan);
            return true;
        }

        Span<byte> span = this.writer.GetSpan(32);
        var result = Utf8Formatter.TryFormat(value, span, out var written); // Always true: the span is long enough for every value.

        // TryFormat wrote directly into the writer buffer, so just commit it.
        this.writer.Advance(written);
        return result;
    }

    /// <summary>
    /// Writes a floating-point number as text that Tinyhand can read. NaN and infinity are written as <c>double.NaN</c>, <c>double.PositiveInfinity</c>, and <c>double.NegativeInfinity</c>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>Always <see langword="true"/>: the text of every value is written.</returns>
    /// <remarks>
    /// A whole number can be written without a decimal point or an exponent (<c>1</c>). Tinyhand reads such text as an integer.
    /// </remarks>
    public bool TryWriteDoubleText(double value)
    {
        if (double.IsNaN(value))
        {
            this.WriteRaw(TinyhandConstants.DoubleNaNSpan);
            return true;
        }
        else if (double.IsPositiveInfinity(value))
        {
            this.WriteRaw(TinyhandConstants.DoublePositiveInfinitySpan);
            return true;
        }
        else if (double.IsNegativeInfinity(value))
        {
            this.WriteRaw(TinyhandConstants.DoubleNegativeInfinitySpan);
            return true;
        }
        else if (value == 0 && double.IsNegative(value))
        {// "-0" would be read back as the integer 0.
            this.WriteRaw(TinyhandConstants.NegativeZeroSpan);
            return true;
        }

        Span<byte> span = this.writer.GetSpan(32);
        var result = Utf8Formatter.TryFormat(value, span, out var written); // Always true: the span is long enough for every value.

        // TryFormat wrote directly into the writer buffer, so just commit it.
        this.writer.Advance(written);
        return result;
    }

    /// <summary>
    /// Writes an integer as a MessagePack value with a fixed size of 5 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteMessagePackInt32(int value)
    {
        Span<byte> span = this.writer.GetSpan(5);
        span[0] = 0xd2;
        WriteBigEndian(value, span.Slice(1));
        this.writer.Advance(5);
    }

    internal static TinyhandRawWriter CreateFromThreadStaticBuffer()
        => new() { writer = ByteBufferWriter.CreateFromThreadStaticBuffer() };

    private static void WriteBigEndian(short value, Span<byte> span) => WriteBigEndian(unchecked((ushort)value), span);

    private static void WriteBigEndian(int value, Span<byte> span) => WriteBigEndian(unchecked((uint)value), span);

    private static void WriteBigEndian(long value, Span<byte> span) => WriteBigEndian(unchecked((ulong)value), span);

    private static void WriteBigEndian(ushort value, Span<byte> span)
    {
        unchecked
        {
            // Write to highest index first so the JIT skips bounds checks on subsequent writes.
            span[1] = (byte)value;
            span[0] = (byte)(value >> 8);
        }
    }

    private static void WriteBigEndian(uint value, Span<byte> span)
    {
        unchecked
        {
            // Write to highest index first so the JIT skips bounds checks on subsequent writes.
            span[3] = (byte)value;
            span[2] = (byte)(value >> 8);
            span[1] = (byte)(value >> 16);
            span[0] = (byte)(value >> 24);
        }
    }

    private static void WriteBigEndian(ulong value, Span<byte> span)
    {
        unchecked
        {
            // Write to highest index first so the JIT skips bounds checks on subsequent writes.
            span[7] = (byte)value;
            span[6] = (byte)(value >> 8);
            span[5] = (byte)(value >> 16);
            span[4] = (byte)(value >> 24);
            span[3] = (byte)(value >> 32);
            span[2] = (byte)(value >> 40);
            span[1] = (byte)(value >> 48);
            span[0] = (byte)(value >> 56);
        }
    }
}
