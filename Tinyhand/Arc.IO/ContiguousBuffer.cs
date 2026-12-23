// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;

namespace Arc.IO;

/// <summary>
/// Collects bytes in one contiguous array rented from the shared pool, which is replaced by a larger array when it is full.<br/>
/// This is a mutable structure: pass it by reference, and dispose it to return the array.
/// </summary>
internal struct ContiguousBuffer : IBufferWriter<byte>, IDisposable
{
    private const int MinimumSize = ByteSequence.DefaultVaultSize;

    private byte[]? array;
    private int written;

    /// <summary>Gets the number of bytes written.</summary>
    public readonly int WrittenCount => this.written;

    /// <summary>Gets the written bytes, valid until the buffer grows or is disposed.</summary>
    public readonly ReadOnlySpan<byte> WrittenSpan => new(this.array, 0, this.written);

    /// <inheritdoc/>
    public void Advance(int count)
    {
        if ((uint)count > (uint)((this.array?.Length ?? 0) - this.written))
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        this.written += count;
    }

    /// <inheritdoc/>
    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        this.Ensure(sizeHint);
        return this.array.AsMemory(this.written);
    }

    /// <inheritdoc/>
    public Span<byte> GetSpan(int sizeHint = 0)
    {
        this.Ensure(sizeHint);
        return this.array.AsSpan(this.written);
    }

    /// <summary>Returns the array to the pool.</summary>
    public void Dispose()
    {
        if (this.array is { } array)
        {
            this.array = null;
            this.written = 0;
            ArrayPool<byte>.Shared.Return(array);
        }
    }

    private void Ensure(int sizeHint)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        var capacity = this.array?.Length ?? 0;
        if (capacity - this.written >= Math.Max(sizeHint, 1))
        {
            return;
        }

        // The first array has the requested size. A larger one has at least twice the capacity, so the copies are linear in the total size.
        long size = capacity == 0
            ? (sizeHint == 0 ? MinimumSize : sizeHint)
            : Math.Max((long)this.written + sizeHint, Math.Min(2L * capacity, Array.MaxLength));
        if (size > Array.MaxLength || size <= this.written)
        {
            throw new OutOfMemoryException("The data does not fit into a contiguous buffer.");
        }

        var newArray = ArrayPool<byte>.Shared.Rent((int)size);
        if (this.array is { } array)
        {
            array.AsSpan(0, this.written).CopyTo(newArray);
            ArrayPool<byte>.Shared.Return(array);
        }

        this.array = newArray;
    }
}
