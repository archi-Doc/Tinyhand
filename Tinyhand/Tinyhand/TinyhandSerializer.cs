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
/// Serializes and deserializes values in the Tinyhand binary format (MessagePack) and in the Tinyhand text format. This is the main class of the library.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>Binary data: <see cref="Serialize{T}(T, TinyhandSerializerOptions)"/> and <see cref="Deserialize{T}(ReadOnlySpan{byte}, TinyhandSerializerOptions)"/>.</description></item>
/// <item><description>Text: <see cref="SerializeToString{T}(T, TinyhandSerializerOptions)"/> and <see cref="DeserializeFromString{T}(ReadOnlySpan{char}, TinyhandSerializerOptions)"/>.</description></item>
/// <item><description>Copies and default values: <see cref="Clone{T}(T, TinyhandSerializerOptions)"/> and <see cref="Reconstruct{T}(TinyhandSerializerOptions)"/>.</description></item>
/// <item><description>Methods with <c>Object</c> in their names call the generated code of a type directly, without looking up a formatter. The data format is the same.</description></item>
/// </list>
/// Supported types are types with a <see cref="TinyhandObjectAttribute"/>, built-in types such as numbers, strings, and dates, and collections of them.<br/>
/// References are not tracked: an object that is referenced twice is written twice. A circular reference overflows the stack, which terminates the process.<br/>
/// The methods can be called from several threads at the same time. Do not change an object while it is serialized, unless <see cref="TinyhandObjectAttribute.LockMemberName"/> is set.<br/>
/// For data from a network or a user, use options with <see cref="TinyhandSecurity.UntrustedData"/>.
/// </remarks>
/// <example>
/// <code>
/// byte[] bytes = TinyhandSerializer.Serialize(person);
/// Person? fromBytes = TinyhandSerializer.Deserialize&lt;Person&gt;(bytes);
///
/// string text = TinyhandSerializer.SerializeToString(person);
/// Person? fromText = TinyhandSerializer.DeserializeFromString&lt;Person&gt;(text);
/// </code>
/// </example>
public static partial class TinyhandSerializer
{
    #region Base

    /// <summary>
    /// The size of the reusable buffers that each thread keeps for serialization, and the default initial size of a pooled buffer, in bytes (32 KiB).
    /// </summary>
    public const int InitialBufferSize = 32 * 1024;

    /// <summary>
    /// Gets or sets the service provider that creates the instances of types with <see cref="TinyhandObjectAttribute.UseServiceProvider"/>. Set it once at startup.
    /// </summary>
    /// <exception cref="TinyhandException">The property is read before it is set.</exception>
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

    /// <summary>
    /// Gets an instance from <see cref="ServiceProvider"/>. This method is called by generated code.
    /// </summary>
    /// <param name="type">The type of the instance.</param>
    /// <returns>The instance.</returns>
    /// <exception cref="TinyhandException"><see cref="ServiceProvider"/> is not set, or it does not provide the type.</exception>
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
    /// Gets or sets the options that are used by methods for binary data if no options are specified. The initial value is <see cref="TinyhandSerializerOptions.Standard"/>.
    /// </summary>
    /// <remarks>
    /// This setting affects the whole process, so an application should change it only once at startup.
    /// A library should not change it, and should pass its options to each call instead.<br/>
    /// Methods for text use <see cref="TinyhandSerializerOptions.ConvertToString"/> if no options are specified.
    /// </remarks>
    public static TinyhandSerializerOptions DefaultOptions { get; set; } = TinyhandSerializerOptions.Standard;

    #endregion

    #region Object

    /// <summary>
    /// Calculates the 64-bit XXHash3 hash of the binary data of an object. The hash is not suitable for security.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="value">The object.</param>
    /// <returns>The hash of the data that is written with <see cref="DefaultOptions"/> without compression, or zero if serialization fails.</returns>
    /// <remarks>
    /// Members with <see cref="KeyAttribute.Exclude"/> are included.
    /// </remarks>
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

    /// <summary>
    /// Serializes an object to a byte array by calling its generated code directly. <see cref="DefaultOptions"/> is used, but the data is never compressed.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="value">The object to serialize.</param>
    /// <returns>The serialized data.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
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

