// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using Arc.Collections;

#pragma warning disable SA1124

namespace Arc.IO;

/// <summary>
/// A buffer writer that stores data in segments of pooled memory. It grows without copying data. Dispose it after use.
/// </summary>
/// <example>
/// <code>
/// using var sequence = new ByteSequence();
/// TinyhandSerializer.Serialize(sequence, person);
/// foreach (ReadOnlyMemory&lt;byte&gt; segment in sequence.ToReadOnlySequence())
/// {
///     stream.Write(segment.Span);
/// }
/// </code>
/// </example>
public class ByteSequence : IBufferWriter<byte>, IDisposable
{
    /// <summary>
    /// The minimum size of a segment, in bytes (32 KiB).
    /// </summary>
    public const int DefaultVaultSize = 32 * 1024;

    /// <summary>
    /// The length, in bytes, from which a copy of the data is written to an array that is not cleared first.
    /// </summary>
    internal const int UninitializedArrayLength = 24 * 1024; // From 16 to 20 KB it was slower than a cleared array when the caller allocates other objects in between.

    #region FieldAndProperty

    private ByteVault? firstVault;
    private ByteVault? lastVault;
    private BytePool.RentedArray? contiguousArray; // A copy of all vaults.

    #endregion

    /// <summary>
    /// Copies the data to pooled memory.
    /// </summary>
    /// <returns>The data. It stays valid after this instance is disposed. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="OverflowException">The data is larger than 2 GB.</exception>
    public BytePool.RentedMemory ToRentMemory()
    {
        if (this.firstVault == null)
        {
            return default;
        }
        else if (this.firstVault == this.lastVault)
        {// Single vault
            var memory = BytePool.Default.Rent(this.firstVault.Size).AsMemory(0, this.firstVault.Size);
            this.firstVault.RentArray.Array.AsSpan(0, this.firstVault.Size).CopyTo(memory.Span);
            return memory;
        }
        else
        {// Multiple vaults
            var size = checked((int)(this.lastVault!.RunningIndex + this.lastVault!.Size));
            var memory = BytePool.Default.Rent(size).AsMemory(0, size);
            var span = memory.Span;
            var vault = this.firstVault;
            while (vault is not null)
            {
                vault.Memory.Slice(0, vault.Size).Span.CopyTo(span);
                span = span.Slice(vault.Size);
                vault = vault.Next as ByteVault;
            }

            return memory;
        }
    }

    /// <summary>
    /// Gets the data without copying it.
    /// </summary>
    /// <returns>The data. It is valid until this instance is written to or disposed.</returns>
    public ReadOnlySequence<byte> ToReadOnlySequence()
    {
        return this.firstVault == null
            ? ReadOnlySequence<byte>.Empty
            : new ReadOnlySequence<byte>(this.firstVault, 0, this.lastVault!, this.lastVault!.Size);
    }

    /// <summary>
    /// Gets the data as contiguous memory. It is copied only if it has more than one segment.
    /// </summary>
    /// <returns>The data. It is valid until this instance is written to or disposed.</returns>
    public ReadOnlyMemory<byte> ToReadOnlyMemory()
    {
        if (this.firstVault == null)
        {
            return default;
        }
        else if (this.firstVault == this.lastVault)
        {// Single vault
            return new ReadOnlyMemory<byte>(this.firstVault.RentArray.Array, 0, this.firstVault.Size);
        }
        else
        {// Multiple vaults
            return this.ToArray();
        }
    }

    /// <summary>
    /// Gets the data as a contiguous span. It is copied only if it has more than one segment.
    /// </summary>
    /// <returns>The data. It is valid until this instance is written to or disposed.</returns>
    public ReadOnlySpan<byte> ToReadOnlySpan() => this.ToReadOnlySpan(0);

    /// <summary>
    /// Adds bytes that were written to the memory of <see cref="GetMemory(int)"/> or <see cref="GetSpan(int)"/>.
    /// </summary>
    /// <param name="count">The number of bytes.</param>
    /// <exception cref="InvalidOperationException">No memory has been requested.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative, or larger than the memory.</exception>
    public void Advance(int count)
    {
        if (this.lastVault == null)
        {
            throw new InvalidOperationException("Cannot advance before acquiring memory.");
        }

        this.lastVault.Advance(count);
    }

    /// <summary>
    /// Returns the memory to the pool and removes the data. The instance can be used again after that.
    /// </summary>
    public void Dispose()
    {
        var current = this.firstVault;
        while (current != null)
        {
            var next = (ByteVault?)current.Next;

            current.RentArray.Return();
            current.Clear();

            current = next;
        }

        this.firstVault = this.lastVault = null;
        this.contiguousArray?.Return();
        this.contiguousArray = null;
    }

    /// <summary>
    /// Gets memory to write to. Call <see cref="Advance(int)"/> after writing.
    /// </summary>
    /// <param name="sizeHint">The minimum size, in bytes, or 0 for any size.</param>
    /// <returns>The memory. It can be larger than requested.</returns>
    public Memory<byte> GetMemory(int sizeHint = 0) => this.GetVault(sizeHint).RemainingMemory;

