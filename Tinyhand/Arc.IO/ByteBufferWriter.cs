// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using Arc.Collections;

#pragma warning disable SA1124
#pragma warning disable SA1202 // Elements should be ordered by access

namespace Arc.IO;

/// <summary>
/// Writes bytes to an <see cref="IBufferWriter{T}"/>, or to a buffer that grows with pooled memory. <see cref="Tinyhand.IO.TinyhandWriter"/> and <see cref="TinyhandRawWriter"/> are based on this type.
/// </summary>
/// <remarks>
/// Dispose every writer that you create, on the same thread and before an <c>await</c>. Do not copy a writer, and pass it by reference.
/// </remarks>
public ref struct ByteBufferWriter
{
    [ThreadStatic]
    private static byte[]? primaryBuffer;
    [ThreadStatic]
    private static byte[]? secondaryBuffer;
    [ThreadStatic]
    private static bool primaryInUse;
    [ThreadStatic]
    private static bool secondaryInUse;

    // Nested serialization rents its own buffer instead of overwriting an active writer.
    internal static ByteBufferWriter CreateFromThreadStaticBuffer(bool secondary = false)
    {
        ref var inUse = ref (secondary ? ref secondaryInUse : ref primaryInUse);
        if (inUse)
        {
            return new ByteBufferWriter(BytePool.Default.Rent(Tinyhand.TinyhandSerializer.InitialBufferSize));
        }

        ref var buffer = ref (secondary ? ref secondaryBuffer : ref primaryBuffer);
        buffer ??= new byte[Tinyhand.TinyhandSerializer.InitialBufferSize];
        inUse = true;
        return new ByteBufferWriter(buffer) { threadStaticSlot = secondary ? (byte)2 : (byte)1 };
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ByteBufferWriter"/> struct that writes to a buffer writer. Call <see cref="Flush"/> after the last byte.
    /// </summary>
    /// <param name="bufferWriter">The buffer writer that receives the data.</param>
    public ByteBufferWriter(IBufferWriter<byte> bufferWriter)
    { // Use other IBufferWriter instance (this.bufferWriter != null).
        this.byteSequence = null;
        this.bufferWriter = bufferWriter;
        this.span = this.bufferWriter.GetSpan();
        this.spanSize = 0;
        this.spanWritten = 0;
        this.initialBuffer = null;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ByteBufferWriter"/> struct that writes to your array first, and to pooled memory if the array is too small.
    /// </summary>
    /// <param name="initialBuffer">The array.</param>
    public ByteBufferWriter(byte[] initialBuffer)
    { // Use initial buffer and ByteSequence (this.bufferWriter null -> not null, this.initialBuffer not null -> null).
        this.byteSequence = null;
        this.bufferWriter = null!;
        this.span = initialBuffer.AsSpan();
        this.spanSize = 0;
        this.spanWritten = 0;
        this.initialBuffer = initialBuffer;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ByteBufferWriter"/> struct that writes to a rented array first, and to more pooled memory if the array is too small.
    /// </summary>
    /// <param name="array">The rented array. The writer returns it to the pool.</param>
    public ByteBufferWriter(BytePool.RentedArray array)
    { // Use ByteArrayPool.Owner and ByteSequence (this.bufferWriter null -> not null, this.initialBuffer not null -> null).
        this.byteSequence = null;
        this.bufferWriter = null!;
        this.span = array.AsSpan();
        this.spanSize = 0;
        this.spanWritten = 0;
        this.initialBuffer = array.Array;
        this.array = array;
    }

    #region FieldAndProperty

    private ByteSequence? byteSequence; // Fast byte sequence class.
    private IBufferWriter<byte> bufferWriter; // IBufferWriter instance.

    private Span<byte> span; // A byte span to be consumed.
    private int spanSize; // The size of the span.
    // private Span<byte> originalSpan; // The original (not sliced) version of the span.
    private long spanWritten; // The size of the written span.
    private byte[]? initialBuffer; // The initial buffer.
    private BytePool.RentedArray? array;
    private byte threadStaticSlot;

    #endregion

    /// <summary>
    /// Returns the buffers of the writer. Spans, memory, and sequences of the writer are then not valid.
    /// </summary>
    public void Dispose()
    {
        if (this.threadStaticSlot != 0)
        {
            if (this.threadStaticSlot == 1)
            {
                primaryInUse = false;
            }
            else
            {
                secondaryInUse = false;
            }

            this.threadStaticSlot = 0;
        }

        if (this.byteSequence is not null)
        {
            this.byteSequence.Dispose();
            this.byteSequence = default;
        }

        if (this.array is not null)
        {
            this.array.Return();
            this.array = default;
        }
    }

    /// <summary>
    /// Makes sure that the next bytes can be written to one buffer.
    /// </summary>
    /// <param name="sizeHint">The number of bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] // Hot path.
    public void Ensure(int sizeHint = 1)
    {
        if (this.span.Length < sizeHint)
        {
            this.Allocate(sizeHint);
        }
    }

    /// <summary>
    /// Acquires a new span to write to, with an optional minimum size.
    /// </summary>
    /// <param name="sizeHint">The minimum size of the requested buffer.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Allocate(int sizeHint = 1)
    {
        this.Flush();

        if (this.bufferWriter == null)
        { // Create an instance of ByteSequence.
            this.byteSequence = new ByteSequence();
            this.bufferWriter = this.byteSequence;
        }

        var memory = this.bufferWriter.GetMemory(sizeHint);
        this.span = memory.Span; // this.spanSize is already initialized in Flush().
    }

    /// <summary>
    /// Gets memory to write to directly. Call <see cref="Advance(int)"/> after writing.
    /// </summary>
    /// <param name="sizeHint">The minimum size, in bytes.</param>
    /// <returns>The memory. It can be larger than requested.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] // Hot path.
    public Span<byte> GetSpan(int sizeHint)
    {
        if (this.span.Length < sizeHint)
        {
            this.Allocate(sizeHint);
        }

        return this.span;
    }

    /// <summary>
    /// Gets a reference to the memory to write to directly. Call <see cref="Advance(int)"/> after writing.
    /// </summary>
    /// <param name="sizeHint">The minimum size, in bytes.</param>
    /// <returns>A reference to the first byte.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref byte GetReference(int sizeHint)
    {
        if (this.span.Length < sizeHint)
        {
            this.Allocate(sizeHint);
        }

        return ref this.span.GetPinnableReference();
    }

    /// <summary>
    /// Commits the data to the <see cref="IBufferWriter{T}"/> of the writer. The <c>FlushAndGet...</c> methods call it automatically.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Flush()
    {
        if (this.spanSize > 0)
        {
            if (this.bufferWriter == null)
            { // Initial buffer to ByteSequence.
                this.byteSequence = new ByteSequence();
                this.bufferWriter = this.byteSequence;
                var span = this.bufferWriter.GetSpan(this.spanSize);
                this.initialBuffer.AsSpan(0, this.spanSize).CopyTo(span);
                this.initialBuffer = default;
                if (this.array is not null)
                {
                    this.array.Return();
                    this.array = default;
                }
            }

            this.spanWritten += this.spanSize;
            this.bufferWriter.Advance(this.spanSize);
            this.span = default;
            this.spanSize = 0;
        }
    }

    /// <summary>
    /// Gets the written data as pooled memory that you own. Do not write to the writer after this call, but dispose it.
    /// </summary>
    /// <returns>The data. It stays valid after the writer is disposed. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public BytePool.RentedMemory FlushAndGetRentMemory()
    {
        if (this.bufferWriter == null)
        { // Initial Buffer
            if (this.array is { } rentArray)
            {
                this.array = default; // Prevent double return.
                return rentArray.AsMemory(0, this.spanSize);
            }
            else
            {
                return BytePool.RentedMemory.CreateFrom(this.initialBuffer.AsSpan(0, this.spanSize).ToArray(), 0, this.spanSize);
            }
        }

        this.Flush();

        if (this.byteSequence == null)
        {
            throw new InvalidOperationException("FlushAndGetMemoryOwner() is not supported for external IBufferWriter<byte>.");
        }

        return this.byteSequence.ToRentMemory();
    }

    /// <summary>
    /// Gets a copy of the written data.
    /// </summary>
    /// <returns>A new array with the exact size.</returns>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public byte[] FlushAndGetArray()
    {
        if (this.bufferWriter == null)
        { // Initial Buffer
            return this.initialBuffer.AsSpan(0, this.spanSize).ToArray();
        }

        this.Flush();

        if (this.byteSequence == null)
        {
            throw new InvalidOperationException("FlushAndGetArray() is not supported for external IBufferWriter<byte>.");
        }

        return this.byteSequence.ToReadOnlySequence().ToArray();
    }

    /// <summary>
    /// Gets the written data without copying it.
    /// </summary>
    /// <returns>The data. It is valid until the writer is used again or disposed.</returns>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public ReadOnlySequence<byte> FlushAndGetReadOnlySequence()
    {
        if (this.bufferWriter == null)
        { // Initial Buffer
            return this.spanSize == 0 ? ReadOnlySequence<byte>.Empty : new ReadOnlySequence<byte>(this.initialBuffer!, 0, this.spanSize);
        }

        this.Flush();

        if (this.byteSequence == null)
        {
            throw new InvalidOperationException("FlushAndGetReadOnlySequence() is not supported for external IBufferWriter<byte>.");
        }

        return this.byteSequence.ToReadOnlySequence();
    }

    /// <summary>
    /// Gets the written data. It is not copied if it fits in the initial buffer.
    /// </summary>
    /// <param name="array">The array that contains the data. It can be larger than the data.</param>
    /// <param name="written">The number of bytes that are valid.</param>
    /// <param name="isInitialBuffer"><see langword="true"/> if the array is the initial buffer, which is valid until the writer is used again or disposed; <see langword="false"/> if it is a new array.</param>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public void FlushAndGetArray(out byte[] array, out int written, out bool isInitialBuffer)
    {
        if (this.bufferWriter == null)
        { // Initial Buffer
            array = this.initialBuffer ?? [];
            written = this.spanSize;
            isInitialBuffer = true;
            return;
        }

        this.Flush();

        if (this.byteSequence == null)
        {
            throw new InvalidOperationException("FlushAndGetArray() is not supported for external IBufferWriter<byte>.");
        }

        array = this.byteSequence.ToReadOnlySequence().ToArray();
        written = array.Length;
        isInitialBuffer = false;
    }

    /// <summary>
    /// Gets the written data. It is not copied if it fits in the initial buffer.
    /// </summary>
    /// <param name="memory">The data.</param>
    /// <param name="isInitialBuffer"><see langword="true"/> if the memory is a part of the initial buffer, which is valid until the writer is used again or disposed; <see langword="false"/> if it is a new array.</param>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public void FlushAndGetMemory(out Memory<byte> memory, out bool isInitialBuffer)
    {
        if (this.bufferWriter == null)
        { // Initial Buffer
            memory = this.initialBuffer.AsMemory(0, this.spanSize);
            isInitialBuffer = true;
            return;
        }

        this.Flush();

        if (this.byteSequence == null)
        {
            throw new InvalidOperationException("FlushAndGetMemory() is not supported for external IBufferWriter<byte>.");
        }

        memory = this.byteSequence.ToReadOnlySequence().ToArray().AsMemory();
        isInitialBuffer = false;
    }

    /// <summary>
    /// Gets the written data. It is not copied if it is in one buffer.
    /// </summary>
    /// <param name="span">The data. It is valid until the writer is used again or disposed.</param>
    /// <param name="isInitialBuffer"><see langword="true"/> if the data is in the initial buffer.</param>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
    public void FlushAndGetReadOnlySpan(out ReadOnlySpan<byte> span, out bool isInitialBuffer)
    {
        if (this.bufferWriter == null)
        { // Initial Buffer
            span = this.initialBuffer.AsSpan(0, this.spanSize);
            isInitialBuffer = true;
            return;
        }

        this.Flush();

        if (this.byteSequence == null)
        {
            throw new InvalidOperationException("FlushAndGetReadOnlySequence() is not supported for external IBufferWriter<byte>.");
        }

        span = this.byteSequence.ToReadOnlySpan();
        isInitialBuffer = false;
    }

    /// <summary>
    /// Gets the written data without committing the pending bytes, so that a copy of this writer can read it
    /// while the original keeps a consistent state.
    /// </summary>
    /// <returns>The written data, valid until the writer is reused or disposed.</returns>
    internal readonly ReadOnlySpan<byte> PeekWrittenSpan()
    {
        if (this.bufferWriter == null)
        { // Initial Buffer
            return this.initialBuffer.AsSpan(0, this.spanSize);
        }

        if (this.byteSequence == null)
        {
            throw new InvalidOperationException("Reading the written data is not supported for external IBufferWriter<byte>.");
        }

        return this.byteSequence.ToReadOnlySpan(this.spanSize);
    }

    /// <summary>
    /// Adds bytes that were written to the memory of <see cref="GetSpan(int)"/>.
    /// </summary>
    /// <param name="count">The number of bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] // Hot path.
    public void Advance(int count)
    {
        this.spanSize += count;
        this.span = this.span.Slice(count); // Faster then position++
    }

    /// <summary>
    /// Gets the number of bytes that have been written.
    /// </summary>
    public long Written => this.spanWritten + this.spanSize;

    /// <summary>
    /// Writes bytes.
    /// </summary>
    /// <param name="source">The bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(scoped ReadOnlySpan<byte> source)
    {
        if (this.span.Length >= source.Length)
        {
            source.CopyTo(this.span);
            this.Advance(source.Length);
        }
        else
        {
            this.WriteMultiBuffer(source);
        }
    }

    private void WriteMultiBuffer(scoped ReadOnlySpan<byte> source)
    {
        int copiedBytes = 0;
        int bytesLeftToCopy = source.Length;
        while (bytesLeftToCopy > 0)
        {
            if (this.span.Length == 0)
            {
                this.Allocate(); // Not the rest of the source: each segment becomes an LZ4 block, and a receiver can limit the size of a block.
            }

            var writable = Math.Min(bytesLeftToCopy, this.span.Length);
            source.Slice(copiedBytes, writable).CopyTo(this.span);
            copiedBytes += writable;
            bytesLeftToCopy -= writable;
            this.Advance(writable);
        }
    }
}
