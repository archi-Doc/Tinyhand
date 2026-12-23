// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Arc;
using Arc.Collections;
using Arc.IO;
using MessagePack.LZ4;
using Tinyhand.IO;

[module: System.Runtime.CompilerServices.SkipLocalsInit]

#pragma warning disable SA1618 // Generic type parameters should be documented

namespace Tinyhand;

/// <summary>
/// Serializes, deserializes, reconstructs, and clones values using Tinyhand binary and text formats.
/// </summary>
public static partial class TinyhandSerializer
{
    #region Base

    public const int InitialBufferSize = 32 * 1024;

    /// <summary>
    /// Gets or sets <see cref="IServiceProvider"/> that is used to create an instance with  <see cref="TinyhandObjectAttribute.UseServiceProvider"/> set to true.
    /// </summary>
    public static IServiceProvider ServiceProvider
    {
        get
        {
            if (serviceProvider == null)
            {
                throw new TinyhandException("Set TinyhandSerializer.ServiceProvider before use.");
            }

            return serviceProvider;
        }

        set
        {
            serviceProvider = value;
        }
    }

    private static IServiceProvider? serviceProvider;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object GetService(Type type)
    {
        var instance = ServiceProvider.GetService(type);
        if (instance == null)
        {
            TinyhandHelper.ThrowNoServiceException(type);
        }

        return instance;
    }

    /// <summary>
    /// Gets or sets the default set of options to use when not explicitly specified for a method call.
    /// </summary>
    /// <value>The default value is <see cref="TinyhandSerializerOptions.Standard"/>.</value>
    /// <remarks>
    /// This is an AppDomain or process-wide setting.
    /// If you're writing a library, you should NOT set or rely on this property but should instead pass
    /// in <see cref="TinyhandSerializerOptions.Standard"/> (or the required options) explicitly to every method call
    /// to guarantee appropriate behavior in any application.
    /// If you are an app author, realize that setting this property impacts the entire application so it should only be
    /// set once, and before any use of <see cref="TinyhandSerializer"/> occurs.
    /// </remarks>
    public static TinyhandSerializerOptions DefaultOptions { get; set; } = TinyhandSerializerOptions.Standard;

    #endregion

    #region Object

    /// <summary>
    /// Calculates the XXHash3 hash value for the specified value.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value to calculate the hash for.</param>
    /// <returns>The XXHash3 hash of the serialized bytes, or zero if serialization fails.</returns>
    public static ulong GetXxHash3<T>(in T? value)
        where T : ITinyhandSerializable<T>
    {
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            T.Serialize(ref writer, ref Unsafe.AsRef(in value), DefaultOptions);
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

    public static byte[] SerializeObject<T>(in T? value)
        where T : ITinyhandSerializable<T>
    {
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            T.Serialize(ref writer, ref Unsafe.AsRef(in value), DefaultOptions);
            return writer.FlushAndGetArray();
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
        }
        finally
        {
            writer.Dispose();
        }
    }

    public static byte[] SerializeObject<T>(in T? value, TinyhandSerializerOptions? options)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? DefaultOptions;
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            if (!options.HasLz4CompressFlag)
            {
                try
                {
                    T.Serialize(ref writer, ref Unsafe.AsRef(in value), options);
                }
                catch (Exception ex)
                {
                    throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
                }
            }
            else
            {
                Serialize(ref writer, value, options);
            }

            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    public static void SerializeObject<T>(ref TinyhandWriter writer, in T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? TinyhandSerializer.DefaultOptions;
        T.Serialize(ref writer, ref Unsafe.AsRef(in value), options);
    }