    /// <summary>
    /// Gets memory to write to. Call <see cref="Advance(int)"/> after writing.
    /// </summary>
    /// <param name="sizeHint">The minimum size, in bytes, or 0 for any size.</param>
    /// <returns>The memory. It can be larger than requested.</returns>
    public Span<byte> GetSpan(int sizeHint = 0) => this.GetVault(sizeHint).RemainingSpan;

    /// <summary>
    /// Copies the data to a new array with the exact size. A large array is not cleared first, because every byte is written.
    /// </summary>
    /// <returns>The copy.</returns>
    internal byte[] ToArray()
    {
        var sequence = this.ToReadOnlySequence();
        var length = checked((int)sequence.Length);
        if (length < UninitializedArrayLength)
        {
            return sequence.ToArray();
        }

        var array = GC.AllocateUninitializedArray<byte>(length);
        sequence.CopyTo(array); // Not a loop over the vaults: with the concurrent garbage collector, that was slower for large arrays.
        return array;
    }

    /// <summary>
    /// Gets the written data followed by <paramref name="pending"/> bytes that were written to the last vault but not advanced yet.
    /// </summary>
    /// <param name="pending">The number of bytes written after the last <see cref="Advance(int)"/>.</param>
    /// <returns>The data; a single vault is returned without copying.</returns>
    internal ReadOnlySpan<byte> ToReadOnlySpan(int pending)
    {
        if (this.firstVault == null)
        {
            return default;
        }
        else if (this.firstVault == this.lastVault)
        {// Single vault
            return new ReadOnlySpan<byte>(this.firstVault.RentArray.Array, 0, this.firstVault.Size + pending);
        }
        else
        {// Multiple vaults
            var lastVault = this.lastVault!;
            var length = checked((int)(lastVault.RunningIndex + lastVault.Size + pending));
            if (this.contiguousArray is null || this.contiguousArray.Array.Length < length)
            {
                this.contiguousArray?.Return();
                this.contiguousArray = BytePool.Default.Rent(length);
            }

            var array = this.contiguousArray.Array;
            var span = array.AsSpan();
            for (var vault = this.firstVault; vault != lastVault; vault = (ByteVault)vault.Next!)
            {
                vault.RentArray.Array.AsSpan(0, vault.Size).CopyTo(span);
                span = span.Slice(vault.Size);
            }

            lastVault.RentArray.Array.AsSpan(0, lastVault.Size + pending).CopyTo(span);
            return array.AsSpan(0, length);
        }
    }

    private ByteVault GetVault(int sizeHint)
    {
        int bufferSizeToAllocate = 0;

        if (sizeHint == 0)
        {
            if (this.lastVault == null || this.lastVault.Remaining == 0)
            {
                bufferSizeToAllocate = DefaultVaultSize;
            }
        }
        else
        {
            if (this.lastVault == null || this.lastVault.Remaining < sizeHint)
            {
                bufferSizeToAllocate = Math.Max(sizeHint, DefaultVaultSize);
            }
        }

        if (bufferSizeToAllocate > 0)
        {
            var vault = new ByteVault(BytePool.Default.Rent(bufferSizeToAllocate));
            this.AddVault(vault);
        }

        return this.lastVault!;
    }

    private void AddVault(ByteVault vault)
    {
        if (this.lastVault == null)
        {
            this.firstVault = this.lastVault = vault;
        }
        else
        {
            if (this.lastVault.Size > 0)
            {// Add a new block.
                this.lastVault.SetNext(vault);
            }
            else
            {// The last block is completely unused. Replace it instead of appending to it.
                var current = this.firstVault!;
                if (this.firstVault == this.lastVault)
                { // Only one vault.
                    this.firstVault = vault;
                }
                else
                {
                    while (current.Next != this.lastVault)
                    {
                        current = (ByteVault)current.Next!;
                    }
                }

                this.lastVault.RentArray.Return();
                this.lastVault.Clear();

                current.SetNext(vault);
            }

            this.lastVault = vault;
        }
    }

    private class ByteVault : ReadOnlySequenceSegment<byte>
    {
        public ByteVault(BytePool.RentedArray rentArray)
        {
            this.RentArray = rentArray;
            this.Memory = rentArray.Array;
        }

        internal BytePool.RentedArray RentArray { get; set; }

        internal int Size { get; set; }

        internal int Remaining => this.RentArray.Array.Length - this.Size;

        internal Memory<byte> RemainingMemory => this.RentArray.Array.AsMemory(this.Size);

        internal Span<byte> RemainingSpan => this.RentArray.Array.AsSpan(this.Size);

        internal void Advance(int count)
        {
            if ((uint)count > (uint)this.Remaining)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            this.Size += count;
        }

        internal void SetNext(ByteVault next)
        {
            this.Next = next;
            next.RunningIndex = this.RunningIndex + this.Size;
            this.Memory = this.Memory.Slice(0, this.Size);
        }

        internal void Clear()
        {
            this.Memory = default;
            this.Next = null;
            this.RunningIndex = 0;
            this.Size = 0;
            this.RentArray = null!;
        }
    }
}
