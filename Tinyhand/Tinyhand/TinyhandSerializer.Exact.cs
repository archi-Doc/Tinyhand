// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using Arc.IO;
using Tinyhand.IO;

namespace Tinyhand;

public static partial class TinyhandSerializer
{
    /// <summary>
    /// Deserializes a value from binary data that contains exactly one value. Bytes after the value cause an exception.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="buffer">The complete data of one value, such as one message.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="TinyhandException">The data is not valid, has extra bytes, or exceeds a limit. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// The structure of the data is checked before an object is created. Extra bytes inside compressed data are rejected too.
    /// </remarks>
    public static T? DeserializeExact<T>(ReadOnlySpan<byte> buffer, TinyhandSerializerOptions? options = null)
    {
        options ??= DefaultOptions;
        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(buffer);
        try
        {
            reader.ApplySecurity(options.Security, ref budget);
            if (options.HasLz4CompressFlag)
            {
                var decompressed = default(ContiguousBuffer);
                try
                {
                    if (TryDecompress(ref reader, ref decompressed))
                    {
                        EnsureEnd(ref reader);
                        var r = reader.CreateSubReader(decompressed.WrittenSpan);
                        return DeserializeSingleValue<T>(ref r, options);
                    }
                }
                finally
                {
                    decompressed.Dispose();
                }
            }

            return DeserializeSingleValue<T>(ref reader, options);
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to deserialize exactly one {typeof(T).FullName} value.", ex);
        }
    }

    /// <summary>
    /// Attempts to deserialize a value from binary data that contains exactly one value, without throwing exceptions.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="buffer">The complete data of one value, such as one message.</param>
    /// <param name="value">The value, or the default value if the method returns false.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns><see langword="true"/> if a value was read; <see langword="false"/> if an error occurred, the data has extra bytes, or the value is null.</returns>
    public static bool TryDeserializeExact<T>(ReadOnlySpan<byte> buffer, [MaybeNullWhen(false)] out T value, TinyhandSerializerOptions? options = null)
    {
        try
        {
            value = DeserializeExact<T>(buffer, options);
            return value is not null;
        }
        catch
        {
            value = default;
            return false;
        }
    }

    internal static void ValidateSingleValue(ref TinyhandReader reader)
    {
        // Validation must not consume the shared allocation/payload budgets a second time.
        TinyhandReader.DeserializationBudget budget = default;
        var validation = reader.ForkForValidation(ref budget);
        validation.Skip();
        EnsureEnd(ref validation);
    }

    internal static void EnsureEnd(ref TinyhandReader reader)
    {
        if (!reader.End)
        {
            throw new TinyhandException("Trailing data follows the deserialized value.");
        }
    }

    private static T? DeserializeSingleValue<T>(ref TinyhandReader reader, TinyhandSerializerOptions options)
    {
        ValidateSingleValue(ref reader);
        var value = options.Resolver.GetFormatter<T>().Deserialize(ref reader, options);
        EnsureEnd(ref reader);
        return value;
    }
}
