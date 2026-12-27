// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;

namespace Tinyhand;

/// <summary>
/// Specifies the size limits for deserialization. Instances are immutable: start with a static property, and change limits with <c>with</c>.
/// </summary>
/// <remarks>
/// Data that exceeds a limit causes a <see cref="TinyhandException"/>. Set the limits with <see cref="TinyhandSecurity.WithLimits(TinyhandDeserializationLimits)"/>.<br/>
/// The limits apply to reading only. Larger data is written without an error, but cannot be read until the limits are raised.<br/>
/// The limits do not include memory that is allocated by constructors, callbacks, and custom formatters. Negative values cause an <see cref="ArgumentOutOfRangeException"/>.
/// </remarks>
public sealed record TinyhandDeserializationLimits
{
    /// <summary>
    /// Gets limits that allow all sizes. Use them only if the size of the data is checked in another way.
    /// </summary>
    public static TinyhandDeserializationLimits Unrestricted { get; } = new();

    /// <summary>
    /// Gets the limits of <see cref="TinyhandSecurity.TrustedData"/>.
    /// </summary>
    public static TinyhandDeserializationLimits TrustedData { get; } = new()
    {
        MaximumInputBytes = 64 * 1024 * 1024,
        MaximumDecompressedBytes = 128 * 1024 * 1024,
        MaximumCollectionLength = 2_097_152,
        MaximumTotalElements = 4_194_304,
        MaximumStringBytes = 16 * 1024 * 1024,
        MaximumBinaryBytes = 64 * 1024 * 1024,
        MaximumTotalPayloadBytes = 128 * 1024 * 1024,
    };

    /// <summary>
    /// Gets the limits of <see cref="TinyhandSecurity.UntrustedData"/>.
    /// </summary>
    public static TinyhandDeserializationLimits UntrustedData { get; } = new()
    {
        MaximumInputBytes = 16 * 1024 * 1024,
        MaximumDecompressedBytes = 64 * 1024 * 1024,
        MaximumCollectionLength = 65_536,
        MaximumTotalElements = 1_048_576,
        MaximumStringBytes = 16 * 1024 * 1024,
        MaximumBinaryBytes = 16 * 1024 * 1024,
        MaximumTotalPayloadBytes = 64 * 1024 * 1024,
        MaximumTotalCollectionBytes = 64 * 1024 * 1024,
    };

    /// <summary>
    /// Gets the maximum size of the input, in bytes: 64 MiB for trusted data, and 16 MiB for untrusted data.
    /// </summary>
    /// <remarks>
    /// For text, the limit applies to the binary data that is created from the text. The size of the text itself is not limited, so check it before you call a method for text.
    /// </remarks>
    public int MaximumInputBytes { get; init => field = Nonnegative(value); } = int.MaxValue;

    /// <summary>
    /// Gets the maximum total size of decompressed LZ4 data, in bytes: 128 MiB for trusted data, and 64 MiB for untrusted data.
    /// </summary>
    public int MaximumDecompressedBytes { get; init => field = Nonnegative(value); } = int.MaxValue;

    /// <summary>
    /// Gets the maximum number of elements of one array, or of pairs of one map: 2,097,152 for trusted data, and 65,536 for untrusted data.
    /// </summary>
    public int MaximumCollectionLength { get; init => field = Nonnegative(value); } = int.MaxValue;

    /// <summary>
    /// Gets the maximum number of elements of all arrays and maps. A pair of a map counts as two. The value is 4,194,304 for trusted data, and 1,048,576 for untrusted data.
    /// </summary>
    public long MaximumTotalElements { get; init => field = Nonnegative(value); } = long.MaxValue;

    /// <summary>
    /// Gets the maximum memory for the elements of all collections, in bytes (the number of elements multiplied by the size of an element). There is no limit for trusted data, and 64 MiB for untrusted data.
    /// </summary>
    /// <remarks>
    /// Objects that the elements refer to, and the overhead of the collections, are not included.
    /// </remarks>
    public long MaximumTotalCollectionBytes { get; init => field = Nonnegative(value); } = long.MaxValue;

    /// <summary>
    /// Gets the maximum size of one string, in UTF-8 bytes: 16 MiB for trusted and untrusted data.
    /// </summary>
    public int MaximumStringBytes { get; init => field = Nonnegative(value); } = int.MaxValue;

    /// <summary>
    /// Gets the maximum size of one binary value or extension value, in bytes: 64 MiB for trusted data, and 16 MiB for untrusted data.
    /// </summary>
    public int MaximumBinaryBytes { get; init => field = Nonnegative(value); } = int.MaxValue;

    /// <summary>
    /// Gets the maximum total size of all strings, binary values, and extension values, in bytes: 128 MiB for trusted data, and 64 MiB for untrusted data.
    /// </summary>
    public long MaximumTotalPayloadBytes { get; init => field = Nonnegative(value); } = long.MaxValue;

    internal bool IsUnrestricted => ReferenceEquals(this, Unrestricted);

    internal void CheckInputLength(long length)
    {
        if (length < 0 || length > this.MaximumInputBytes)
        {
            throw new TinyhandException("The input exceeds the maximum deserialization input length.");
        }
    }

    private static int Nonnegative(int value) => value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));

    private static long Nonnegative(long value) => value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
}
