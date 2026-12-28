// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
        BinaryPrimitives.WriteUInt128BigEndian(MemoryMarshal.CreateSpan(ref this.writer.Append(16), 16), value);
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
        else if (count <= ushort.MaxValue)
        {
            this.WriteCode(MessagePackCode.Array16, (ushort)count);
        }
        else
        {
            this.WriteCode(MessagePackCode.Array32, count);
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
    public void WriteMapHeader(uint count)
    {
        if (count <= MessagePackRange.MaxFixMapCount)
        {
            this.writer.Append(1) = (byte)(MessagePackCode.MinFixMap | count);
        }
        else if (count <= ushort.MaxValue)
        {
            this.WriteCode(MessagePackCode.Map16, (ushort)count);
        }
        else
        {
            this.WriteCode(MessagePackCode.Map32, count);
        }
    }

    /// <summary>
    /// Writes an integer in the smallest format (1 to 2 bytes).
    /// </summary>
    /// <param name="value">The value.</param>
    public void Write(byte value)
    {
        if (value <= MessagePackCode.MaxFixInt)
        {
            this.writer.Append(1) = value;
        }
        else
        {
            this.WriteUInt8(value);
        }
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
    public void Write(sbyte value)
    {
        if (value < MessagePackRange.MinFixNegativeInt)
        {
            this.WriteInt8(value);
        }
        else
        {
            this.writer.Append(1) = unchecked((byte)value);
        }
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
    public void Write(ushort value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            this.writer.Append(1) = unchecked((byte)value);
        }
        else if (value <= byte.MaxValue)
        {
            this.WriteCode(MessagePackCode.UInt8, unchecked((byte)value));
        }
        else
        {
            this.WriteUInt16(value);
        }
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
    public void Write(short value)
    {
        if (value >= 0)
        {
            this.Write((ushort)value);
        }
        else
        {
            // negative int(use int)
            if (value >= MessagePackRange.MinFixNegativeInt)
            {
                this.writer.Append(1) = unchecked((byte)value);
            }
            else if (value >= sbyte.MinValue)
            {
                this.WriteCode(MessagePackCode.Int8, unchecked((byte)value));
            }
            else
            {
                this.WriteInt16(value);
            }
        }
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
    public unsafe void Write(uint value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            this.writer.Append(1) = unchecked((byte)value);
        }
        else if (value <= byte.MaxValue)
        {
            this.WriteCode(MessagePackCode.UInt8, unchecked((byte)value));
        }
        else if (value <= ushort.MaxValue)
        {
            this.WriteCode(MessagePackCode.UInt16, (ushort)value);
        }
        else
        {
            this.WriteUInt32(value);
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
        if (value >= 0)
        {
            this.Write((uint)value);
        }
        else
        {
            // negative int(use int)
            if (value >= MessagePackRange.MinFixNegativeInt)
            {
                this.writer.Append(1) = unchecked((byte)value);
            }
            else if (value >= sbyte.MinValue)
            {
                this.WriteCode(MessagePackCode.Int8, unchecked((byte)value));
            }
            else if (value >= short.MinValue)
            {
                this.WriteCode(MessagePackCode.Int16, unchecked((ushort)value));
            }
            else
            {
                this.WriteInt32(value);
            }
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
    public void Write(ulong value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            this.writer.Append(1) = unchecked((byte)value);
        }
        else if (value <= byte.MaxValue)
        {
            this.WriteCode(MessagePackCode.UInt8, unchecked((byte)value));
        }
        else if (value <= ushort.MaxValue)
        {
            this.WriteCode(MessagePackCode.UInt16, (ushort)value);
        }
        else if (value <= uint.MaxValue)
        {
            this.WriteCode(MessagePackCode.UInt32, (uint)value);
        }
        else
        {
            this.WriteUInt64(value);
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
    public void Write(long value)
    {
        if (value >= 0)
        {
            this.Write((ulong)value);
        }
        else
        {
            // negative int(use int)
            if (value >= MessagePackRange.MinFixNegativeInt)
            {
                this.writer.Append(1) = unchecked((byte)value);
            }
            else if (value >= sbyte.MinValue)
            {
                this.WriteCode(MessagePackCode.Int8, unchecked((byte)value));
            }
            else if (value >= short.MinValue)
            {
                this.WriteCode(MessagePackCode.Int16, unchecked((ushort)value));
            }
            else if (value >= int.MinValue)
            {
                this.WriteCode(MessagePackCode.Int32, unchecked((uint)value));
            }
            else
            {
                this.WriteInt64(value);
            }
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
        BuiltinEncoder.WriteExtension(ref this.writer.Append(18), MessagePackExtensionCodes.Int128, unchecked((UInt128)value));
    }

    /// <summary>
    /// Writes an integer as an extension value with a fixed size of 18 bytes, which is specific to Tinyhand.
    /// </summary>
    /// <param name="value">The value.</param>
    public void WriteUInt128(UInt128 value)
    {
        BuiltinEncoder.WriteExtension(ref this.writer.Append(18), MessagePackExtensionCodes.UInt128, value);
    }

    /// <summary>
    /// Writes a boolean.
    /// </summary>
    /// <param name="value">The value.</param>
    public void Write(bool value)
    {
        this.writer.Append(1) = value ? MessagePackCode.True : MessagePackCode.False;
    }

    /// <summary>
    /// Writes a character as an integer.
    /// </summary>
    /// <param name="value">The value.</param>
    public void Write(char value) => this.Write((ushort)value);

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
        int length = src.Length;
        this.WriteBinHeader(length);
        src.CopyTo(MemoryMarshal.CreateSpan(ref this.writer.Append(length), length));
    }

    /// <summary>
    /// Writes binary data with its header.
    /// </summary>
    /// <param name="src">The bytes.</param>
    public void Write(in ReadOnlySequence<byte> src)
    {
        int length = checked((int)src.Length);
        this.WriteBinHeader(length);
        src.CopyTo(MemoryMarshal.CreateSpan(ref this.writer.Append(length), length));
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
        this.WriteStringHeader(length);
        utf8Bytes.CopyTo(MemoryMarshal.CreateSpan(ref this.writer.Append(length), length));
    }

    /// <summary>
    /// Writes a string from UTF-8 text.
    /// </summary>
    /// <param name="utf8Bytes">The UTF-8 text. It is not validated.</param>
    public void WriteString(ReadOnlySpan<byte> utf8Bytes)
    {
        var length = utf8Bytes.Length;
        this.WriteStringHeader(length);
        utf8Bytes.CopyTo(MemoryMarshal.CreateSpan(ref this.writer.Append(length), length));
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
        else if (byteCount <= byte.MaxValue)
        {
            ref byte destination = ref this.writer.Append(2, byteCount + 2);
            destination = MessagePackCode.Str8;
            Unsafe.Add(ref destination, 1) = (byte)byteCount;
        }
        else if (byteCount <= ushort.MaxValue)
        {
            ref byte destination = ref this.writer.Append(3, byteCount + 3);
            destination = MessagePackCode.Str16;
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (ushort)byteCount);
        }
        else
        {
            ref byte destination = ref this.writer.Append(5, checked(byteCount + 5));
            destination = MessagePackCode.Str32;
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (uint)byteCount);
        }
    }

    /// <summary>
    /// Writes a string.
    /// </summary>
    /// <param name="value">The string, or null to write nil.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public unsafe void Write(string? value)
    {
        if (value == null)
        {
            this.WriteNil();
            return;
        }

        ref byte buffer = ref this.WriteString_PrepareSpan(value.Length, out int bufferSize, out int useOffset);
        fixed (char* pValue = value)
        {
            fixed (byte* pBuffer = &buffer)
            {
                int byteCount = Encoding.UTF8.GetBytes(pValue, value.Length, pBuffer + useOffset, bufferSize);
                this.WriteString_PostEncoding(pBuffer, useOffset, byteCount);
            }
        }
    }

    /// <summary>
    /// Writes a string.
    /// </summary>
    /// <param name="value">The characters.</param>
    public unsafe void Write(scoped ReadOnlySpan<char> value)
    {
        ref byte buffer = ref this.WriteString_PrepareSpan(value.Length, out int bufferSize, out int useOffset);
        fixed (byte* pBuffer = &buffer)
        {
            int byteCount = Encoding.UTF8.GetBytes(value, new Span<byte>(pBuffer + useOffset, bufferSize));
            this.WriteString_PostEncoding(pBuffer, useOffset, byteCount);
        }
    }

    /// <summary>
    /// Writes the header of an extension value. Write exactly the announced number of bytes after it with <see cref="WriteRaw(ReadOnlySpan{byte})"/>.
    /// </summary>
    /// <param name="extensionHeader">The type code and the length of the content.</param>
    public void WriteExtensionFormatHeader(ExtensionHeader extensionHeader)
    {
        var length = extensionHeader.Length;
        var typeCode = extensionHeader.TypeCode;
        var fixedCode = length switch
        {
            1 => MessagePackCode.FixExt1,
            2 => MessagePackCode.FixExt2,
            4 => MessagePackCode.FixExt4,
            8 => MessagePackCode.FixExt8,
            16 => MessagePackCode.FixExt16,
            _ => default,
        };

        if (fixedCode != default)
        {
            this.WriteCode(fixedCode, typeCode);
        }
        else if (length <= byte.MaxValue)
        {
            ref byte destination = ref this.writer.Append(3, (int)length + 3);
            destination = MessagePackCode.Ext8;
            Unsafe.Add(ref destination, 1) = (byte)length;
            Unsafe.Add(ref destination, 2) = typeCode;
        }
        else if (length <= ushort.MaxValue)
        {
            ref byte destination = ref this.writer.Append(4, (int)length + 4);
            destination = MessagePackCode.Ext16;
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), (ushort)length);
            Unsafe.Add(ref destination, 3) = typeCode;
        }
        else
        {
            ref byte destination = ref this.writer.Append(6);
            destination = MessagePackCode.Ext32;
            BuiltinEncoder.WriteBigEndian(ref Unsafe.Add(ref destination, 1), length);
            Unsafe.Add(ref destination, 5) = typeCode;
        }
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

        Span<byte> span = this.writer.GetSpan(checked(maxByteCount + 6));

        // Invalid sequences are replaced (as Encoding.UTF8 does in Write(string)) rather than
        // silently truncating the identifier at the first one.
        Utf8.FromUtf16(source, span.Slice(6), out var _, out var bytesWritten, replaceInvalidSequences: true);

        span[0] = MessagePackCode.Ext32;
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(1), (uint)bytesWritten);
        span[5] = MessagePackExtensionCodes.Identifier;

        this.writer.Advance(bytesWritten + 6);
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
    /// Estimates the length of the header required for a given string.
    /// </summary>
    /// <param name="characterLength">The length of the string to be written, in characters.</param>
    /// <param name="bufferSize">Receives the guaranteed length of the returned buffer.</param>
    /// <param name="encodedBytesOffset">Receives the offset within the returned buffer to write the encoded string to.</param>
    /// <returns>
    /// A reference to the first byte in the buffer.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref byte WriteString_PrepareSpan(int characterLength, out int bufferSize, out int encodedBytesOffset)
    {
        // MaxByteCount -> WritePrefix -> GetBytes has some overheads of `MaxByteCount`
        // solves heuristic length check

        // ensure buffer by MaxByteCount(faster than GetByteCount)
        bufferSize = checked(Encoding.UTF8.GetMaxByteCount(characterLength) + 5);
        ref byte buffer = ref this.writer.GetReference(bufferSize);

        int useOffset;
        if (characterLength <= MessagePackRange.MaxFixStringLength)
        {
            useOffset = 1;
        }
        else if (characterLength <= byte.MaxValue)
        {
            useOffset = 2;
        }
        else if (characterLength <= ushort.MaxValue)
        {
            useOffset = 3;
        }
        else
        {
            useOffset = 5;
        }

        encodedBytesOffset = useOffset;
        bufferSize -= useOffset;
        return ref buffer;
    }

    /// <summary>
    /// Finalizes an encoding of a string.
    /// </summary>
    /// <param name="pBuffer">A pointer obtained from a prior call to <see cref="WriteString_PrepareSpan"/>.</param>
    /// <param name="estimatedOffset">The offset obtained from a prior call to <see cref="WriteString_PrepareSpan"/>.</param>
    /// <param name="byteCount">The number of bytes used to actually encode the string.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private unsafe void WriteString_PostEncoding(byte* pBuffer, int estimatedOffset, int byteCount)
    {
        // move body and write prefix
        if (byteCount <= MessagePackRange.MaxFixStringLength)
        {
            Debug.Assert(estimatedOffset == 1); // Each character has at least one byte, so the estimation is based on the same or a smaller length.
            pBuffer[0] = (byte)(MessagePackCode.MinFixStr | byteCount);
            this.writer.AdvanceUnchecked(byteCount + 1);
        }
        else if (byteCount <= byte.MaxValue)
        {
            if (estimatedOffset != 2)
            {
                Buffer.MemoryCopy(pBuffer + estimatedOffset, pBuffer + 2, byteCount, byteCount);
            }

            pBuffer[0] = MessagePackCode.Str8;
            pBuffer[1] = unchecked((byte)byteCount);
            this.writer.AdvanceUnchecked(byteCount + 2);
        }
        else if (byteCount <= ushort.MaxValue)
        {
            if (estimatedOffset != 3)
            {
                Buffer.MemoryCopy(pBuffer + estimatedOffset, pBuffer + 3, byteCount, byteCount);
            }

            pBuffer[0] = MessagePackCode.Str16;
            BuiltinEncoder.WriteBigEndian(ref pBuffer[1], (ushort)byteCount);
            this.writer.AdvanceUnchecked(byteCount + 3);
        }
        else
        {
            if (estimatedOffset != 5)
            {
                Buffer.MemoryCopy(pBuffer + estimatedOffset, pBuffer + 5, byteCount, byteCount);
            }

            pBuffer[0] = MessagePackCode.Str32;
            BuiltinEncoder.WriteBigEndian(ref pBuffer[1], (uint)byteCount);
            this.writer.AdvanceUnchecked(byteCount + 5);
        }
    }
}