    /// <summary>
    /// Serializes an object to a byte array by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="value">The object to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. The data is compressed if the options request it.</param>
    /// <returns>The serialized data.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    public static byte[] SerializeObject<T>(in T? value, TinyhandSerializerOptions? options)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? DefaultOptions;
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            try
            {
                if (!options.HasLz4CompressFlag)
                {
                    T.Serialize(ref writer, ref Unsafe.AsRef(in value), options);
                }
                else
                {// The generated code is called here as well: Serialize(ref writer, ...) would look up a formatter.
                    var w = TinyhandWriter.CreateFromThreadStaticBuffer2();
                    try
                    {
                        T.Serialize(ref w, ref Unsafe.AsRef(in value), options);
                        ToLZ4BinaryCore(w.FlushAndGetReadOnlySequence(), ref writer);
                    }
                    finally
                    {
                        w.Dispose();
                    }
                }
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
    /// Writes an object by calling its generated code directly. Use this method in custom serialization code to write a nested object.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="writer">The writer that receives the data.</param>
    /// <param name="value">The object to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. The data is never compressed.</param>
    /// <remarks>
    /// Exceptions are not wrapped in a <see cref="TinyhandException"/>.
    /// </remarks>
    public static void SerializeObject<T>(ref TinyhandWriter writer, in T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? TinyhandSerializer.DefaultOptions;
        T.Serialize(ref writer, ref Unsafe.AsRef(in value), options);
    }

    /// <summary>
    /// Serializes an object to pooled memory by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="value">The object to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. The data is never compressed.</param>
    /// <returns>The serialized data. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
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

    /// <summary>
    /// Reads an object that was written either as a string or in its usual format. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">A type that implements <see cref="IStringConvertible{T}"/> and has a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="reader">The reader that provides the data.</param>
    /// <param name="value">The existing object, or null. A string replaces it. Data in the usual format is read into it.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <exception cref="TinyhandException">The string is not valid, or has extra characters at the end, and <see cref="TinyhandSecurity.ValidateStringValues"/> is set.</exception>
    public static void ReadStringConvertibleOrDeserializeObject<T>(ref TinyhandReader reader, scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>, IStringConvertible<T>
    {
        options ??= DefaultOptions;
        reader.ApplySecurity(options.Security);
        if (reader.IsNextStringOrIdentifier)
        {// The reader converts the text without creating a string, and checks it in the same way.
            reader.ReadStringConvertible(ref value);
        }
        else
        {
            DeserializeObject(ref reader, ref value, options);
        }
    }

    /// <summary>
    /// Reads an object that was written either as a string or in its usual format, and creates an object with default values if the result is null. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">A type that implements <see cref="IStringConvertible{T}"/> and has a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="reader">The reader that provides the data.</param>
    /// <param name="value">The existing object, or null. A string replaces it. Data in the usual format is read into it. It is not null when the method returns.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <exception cref="TinyhandException">The string is not valid, or has extra characters at the end, and <see cref="TinyhandSecurity.ValidateStringValues"/> is set.</exception>
    public static void ReadStringConvertibleOrDeserializeAndReconstructObject<T>(ref TinyhandReader reader, scoped ref T value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>, ITinyhandReconstructable<T>, IStringConvertible<T>
    {
        options ??= DefaultOptions;
        reader.ApplySecurity(options.Security);
        if (reader.IsNextStringOrIdentifier)
        {
            reader.ReadStringConvertible(ref value!);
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

    /// <summary>
    /// Deserializes an object by calling its generated code directly. <see cref="DefaultOptions"/> is used. Compressed data is not supported.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="data">The serialized data.</param>
    /// <returns>The object, or null if the data is nil.</returns>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit. <see cref="Exception.InnerException"/> is the cause.</exception>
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

    /// <summary>
    /// Deserializes data into an existing object by calling its generated code directly. <see cref="DefaultOptions"/> is used. Compressed data is not supported.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="data">The serialized data.</param>
    /// <param name="value">The object to update. If it is null, a new object is created. Nil in the data does not change it.</param>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// Members that are not serialized keep their values. Members whose types have a <see cref="TinyhandObjectAttribute"/> are read in place too (see <see cref="TinyhandObjectAttribute.ReuseMembers"/>).
    /// Dictionaries and sets are cleared and filled again. Arrays, lists, and other collections are replaced by new instances.<br/>
    /// Nil in the data keeps the current value of a member. Members that are equal to their initializers are written as nil,
    /// so use <c>SkipDefaultValues = false</c> (<see cref="TinyhandObjectAttribute.SkipDefaultValues"/>) for types that are read in this way.
    /// A member that is missing in the data also keeps its value, with these exceptions for members with a string key:
    /// <list type="bullet">
    /// <item><description>A member whose initializer is a number, a character, a non-empty string, an enum value, or null for a string (<c>= null!</c>) is reset to the initializer. This includes the members of a missing struct, unless the struct is nullable.</description></item>
    /// <item><description>A non-nullable member whose type has a <see cref="TinyhandObjectAttribute"/> is replaced by a new instance if it is not reused (<see cref="ReuseAttribute"/>, <see cref="TinyhandObjectAttribute.ReuseMembers"/>).</description></item>
    /// <item><description>Any other non-nullable member that is null is created: an empty string, an empty collection, or a new object. For nullable members, see <see cref="ReconstructAttribute"/>.</description></item>
    /// <item><description>A non-nullable member of a union type causes an exception (see <see cref="TinyhandUnionAttribute"/>).</description></item>
    /// </list>
    /// If an exception is thrown, some members may already have new values.
    /// </remarks>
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

    /// <summary>
    /// Reads data into an existing object by calling its generated code directly. Use this method in custom serialization code to read a nested object.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="reader">The reader that provides the data. It is positioned after the value when the method returns.</param>
    /// <param name="value">The object to update. If it is null, a new object is created. Nil in the data does not change it.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. Compressed data is not supported.</param>
    /// <remarks>
    /// Exceptions are not wrapped in a <see cref="TinyhandException"/>.
    /// </remarks>
    public static void DeserializeObject<T>(ref TinyhandReader reader, scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? DefaultOptions;
        reader.ApplySecurity(options.Security);
        T.Deserialize(ref reader, ref value, options);
    }

    /// <summary>
    /// Reads data into an existing object by calling its generated code directly, and creates an object with default values if the result is null.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="reader">The reader that provides the data. It is positioned after the value when the method returns.</param>
    /// <param name="value">The object to update. If it is null, a new object is created. It is not null when the method returns.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. Compressed data is not supported.</param>
    /// <remarks>
    /// Exceptions are not wrapped in a <see cref="TinyhandException"/>.
    /// </remarks>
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

    /// <summary>
    /// Reads an object by calling its generated code directly. Use this method in custom serialization code to read a nested object.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="reader">The reader that provides the data. It is positioned after the value when the method returns.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. Compressed data is not supported.</param>
    /// <returns>The object, or null if the data is nil.</returns>
    /// <remarks>
    /// Exceptions are not wrapped in a <see cref="TinyhandException"/>.
    /// </remarks>
    public static T? DeserializeObject<T>(ref TinyhandReader reader, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? DefaultOptions;
        reader.ApplySecurity(options.Security);
        var value = default(T);
        T.Deserialize(ref reader, ref value, options);
        return value;
    }

    /// <summary>
    /// Reads an object by calling its generated code directly, and creates an object with default values if the data is nil.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="reader">The reader that provides the data. It is positioned after the value when the method returns.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. Compressed data is not supported.</param>
    /// <returns>The object. It is not null.</returns>
    /// <remarks>
    /// Exceptions are not wrapped in a <see cref="TinyhandException"/>.
    /// </remarks>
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

    /// <summary>
    /// Attempts to deserialize an object by calling its generated code directly. <see cref="DefaultOptions"/> is used. Compressed data is not supported.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="data">The serialized data.</param>
    /// <param name="value">The object, or the default value if the method returns false.</param>
    /// <returns><see langword="true"/> if an object was read; <see langword="false"/> if an error occurred or the data is nil.</returns>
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

    /// <summary>
    /// Attempts to read data into an existing object by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="reader">The reader that provides the data. Its position is undefined if an error occurred.</param>
    /// <param name="value">The object to update. If it is null, a new object is created. It is set to the default value if an error occurs.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. Compressed data is not supported.</param>
    /// <returns><see langword="true"/> if no error occurred and <paramref name="value"/> is not null; otherwise, <see langword="false"/>.</returns>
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
    /// Creates an object with default values if <paramref name="value"/> is null, and calls its method with a <see cref="TinyhandOnReconstructedAttribute"/>.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>. Unions are not supported.</typeparam>
    /// <param name="value">The existing object, or null. It is not null when the method returns. In an existing struct, members with constant initializers are reset to them.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <exception cref="TinyhandException">The type is a union.</exception>
    public static void ReconstructObject<T>([NotNull] scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandReconstructable<T>
    {
        options = options ?? DefaultOptions;
        T.Reconstruct(ref value, options);
    }

    /// <summary>
    /// Creates an object with default values by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>. Unions are not supported.</typeparam>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The new object. Its members have the values of their initializers. For a struct, only constant initializers are applied, because its constructor is not called.</returns>
    /// <exception cref="TinyhandException">The type is a union.</exception>
    public static T ReconstructObject<T>(TinyhandSerializerOptions? options = null)
        where T : ITinyhandReconstructable<T>
    {
        var obj = default(T);
        options = options ?? DefaultOptions;
        T.Reconstruct(ref obj, options);
        return obj;
    }

    /// <summary>
    /// Creates a deep copy of an object by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>. Unions are not supported.</typeparam>
    /// <param name="value">The object to copy.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The copy, or null if <paramref name="value"/> is null.</returns>
    /// <exception cref="TinyhandException">The type, or the type of a member, is a union.</exception>
    /// <remarks>
    /// Only serialized members are copied. Other members have their initial values. Callbacks are not called, and the lock of the object is not entered.
    /// </remarks>
    [return: NotNullIfNotNull(nameof(value))]
    public static T? CloneObject<T>(in T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandCloneable<T>
    {
        options = options ?? DefaultOptions;
        return T.Clone(ref Unsafe.AsRef(in value), options);
    }

    #endregion

    /// <summary>
    /// Determines whether a type can be serialized.
    /// </summary>
    /// <typeparam name="T">The type to check. The types of its elements are not checked.</typeparam>
    /// <param name="options">The options that provide the resolver, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns><see langword="true"/> if there is a formatter for the type; otherwise, <see langword="false"/>.</returns>
    public static bool IsRegistered<T>(TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        return options.Resolver.TryGetFormatter<T>() is not null;
    }

    /// <summary>
    /// Creates a value with default values: an object whose members have the values of their initializers, an empty string, or an empty collection.
    /// For a struct, only constant initializers are applied, because its constructor is not called.
    /// </summary>
    /// <typeparam name="T">The type of the value. Unions are not supported.</typeparam>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The new value.</returns>
    /// <exception cref="FormatterNotRegisteredException">The type is not supported.</exception>
    /// <exception cref="TinyhandException">The type is a union.</exception>
    public static T Reconstruct<T>(TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        return options.Resolver.GetFormatter<T>().Reconstruct(options);
    }

    /// <summary>
    /// Creates a deep copy of a value without creating binary data.
    /// </summary>
    /// <typeparam name="T">The type of the value. Unions are not supported.</typeparam>
    /// <param name="value">The value to copy.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The copy, or null if <paramref name="value"/> is null.</returns>
    /// <exception cref="FormatterNotRegisteredException">The type is not supported.</exception>
    /// <exception cref="TinyhandException">The type, or the type of a member, is a union.</exception>
    /// <remarks>
    /// Only serialized members are copied. Other members have their initial values. Callbacks are not called, and the lock of the object is not entered.
    /// To copy a union, serialize and deserialize it.
    /// </remarks>
    [return: NotNullIfNotNull(nameof(value))]
    public static T? Clone<T>(T? value, TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        return options.Resolver.GetFormatter<T>().Clone(value, options);
    }

    /// <summary>
    /// Serializes a value to a buffer writer, such as <see cref="ArrayBufferWriter{T}"/>. Reuse the buffer to avoid allocations.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union.</typeparam>
    /// <param name="writer">The buffer writer that receives the data.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// If serialization fails, the buffer writer can already contain a part of the data. An exception of the buffer writer itself is wrapped only in some cases.
    /// </remarks>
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
    /// Serializes a value to a byte array.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union, and use the same type for deserialization. If the type is a base class, the members of derived classes are not written.</typeparam>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The serialized data.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause, such as a <see cref="FormatterNotRegisteredException"/> if the type is not supported.</exception>
    /// <remarks>
    /// The limits of <see cref="TinyhandSecurity"/> apply to deserialization only. Data that exceeds them is written without an error, but cannot be read until the limits are raised.
    /// </remarks>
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
    /// Serializes a value to pooled memory. This avoids allocations, but the memory must be returned.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union.</typeparam>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The serialized data. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <example>
    /// <code>
    /// var rented = TinyhandSerializer.SerializeToRentMemory(person);
    /// try
    /// {
    ///     stream.Write(rented.Span);
    /// }
    /// finally
    /// {
    ///     rented.Return();
    /// }
    /// </code>
    /// </example>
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
    /// Serializes a value as the source of a hash or a digital signature. The result cannot be deserialized.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value to serialize.</param>
    /// <param name="level">The members whose <see cref="KeyAttribute.Level"/> is higher than this value are left out.</param>
    /// <returns>The data to be hashed or signed.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// Set <see cref="TinyhandObjectAttribute.SkipDefaultValues"/> to false for every type that is signed or hashed.
    /// Otherwise, members that are equal to their initializers are left out, and different objects can give the same data.<br/>
    /// To leave out the signature itself, set a <see cref="KeyAttribute.Level"/> on its member, and use a lower <paramref name="level"/>.
    /// Members with <see cref="KeyAttribute.Exclude"/> are included.
    /// An identifier of the type is added (<see cref="TinyhandObjectAttribute.AddSignatureId"/>).
    /// </remarks>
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
    /// Serializes a value and writes the data to a stream. The stream is not flushed, and stays open.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union.</typeparam>
    /// <param name="stream">The stream that receives the data.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="TinyhandException">Serialization or writing failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// The value is serialized to memory first. Nothing is written if serialization fails.
    /// </remarks>
    public static void Serialize<T>(Stream stream, T value, TinyhandSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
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
    /// Serializes a value to a writer. Call it repeatedly to write several values one after another.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union.</typeparam>
    /// <param name="writer">The writer that receives the data.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. If they request compression, each value is compressed separately.</param>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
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
    /// Serializes a value and writes the data to a stream asynchronously. The stream is not flushed, and stays open.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union.</typeparam>
    /// <param name="stream">The stream that receives the data.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>A task that completes when the data is written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="TinyhandException">Serialization or writing failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// The value is serialized to memory before the method returns the task, so it can be changed after that. Only writing is asynchronous.
    /// </remarks>
    public static async Task SerializeAsync<T>(Stream stream, T value, TinyhandSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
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
    /// Deserializes a value from binary data.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the type that was used for serialization.</typeparam>
    /// <param name="buffer">The serialized data.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. Use <see cref="TinyhandSerializerOptions.Lz4"/> for compressed data.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// Bytes after the value are ignored, unless <see cref="TinyhandSecurity.RequireCompleteInput"/> is set. To always reject them, use <see cref="DeserializeExact{T}(ReadOnlySpan{byte}, TinyhandSerializerOptions)"/>.
    /// </remarks>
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
    /// Attempts to deserialize a value from binary data without throwing exceptions.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="buffer">The serialized data.</param>
    /// <param name="value">The value, or the default value if the method returns false.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns><see langword="true"/> if a value was read; <see langword="false"/> if an error occurred or the value is null.</returns>
    /// <remarks>
    /// To find out the cause of an error, use <see cref="Deserialize{T}(ReadOnlySpan{byte}, TinyhandSerializerOptions)"/>.
    /// </remarks>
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
    /// Deserializes a value from binary data with <see cref="DefaultOptions"/>.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the type that was used for serialization.</typeparam>
    /// <param name="buffer">The serialized data.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// Bytes after the value are ignored, unless <see cref="TinyhandSecurity.RequireCompleteInput"/> is set.
    /// </remarks>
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
    /// Deserializes the first value of a buffer and gets its length. Use this method to read several values from one buffer.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="buffer">The data, which starts with the value.</param>
    /// <param name="bytesRead">The number of bytes that the value uses.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// Bytes after the value are allowed, even if <see cref="TinyhandSecurity.RequireCompleteInput"/> is set.
    /// <see cref="TinyhandDeserializationLimits.MaximumInputBytes"/> applies to the whole buffer.
    /// </remarks>
    /// <example>
    /// <code>
    /// ReadOnlySpan&lt;byte&gt; rest = buffer;
    /// while (rest.Length &gt; 0)
    /// {
    ///     var item = TinyhandSerializer.Deserialize&lt;Person&gt;(rest, out var bytesRead, null);
    ///     rest = rest.Slice(bytesRead);
    /// }
    /// </code>
    /// </example>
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
    /// Attempts to deserialize the first value of a buffer and to get its length, without throwing exceptions.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="buffer">The data, which starts with the value.</param>
    /// <param name="value">The value, or the default value if the method returns false.</param>
    /// <param name="bytesRead">The number of bytes that the value uses, or zero if an error occurred.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns><see langword="true"/> if a value was read; <see langword="false"/> if an error occurred or the value is null.</returns>
    /// <remarks>
    /// Bytes after the value are allowed, even if <see cref="TinyhandSecurity.RequireCompleteInput"/> is set.
    /// <see cref="TinyhandDeserializationLimits.MaximumInputBytes"/> applies to the whole buffer.
    /// </remarks>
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
    /// Deserializes the next value of a reader. Call it repeatedly to read several values.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="reader">The reader that provides the data. It is positioned after the value when the method returns.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// The limits of the reader apply to the total of all values that it reads.
    /// </remarks>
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
    /// Deserializes the first value from the current position of a stream. The stream stays open.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="stream">The stream to read. It is read to its end.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit, or reading failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// A seekable stream is positioned after the value, so repeated calls read a sequence of values.
    /// However, each call reads the whole rest of the stream, and <see cref="TinyhandDeserializationLimits.MaximumInputBytes"/> applies to all of it.
    /// For many values, read the data into one array, and use <see cref="Deserialize{T}(ReadOnlySpan{byte}, out int, TinyhandSerializerOptions)"/>.<br/>
    /// If the stream cannot seek, the data after the first value is lost. A network stream ends only when it is closed,
    /// so send the length of each message first, and deserialize the message from a buffer.<br/>
    /// If an exception is thrown, the position of the stream is undefined.
    /// </remarks>
    public static T? Deserialize<T>(Stream stream, TinyhandSerializerOptions? options = null)
        => Deserialize<T>(stream, options, CancellationToken.None);

    /// <summary>
    /// Deserializes the first value from the current position of a stream. The stream stays open.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="stream">The stream to read. It is read to its end.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <param name="cancellationToken">The token that cancels the operation. It is checked before each read.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit, or reading failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
    /// <remarks>
    /// See <see cref="Deserialize{T}(Stream, TinyhandSerializerOptions)"/> for the position of the stream and for network streams.
    /// </remarks>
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
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TinyhandException("Error occurred while reading from the stream.", ex);
            }

            // Invalid data is not a read error: it is reported as by the other overloads.
            return DeserializeAndRewindStreamIfPossible<T>(stream, options, buffer.WrittenSpan);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    /// <summary>
    /// Reads a stream asynchronously, and deserializes the first value. The stream stays open.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="stream">The stream to read. It is read from the current position to its end.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit, or reading failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// See <see cref="Deserialize{T}(Stream, TinyhandSerializerOptions)"/> for the position of the stream and for network streams.
    /// </remarks>
    public static ValueTask<T?> DeserializeAsync<T>(Stream stream, TinyhandSerializerOptions? options = null)
        => DeserializeAsync<T>(stream, options, CancellationToken.None);

    /// <summary>
    /// Reads a stream asynchronously, and deserializes the first value. The stream stays open.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="stream">The stream to read. It is read from the current position to its end.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>.</param>
    /// <param name="cancellationToken">The token that cancels reading.</param>
    /// <returns>The value, or null if the data is nil.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="TinyhandException">The data is not valid, or exceeds a limit, or reading failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
    /// <remarks>
    /// See <see cref="Deserialize{T}(Stream, TinyhandSerializerOptions)"/> for the position of the stream and for network streams.
    /// </remarks>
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
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TinyhandException("Error occurred while reading from the stream.", ex);
            }

            // Invalid data is not a read error: it is reported as by the other overloads.
            return DeserializeAndRewindStreamIfPossible<T>(stream, options, buffer.WrittenSpan);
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
            var uncompressedLength = ReadLz4BlockLength(ref lengthReader);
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

    /// <summary>
    /// Reads the uncompressed length of an LZ4 block. An integer outside the range of <see cref="int"/> is as invalid as a negative one.
    /// </summary>
    /// <param name="lengthReader">The reader of the block lengths.</param>
    /// <returns>The length as it is written in the data; the caller checks its range.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int ReadLz4BlockLength(ref TinyhandReader lengthReader)
    {
        try
        {
            return lengthReader.ReadInt32();
        }
        catch (OverflowException)
        {
            throw new TinyhandException("Invalid LZ4 block length.");
        }
    }

    internal static void ToLZ4BinaryCore(scoped in ReadOnlySequence<byte> msgpackUncompressedData, ref TinyhandWriter writer)
    {
        // Write to [Ext(98:int,int...), bin,bin,bin...]
        var sequenceCount = 0;
        var extHeaderSize = 0;
        foreach (var item in msgpackUncompressedData)
        {
            if (item.IsEmpty)
            {// The writer adds an empty segment if the requested memory was not used. A block must not be empty.
                continue;
            }

            sequenceCount++;
            extHeaderSize += GetUInt32WriteSize((uint)item.Length);
        }

        writer.WriteArrayHeader(sequenceCount + 1);
        writer.WriteExtensionFormatHeader(new ExtensionHeader(MessagePackExtensionCodes.Lz4BlockArray, extHeaderSize));
        foreach (var item in msgpackUncompressedData)
        {
            if (!item.IsEmpty)
            {
                writer.Write(item.Length);
            }
        }

        foreach (var item in msgpackUncompressedData)
        {
            if (item.IsEmpty)
            {
                continue;
            }

            var maxCompressedLength = MessagePack.LZ4.LZ4Codec.MaximumOutputLength(item.Length);
            var lz4Span = writer.GetSpan(maxCompressedLength + 5);
            int lz4Length = MessagePack.LZ4.LZ4Codec.Encode(item.Span, lz4Span.Slice(5, lz4Span.Length - 5));
            WriteBin32Header((uint)lz4Length, lz4Span);
            writer.Advance(lz4Length + 5);
        }
    }

    private static bool TryDeserializeFromMemoryStream<T>(Stream stream, TinyhandSerializerOptions? options, out T? result)
    {
        if (stream is MemoryStream ms && ms.CanSeek && ms.TryGetBuffer(out ArraySegment<byte> streamBuffer))
        {// A closed stream is read as other streams, so that the exception is wrapped.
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
            try
            {
                // Reverse the stream as many bytes as we left unread.
                streamToRewind.Seek(bytesRead - data.Length, SeekOrigin.Current);
            }
            catch (Exception ex)
            {
                throw new TinyhandException("Error occurred while reading from the stream.", ex);
            }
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

        long length;
        try
        {
            length = stream.Length - stream.Position;
        }
        catch (Exception ex)
        {
            throw new TinyhandException("Error occurred while reading from the stream.", ex);
        }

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
