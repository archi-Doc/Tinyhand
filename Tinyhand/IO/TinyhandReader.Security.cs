// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Tinyhand.IO;

public ref partial struct TinyhandReader
{
    /// <summary>
    /// Attaches size limits before reading. A restricted reader and all its copies share one cumulative budget;
    /// subsequent calls never reset that budget. Custom formatters should call this before reading or allocating.
    /// </summary>
    /// <param name="security">The security policy for this deserialization.</param>
    /// <remarks>
    /// Reapplying the same limits or an unrestricted policy preserves the existing limits and consumed budget.
    /// Different finite limits cannot be applied to an active restricted reader; create a new reader for a new operation.
    /// </remarks>
    /// <exception cref="TinyhandException">The input exceeds its limit, or different finite limits are already attached.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ApplySecurity(TinyhandSecurity security)
    {
        this.validateStringValues |= security.ValidateStringValues;
        var limits = security.Limits;
        if (limits.IsUnrestricted)
        {
            return;
        }

        if (Unsafe.IsNullRef(ref this.budget))
        {
            this.AttachLimits(limits);
        }
        else if (!ReferenceEquals(this.budget.Limits, limits))
        {
            this.budget.CheckCompatibleLimits(limits);
        }
    }

    /// <summary>Charges the logical storage for a collection before allocating or modifying it.</summary>
    /// <typeparam name="T">The stored element type. For a map, use its key/value pair type.</typeparam>
    /// <param name="count">The declared element or pair count.</param>
    /// <remarks>Copies and sub-readers share this cumulative budget. The charge includes reused storage, but not collection overhead or referenced objects.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ReserveCollectionStorage<T>(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (!Unsafe.IsNullRef(ref this.budget))
        {
            this.budget.ReserveCollectionStorage((long)count * Unsafe.SizeOf<T>());
        }
    }

    /// <summary>
    /// Attaches size limits as <see cref="ApplySecurity(TinyhandSecurity)"/> does, but keeps the budget in the caller's storage.<br/>
    /// An operation that creates its own reader passes a local variable, because neither the reader nor its copies outlive the call.
    /// </summary>
    /// <param name="security">The security policy for this deserialization.</param>
    /// <param name="storage">The storage of the budget, which is initialized if the reader has no limits yet.</param>
    internal void ApplySecurity(TinyhandSecurity security, [UnscopedRef] ref DeserializationBudget storage)
    {
        if (Unsafe.IsNullRef(ref this.budget) && !security.Limits.IsUnrestricted)
        {
            security.Limits.CheckInputLength(this.remaining);
            storage = new DeserializationBudget(security.Limits);
            this.budget = ref storage;
        }

        this.ApplySecurity(security);
    }

    // Only internal, non-allocating lookahead may avoid cumulative charges. Public Fork and reader copies cannot.
    internal readonly TinyhandReader ForkForValidation([UnscopedRef] ref DeserializationBudget storage)
    {
        var reader = this;
        if (!Unsafe.IsNullRef(ref this.budget))
        {
            storage = this.budget;
            reader.budget = ref storage;
        }

        return reader;
    }

    // Commit successful lookahead without re-reading headers and without replacing the budget shared by public reader copies.
    internal void CompleteValidation(int consumed, scoped in DeserializationBudget validated)
    {
        this.Advance(consumed - this.Consumed);
        if (!Unsafe.IsNullRef(ref this.budget))
        {
            this.budget.Commit(in validated);
        }
    }

    internal void ReserveDecompressedBytes(long length)
    {
        if (!Unsafe.IsNullRef(ref this.budget))
        {
            this.budget.ReserveDecompressedBytes(length);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AttachLimits(TinyhandDeserializationLimits limits)
    {// The reader belongs to the caller and may be used by later operations, so its budget is on the heap.
        limits.CheckInputLength(this.remaining);
        this.budget = ref new BudgetHolder(limits).Budget;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ReserveCollection(int count, bool map)
    {
        if (!Unsafe.IsNullRef(ref this.budget))
        {
            this.budget.ReserveCollection(count, map);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ReservePayload(long length, bool text)
    {
        if (!Unsafe.IsNullRef(ref this.budget))
        {
            this.budget.ReservePayload(length, text);
        }
    }

    private sealed class BudgetHolder(TinyhandDeserializationLimits limits)
    {
        private DeserializationBudget budget = new(limits);

        internal ref DeserializationBudget Budget => ref this.budget;
    }

    /// <summary>
    /// The limits of a restricted reader and the amounts that remain for the reader and its copies.
    /// </summary>
    internal struct DeserializationBudget
    {
        private readonly TinyhandDeserializationLimits limits;
        private long remainingElements;
        private long remainingPayloadBytes;
        private long remainingDecompressedBytes;
        private long remainingCollectionBytes;

        internal DeserializationBudget(TinyhandDeserializationLimits limits)
        {
            this.limits = limits;
            this.remainingElements = limits.MaximumTotalElements;
            this.remainingPayloadBytes = limits.MaximumTotalPayloadBytes;
            this.remainingDecompressedBytes = limits.MaximumDecompressedBytes;
            this.remainingCollectionBytes = limits.MaximumTotalCollectionBytes;
        }

        internal readonly TinyhandDeserializationLimits Limits => this.limits;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal readonly void CheckCompatibleLimits(TinyhandDeserializationLimits limits)
        {
            if (limits != TinyhandDeserializationLimits.Unrestricted && limits != this.limits)
            {
                throw new TinyhandException("Different deserialization limits cannot be applied to an active reader.");
            }
        }

        internal void Commit(scoped in DeserializationBudget validated)
        {
            this.remainingElements = Math.Min(this.remainingElements, validated.remainingElements);
            this.remainingPayloadBytes = Math.Min(this.remainingPayloadBytes, validated.remainingPayloadBytes);
            this.remainingDecompressedBytes = Math.Min(this.remainingDecompressedBytes, validated.remainingDecompressedBytes);
            this.remainingCollectionBytes = Math.Min(this.remainingCollectionBytes, validated.remainingCollectionBytes);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void ReserveCollectionStorage(long length)
        {
            if (length > this.remainingCollectionBytes)
            {
                throw new TinyhandException("The collection exceeds the deserialization storage limit.");
            }

            this.remainingCollectionBytes -= length;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ReserveCollection(int count, bool map)
        {
            var elements = map ? 2L * count : count;
            if ((uint)count > (uint)this.limits.MaximumCollectionLength || elements > this.remainingElements)
            {
                ThrowCollectionLimit();
            }

            this.remainingElements -= elements;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ReservePayload(long length, bool text)
        {
            if ((ulong)length > (ulong)(text ? this.limits.MaximumStringBytes : this.limits.MaximumBinaryBytes) || length > this.remainingPayloadBytes)
            {
                ThrowPayloadLimit();
            }

            this.remainingPayloadBytes -= length;
        }

        internal void ReserveDecompressedBytes(long length)
        {
            if (length < 0 || length > this.remainingDecompressedBytes)
            {
                throw new TinyhandException("The compressed data exceeds the deserialization output limit.");
            }

            this.remainingDecompressedBytes -= length;
        }

        [DoesNotReturn]
        private static void ThrowCollectionLimit() => throw new TinyhandException("The collection exceeds the deserialization element limit.");

        [DoesNotReturn]
        private static void ThrowPayloadLimit() => throw new TinyhandException("The value exceeds the deserialization payload limit.");
    }
}