    public static BytePool.RentedMemory SerializeObjectToRentMemory<T>(in T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? TinyhandSerializer.DefaultOptions;
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            T.Serialize(ref writer, ref Unsafe.AsRef(in value), options);
            return writer.FlushAndGetRentMemory();
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
        }
        finally
        {
            writer.Dispose();
        }
    }

    public static void ReadStringConvertibleOrDeserializeObject<T>(ref TinyhandReader reader, scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>, IStringConvertible<T>
    {
        options ??= DefaultOptions;
        reader.ApplySecurity(options.Security);
        var st = reader.ReadStringIfPresent();
        if (st is not null)
        {
            var success = T.TryParse(st, out var parsed, out var consumed);
            if (reader.ValidateStringValues && (!success || consumed != st.Length))
            {
                throw new TinyhandException("The string-convertible value is invalid or contains trailing characters.");
            }

            value = parsed;
        }
        else
        {
            DeserializeObject(ref reader, ref value, options);
        }
    }

    public static void ReadStringConvertibleOrDeserializeAndReconstructObject<T>(ref TinyhandReader reader, scoped ref T value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>, ITinyhandReconstructable<T>, IStringConvertible<T>
    {
        options ??= DefaultOptions;
        reader.ApplySecurity(options.Security);
        var st = reader.ReadStringIfPresent();
        if (st is not null)
        {
            var success = T.TryParse(st, out var parsed, out var consumed);
            if (reader.ValidateStringValues && (!success || consumed != st.Length))
            {
                throw new TinyhandException("The string-convertible value is invalid or contains trailing characters.");
            }

            value = parsed!;
        }
        else
        {
            DeserializeObject(ref reader, ref value!, options);
        }

        if (value is null)
        {
            ReconstructObject<T>(ref value, options);
        }
    }

    public static T? DeserializeObject<T>(ReadOnlySpan<byte> data)
        where T : ITinyhandSerializable<T>
    {
        var options = DefaultOptions;
        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(data);

        try
        {
            reader.ApplySecurity(options.Security, ref budget);
            var value = default(T);
            if (options.Security.RequireCompleteInput)
            {
                ValidateSingleValue(ref reader);
            }

            T.Deserialize(ref reader, ref value, options);
            if (options.Security.RequireCompleteInput)
            {
                EnsureEnd(ref reader);
            }

            return value;
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
        }
    }

    public static void DeserializeObject<T>(ReadOnlySpan<byte> data, ref T? value)
        where T : ITinyhandSerializable<T>
    {
        var options = DefaultOptions;
        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(data);

        try
        {
            reader.ApplySecurity(options.Security, ref budget);
            if (options.Security.RequireCompleteInput)
            {
                ValidateSingleValue(ref reader);
            }

            T.Deserialize(ref reader, ref value, options);
            if (options.Security.RequireCompleteInput)
            {
                EnsureEnd(ref reader);
            }
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
        }
    }

    public static void DeserializeObject<T>(ref TinyhandReader reader, scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? DefaultOptions;
        reader.ApplySecurity(options.Security);
        T.Deserialize(ref reader, ref value, options);
    }

    public static void DeserializeAndReconstructObject<T>(ref TinyhandReader reader, [NotNull] scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>, ITinyhandReconstructable<T>
    {
        options = options ?? DefaultOptions;
        reader.ApplySecurity(options.Security);
        T.Deserialize(ref reader, ref value, options);
        if (value is null)
        {
            T.Reconstruct(ref value, options);
            // value = options.Resolver.GetFormatter<T>().Reconstruct(options);
        }
    }

    public static T? DeserializeObject<T>(ref TinyhandReader reader, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? DefaultOptions;
        reader.ApplySecurity(options.Security);
        var value = default(T);
        T.Deserialize(ref reader, ref value, options);
        return value;
    }

    public static T DeserializeAndReconstructObject<T>(ref TinyhandReader reader, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>, ITinyhandReconstructable<T>
    {
        options = options ?? DefaultOptions;
        reader.ApplySecurity(options.Security);
        var value = default(T);
        T.Deserialize(ref reader, ref value, options);
        if (value == null)
        {
            T.Reconstruct(ref value, options);
        }

        return value;
        // return value ?? options.Resolver.GetFormatter<T>().Reconstruct(options);
    }

    public static bool TryDeserializeObject<T>(ReadOnlySpan<byte> data, [MaybeNullWhen(false)] out T value)
        where T : ITinyhandSerializable<T>
    {
        var options = DefaultOptions;
        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(data);
        try
        {
            reader.ApplySecurity(options.Security, ref budget);
            if (options.Security.RequireCompleteInput)
            {
                ValidateSingleValue(ref reader);
            }

            value = default;
            T.Deserialize(ref reader, ref value, options);
            if (options.Security.RequireCompleteInput)
            {
                EnsureEnd(ref reader);
            }

            return value is not null;
        }
        catch
        {
            value = default;
            return false;
        }
    }

    public static bool TryDeserializeObject<T>(ref TinyhandReader reader, scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? DefaultOptions;
        try
        {
            reader.ApplySecurity(options.Security);
            T.Deserialize(ref reader, ref value, options);
            return value is not null;
        }
        catch
        {
            value = default;
            return false;
        }
    }

    /* /// <summary>
    /// Gets the type identifier (FarmHash.Hash64(Type.FullName)).
    /// </summary>
    /// <typeparam name="T">The type to get the identifier for.</typeparam>
    /// <returns>The type identifier.</returns>
    public static ulong GetTypeIdentifierObject<T>()
        where T : ITinyhandSerializable<T>
        => T.GetTypeIdentifier(); // GetTypeIdentifierCode */

    /// <summary>
    /// Reconstructs a Tinyhand object through its static reconstruction method.
    /// </summary>
    /// <param name="value">The object to reconstruct.</param>
    /// <param name="options">The options. Set <see langword="null"/> to use default options.</param>
    public static void ReconstructObject<T>([NotNull] scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandReconstructable<T>
    {
        options = options ?? DefaultOptions;
        T.Reconstruct(ref value, options);
    }

    public static T ReconstructObject<T>(TinyhandSerializerOptions? options = null)
        where T : ITinyhandReconstructable<T>
    {
        var obj = default(T);
        options = options ?? DefaultOptions;
        T.Reconstruct(ref obj, options);
        return obj;
    }

    /// <summary>
    /// Creates a deep copy of the object.
    /// </summary>
    /// <param name="value">The object to clone.</param>
    /// <param name="options">The options. Set <see langword="null"/> to use default options.</param>
    /// <returns>The cloned value, or null if the input is null.</returns>
    [return: NotNullIfNotNull(nameof(value))]
    public static T? CloneObject<T>(in T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandCloneable<T>
    {
        options = options ?? DefaultOptions;
        return T.Clone(ref Unsafe.AsRef(in value), options);
    }

    #endregion

    /// <summary>
    /// Determines whether the specified type <typeparamref name="T"/> is registered with the resolver in the given <see cref="TinyhandSerializerOptions"/>.
    /// </summary>
    /// <typeparam name="T">The type to check for registration.</typeparam>
    /// <param name="options">
    /// The serializer options to use for checking registration.
    /// If <c>null</c>, <see cref="DefaultOptions"/> will be used.
    /// </param>
    /// <returns>
    /// <c>true</c> if a formatter for type <typeparamref name="T"/> is registered; otherwise, <c>false</c>.
    /// </returns>
    public static bool IsRegistered<T>(TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        return options.Resolver.TryGetFormatter<T>() is not null;
    }

    /// <summary>
    /// Reconstructs a value through its registered formatter.
    /// </summary>
    /// <typeparam name="T">The type of value to reconstruct.</typeparam>
    /// <param name="options">The options. Set <see langword="null"/> to use default options.</param>
    /// <returns>The created instance.</returns>
    public static T Reconstruct<T>(TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        return options.Resolver.GetFormatter<T>().Reconstruct(options);
    }

    /// <summary>
    /// Creates a deep copy of the object.
    /// </summary>
    /// <param name="value">The object to clone.</param>
    /// <param name="options">The options. Set <see langword="null"/> to use default options.</param>
    /// <returns>The cloned value, or null if the input is null.</returns>
    [return: NotNullIfNotNull(nameof(value))]
    public static T? Clone<T>(T? value, TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        return options.Resolver.GetFormatter<T>().Clone(value, options);
    }

    /// <summary>
    /// Serializes a given value with the specified buffer writer.
    /// </summary>
    /// <param name="writer">The buffer writer to serialize with.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options. Set <see langword="null"/> to use default options.</param>
    /// <exception cref="TinyhandException">Thrown when any error occurs during serialization.</exception>
    public static void Serialize<T>(IBufferWriter<byte> writer, T value, TinyhandSerializerOptions? options = null)
    {
        var w = new TinyhandWriter(writer);
        try
        {
            options = options ?? DefaultOptions;
            if (!options.HasLz4CompressFlag)
            {
                try
                {
                    options.Resolver.GetFormatter<T>().Serialize(ref w, value, options);
                }
                catch (Exception ex)
                {
                    throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
                }
            }
            else
            {
                Serialize(ref w, value, options);
            }

            w.Flush();
        }
        finally
        {
            w.Dispose();
        }
    }

    /// <summary>
    /// Serializes a given value to a byte array.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options. Set <see langword="null"/> to use default options.</param>
    /// <returns>A byte array with the serialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during serialization.</exception>
    public static byte[] Serialize<T>(T value, TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            if (!options.HasLz4CompressFlag)
            {
                try
                {
                    options.Resolver.GetFormatter<T>().Serialize(ref writer, value, options);
                }
                catch (Exception ex)
                {
                    throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
                }
            }
            else
            {
                Serialize(ref writer, value, options);
            }

            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Serializes a given value to a <see cref="BytePool.RentedMemory"/>.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options. Set <see langword="null"/> to use default options.</param>
    /// <returns>The serialized bytes. Return the memory to its pool after use.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during serialization.</exception>
    public static BytePool.RentedMemory SerializeToRentMemory<T>(T value, TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            if (!options.HasLz4CompressFlag)
            {
                try
                {
                    options.Resolver.GetFormatter<T>().Serialize(ref writer, value, options);
                }
                catch (Exception ex)
                {
                    throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
                }
            }
            else
            {
                Serialize(ref writer, value, options);
            }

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
    public static byte[] SerializeSignature<T>(T value, int level)
    {
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        writer.Level = level;
        try
        {
            var options = TinyhandSerializerOptions.Signature;
            try
            {
                options.Resolver.GetFormatter<T>().Serialize(ref writer, value, options);
            }
            catch (Exception ex)
            {
                throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
            }

            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Serializes a given value to the specified stream.
    /// </summary>
    /// <param name="stream">The stream to serialize to.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <exception cref="TinyhandException">Thrown when any error occurs during serialization.</exception>
    public static void Serialize<T>(Stream stream, T value, TinyhandSerializerOptions? options = null)
    {
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            Serialize(ref writer, value, options);

            try
            {
                foreach (var segment in writer.FlushAndGetReadOnlySequence())
                {
                    stream.Write(segment.Span);
                }
            }
            catch (Exception ex)
            {
                throw new TinyhandException("Error occurred while writing the serialized data to the stream.", ex);
            }
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Serializes a given value with the specified buffer writer.
    /// </summary>
    /// <param name="writer">The buffer writer to serialize with.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <exception cref="TinyhandException">Thrown when any error occurs during serialization.</exception>
    public static void Serialize<T>(ref TinyhandWriter writer, T value, TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;

        try
        {
            if (options.HasLz4CompressFlag && !PrimitiveChecker<T>.IsTinyhandFixedSizePrimitive)
            {
                var w = TinyhandWriter.CreateFromThreadStaticBuffer2();
                w.Level = writer.Level;
                try
                {
                    options.Resolver.GetFormatter<T>().Serialize(ref w, value, options);
                    ToLZ4BinaryCore(w.FlushAndGetReadOnlySequence(), ref writer);
                }
                finally
                {
                    w.Dispose();
                }
            }
            else
            {
                options.Resolver.GetFormatter<T>().Serialize(ref writer, value, options);
            }
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
        }
    }

    /// <summary>
    /// Serializes a given value to the specified stream.
    /// </summary>
    /// <param name="stream">The stream to serialize to.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <returns>A task that completes with the result of the async serialization operation.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during serialization.</exception>
    public static async Task SerializeAsync<T>(Stream stream, T value, TinyhandSerializerOptions? options = null)
    {
        var byteSequence = new ByteSequence();
        try
        {
            Serialize<T>(byteSequence, value, options);

            try
            {
                foreach (var segment in byteSequence.ToReadOnlySequence())
                {
                    await stream.WriteAsync(segment).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                throw new TinyhandException("Error occurred while writing the serialized data to the stream.", ex);
            }
        }
        finally
        {
            byteSequence.Dispose();
        }
    }

    /// <summary>
    /// Deserializes a value of a given type from a sequence of bytes.
    /// </summary>
    /// <typeparam name="T">The type of value to deserialize.</typeparam>
    /// <param name="buffer">The buffer to deserialize from.</param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <returns>The deserialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during deserialization.</exception>
    public static T? Deserialize<T>(ReadOnlySpan<byte> buffer, TinyhandSerializerOptions? options = null)
    {
        options ??= DefaultOptions;
        if (options.Security.RequireCompleteInput)
        {
            return DeserializeExact<T>(buffer, options);
        }

        return Deserialize<T>(buffer, out _, options);
    }

    /// <summary>
    /// Attempts to deserialize a value of a given type from a sequence of bytes.
    /// </summary>
    /// <typeparam name="T">The type of value to deserialize.</typeparam>
    /// <param name="buffer">The buffer to deserialize from.</param>
    /// <param name="value">The non-null result on success, or the default value on failure.</param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <returns>True if deserialization succeeds with a non-null result; otherwise, false.</returns>
    public static bool TryDeserialize<T>(ReadOnlySpan<byte> buffer, [MaybeNullWhen(false)] out T value, TinyhandSerializerOptions? options = null)
    {
        try
        {
            value = Deserialize<T>(buffer, options);
            return value != null;
        }
        catch
        {
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Deserializes a value of a given type from a sequence of bytes.
    /// </summary>
    /// <typeparam name="T">The type of value to deserialize.</typeparam>
    /// <param name="buffer">The buffer to deserialize from.</param>
    /// <returns>The deserialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during deserialization.</exception>
    public static T? Deserialize<T>(ReadOnlySpan<byte> buffer)
    {
        var options = DefaultOptions;
        if (options.HasLz4CompressFlag || options.Security.RequireCompleteInput)
        {
            return Deserialize<T>(buffer, options);
        }

        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(buffer);

        try
        {
            reader.ApplySecurity(options.Security, ref budget);
            return options.Resolver.GetFormatter<T>().Deserialize(ref reader, options);
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
        }
    }

    /// <summary>
    /// Deserializes a value of a given type from a sequence of bytes.
    /// </summary>
    /// <typeparam name="T">The type of value to deserialize.</typeparam>
    /// <param name="buffer">The memory to deserialize from.</param>
    /// <param name="bytesRead">The number of bytes read.</param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <returns>The deserialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during deserialization.</exception>
    public static T? Deserialize<T>(ReadOnlySpan<byte> buffer, out int bytesRead, TinyhandSerializerOptions? options)
    {
        options ??= DefaultOptions;
        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(buffer);

        try
        {
            reader.ApplySecurity(options.Security, ref budget);
            var result = options.HasLz4CompressFlag
                ? DeserializeLz4<T>(ref reader, options)
                : options.Resolver.GetFormatter<T>().Deserialize(ref reader, options);
            bytesRead = (int)reader.Consumed; // buffer.Slice(0, (int)reader.Consumed).Length;
            return result;
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
        }
#if DEBUG
        finally
        {
            Debug.Assert(reader.Depth == 0, "reader.Depth should be 0.");
        }
#endif
    }

    /// <summary>
    /// Attempts to deserialize a value of a given type from a sequence of bytes.
    /// </summary>
    /// <typeparam name="T">The type of value to deserialize.</typeparam>
    /// <param name="buffer">The buffer to deserialize from.</param>
    /// <param name="value">The non-null result on success, or the default value on failure.</param>
    /// <param name="bytesRead">The consumed byte count, or zero when deserialization throws.</param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <returns>True if deserialization succeeds with a non-null result; otherwise, false.</returns>
    public static bool TryDeserialize<T>(ReadOnlySpan<byte> buffer, [MaybeNullWhen(false)] out T value, out int bytesRead, TinyhandSerializerOptions? options = null)
    {
        try
        {
            value = Deserialize<T>(buffer, out bytesRead, options);
            return value != null;
        }
        catch
        {
        }

        value = default;
        bytesRead = 0;
        return false;
    }

    /// <summary>
    /// Deserializes a value of a given type from a sequence of bytes.
    /// </summary>
    /// <typeparam name="T">The type of value to deserialize.</typeparam>
    /// <param name="reader">The reader to deserialize from.</param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <returns>The deserialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during deserialization.</exception>
    public static T? Deserialize<T>(ref TinyhandReader reader, TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;

        try
        {
            reader.ApplySecurity(options.Security);
            return options.HasLz4CompressFlag
                ? DeserializeLz4<T>(ref reader, options)
                : options.Resolver.GetFormatter<T>().Deserialize(ref reader, options);
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
        }
#if DEBUG
        finally
        {
            Debug.Assert(reader.Depth == 0, "reader.Depth should be 0.");
        }
#endif
    }

    /// <summary>
    /// Deserializes the entire content of a <see cref="Stream"/>.
    /// </summary>
    /// <typeparam name="T">The type of value to deserialize.</typeparam>
    /// <param name="stream">
    /// The stream to deserialize from.
    /// The entire stream will be read, and the first msgpack token deserialized will be returned.
    /// If <see cref="Stream.CanSeek"/> is true on the stream, its position will be set to just after the last deserialized byte.
    /// </param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <returns>The deserialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during deserialization.</exception>
    public static T? Deserialize<T>(Stream stream, TinyhandSerializerOptions? options = null)
        => Deserialize<T>(stream, options, CancellationToken.None);

    /// <summary>Deserializes a buffered stream with cancellation and the selected input-size limit.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="stream">The input stream.</param>
    /// <param name="options">The deserialization options.</param>
    /// <param name="cancellationToken">Cancellation checked between synchronous reads.</param>
    /// <returns>The deserialized value.</returns>
    public static T? Deserialize<T>(Stream stream, TinyhandSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= DefaultOptions;
        cancellationToken.ThrowIfCancellationRequested();
        var limits = options.Security.Limits;
        var expectedLength = GetRemainingLength(stream, limits);

        if (TryDeserializeFromMemoryStream(stream, options, out T? result))
        {
            return result;
        }

        var buffer = default(ContiguousBuffer);
        try
        {
            int bytesRead;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                bytesRead = stream.Read(GetReadMemory(ref buffer, expectedLength, limits).Span);
                buffer.Advance(bytesRead);
                limits.CheckInputLength(buffer.WrittenCount);
            }
            while (bytesRead > 0);

            return DeserializeAndRewindStreamIfPossible<T>(stream, options, buffer.WrittenSpan);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new TinyhandException("Error occurred while reading from the stream.", ex);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    /// <summary>
    /// Deserializes the entire content of a <see cref="Stream"/>.
    /// </summary>
    /// <typeparam name="T">The type of value to deserialize.</typeparam>
    /// <param name="stream">
    /// The stream to deserialize from.
    /// The entire stream will be read, and the first msgpack token deserialized will be returned.
    /// If <see cref="Stream.CanSeek"/> is true on the stream, its position will be set to just after the last deserialized byte.
    /// </param>
    /// <param name="options">The options. Use <c>null</c> to use default options.</param>
    /// <returns>The deserialized value.</returns>
    /// <exception cref="TinyhandException">Thrown when any error occurs during deserialization.</exception>
    public static ValueTask<T?> DeserializeAsync<T>(Stream stream, TinyhandSerializerOptions? options = null)
        => DeserializeAsync<T>(stream, options, CancellationToken.None);

    /// <summary>Deserializes a buffered stream with cancellation and the selected input-size limit.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="stream">The input stream.</param>
    /// <param name="options">The deserialization options.</param>
    /// <param name="cancellationToken">Cancellation passed to asynchronous stream reads.</param>
    /// <returns>The deserialized value.</returns>
    public static async ValueTask<T?> DeserializeAsync<T>(Stream stream, TinyhandSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= DefaultOptions;
        cancellationToken.ThrowIfCancellationRequested();
        var limits = options.Security.Limits;
        var expectedLength = GetRemainingLength(stream, limits);

        if (TryDeserializeFromMemoryStream(stream, options, out T? result))
        {
            return result;
        }

        var buffer = default(ContiguousBuffer);
        try
        {
            int bytesRead;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                bytesRead = await stream.ReadAsync(GetReadMemory(ref buffer, expectedLength, limits), cancellationToken).ConfigureAwait(false);
                buffer.Advance(bytesRead);
                limits.CheckInputLength(buffer.WrittenCount);
            }
            while (bytesRead > 0);

            return DeserializeAndRewindStreamIfPossible<T>(stream, options, buffer.WrittenSpan);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new TinyhandException("Error occurred while reading from the stream.", ex);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    /// <summary>
    /// Decompresses an LZ4 block array ([Ext(98:int,int...), bin,bin,bin...]) into one contiguous span of a buffer writer.
    /// </summary>
    /// <typeparam name="TWriter">The type of the buffer writer; a structure is not boxed.</typeparam>
    /// <param name="reader">The reader, which advances only if the next value is an LZ4 block array.</param>
    /// <param name="writer">The buffer writer that receives the decompressed data.</param>
    /// <returns><see langword="true"/> if the data was decompressed; <see langword="false"/> if the next value is not compressed.</returns>
    internal static bool TryDecompress<TWriter>(ref TinyhandReader reader, ref TWriter writer)
        where TWriter : IBufferWriter<byte>
    {
        if (reader.End || reader.NextMessagePackType != MessagePackType.Array)
        {
            return false;
        }

        TinyhandReader.DeserializationBudget validationBudget = default;
        var peekReader = reader.ForkForValidation(ref validationBudget);
        var arrayLength = peekReader.ReadArrayHeader();
        if (arrayLength == 0 || peekReader.NextMessagePackType != MessagePackType.Extension)
        {
            return false;
        }

        var header = peekReader.ReadExtensionFormatHeader();
        if (header.TypeCode != MessagePackExtensionCodes.Lz4BlockArray)
        {
            return false;
        }

        // Commit successful lookahead once, preserving the budget shared by reader copies.
        reader.CompleteValidation(peekReader.Consumed, in validationBudget);

        var blockCount = arrayLength - 1;
        if (blockCount > header.Length)
        {
            throw new TinyhandException("Invalid LZ4 block length metadata.");
        }

        // The blocks are validated and their lengths are summed first, so that the data is decoded into one contiguous span
        // (a buffer made of several segments would be copied once more to be read as a span).
        var lengths = reader.ReadRaw(checked((int)header.Length));
        var lengthReader = reader.CreateSubReader(lengths);
        var blockReader = reader.ForkForValidation(ref validationBudget);
        long totalLength = 0;
        for (var i = 0; i < blockCount; i++)
        {
            var uncompressedLength = lengthReader.ReadInt32();
            if (!blockReader.TryReadBytes(out var block))
            {
                throw new TinyhandException("Invalid LZ4 block.");
            }

            // The length comes from the data, so it is validated before it is used to size a buffer;
            // an LZ4 block expands by at most 255x, and an empty block produces no output.
            if (uncompressedLength <= 0 || uncompressedLength > (long)block.Length * 255)
            {
                throw new TinyhandException("Invalid LZ4 block length.");
            }

            totalLength += uncompressedLength;
        }

        if (!lengthReader.End)
        {
            throw new TinyhandException("Invalid LZ4 block length metadata.");
        }

        if (totalLength > Array.MaxLength)
        {
            throw new TinyhandException("Invalid LZ4 block length.");
        }

        reader.ReserveDecompressedBytes(totalLength);
        if (totalLength > 0)
        {
            var destination = writer.GetSpan((int)totalLength);
            var written = 0;
            lengthReader = reader.CreateSubReader(lengths);
            for (var i = 0; i < blockCount; i++)
            {
                reader.TryReadBytes(out var block); // Validated above.
                written += LZ4Codec.Decode(block, destination.Slice(written, lengthReader.ReadInt32())); // Decodes exactly the given length, or throws.
            }

            writer.Advance(written);
        }

        return true;
    }

    internal static void ToLZ4BinaryCore(scoped in ReadOnlySequence<byte> msgpackUncompressedData, ref TinyhandWriter writer)
    {
        // Write to [Ext(98:int,int...), bin,bin,bin...]
        var sequenceCount = 0;
        var extHeaderSize = 0;
        foreach (var item in msgpackUncompressedData)
        {
            sequenceCount++;
            extHeaderSize += GetUInt32WriteSize((uint)item.Length);
        }

        writer.WriteArrayHeader(sequenceCount + 1);
        writer.WriteExtensionFormatHeader(new ExtensionHeader(MessagePackExtensionCodes.Lz4BlockArray, extHeaderSize));
        foreach (var item in msgpackUncompressedData)
        {
            writer.Write(item.Length);
        }

        foreach (var item in msgpackUncompressedData)
        {
            var maxCompressedLength = MessagePack.LZ4.LZ4Codec.MaximumOutputLength(item.Length);
            var lz4Span = writer.GetSpan(maxCompressedLength + 5);
            int lz4Length = MessagePack.LZ4.LZ4Codec.Encode(item.Span, lz4Span.Slice(5, lz4Span.Length - 5));
            WriteBin32Header((uint)lz4Length, lz4Span);
            writer.Advance(lz4Length + 5);
        }
    }

    private static bool TryDeserializeFromMemoryStream<T>(Stream stream, TinyhandSerializerOptions? options, out T? result)
    {
        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> streamBuffer))
        {
            result = Deserialize<T>(streamBuffer.AsSpan(checked((int)ms.Position)), out int bytesRead, options);

            // Emulate that we had actually "read" from the stream.
            ms.Seek(bytesRead, SeekOrigin.Current);
            return true;
        }

        result = default;
        return false;
    }

    private static T? DeserializeAndRewindStreamIfPossible<T>(Stream streamToRewind, TinyhandSerializerOptions options, ReadOnlySpan<byte> data)
    {
        var result = Deserialize<T>(data, out int bytesRead, options);
        if (bytesRead < data.Length && streamToRewind.CanSeek)
        {
            // Reverse the stream as many bytes as we left unread.
            streamToRewind.Seek(bytesRead - data.Length, SeekOrigin.Current);
        }

        return result;
    }

    /// <summary>
    /// Deserializes a value that may be compressed. Data which is not an LZ4 block array is read as it is.
    /// </summary>
    private static T? DeserializeLz4<T>(ref TinyhandReader reader, TinyhandSerializerOptions options)
    {
        var decompressed = default(ContiguousBuffer);
        try
        {
            if (!TryDecompress(ref reader, ref decompressed))
            {
                return options.Resolver.GetFormatter<T>().Deserialize(ref reader, options);
            }

            var r = reader.CreateSubReader(decompressed.WrittenSpan);
            return options.Security.RequireCompleteInput
                ? DeserializeSingleValue<T>(ref r, options)
                : options.Resolver.GetFormatter<T>().Deserialize(ref r, options);
        }
        finally
        {
            decompressed.Dispose();
        }
    }

    /// <summary>
    /// Gets the length of the rest of a seekable stream after checking its limit, or zero if the length is unknown.
    /// </summary>
    private static int GetRemainingLength(Stream stream, TinyhandDeserializationLimits limits)
    {
        if (!stream.CanSeek)
        {
            return 0;
        }

        var length = stream.Length - stream.Position;
        limits.CheckInputLength(length);
        return (int)length;
    }

    /// <summary>
    /// Gets the destination of the next stream read.<br/>
    /// A stream of known length is read at once with one additional byte, so that its end is detected without another buffer.<br/>
    /// Nothing is requested beyond the first byte that exceeds the input limit.
    /// </summary>
    private static Memory<byte> GetReadMemory(ref ContiguousBuffer buffer, int expectedLength, TinyhandDeserializationLimits limits)
    {
        var remaining = (long)expectedLength - buffer.WrittenCount;
        var memory = buffer.GetMemory(remaining > 0 ? (int)Math.Min(remaining + 1, Array.MaxLength) : 0);
        var maximum = (long)limits.MaximumInputBytes - buffer.WrittenCount + 1;
        return memory.Length > maximum ? memory.Slice(0, (int)maximum) : memory;
    }

    private static int GetUInt32WriteSize(uint value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            return 1;
        }
        else if (value <= byte.MaxValue)
        {
            return 2;
        }
        else if (value <= ushort.MaxValue)
        {
            return 3;
        }
        else
        {
            return 5;
        }
    }

    private static void WriteBin32Header(uint value, Span<byte> span)
    {
        unchecked
        {
            span[0] = MessagePackCode.Bin32;

            // Write to highest index first so the JIT skips bounds checks on subsequent writes.
            span[4] = (byte)value;
            span[3] = (byte)(value >> 8);
            span[2] = (byte)(value >> 16);
            span[1] = (byte)(value >> 24);
        }
    }

    private static class PrimitiveChecker<T>
    {
        public static readonly bool IsTinyhandFixedSizePrimitive;

        static PrimitiveChecker()
        {
            IsTinyhandFixedSizePrimitive = IsTinyhandFixedSizePrimitiveTypeHelper(typeof(T));
        }
    }

    private static bool IsTinyhandFixedSizePrimitiveTypeHelper(Type type)
    {
        return type == typeof(short)
            || type == typeof(int)
            || type == typeof(long)
            || type == typeof(ushort)
            || type == typeof(uint)
            || type == typeof(ulong)
            || type == typeof(float)
            || type == typeof(double)
            || type == typeof(bool)
            || type == typeof(byte)
            || type == typeof(sbyte)
            || type == typeof(char);
    }
}
