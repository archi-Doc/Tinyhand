// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.Unicode;
using Arc;
using Arc.Collections;
using Arc.IO;
using Tinyhand.Formatters;

#pragma warning disable SA1124

namespace Tinyhand.IO;

/// <summary>
/// Writes values as binary data. Use it in custom serialization code, or to create data without a model type.
/// </summary>
/// <remarks>
/// Each method writes one value. After an array header or a map header, write exactly the announced number of elements, or of keys and values.<br/>
/// Dispose every writer that you create, on the same thread and before an <c>await</c>. Do not copy a writer, and pass it by reference.
/// Do not dispose a writer that is passed to your method.<br/>
/// <c>new TinyhandWriter()</c> is also a valid writer, which uses pooled memory.
/// </remarks>
/// <example>
/// <code>
/// var writer = TinyhandWriter.CreateFromBytePool();
/// try
/// {
///     writer.WriteArrayHeader(2);
///     writer.Write(1);
///     writer.Write("Ada");
///     byte[] bytes = writer.FlushAndGetArray();
/// }
/// finally
/// {
///     writer.Dispose();
/// }
/// </code>
/// </example>
public ref struct TinyhandWriter
{
    /// <summary>
    /// The default value of <see cref="Level"/>. Members with a higher <see cref="KeyAttribute.Level"/> are not written.
    /// </summary>
    public const int DefaultLevel = 0x0100_0000;

    /// <summary>
    /// A common level for <see cref="TinyhandSerializer.SerializeSignature{T}(T, int)"/>. The library itself does not use it.
    /// </summary>
    public const int DefaultSignatureLevel = 0x0000_1000;

    // The formats of integers and headers are selected with a table instead of branches, based on MessagePackPrimitives of MessagePack for C# (https://github.com/Cysharp/MessagePack-CSharp).
    // The index is the number of leading zeros. An entry consists of the shift that moves the value next to the code (bits 0 to 7), the code (bits 8 to 15), and the length including the code (bits 16 to 23).
    // The shift is for 64-bit values. The same entries are used for 32-bit values, because the shift operator of C# then uses only the lower 5 bits (56, 48, 32 -> 24, 16, 0).
    private const int FormatStoreLength = 5; // The number of bytes that are stored for a 32-bit value, also if the value is shorter.
    private const int FormatStoreLength64 = 9; // The number of bytes that are stored for a 64-bit value, also if the value is shorter.
    private const int LongMixedTextLength = 64; // The number of remaining characters from which text of several kinds of characters is left to the encoder of the runtime.
    private const int MaxShortStringLength = 65536; // The number of characters up to which a string is encoded here. Longer strings are left to the encoder of the runtime: the loops of this type were measured up to a few thousand characters.
    private const uint Format8 = (2u << 16) | 56;
    private const uint Format16 = (3u << 16) | 48;
    private const uint Format32 = (5u << 16) | 32;
    private const uint Format64 = 9u << 16;
    private const uint U8 = Format8 | ((uint)MessagePackCode.UInt8 << 8);
    private const uint U16 = Format16 | ((uint)MessagePackCode.UInt16 << 8);
    private const uint U32 = Format32 | ((uint)MessagePackCode.UInt32 << 8);
    private const uint U64 = Format64 | ((uint)MessagePackCode.UInt64 << 8);
    private const uint I8 = Format8 | ((uint)MessagePackCode.Int8 << 8);
    private const uint I16 = Format16 | ((uint)MessagePackCode.Int16 << 8);
    private const uint I32 = Format32 | ((uint)MessagePackCode.Int32 << 8);
    private const uint I64 = Format64 | ((uint)MessagePackCode.Int64 << 8);
    private const uint A16 = Format16 | ((uint)MessagePackCode.Array16 << 8);
    private const uint A32 = Format32 | ((uint)MessagePackCode.Array32 << 8);
    private const uint M16 = Format16 | ((uint)MessagePackCode.Map16 << 8);
    private const uint M32 = Format32 | ((uint)MessagePackCode.Map32 << 8);
    private const uint B16 = Format16 | ((uint)MessagePackCode.Bin16 << 8);
    private const uint B32 = Format32 | ((uint)MessagePackCode.Bin32 << 8);
    private const uint S8 = Format8 | ((uint)MessagePackCode.Str8 << 8);
    private const uint S16 = Format16 | ((uint)MessagePackCode.Str16 << 8);
    private const uint S32 = Format32 | ((uint)MessagePackCode.Str32 << 8);

    // The type code of an extension follows the length, so the header is one byte longer.
    private const uint E8 = Format8 + (1u << 16) + ((uint)MessagePackCode.Ext8 << 8);
    private const uint E16 = Format16 + (1u << 16) + ((uint)MessagePackCode.Ext16 << 8);
    private const uint E32 = Format32 + (1u << 16) + ((uint)MessagePackCode.Ext32 << 8);

    /// <summary>
    /// Creates a writer that uses pooled memory. Dispose it after use.
    /// </summary>
    /// <param name="initialBufferSize">The initial size of the buffer, in bytes. More memory is rented if necessary.</param>
    /// <returns>The new writer.</returns>
    public static TinyhandWriter CreateFromBytePool(int initialBufferSize = TinyhandSerializer.InitialBufferSize)
        => new(BytePool.Default.Rent(initialBufferSize));

    /// <summary>
    /// Creates a writer that uses the buffer of the current thread. This is the fastest way to write small data. Dispose the writer on the same thread, and before an <c>await</c>.
    /// </summary>
    /// <returns>The new writer. If the buffer is already in use, the writer uses pooled memory.</returns>
    public static TinyhandWriter CreateFromThreadStaticBuffer()
        => new() { writer = ByteBufferWriter.CreateFromThreadStaticBuffer() };

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandWriter"/> struct that writes to a buffer writer. Call <see cref="Flush"/> after the last value.
    /// </summary>
    /// <param name="writer">The buffer writer that receives the data.</param>
    public TinyhandWriter(IBufferWriter<byte> writer)
    {
        this.writer = new ByteBufferWriter(writer);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandWriter"/> struct that writes to your array first, and to pooled memory if the array is too small.
    /// </summary>
    /// <param name="initialBuffer">The array.</param>
    public TinyhandWriter(byte[] initialBuffer)
    {
        this.writer = new ByteBufferWriter(initialBuffer);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandWriter"/> struct that writes to a rented array first, and to more pooled memory if the array is too small.
    /// </summary>
    /// <param name="array">The rented array. The writer returns it to the pool.</param>
    public TinyhandWriter(BytePool.RentedArray array)
    {
        this.writer = new ByteBufferWriter(array);
    }

    /// <summary>
    /// Returns the buffers of the writer. Spans, memory, and sequences of the writer are then not valid. It does not call <see cref="Flush"/>.
    /// </summary>
    public void Dispose()
    {
        this.writer.Dispose();
    }

    #region FieldAndProperty

    private ByteBufferWriter writer;
    private int levelOffset; // Relative to DefaultLevel, so that the level is also correct if no constructor was called.

    /// <summary>
    /// Gets or sets the level of the data. Members with a higher <see cref="KeyAttribute.Level"/> are not written. The default is <see cref="DefaultLevel"/>.
    /// </summary>
    public int Level
    {
        readonly get => unchecked(DefaultLevel + this.levelOffset);
        set => this.levelOffset = unchecked(value - DefaultLevel);
    }

    /// <summary>
    /// Gets the number of bytes that have been written.
    /// </summary>
    public long Written => this.writer.Written;

    // Debug: a span of constants (except bytes) allocates 72 bytes with every access if the code is not optimized, so the tables are arrays. The tests check that nothing is allocated.
    // Release: the span is a constant address, which is faster than an array.
    // Index: the number of leading zeros as a 64-bit value; for a negative value 64 + the number of leading zeros of ~value.
    // Values that fit in one byte are written before the table is used, so their entries are only placeholders.
#if DEBUG
    private static readonly uint[] IntegerFormats =
#else
    private static ReadOnlySpan<uint> IntegerFormats =>
#endif
    [
        U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, // 0 to 31: 33 to 64 bits
        U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64, U64,
        U32, U32, U32, U32, U32, U32, U32, U32, U32, U32, U32, U32, U32, U32, U32, U32, // 32 to 47: 17 to 32 bits
        U16, U16, U16, U16, U16, U16, U16, U16, // 48 to 55: 9 to 16 bits
        U8, U8, U8, U8, U8, U8, U8, U8, U8, // 56 to 64: 0 to 8 bits
        I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, // 65 to 96: 32 to 63 bits
        I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64, I64,
        I32, I32, I32, I32, I32, I32, I32, I32, I32, I32, I32, I32, I32, I32, I32, I32, // 97 to 112: 16 to 31 bits
        I16, I16, I16, I16, I16, I16, I16, I16, // 113 to 120: 8 to 15 bits
        I8, I8, I8, I8, I8, I8, I8, I8, // 121 to 128: 0 to 7 bits
    ];

    // Index: the number of leading zeros as a 32-bit value. 0 to 15: 17 to 32 bits, 16 to 23: 9 to 16 bits, 24 to 32: 0 to 8 bits.
#if DEBUG
    private static readonly uint[] ArrayHeaderFormats =
#else
    private static ReadOnlySpan<uint> ArrayHeaderFormats =>
#endif
    [
        A32, A32, A32, A32, A32, A32, A32, A32, A32, A32, A32, A32, A32, A32, A32, A32,
        A16, A16, A16, A16, A16, A16, A16, A16,
        A16, A16, A16, A16, A16, A16, A16, A16, A16,
    ];

#if DEBUG
    private static readonly uint[] MapHeaderFormats =
#else
    private static ReadOnlySpan<uint> MapHeaderFormats =>
#endif
    [
        M32, M32, M32, M32, M32, M32, M32, M32, M32, M32, M32, M32, M32, M32, M32, M32,
        M16, M16, M16, M16, M16, M16, M16, M16,
        M16, M16, M16, M16, M16, M16, M16, M16, M16,
    ];

#if DEBUG
    private static readonly uint[] StringHeaderFormats =
#else
    private static ReadOnlySpan<uint> StringHeaderFormats =>
#endif
    [
        S32, S32, S32, S32, S32, S32, S32, S32, S32, S32, S32, S32, S32, S32, S32, S32,
        S16, S16, S16, S16, S16, S16, S16, S16,
        S8, S8, S8, S8, S8, S8, S8, S8, S8,
    ];

#if DEBUG
    private static readonly uint[] ExtensionHeaderFormats =
#else
    private static ReadOnlySpan<uint> ExtensionHeaderFormats =>
#endif
    [
        E32, E32, E32, E32, E32, E32, E32, E32, E32, E32, E32, E32, E32, E32, E32, E32,
        E16, E16, E16, E16, E16, E16, E16, E16,
        E8, E8, E8, E8, E8, E8, E8, E8, E8,
    ];

    #endregion

    /// <summary>
    /// Creates a writer with the same <see cref="Level"/> that writes to a buffer writer.
    /// </summary>
    /// <param name="writer">The buffer writer that receives the data.</param>
    /// <returns>The new writer.</returns>
    public TinyhandWriter CreateWithSameSettings(IBufferWriter<byte> writer) => new TinyhandWriter(writer)
    {
        Level = this.Level,
    };

    /// <summary>
    /// Creates a writer with the same <see cref="Level"/> that writes to your array first, and to pooled memory if the array is too small.
    /// </summary>
    /// <param name="initialBuffer">The array.</param>
    /// <returns>The new writer.</returns>
    public TinyhandWriter CreateWithSameSettings(byte[] initialBuffer) => new TinyhandWriter(initialBuffer)
    {
        Level = this.Level,
    };

    /// <summary>
    /// Creates a writer with the same <see cref="Level"/> that uses pooled memory.
    /// </summary>
    /// <returns>The new writer.</returns>
    public TinyhandWriter CreateWithSameSettings() => new TinyhandWriter()
    {
        Level = this.Level,
    };

    /// <summary>
    /// Gets a copy of the written data.
    /// </summary>
    /// <returns>A new array with the exact size.</returns>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public byte[] FlushAndGetArray() => this.writer.FlushAndGetArray();

    /// <summary>
    /// Gets the written data without copying it.
    /// </summary>
    /// <returns>The data. It is valid until the writer is used again or disposed.</returns>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public ReadOnlySequence<byte> FlushAndGetReadOnlySequence() => this.writer.FlushAndGetReadOnlySequence();

    /// <summary>
    /// Gets the written data. It is not copied if it fits in the initial buffer.
    /// </summary>
    /// <param name="array">The array that contains the data. It can be larger than the data.</param>
    /// <param name="written">The number of bytes that are valid.</param>
    /// <param name="isInitialBuffer"><see langword="true"/> if the array is the initial buffer, which is valid until the writer is used again or disposed; <see langword="false"/> if it is a new array.</param>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public void FlushAndGetArray(out byte[] array, out int written, out bool isInitialBuffer)
        => this.writer.FlushAndGetArray(out array, out written, out isInitialBuffer);

    /// <summary>
    /// Gets the written data. It is not copied if it fits in the initial buffer.
    /// </summary>
    /// <param name="memory">The data.</param>
    /// <param name="isInitialBuffer"><see langword="true"/> if the memory is a part of the initial buffer, which is valid until the writer is used again or disposed; <see langword="false"/> if it is a new array.</param>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public void FlushAndGetMemory(out Memory<byte> memory, out bool isInitialBuffer)
        => this.writer.FlushAndGetMemory(out memory, out isInitialBuffer);

    /// <summary>
    /// Gets the written data. It is not copied if it is in one buffer.
    /// </summary>
    /// <param name="span">The data. It is valid until the writer is used again or disposed.</param>
    /// <param name="isInitialBuffer"><see langword="true"/> if the data is in the initial buffer.</param>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public void FlushAndGetReadOnlySpan(out ReadOnlySpan<byte> span, out bool isInitialBuffer)
        => this.writer.FlushAndGetReadOnlySpan(out span, out isInitialBuffer);

    /// <summary>
    /// Gets the written data as pooled memory that you own. Do not write to the writer after this call, but dispose it.
    /// </summary>
    /// <returns>The data. It stays valid after the writer is disposed. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public BytePool.RentedMemory FlushAndGetRentMemory()
        => this.writer.FlushAndGetRentMemory();

    /// <summary>
    /// Commits the written data to the <see cref="IBufferWriter{T}"/> that the writer was created with. Call it after the last value. Other writers do not need it.
    /// </summary>
    public void Flush() => this.writer.Flush();

    /// <summary>
    /// Gets memory to write to directly. Call <see cref="Advance(int)"/> after writing.
    /// </summary>
    /// <param name="length">The minimum size, in bytes.</param>
    /// <returns>The memory. It can be larger than requested.</returns>
    public Span<byte> GetSpan(int length) => this.writer.GetSpan(length);

    /// <summary>
    /// Adds bytes that were written to the memory of <see cref="GetSpan(int)"/>.
    /// </summary>
    /// <param name="count">The number of bytes.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative, or larger than the memory.</exception>
    public void Advance(int count) => this.writer.Advance(count);

    /// <summary>
    /// Makes sure that the next bytes can be written to one buffer.
    /// </summary>
    /// <param name="sizeHint">The number of bytes.</param>
    public void Ensure(int sizeHint) => this.writer.Ensure(sizeHint);

    /// <summary>
    /// Writes the memory of an unmanaged value without a header, in the byte order of the computer. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.ReadUnsafe{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public unsafe void WriteUnsafe<T>(T value)
        where T : unmanaged
    {
        Unsafe.WriteUnaligned(ref this.writer.Append(sizeof(T)), value);
    }

    /// <summary>
    /// Writes bytes without a header, such as a value that is already encoded, or the content after <see cref="WriteBinHeader(int)"/>.
    /// </summary>
    /// <param name="span">The bytes.</param>
    public void WriteRaw(scoped ReadOnlySpan<byte> span) => this.writer.Write(span);

    /// <summary>
    /// Writes bytes without a header, such as a value that is already encoded, or the content after <see cref="WriteBinHeader(int)"/>.
    /// </summary>
    /// <param name="sequence">The bytes.</param>
    public void WriteRaw(scoped in ReadOnlySequence<byte> sequence)
    {
        if (sequence.IsSingleSegment)
        {
            this.writer.Write(sequence.FirstSpan);
            return;
        }

        foreach (ReadOnlyMemory<byte> segment in sequence)
        {
            this.writer.Write(segment.Span);
        }
    }

    /// <summary>
    /// Writes one byte without a header. The data is not valid MessagePack.
    /// </summary>
    /// <param name="value">The byte.</param>
    public void WriteRawInt8(sbyte value)
    {
        this.writer.Append(1) = unchecked((byte)value);
    }

    /// <summary>
    /// Writes one byte without a header. The data is not valid MessagePack.
    /// </summary>
    /// <param name="value">The byte.</param>
    public void WriteRawUInt8(byte value)
    {
        this.writer.Append(1) = value;
    }

    /// <summary>
    /// Writes a <see cref="short"/> without a header, in big-endian byte order. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.TryReadBigEndian(out short)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteRawInt16(short value)
    {
        BuiltinEncoder.WriteBigEndian(ref this.writer.Append(2), unchecked((ushort)value));
    }

    /// <summary>
    /// Writes a <see cref="ushort"/> without a header, in big-endian byte order. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.TryReadBigEndian(out ushort)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteRawUInt16(ushort value)
    {
        BuiltinEncoder.WriteBigEndian(ref this.writer.Append(2), value);
    }

    /// <summary>
    /// Writes an <see cref="int"/> without a header, in big-endian byte order. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.TryReadBigEndian(out int)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteRawInt32(int value)
    {
        BuiltinEncoder.WriteBigEndian(ref this.writer.Append(4), unchecked((uint)value));
    }

    /// <summary>
    /// Writes a <see cref="uint"/> without a header, in big-endian byte order. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.TryReadBigEndian(out uint)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteRawUInt32(uint value)
    {
        BuiltinEncoder.WriteBigEndian(ref this.writer.Append(4), value);
    }

    /// <summary>
    /// Writes a <see cref="long"/> without a header, in big-endian byte order. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.TryReadBigEndian(out long)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteRawInt64(long value)
    {
        BuiltinEncoder.WriteBigEndian(ref this.writer.Append(8), unchecked((ulong)value));
    }

    /// <summary>
    /// Writes a <see cref="ulong"/> without a header, in big-endian byte order. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.TryReadBigEndian(out ulong)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteRawUInt64(ulong value)
    {
        BuiltinEncoder.WriteBigEndian(ref this.writer.Append(8), value);
    }

    /// <summary>
    /// Writes an <see cref="Int128"/> without a header, in big-endian byte order. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.TryReadBigEndian(out Int128)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteRawInt128(Int128 value)
    {
        this.WriteRawUInt128(unchecked((UInt128)value));
    }

    /// <summary>
    /// Writes a <see cref="UInt128"/> without a header, in big-endian byte order. The data is not valid MessagePack. Read it with <see cref="TinyhandReader.TryReadBigEndian(out UInt128)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteRawUInt128(UInt128 value)
    {
        ref byte destination = ref this.writer.Append(16);
        BuiltinEncoder.WriteBigEndian(ref destination, (ulong)(value >> 64));
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 8), unchecked((ulong)value));
    }

    /// <summary>
    /// Writes nil, which represents null.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public unsafe void WriteNil()
    {
        /*fixed (byte* b = &this.writer.GetReference(1))
        {
            b[0] = MessagePackCode.Nil;
        }*/

        this.writer.Append(1) = MessagePackCode.Nil;
    }

    /// <summary>
    /// Writes the header of an array. Write exactly this number of elements after it.
    /// </summary>
    /// <param name="count">The number of elements.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative.</exception>
    public void WriteArrayHeader(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        this.WriteArrayHeader((uint)count);
    }

    /// <summary>
    /// Writes the header of an array. Write exactly this number of elements after it.
    /// </summary>
    /// <param name="count">The number of elements.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteArrayHeader(uint count)
    {
        if (count <= MessagePackRange.MaxFixArrayCount)
        {
            this.writer.Append(1) = (byte)(MessagePackCode.MinFixArray | count);
        }
        else
        {
            this.WriteFormat(count, GetFormat(ArrayHeaderFormats, count));
        }
    }

    /// <summary>
    /// Writes the header of a map. Write a key and a value for each pair after it.
    /// </summary>
    /// <param name="count">The number of pairs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative.</exception>
    public void WriteMapHeader(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        this.WriteMapHeader((uint)count);
    }

    /// <summary>
    /// Writes the header of a map. Write a key and a value for each pair after it.
    /// </summary>
    /// <param name="count">The number of pairs.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteMapHeader(uint count)
    {
        if (count <= MessagePackRange.MaxFixMapCount)
        {
            this.writer.Append(1) = (byte)(MessagePackCode.MinFixMap | count);
        }
        else
        {
            this.WriteFormat(count, GetFormat(MapHeaderFormats, count));
        }
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 2 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(byte value)
    {
        // A fixint overwrites the prefix. Other values follow it.
        var extra = value >> 7;
        ref byte destination = ref this.writer.Append(1 + extra);
        destination = MessagePackCode.UInt8;
        Unsafe.Add(ref destination, extra) = value;
    }

    /// <summary>
    /// Writes an integer in a format with a fixed size of 2 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt8(byte value)
    {
        this.WriteCode(MessagePackCode.UInt8, value);
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 2 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(sbyte value)
    {
        var extra = (int)(unchecked((uint)(value - MessagePackRange.MinFixNegativeInt)) >> 31);
        ref byte destination = ref this.writer.Append(1 + extra);
        destination = MessagePackCode.Int8;
        Unsafe.Add(ref destination, extra) = unchecked((byte)value);
    }

    /// <summary>
    /// Writes an integer in a format with a fixed size of 2 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteInt8(sbyte value)
    {
        this.WriteCode(MessagePackCode.Int8, unchecked((byte)value));
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 3 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(ushort value)
    {
        this.Write((uint)value);
    }

    /// <summary>
    /// Writes an integer in a format with a fixed size of 3 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt16(ushort value)
    {
        this.WriteCode(MessagePackCode.UInt16, value);
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 3 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(short value)
    {
        this.Write((int)value);
    }

    /// <summary>
    /// Writes an integer in a format with a fixed size of 3 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteInt16(short value)
    {
        this.WriteCode(MessagePackCode.Int16, unchecked((ushort)value));
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 5 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(uint value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            this.writer.Append(1) = unchecked((byte)value);
        }
        else
        {
            this.WriteFormat(value, GetIntegerFormat(BitOperations.LeadingZeroCount(value) + 32));
        }
    }

    /// <summary>
    /// Writes an integer in a format with a fixed size of 5 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt32(uint value)
    {
        this.WriteCode(MessagePackCode.UInt32, value);
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 5 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(int value)
    {
        if (unchecked((uint)(value - MessagePackRange.MinFixNegativeInt)) <= MessagePackRange.MaxFixPositiveInt - MessagePackRange.MinFixNegativeInt)
        {
            this.writer.Append(1) = unchecked((byte)value);
        }
        else
        {
            var sign = value >> 31; // 0 or -1
            var index = BitOperations.LeadingZeroCount((uint)(value ^ sign)) + 32 + (sign & 64);
            this.WriteFormat(unchecked((uint)value), GetIntegerFormat(index));
        }
    }

    /// <summary>
    /// Writes an integer in a format with a fixed size of 5 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteInt32(int value)
    {
        this.WriteCode(MessagePackCode.Int32, unchecked((uint)value));
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 9 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(ulong value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            this.writer.Append(1) = unchecked((byte)value);
        }
        else
        {
            this.WriteFormat(value, GetIntegerFormat(BitOperations.LeadingZeroCount(value)));
        }
    }

    /// <summary>
    /// Writes an integer in a format with a fixed size of 9 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt64(ulong value)
    {
        this.WriteCode(MessagePackCode.UInt64, value);
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 9 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(long value)
    {
        if (unchecked((ulong)(value - MessagePackRange.MinFixNegativeInt)) <= MessagePackRange.MaxFixPositiveInt - MessagePackRange.MinFixNegativeInt)
        {
            this.writer.Append(1) = unchecked((byte)value);
        }
        else
        {
            var sign = value >> 63; // 0 or -1
            var index = BitOperations.LeadingZeroCount((ulong)(value ^ sign)) + ((int)sign & 64);
            this.WriteFormat(unchecked((ulong)value), GetIntegerFormat(index));
        }
    }

    /// <summary>
    /// Writes an integer in a format with a fixed size of 9 bytes.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteInt64(long value)
    {
        this.WriteCode(MessagePackCode.Int64, unchecked((ulong)value));
    }

    /// <summary>
    /// Writes an integer in the smallest format. A value outside the range of <see cref="long"/> is written as an extension value, which is specific to Tinyhand.
    /// </summary>
    /// <param name="value">The value.</param>
    public void Write(Int128 value)
    {
        var ripper = Unsafe.As<Int128, Int128Ripper>(ref value);
        var lower = unchecked((long)ripper.Lower);

        // The value fits in a long only when the upper half is the sign extension of the lower half.
        if (ripper.Upper == unchecked((ulong)(lower >> 63)))
        {
            this.Write(lower);
        }
        else
        {
            this.WriteInt128(value);
        }
    }

    /// <summary>
    /// Writes an integer in the smallest format. A value that does not fit in 64 bits is written as an extension value, which is specific to Tinyhand.
    /// </summary>
    /// <param name="value">The value.</param>
    public void Write(UInt128 value)
    {
        var ripper = Unsafe.As<UInt128, Int128Ripper>(ref value);
        if (ripper.Upper == 0)
        {
            this.Write(ripper.Lower);
        }
        else
        {
            this.WriteUInt128(value);
        }
    }

    /// <summary>
    /// Writes an integer as an extension value with a fixed size of 18 bytes, which is specific to Tinyhand.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteInt128(Int128 value)
    {
        this.WriteFixExt16(MessagePackExtensionCodes.Int128, unchecked((UInt128)value));
    }

    /// <summary>
    /// Writes an integer as an extension value with a fixed size of 18 bytes, which is specific to Tinyhand.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt128(UInt128 value)
    {
        this.WriteFixExt16(MessagePackExtensionCodes.UInt128, value);
    }

    /// <summary>
    /// Writes a boolean.
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(bool value)
    {
        // Without a branch, because booleans are often unpredictable. Any value other than 0 is true, also if it did not come from .NET.
        var bits = (int)Unsafe.BitCast<bool, byte>(value);
        this.writer.Append(1) = unchecked((byte)(MessagePackCode.False | ((uint)-bits >> 31)));
    }

    /// <summary>
    /// Writes a character as an integer.
    /// </summary>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(char value) => this.Write((uint)value);

    /// <summary>
    /// Writes a 32-bit floating-point number.
    /// </summary>
    /// <param name="value">The value.</param>
    public void Write(float value)
    {
        this.WriteCode(MessagePackCode.Float32, BitConverter.SingleToUInt32Bits(value));
    }

    /// <summary>
    /// Writes a 64-bit floating-point number.
    /// </summary>
    /// <param name="value">The value.</param>
    public void Write(double value)
    {
        this.WriteCode(MessagePackCode.Float64, BitConverter.DoubleToUInt64Bits(value));
    }

    /// <summary>
    /// Writes a date and time as an extension value, which is specific to Tinyhand. <see cref="DateTime.Kind"/> is preserved.
    /// </summary>
    /// <param name="dateTime">The value.</param>
    public void Write(DateTime dateTime)
    {
        ref byte destination = ref this.writer.Append(10);
        destination = MessagePackCode.FixExt8;
        Unsafe.Add(ref destination, 1) = MessagePackExtensionCodes.DateTime;
        // WriteBigEndian(Unsafe.As<DateTime, ulong>(ref dateTime), span.Slice(2));
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 2), unchecked((ulong)dateTime.ToBinary()));
    }

    /*public void Write(DateTime dateTime)
    {
        // Timestamp spec
        // https://github.com/msgpack/msgpack/pull/209
        // FixExt4(-1) => seconds |  [1970-01-01 00:00:00 UTC, 2106-02-07 06:28:16 UTC) range
        // FixExt8(-1) => nanoseconds + seconds | [1970-01-01 00:00:00.000000000 UTC, 2514-05-30 01:53:04.000000000 UTC) range
        // Ext8(12,-1) => nanoseconds + seconds | [-584554047284-02-23 16:59:44 UTC, 584554051223-11-09 07:00:16.000000000 UTC) range

        // The spec requires UTC. Convert to UTC if we're sure the value was expressed as Local time.
        // If it's Unspecified, we want to leave it alone since .NET will change the value when we convert
        // and we simply don't know, so we should leave it as-is.
        if (dateTime.Kind == DateTimeKind.Local)
        {
            dateTime = dateTime.ToUniversalTime();
        }

        var secondsSinceBclEpoch = dateTime.Ticks / TimeSpan.TicksPerSecond;
        var seconds = secondsSinceBclEpoch - DateTimeConstants.BclSecondsAtUnixEpoch;
        var nanoseconds = (dateTime.Ticks % TimeSpan.TicksPerSecond) * DateTimeConstants.NanosecondsPerTick;

        if ((seconds >> 34) == 0)
        {
            var data64 = unchecked((ulong)((nanoseconds << 34) | seconds));
            if ((data64 & 0xffffffff00000000L) == 0)
            {
                // timestamp 32(seconds in 32-bit unsigned int)
                var data32 = (uint)data64;
                Span<byte> span = this.writer.GetSpan(6);
                span[0] = MessagePackCode.FixExt4;
                span[1] = unchecked((byte)ReservedMessagePackExtensionTypeCode.DateTime);
                WriteBigEndian(data32, span.Slice(2));
                this.writer.Advance(6);
            }
            else
            {
                // timestamp 64(nanoseconds in 30-bit unsigned int | seconds in 34-bit unsigned int)
                Span<byte> span = this.writer.GetSpan(10);
                span[0] = MessagePackCode.FixExt8;
                span[1] = unchecked((byte)ReservedMessagePackExtensionTypeCode.DateTime);
                WriteBigEndian(data64, span.Slice(2));
                this.writer.Advance(10);
            }
        }
        else
        {
            // timestamp 96( nanoseconds in 32-bit unsigned int | seconds in 64-bit signed int )
            Span<byte> span = this.writer.GetSpan(15);
            span[0] = MessagePackCode.Ext8;
            span[1] = 12;
            span[2] = unchecked((byte)ReservedMessagePackExtensionTypeCode.DateTime);
            WriteBigEndian((uint)nanoseconds, span.Slice(3));
            WriteBigEndian(seconds, span.Slice(7));
            this.writer.Advance(15);
        }
    }*/

    /// <summary>
    /// Writes binary data with its header.
    /// </summary>
    /// <param name="src">The bytes, or null to write nil.</param>
    public void Write(byte[]? src)
    {
        if (src == null)
        {
            this.WriteNil();
        }
        else
        {
            this.Write(src.AsSpan());
        }
    }

    /// <summary>
    /// Writes binary data with its header. To write UTF-8 text, use <see cref="WriteString(ReadOnlySpan{byte})"/>.
    /// </summary>
    /// <param name="src">The bytes.</param>
    public void Write(scoped ReadOnlySpan<byte> src)
    {
        ref byte destination = ref this.AppendBin(src.Length);
        src.CopyTo(MemoryMarshal.CreateSpan(ref destination, src.Length));
    }

    /// <summary>
    /// Writes binary data with its header.
    /// </summary>
    /// <param name="src">The bytes.</param>
    public void Write(in ReadOnlySequence<byte> src)
    {
        var length = checked((int)src.Length);
        ref byte destination = ref this.AppendBin(length);
        src.CopyTo(MemoryMarshal.CreateSpan(ref destination, length));
    }

    /// <summary>
    /// Writes the header of binary data. Write exactly this number of bytes after it with <see cref="WriteRaw(ReadOnlySpan{byte})"/>.
    /// </summary>
    /// <param name="length">The number of bytes.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative.</exception>
    public void WriteBinHeader(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        // When we write the header, we'll ask for all the space we need for the payload as well
        // as that may help ensure we only allocate a buffer once.
        if (length <= byte.MaxValue)
        {
            ref byte destination = ref this.writer.Append(2, length + 2);
            destination = MessagePackCode.Bin8;
            Unsafe.Add(ref destination, 1) = (byte)length;
        }
        else if (length <= ushort.MaxValue)
        {
            ref byte destination = ref this.writer.Append(3, length + 3);
            destination = MessagePackCode.Bin16;
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (ushort)length);
        }
        else
        {
            ref byte destination = ref this.writer.Append(5, checked(length + 5));
            destination = MessagePackCode.Bin32;
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (uint)length);
        }
    }

    /// <summary>
    /// Writes a string from UTF-8 text.
    /// </summary>
    /// <param name="utf8Bytes">The UTF-8 text. It is not validated.</param>
    public void WriteString(in ReadOnlySequence<byte> utf8Bytes)
    {
        var length = checked((int)utf8Bytes.Length);
        ref byte destination = ref this.AppendString(length);
        utf8Bytes.CopyTo(MemoryMarshal.CreateSpan(ref destination, length));
    }

    /// <summary>
    /// Writes a string from UTF-8 text.
    /// </summary>
    /// <param name="utf8Bytes">The UTF-8 text. It is not validated.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteString(ReadOnlySpan<byte> utf8Bytes)
    {
        // It is inlined, so that a literal is written with a few constant stores.
        ref byte destination = ref this.AppendString(utf8Bytes.Length);
        utf8Bytes.CopyTo(MemoryMarshal.CreateSpan(ref destination, utf8Bytes.Length));
    }

    /// <summary>
    /// Writes the header of a string. Write exactly this number of UTF-8 bytes after it with <see cref="WriteRaw(ReadOnlySpan{byte})"/>.
    /// </summary>
    /// <param name="byteCount">The number of bytes.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative.</exception>
    public void WriteStringHeader(int byteCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(byteCount);
        // When we write the header, we'll ask for all the space we need for the payload as well
        // as that may help ensure we only allocate a buffer once.
        if (byteCount <= MessagePackRange.MaxFixStringLength)
        {
            this.writer.Append(1, byteCount + 1) = (byte)(MessagePackCode.MinFixStr | byteCount);
        }
        else
        {// The reserved space includes the payload, so it is always larger than the 5 bytes that are stored.
            var format = GetFormat(StringHeaderFormats, (uint)byteCount);
            var headerLength = GetLength(format);
            StoreFormat(ref this.writer.Append(headerLength, checked(byteCount + headerLength)), (uint)byteCount, format);
        }
    }

    /// <summary>
    /// Writes a string.
    /// </summary>
    /// <param name="value">The string, or null to write nil.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(string? value)
    {
        if (value == null)
        {
            this.WriteNil();
            return;
        }

        this.WriteUtf16(ref MemoryMarshal.GetReference(value.AsSpan()), value.Length);
    }

    /// <summary>
    /// Writes a string.
    /// </summary>
    /// <param name="value">The characters.</param>
    public void Write(scoped ReadOnlySpan<char> value)
    {
        this.WriteUtf16(ref MemoryMarshal.GetReference(value), value.Length);
    }

    /// <summary>
    /// Writes the header of an extension value. Write exactly the announced number of bytes after it with <see cref="WriteRaw(ReadOnlySpan{byte})"/>.
    /// </summary>
    /// <param name="extensionHeader">The type code and the length of the content.</param>
    public void WriteExtensionFormatHeader(ExtensionHeader extensionHeader)
    {
        var length = extensionHeader.Length;
        var typeCode = extensionHeader.TypeCode;
        if (length <= 16 && (length & (length - 1)) == 0)
        {// 0, 1, 2, 4, 8, 16
            if (length == 0)
            {
                ref byte empty = ref this.writer.Append(3);
                empty = MessagePackCode.Ext8;
                Unsafe.Add(ref empty, 1) = 0;
                Unsafe.Add(ref empty, 2) = typeCode;
                return;
            }

            // The codes of the 5 fixed lengths are consecutive.
            this.WriteCode((byte)(MessagePackCode.FixExt1 + BitOperations.TrailingZeroCount(length)), typeCode);
            return;
        }

        // The length is 3 or more, so the reserved space is not smaller than the 5 bytes that are stored.
        var format = GetFormat(ExtensionHeaderFormats, length);
        var headerLength = GetLength(format);
        ref byte destination = ref this.writer.Append(headerLength, length <= ushort.MaxValue ? (int)length + headerLength : headerLength);
        StoreFormat(ref destination, length, format);
        Unsafe.Add(ref destination, headerLength - 1) = typeCode;
    }

    /// <summary>
    /// Writes an extension value.
    /// </summary>
    /// <param name="extensionData">The type code and the content.</param>
    public void WriteExtensionFormat(ExtensionResult extensionData)
    {
        this.WriteExtensionFormatHeader(extensionData.Header);
        this.WriteRaw(extensionData.Data);
    }

    /// <summary>
    /// Writes an identifier, which is converted to text without quotation marks. It is an extension value, which is specific to Tinyhand.
    /// </summary>
    /// <param name="utf8">The identifier as UTF-8 text.</param>
    /// <remarks>
    /// A string member accepts it, and <see cref="TinyhandReader.ReadString"/> reads it, but <see cref="TinyhandReader.ReadStringSpan"/> does not.
    /// Types with string keys do not accept it as a key, so write a string for the key of a member.<br/>
    /// Text that is not valid as an identifier, for example with a space, is converted to text in quotation marks.
    /// </remarks>
    public void WriteIdentifier(ReadOnlySpan<byte> utf8)
    {// code[1], length[4], extcode[1], utf8
        var spanLength = checked(6 + utf8.Length);
        ref byte destination = ref this.writer.Append(spanLength);
        destination = MessagePackCode.Ext32;
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (uint)utf8.Length);
        Unsafe.Add(ref destination, 5) = MessagePackExtensionCodes.Identifier;
        utf8.CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref destination, 6), utf8.Length));
    }

    /// <summary>
    /// Writes an identifier, which is converted to text without quotation marks. It is an extension value, which is specific to Tinyhand.
    /// </summary>
    /// <param name="utf16">The identifier.</param>
    /// <remarks>
    /// A string member accepts it, and <see cref="TinyhandReader.ReadString"/> reads it, but <see cref="TinyhandReader.ReadStringSpan"/> does not.
    /// Types with string keys do not accept it as a key, so write a string for the key of a member.<br/>
    /// Text that is not valid as an identifier, for example with a space, is converted to text in quotation marks.
    /// </remarks>
    public void WriteIdentifier(string utf16)
    {// code[1], length[4], extcode[1], utf8
        var source = utf16.AsSpan();
        var maxByteCount = Encoding.UTF8.GetMaxByteCount(source.Length);

        ref byte destination = ref this.writer.GetReference(checked(maxByteCount + 6));

        // Invalid sequences are replaced (as Encoding.UTF8 does in Write(string)) rather than
        // silently truncating the identifier at the first one.
        Utf8.FromUtf16(source, MemoryMarshal.CreateSpan(ref Unsafe.Add(ref destination, 6), maxByteCount), out var _, out var bytesWritten, replaceInvalidSequences: true);

        destination = MessagePackCode.Ext32;
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (uint)bytesWritten);
        Unsafe.Add(ref destination, 5) = MessagePackExtensionCodes.Identifier;

        this.writer.AdvanceUnchecked(bytesWritten + 6);
    }

    /// <summary>
    /// Converts a value to a string and writes it. Read it with <see cref="TinyhandReader.ReadStringConvertible{T}(ref T)"/>.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="obj">The value. Nil is written if it is null, and an empty string is written if <c>TryFormat</c> fails.</param>
    [SkipLocalsInit]
    public void WriteStringConvertible<T>(T? obj)
        where T : IStringConvertible<T>
    {
        if (obj is null)
        {
            this.WriteNil();
            return;
        }

        var length = obj.GetStringLength();
        if (length < 0)
        {
            length = T.MaxStringLength;
        }

        if (length < 0)
        {
            this.WriteNil();
            return;
        }

        char[]? pooledName = default;
        var destination = length <= TinyhandConstants.StackallocThreshold ? stackalloc char[length] : (pooledName = ArrayPool<char>.Shared.Rent(length));
        try
        {
            if (obj.TryFormat(destination, out var written))
            {
                this.Write(destination.Slice(0, written));
            }
            else
            {
                this.Write(ReadOnlySpan<char>.Empty);
            }
        }
        finally
        {
            if (pooledName != null)
            {
                ArrayPool<char>.Shared.Return(pooledName);
            }
        }
    }

    /// <summary>
    /// Creates a writer over the second thread-static buffer, for binary data that is compressed or converted to text into the first one.
    /// </summary>
    /// <returns>The writer. Dispose it to release the buffer.</returns>
    internal static TinyhandWriter CreateFromThreadStaticBuffer2()
        => new() { writer = ByteBufferWriter.CreateFromThreadStaticBuffer(secondary: true) };

    /// <summary>
    /// Gets the written bytes without committing them (see <see cref="ByteBufferWriter.PeekWrittenSpan"/>).
    /// </summary>
    /// <returns>The written data, valid until the writer is reused or disposed.</returns>
    internal readonly ReadOnlySpan<byte> PeekWrittenSpan() => this.writer.PeekWrittenSpan();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetIntegerFormat(int index)
        => Unsafe.Add(ref MemoryMarshal.GetReference(IntegerFormats), (nint)(uint)index);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetFormat(ReadOnlySpan<uint> formats, uint value)
        => Unsafe.Add(ref MemoryMarshal.GetReference(formats), (nint)(uint)BitOperations.LeadingZeroCount(value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetLength(uint format) => (int)(format >> 16);

    /// <summary>
    /// Stores a code and a 32-bit value without a branch. It always stores 5 bytes, also if the format is shorter.
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <param name="format">The entry of the table.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreFormat(ref byte destination, uint value, uint format)
    {
        destination = unchecked((byte)(format >> 8));
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), value << (int)format);
    }

    /// <summary>
    /// Encodes 0 to 31 characters if all of them are ASCII characters. It stores no more bytes than characters.
    /// </summary>
    /// <param name="source">The first character.</param>
    /// <param name="length">The number of characters.</param>
    /// <param name="destination">The position to write to.</param>
    /// <returns><see langword="false"/> if there is another character. The content of the destination is then undefined.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryEncodeShortAscii(ref char source, int length, ref byte destination)
    {
        // The first and the last part are read separately. They can overlap, so any length is possible without a loop.
        ref byte bytes = ref Unsafe.As<char, byte>(ref source);
        if (length >= 8)
        {
            ref byte last = ref Unsafe.Add(ref bytes, (nint)(uint)((length - 8) * 2));
            var first8 = Vector128.LoadUnsafe(ref bytes).AsUInt16();
            var last8 = Vector128.LoadUnsafe(ref last).AsUInt16();
            if (length <= 16)
            {
                if (((first8 | last8) & Vector128.Create((ushort)0xFF80)) != Vector128<ushort>.Zero)
                {
                    return false;
                }

                var ascii = NarrowAscii(first8, last8).AsUInt64();
                Unsafe.WriteUnaligned(ref destination, ascii.ToScalar());
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, length - 8), ascii.GetElement(1));
                return true;
            }

            var second8 = Vector128.LoadUnsafe(ref bytes, 16).AsUInt16();
            var third8 = Vector128.LoadUnsafe(ref Unsafe.Subtract(ref last, 16)).AsUInt16();
            if (((first8 | second8 | third8 | last8) & Vector128.Create((ushort)0xFF80)) != Vector128<ushort>.Zero)
            {
                return false;
            }

            NarrowAscii(first8, second8).StoreUnsafe(ref destination);
            NarrowAscii(third8, last8).StoreUnsafe(ref Unsafe.Add(ref destination, length - 16));
            return true;
        }
        else if (length >= 4)
        {
            var first4 = Unsafe.ReadUnaligned<ulong>(ref bytes);
            var last4 = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref bytes, (nint)(uint)((length - 4) * 2)));
            if (((first4 | last4) & 0xFF80_FF80_FF80_FF80) != 0)
            {
                return false;
            }

            var characters = Vector128.Create(first4, last4).AsUInt16();
            var ascii = NarrowAscii(characters, characters).AsUInt64().ToScalar();
            Unsafe.WriteUnaligned(ref destination, unchecked((uint)ascii));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, length - 4), (uint)(ascii >> 32));
            return true;
        }
        else if (length != 0)
        {// 1 to 3: the first, the middle, and the last character.
            uint first = source;
            uint middle = Unsafe.Add(ref source, length >> 1);
            uint last = Unsafe.Add(ref source, length - 1);
            if ((first | middle | last) > 0x7F)
            {
                return false;
            }

            destination = (byte)first;
            Unsafe.Add(ref destination, length >> 1) = (byte)middle;
            Unsafe.Add(ref destination, length - 1) = (byte)last;
        }

        return true;
    }

    /// <summary>
    /// Encodes 32 or more characters if all of them are ASCII characters. It stores no more bytes than characters.
    /// </summary>
    /// <param name="source">The first character.</param>
    /// <param name="length">The number of characters.</param>
    /// <param name="destination">The position to write to.</param>
    /// <returns><see langword="false"/> if there is another character. The content of the destination is then undefined.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryEncodeAscii(ref char source, int length, ref byte destination)
    {
        if (Avx2.IsSupported)
        {
            var end = (nuint)(uint)(length - 32);
            for (nuint i = 0; i < end; i += 32)
            {
                if (!TryEncodeAscii32(ref source, ref destination, i))
                {
                    return false;
                }
            }

            return TryEncodeAscii32(ref source, ref destination, end);
        }

        var last = (nuint)(uint)(length - 16);
        for (nuint i = 0; i < last; i += 16)
        {
            if (!TryEncodeAscii16(ref source, ref destination, i))
            {
                return false;
            }
        }

        return TryEncodeAscii16(ref source, ref destination, last); // It overlaps the previous part unless the length is a multiple of 16.
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryEncodeAscii32(ref char source, ref byte destination, nuint offset)
    {
        ref ushort characters = ref Unsafe.As<char, ushort>(ref source);
        var lower = Vector256.LoadUnsafe(ref characters, offset);
        var upper = Vector256.LoadUnsafe(ref characters, offset + 16);
        if (((lower | upper) & Vector256.Create((ushort)0xFF80)) != Vector256<ushort>.Zero)
        {
            return false;
        }

        // Pack works within 128-bit lanes. Swap the middle two 64-bit blocks.
        var packed = Avx2.PackUnsignedSaturate(lower.AsInt16(), upper.AsInt16());
        Avx2.Permute4x64(packed.AsUInt64(), 0xD8).AsByte().StoreUnsafe(ref destination, offset);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryEncodeAscii16(ref char source, ref byte destination, nuint offset)
    {
        ref ushort characters = ref Unsafe.As<char, ushort>(ref source);
        var lower = Vector128.LoadUnsafe(ref characters, offset);
        var upper = Vector128.LoadUnsafe(ref characters, offset + 8);
        if (((lower | upper) & Vector128.Create((ushort)0xFF80)) != Vector128<ushort>.Zero)
        {
            return false;
        }

        NarrowAscii(lower, upper).StoreUnsafe(ref destination, offset);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EncodeThreeByteCharacters(Vector128<ushort> chars, ref byte destination)
    {
        // Each lane holds the first two UTF-8 bytes or the third byte. Interleave them
        // into two overlapping stores (bytes 0..15 and 8..23).
        var pairs = (Vector128.Create((ushort)0x80E0) | (chars >> 12) | ((chars << 2) & Vector128.Create((ushort)0x3F00))).AsByte();
        var tails = (Vector128.Create((ushort)0x80) | (chars & Vector128.Create((ushort)0x3F))).AsByte();
        const byte X = 0xFF;
        var first = Ssse3.Shuffle(pairs, Vector128.Create((byte)0, 1, X, 2, 3, X, 4, 5, X, 6, 7, X, 8, 9, X, 10)) |
            Ssse3.Shuffle(tails, Vector128.Create(X, X, 0, X, X, 2, X, X, 4, X, X, 6, X, X, 8, X));
        var last = Ssse3.Shuffle(pairs, Vector128.Create(X, 6, 7, X, 8, 9, X, 10, 11, X, 12, 13, X, 14, 15, X)) |
            Ssse3.Shuffle(tails, Vector128.Create((byte)4, X, X, 6, X, X, 8, X, X, 10, X, X, 12, X, X, 14));
        first.StoreUnsafe(ref destination);
        last.StoreUnsafe(ref destination, 8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EncodeTwoByteCharacters(Vector128<ushort> chars, ref byte destination)
        => (Vector128.Create((ushort)0x80C0) | (chars >> 6) | ((chars & Vector128.Create((ushort)0x3F)) << 8)).AsByte().StoreUnsafe(ref destination);

    /// <summary>
    /// Encodes characters if there is no invalid surrogate. It can store one more byte than the maximum size (3 bytes per character).
    /// </summary>
    /// <param name="source">The first character.</param>
    /// <param name="length">The number of characters.</param>
    /// <param name="destination">The position to write to.</param>
    /// <returns>The number of UTF-8 bytes, or -1 if there is an invalid surrogate, which the encoder of the runtime replaces, or if the encoder of the runtime is faster for the text. The content of the destination is then undefined.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TryEncodeCharacters(ref char source, int length, ref byte destination)
    {
        nuint count = 0;
        nuint i = 0;
        if (Ssse3.IsSupported && length >= 8)
        {
            for (; i + 8 <= (uint)length; i += 8)
            {
                var chars = Vector128.LoadUnsafe(ref Unsafe.As<char, ushort>(ref source), i);
                // U+0800 through U+D7FF always encode as three bytes and exclude surrogates.
                if (Vector128.LessThanAll(chars - Vector128.Create((ushort)0x800), Vector128.Create((ushort)0xD000)))
                {
                    EncodeThreeByteCharacters(chars, ref Unsafe.Add(ref destination, count));
                    count += 24;
                    continue;
                }

                // U+0080 through U+07FF encode as two bytes: 110xxxxx 10xxxxxx, which is one little-endian 16-bit value per character.
                if (!Vector128.LessThanAll(chars - Vector128.Create((ushort)0x80), Vector128.Create((ushort)0x780)))
                {// Characters of different kinds. Testing the following characters again costs more than it saves for text that alternates.
                    if ((uint)length - i >= LongMixedTextLength)
                    {// The encoder of the runtime is faster than the loop below for long text.
                        return -1;
                    }

                    goto Scalar;
                }

                EncodeTwoByteCharacters(chars, ref Unsafe.Add(ref destination, count));
                count += 16;
            }

            if (i < (uint)length)
            {// 1 to 7 characters are left. If the last 8 characters are of one kind, they are encoded at once: the characters that are already encoded are stored again at the same position.
                var start = (nuint)(uint)length - 8;
                var chars = Vector128.LoadUnsafe(ref Unsafe.As<char, ushort>(ref source), start);
                if (Vector128.LessThanAll(chars - Vector128.Create((ushort)0x800), Vector128.Create((ushort)0xD000)))
                {
                    count -= (i - start) * 3;
                    EncodeThreeByteCharacters(chars, ref Unsafe.Add(ref destination, count));
                    return (int)count + 24;
                }
                else if (Vector128.LessThanAll(chars - Vector128.Create((ushort)0x80), Vector128.Create((ushort)0x780)))
                {
                    count -= (i - start) * 2;
                    EncodeTwoByteCharacters(chars, ref Unsafe.Add(ref destination, count));
                    return (int)count + 16;
                }
            }
        }

    Scalar:
        for (; i < (uint)length; i++)
        {
            uint c = Unsafe.Add(ref source, i);
            ref byte next = ref Unsafe.Add(ref destination, count);
            if (c >= 0x800)
            {
                if (c - 0xD800 < 0x800)
                {
                    var low = i + 1 < (uint)length ? (uint)Unsafe.Add(ref source, i + 1) - 0xDC00 : uint.MaxValue;
                    if (c >= 0xDC00 || low >= 0x400)
                    {
                        return -1;
                    }

                    // 11110xxx 10xxxxxx 10xxxxxx 10xxxxxx
                    c = 0x1_0000 + ((c - 0xD800) << 10) + low;
                    Unsafe.WriteUnaligned(ref next, 0x8080_80F0 | (c >> 18) | ((c >> 4) & 0x3F00) | ((c << 10) & 0x3F_0000) | ((c << 24) & 0x3F00_0000));
                    count += 4;
                    i++;
                    continue;
                }

                // 1110xxxx 10xxxxxx 10xxxxxx, from the lowest byte of a little-endian value.
                Unsafe.WriteUnaligned(ref next, 0x80_80E0 | (c >> 12) | ((c << 2) & 0x3F00) | ((c << 16) & 0x3F_0000));
                count += 3;
            }
            else if (c >= 0x80)
            {// 110xxxxx 10xxxxxx
                Unsafe.WriteUnaligned(ref next, (ushort)(0x80C0 | (c >> 6) | ((c << 8) & 0x3F00)));
                count += 2;
            }
            else
            {
                next = (byte)c;
                count++;
            }
        }

        return (int)count;
    }

    /// <summary>
    /// Encodes characters of text that starts with an ASCII character, if there is no invalid surrogate. It can store one more byte than the maximum size (3 bytes per character).
    /// </summary>
    /// <param name="source">The first character.</param>
    /// <param name="length">The number of characters.</param>
    /// <param name="destination">The position to write to.</param>
    /// <returns>The number of UTF-8 bytes, or -1 if there is an invalid surrogate, which the encoder of the runtime replaces, or if the encoder of the runtime is faster for the text. The content of the destination is then undefined.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TryEncodeMostlyAscii(ref char source, int length, ref byte destination)
    {
        nuint count = 0;
        nuint i = 0;
        while (i + 8 <= (uint)length)
        {
            // 8 characters are stored as ASCII characters. If another character is among them, the bytes from that position are overwritten.
            var chars = Vector128.LoadUnsafe(ref Unsafe.As<char, ushort>(ref source), i);
            var others = Vector128.GreaterThan(chars, Vector128.Create((ushort)0x7F)).AsByte().ExtractMostSignificantBits();
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, count), NarrowAscii(chars, chars).AsUInt64().ToScalar());
            if (others == 0)
            {
                i += 8;
                count += 8;
                continue;
            }

            var ascii = (nuint)(uint)(BitOperations.TrailingZeroCount(others) >> 1);
            i += ascii;
            count += ascii;

            // The other characters are encoded one by one up to the next ASCII character, so that text of another script is not tested 8 characters at a time.
            var longRun = i + 4; // Accented letters and symbols stand alone or in pairs. Several characters in a row are another script.
            do
            {
                if (i >= longRun && (uint)length - i >= LongMixedTextLength)
                {// Long text of another script that only starts with an ASCII character: the encoder of the runtime is faster than this loop.
                    return -1;
                }

                var written = EncodeCharacter(ref source, i, length, ref Unsafe.Add(ref destination, count));
                if (written < 0)
                {
                    return -1;
                }

                count += (nuint)(uint)written;
                i += (nuint)(uint)(written >> 2) + 1; // A surrogate pair is 4 bytes.
            }
            while (i < (uint)length && Unsafe.Add(ref source, i) > 0x7F);
        }

        while (i < (uint)length)
        {
            var written = EncodeCharacter(ref source, i, length, ref Unsafe.Add(ref destination, count));
            if (written < 0)
            {
                return -1;
            }

            count += (nuint)(uint)written;
            i += (nuint)(uint)(written >> 2) + 1;
        }

        return (int)count;
    }

    /// <summary>
    /// Encodes one character, or two characters that are a surrogate pair. It can store one more byte than the number that it returns.
    /// </summary>
    /// <returns>The number of UTF-8 bytes, which is 4 for a surrogate pair, or -1 if the surrogate is invalid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int EncodeCharacter(ref char source, nuint i, int length, ref byte next)
    {
        uint c = Unsafe.Add(ref source, i);
        if (c < 0x80)
        {
            next = (byte)c;
            return 1;
        }
        else if (c < 0x800)
        {// 110xxxxx 10xxxxxx
            Unsafe.WriteUnaligned(ref next, (ushort)(0x80C0 | (c >> 6) | ((c << 8) & 0x3F00)));
            return 2;
        }
        else if (c - 0xD800 >= 0x800)
        {// 1110xxxx 10xxxxxx 10xxxxxx, from the lowest byte of a little-endian value.
            Unsafe.WriteUnaligned(ref next, 0x80_80E0 | (c >> 12) | ((c << 2) & 0x3F00) | ((c << 16) & 0x3F_0000));
            return 3;
        }

        var low = i + 1 < (uint)length ? (uint)Unsafe.Add(ref source, i + 1) - 0xDC00 : uint.MaxValue;
        if (c >= 0xDC00 || low >= 0x400)
        {
            return -1;
        }

        // 11110xxx 10xxxxxx 10xxxxxx 10xxxxxx
        c = 0x1_0000 + ((c - 0xD800) << 10) + low;
        Unsafe.WriteUnaligned(ref next, 0x8080_80F0 | (c >> 18) | ((c >> 4) & 0x3F00) | ((c << 10) & 0x3F_0000) | ((c << 24) & 0x3F00_0000));
        return 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> NarrowAscii(Vector128<ushort> lower, Vector128<ushort> upper)
        => Sse2.IsSupported ? Sse2.PackUnsignedSaturate(lower.AsInt16(), upper.AsInt16()) : Vector128.Narrow(lower, upper);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetStringHeaderLength(uint byteCount)
        => byteCount <= MessagePackRange.MaxFixStringLength ? 1 : GetLength(GetFormat(StringHeaderFormats, byteCount));

    /// <summary>
    /// Estimates the length of the header of a string, so that the string can be encoded behind it.
    /// </summary>
    /// <param name="source">The first character.</param>
    /// <param name="length">The number of characters.</param>
    /// <returns>The length of the header.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int EstimateStringHeaderLength(ref char source, int length)
    {
        // Text that starts with a character of 3 bytes (such as Japanese) usually consists of such characters.
        return GetStringHeaderLength(source >= 0x800 ? (uint)length * 3 : (uint)length);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteCode(byte code, byte value)
    {
        ref byte destination = ref this.writer.Append(2);
        destination = code;
        Unsafe.Add(ref destination, 1) = value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteCode(byte code, ushort value)
    {
        ref byte destination = ref this.writer.Append(3);
        destination = code;
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteCode(byte code, uint value)
    {
        ref byte destination = ref this.writer.Append(5);
        destination = code;
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteCode(byte code, ulong value)
    {
        ref byte destination = ref this.writer.Append(9);
        destination = code;
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), value);
    }

    /// <summary>
    /// Writes a code and a 32-bit value, of which the format is selected with a table.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="format">The entry of the table.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteFormat(uint value, uint format)
    {
        // The table requires more space than a short value. Near the end of the buffer only the space of the value itself is requested, so that every buffer is filled to the last byte.
        var span = this.writer.GetSpan(0);
        if (span.Length >= FormatStoreLength)
        {
            StoreFormat(ref MemoryMarshal.GetReference(span), value, format);
            this.writer.AdvanceUnchecked(GetLength(format));
        }
        else
        {
            this.WriteFormatAtEnd(value, format);
        }
    }

    /// <summary>
    /// Writes a code and a 64-bit value, of which the format is selected with a table.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="format">The entry of the table.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteFormat(ulong value, uint format)
    {
        var span = this.writer.GetSpan(0);
        if (span.Length >= FormatStoreLength64)
        {
            ref byte destination = ref MemoryMarshal.GetReference(span);
            destination = unchecked((byte)(format >> 8));
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), value << (int)format);
            this.writer.AdvanceUnchecked(GetLength(format));
        }
        else
        {
            this.WriteFormatAtEnd(value, format);
        }
    }

    /// <summary>
    /// Writes a code and a value near the end of the buffer, or to the next buffer. It stores only the bytes of the format.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="format">The entry of the table.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteFormatAtEnd(ulong value, uint format)
    {
        var length = GetLength(format);
        ref byte destination = ref this.writer.Append(length);
        destination = unchecked((byte)(format >> 8));
        for (var i = length - 1; i > 0; i--)
        {
            Unsafe.Add(ref destination, i) = unchecked((byte)value);
            value >>= 8;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteFixExt16(byte typeCode, UInt128 value)
    {
        ref byte destination = ref this.writer.Append(18);
        destination = MessagePackCode.FixExt16;
        Unsafe.Add(ref destination, 1) = typeCode;
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 2), (ulong)(value >> 64));
        BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 10), unchecked((ulong)value));
    }

    /// <summary>
    /// Writes the header of binary data and adds the space of the payload.
    /// </summary>
    /// <param name="length">The number of bytes. It must not be negative.</param>
    /// <returns>A reference to the payload. The caller must write all of it.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref byte AppendBin(int length)
    {
        if (length <= byte.MaxValue)
        {
            ref byte destination = ref this.writer.Append(length + 2);
            destination = MessagePackCode.Bin8;
            Unsafe.Add(ref destination, 1) = (byte)length;
            return ref Unsafe.Add(ref destination, 2);
        }

        return ref this.AppendLargeBin(length);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref byte AppendLargeBin(int length)
    {
        var headerLength = length <= ushort.MaxValue ? 3 : 5;
        ref byte destination = ref this.writer.Append(checked(length + headerLength));
        StoreFormat(ref destination, (uint)length, length <= ushort.MaxValue ? B16 : B32);
        return ref Unsafe.Add(ref destination, headerLength);
    }

    /// <summary>
    /// Writes the header of a string and adds the space of the payload.
    /// </summary>
    /// <param name="length">The number of UTF-8 bytes. It must not be negative.</param>
    /// <returns>A reference to the payload. The caller must write all of it.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref byte AppendString(int length)
    {
        if (length <= MessagePackRange.MaxFixStringLength)
        {
            ref byte destination = ref this.writer.Append(length + 1);
            destination = (byte)(MessagePackCode.MinFixStr | length);
            return ref Unsafe.Add(ref destination, 1);
        }

        return ref this.AppendLargeString(length);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref byte AppendLargeString(int length)
    {
        var format = GetFormat(StringHeaderFormats, (uint)length);
        var headerLength = GetLength(format);
        ref byte destination = ref this.writer.Append(checked(length + headerLength));
        StoreFormat(ref destination, (uint)length, format); // The payload overwrites the bytes that do not belong to the header.
        return ref Unsafe.Add(ref destination, headerLength);
    }

    /// <summary>
    /// Writes a string.
    /// </summary>
    /// <param name="source">The first character. It is not read if the length is 0.</param>
    /// <param name="length">The number of characters.</param>
    private void WriteUtf16(scoped ref char source, int length)
    {
        if (length > MaxShortStringLength || !Vector128.IsHardwareAccelerated || !BitConverter.IsLittleEndian)
        {
            this.WriteUtf16WithEncoding(ref source, length);
            return;
        }

        // The same space as in WriteUtf16WithEncoding is requested.
        ref byte destination = ref this.writer.GetReference((length * 3) + 8);
        if (length <= MessagePackRange.MaxFixStringLength)
        {
            if (TryEncodeShortAscii(ref source, length, ref Unsafe.Add(ref destination, 1)))
            {
                destination = (byte)(MessagePackCode.MinFixStr | length);
                this.writer.AdvanceUnchecked(length + 1);
                return;
            }
        }
        else if (source <= 0x7F)
        {
            var headerLength = GetStringHeaderLength((uint)length);
            if (TryEncodeAscii(ref source, length, ref Unsafe.Add(ref destination, headerLength)))
            {
                this.CompleteString(ref destination, headerLength, length);
                return;
            }
        }

        // If the first character is not an ASCII character, the others usually are not either. Otherwise the text is mostly ASCII, with a few other characters.
        // Starting the encoder of the runtime takes longer than encoding a short string here.
        var estimatedLength = EstimateStringHeaderLength(ref source, length);
        ref byte payload = ref Unsafe.Add(ref destination, estimatedLength);
        var byteCount = source > 0x7F ? TryEncodeCharacters(ref source, length, ref payload) : TryEncodeMostlyAscii(ref source, length, ref payload);
        if (byteCount < 0)
        {
            byteCount = Encoding.UTF8.GetBytes(MemoryMarshal.CreateReadOnlySpan(ref source, length), MemoryMarshal.CreateSpan(ref payload, length * 3));
        }

        this.CompleteString(ref destination, estimatedLength, byteCount);
    }

    /// <summary>
    /// Writes a string of any length and with any characters.
    /// </summary>
    /// <param name="source">The first character. It is not read if the length is 0.</param>
    /// <param name="length">The number of characters.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteUtf16WithEncoding(scoped ref char source, int length)
    {
        // The maximum size is requested, because it is faster than counting the bytes.
        var maxByteCount = Encoding.UTF8.GetMaxByteCount(length);
        ref byte destination = ref this.writer.GetReference(checked(maxByteCount + 5));

        var estimatedLength = length == 0 ? 1 : EstimateStringHeaderLength(ref source, length);
        var byteCount = Encoding.UTF8.GetBytes(MemoryMarshal.CreateReadOnlySpan(ref source, length), MemoryMarshal.CreateSpan(ref Unsafe.Add(ref destination, estimatedLength), maxByteCount));
        this.CompleteString(ref destination, estimatedLength, byteCount);
    }

    /// <summary>
    /// Writes the header of a string that is already encoded, and adds both to the written data.
    /// </summary>
    /// <param name="destination">The position of the header.</param>
    /// <param name="estimatedLength">The space between the position of the header and the encoded string. The string is moved if the length of the header is different.</param>
    /// <param name="byteCount">The number of UTF-8 bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void CompleteString(ref byte destination, int estimatedLength, int byteCount)
    {
        var headerLength = GetStringHeaderLength((uint)byteCount);
        if (headerLength != estimatedLength)
        {
            MemoryMarshal.CreateSpan(ref Unsafe.Add(ref destination, estimatedLength), byteCount).CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref destination, headerLength), byteCount));
        }

        // The string is already there, so only the bytes of the header are stored.
        if (headerLength == 1)
        {
            destination = (byte)(MessagePackCode.MinFixStr | byteCount);
        }
        else if (headerLength == 2)
        {
            destination = MessagePackCode.Str8;
            Unsafe.Add(ref destination, 1) = (byte)byteCount;
        }
        else if (headerLength == 3)
        {
            destination = MessagePackCode.Str16;
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (ushort)byteCount);
        }
        else
        {
            destination = MessagePackCode.Str32;
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (uint)byteCount);
        }

        this.writer.AdvanceUnchecked(byteCount + headerLength);
    }
}
