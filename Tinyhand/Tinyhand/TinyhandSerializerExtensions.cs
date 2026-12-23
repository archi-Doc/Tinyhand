// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using Arc.Collections;
using Arc.IO;
using Tinyhand.IO;

namespace Tinyhand;

/// <summary>
/// Adds binary serialization, signature generation, and hashing to Tinyhand object instances.
/// </summary>
public static partial class TinyhandSerializerExtensions
{
    /// <summary>
    /// Calculates the XXHash3 hash value for the specified value.
    /// </summary>
    /// <param name="value">The value to calculate the hash for.</param>
    /// <returns>The XXHash3 hash of the serialized bytes, or zero if serialization fails.</returns>
    public static ulong GetXxHash3(this ITinyhandSerializable value)
    {
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            value.Serialize(ref writer, TinyhandSerializer.DefaultOptions);
            writer.FlushAndGetReadOnlySpan(out var span, out _);
            return Arc.Crypto.XxHash3.Hash64(span);
        }
        catch
        {
            return 0;
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Serializes the Tinyhand object to a byte array.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The serialization options. If null, default options will be used.</param>
    /// <returns>A byte array containing the serialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when serialization fails.</exception>
    public static byte[] Serialize(this ITinyhandSerializable value, TinyhandSerializerOptions? options = null)
    {
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            SerializeInternal(value, ref writer, options);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Serializes the Tinyhand object to pooled memory.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The serialization options. If null, default options will be used.</param>
    /// <returns>The serialized bytes. Return the memory to its pool after use.</returns>
    /// <exception cref="TinyhandException">Thrown when serialization fails.</exception>
    public static BytePool.RentedMemory SerializeToRentMemory(this ITinyhandSerializable value, TinyhandSerializerOptions? options = null)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            SerializeInternal(value, ref writer, options);
            return writer.FlushAndGetRentMemory();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Serializes a given value in signature mode.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <param name="level">The level for serialization (members with this level or lower will be serialized).</param>
    /// <returns>A byte array with the serialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during serialization.</exception>
    public static byte[] SerializeSignature(this ITinyhandSerializable value, int level)
    {
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        writer.Level = level;
        try
        {
            SerializeInternal(value, ref writer, TinyhandSerializerOptions.Signature);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Serializes a given value in signature mode.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <param name="level">The level for serialization (members with this level or lower will be serialized).</param>
    /// <returns>The signature bytes. Return the memory to its pool after use.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during serialization.</exception>
    public static BytePool.RentedMemory SerializeSignatureToRentMemory(this ITinyhandSerializable value, int level)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        writer.Level = level;
        try
        {
            SerializeInternal(value, ref writer, TinyhandSerializerOptions.Signature);
            return writer.FlushAndGetRentMemory();
        }
        finally
        {
            writer.Dispose();
        }
    }

    public static bool TryDeserialize(this ITinyhandSerializable value, ref TinyhandReader reader, TinyhandSerializerOptions? options = null)
    {
        options = options ?? TinyhandSerializer.DefaultOptions;
        try
        {
            reader.ApplySecurity(options.Security);
            if (options.HasLz4CompressFlag)
            {
                var decompressed = default(ContiguousBuffer);
                try
                {
                    if (TinyhandSerializer.TryDecompress(ref reader, ref decompressed))
                    {
                        var r = reader.CreateSubReader(decompressed.WrittenSpan);
                        if (options.Security.RequireCompleteInput)
                        {
                            TinyhandSerializer.ValidateSingleValue(ref r);
                        }

                        value.Deserialize(ref r, options);
                        if (options.Security.RequireCompleteInput)
                        {
                            TinyhandSerializer.EnsureEnd(ref r);
                        }
                    }
                    else
                    {
                        value.Deserialize(ref reader, options);
                    }
                }
                finally
                {
                    decompressed.Dispose();
                }
            }
            else
            {
                value.Deserialize(ref reader, options);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryDeserialize(this ITinyhandSerializable value, ReadOnlySpan<byte> data, TinyhandSerializerOptions? options = null)
    {
        options ??= TinyhandSerializer.DefaultOptions;
        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(data);
        try
        {
            reader.ApplySecurity(options.Security, ref budget);
            if (options.Security.RequireCompleteInput)
            {
                TinyhandSerializer.ValidateSingleValue(ref reader);
            }

            var success = value.TryDeserialize(ref reader, options);
            if (success && options.Security.RequireCompleteInput)
            {
                TinyhandSerializer.EnsureEnd(ref reader);
            }

            return success;
        }
        catch
        {
            return false;
        }
    }

    /* /// <summary>
    /// Gets the type identifier (FarmHash.Hash64(Type.FullName)) for the specified value.
    /// </summary>
    /// <param name="value">The value to get the type identifier for.</param>
    /// <returns>The type identifier.</returns>
    public static ulong GetTypeIdentifier(this ITinyhandSerializable value)
        => value.GetTypeIdentifier(); // GetTypeIdentifierCode */

    /// <summary>
    /// Serializes the specified value using the provided TinyhandWriter and options.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <param name="writer">The TinyhandWriter to use for serialization.</param>
    /// <param name="options">The serialization options. If null, default options will be used.</param>
    /// <exception cref="TinyhandException">Thrown when serialization fails.</exception>
    internal static void SerializeInternal(this ITinyhandSerializable value, ref TinyhandWriter writer, TinyhandSerializerOptions? options = null)
    {
        options = options ?? TinyhandSerializer.DefaultOptions;
        try
        {
            if (options.HasLz4CompressFlag)
            {
                var w = TinyhandWriter.CreateFromThreadStaticBuffer2();
                w.Level = writer.Level;
                try
                {
                    value.Serialize(ref w, options);
                    TinyhandSerializer.ToLZ4BinaryCore(w.FlushAndGetReadOnlySequence(), ref writer);
                }
                finally
                {
                    w.Dispose();
                }
            }
            else
            {
                value.Serialize(ref writer, options);
            }
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to serialize the value.", ex);
        }
    }
}
