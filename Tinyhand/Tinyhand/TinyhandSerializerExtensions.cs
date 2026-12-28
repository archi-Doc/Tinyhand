// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using Arc.Collections;
using Arc.IO;
using Tinyhand.IO;

namespace Tinyhand;

/// <summary>
/// Provides methods that serialize an object, or read data into it, without specifying its type, such as <c>person.Serialize()</c>.
/// </summary>
/// <remarks>
/// They are available for types with a <see cref="TinyhandObjectAttribute"/>. The runtime type of the object is used, and no union key is written.
/// To serialize a union, use <see cref="TinyhandSerializer.Serialize{T}(T, TinyhandSerializerOptions)"/> with the interface or abstract class.
/// </remarks>
public static partial class TinyhandSerializerExtensions
{
    /// <summary>
    /// Calculates the 64-bit XXHash3 hash of the binary data of the object. The hash is not suitable for security.
    /// </summary>
    /// <param name="value">The object.</param>
    /// <returns>The hash of the data that is written with <see cref="TinyhandSerializer.DefaultOptions"/> without compression, or zero if serialization fails.</returns>
    /// <remarks>
    /// Members with <see cref="KeyAttribute.Exclude"/> are included.
    /// </remarks>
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
    /// Serializes the object to a byte array.
    /// </summary>
    /// <param name="value">The object to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The serialized data.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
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
    /// Serializes the object to pooled memory.
    /// </summary>
    /// <param name="value">The object to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The serialized data. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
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
    /// Serializes the object as the source of a hash or a digital signature. The result cannot be deserialized.
    /// </summary>
    /// <param name="value">The object to serialize.</param>
    /// <param name="level">The members whose <see cref="KeyAttribute.Level"/> is higher than this value are left out.</param>
    /// <returns>The data to be hashed or signed.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// Set <see cref="TinyhandObjectAttribute.SkipDefaultValues"/> to false for every type that is signed or hashed.
    /// Otherwise, different objects can give the same data. See <see cref="TinyhandSerializer.SerializeSignature{T}(T, int)"/>.
    /// </remarks>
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
    /// Serializes the object as the source of a hash or a digital signature, to pooled memory. The result cannot be deserialized.
    /// </summary>
    /// <param name="value">The object to serialize.</param>
    /// <param name="level">The members whose <see cref="KeyAttribute.Level"/> is higher than this value are left out.</param>
    /// <returns>The data to be hashed or signed. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// Set <see cref="TinyhandObjectAttribute.SkipDefaultValues"/> to false for every type that is signed or hashed.
    /// Otherwise, different objects can give the same data. See <see cref="TinyhandSerializer.SerializeSignature{T}(T, int)"/>.
    /// </remarks>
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

    /// <summary>
    /// Attempts to read data into this object without throwing exceptions.
    /// </summary>
    /// <param name="value">The object to update. It must be a class: a struct is copied by the call, so the variable does not change.</param>
    /// <param name="reader">The reader that provides the data. It is positioned after the value if the method returns true.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns><see langword="true"/> if no error occurred. If the method returns <see langword="false"/>, some members may already have new values.</returns>
    /// <remarks>
    /// Members that are nil in the data, or are not serialized, keep their values. A member with a string key that is missing in the data can be reset to its initializer, or be replaced by a new instance.
    /// See <see cref="TinyhandSerializer.DeserializeObject{T}(ReadOnlySpan{byte}, ref T)"/> for details.
    /// </remarks>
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

    /// <summary>
    /// Attempts to deserialize data into this object without throwing exceptions.
    /// </summary>
    /// <param name="value">The object to update. It must be a class: a struct is copied by the call, so the variable does not change.</param>
    /// <param name="data">The serialized data.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns><see langword="true"/> if no error occurred. If the method returns <see langword="false"/>, some members may already have new values.</returns>
    /// <remarks>
    /// Members that are nil in the data, or are not serialized, keep their values. A member with a string key that is missing in the data can be reset to its initializer, or be replaced by a new instance.
    /// See <see cref="TinyhandSerializer.DeserializeObject{T}(ReadOnlySpan{byte}, ref T)"/> for details.
    /// </remarks>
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
