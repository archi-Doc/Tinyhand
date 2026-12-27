// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading;
using Arc;
using Arc.Collections;
using Tinyhand.IO;

#pragma warning disable SA1401 // Generic caches are shared by the containing type.
#pragma warning disable SA1204 // Group the per-type cache with its adapter.

namespace Tinyhand;

/// <summary>
/// Serializes values whose type is known only at run time. A type is represented by a 32-bit identifier, which you store together with the data.
/// </summary>
/// <remarks>
/// Built-in types, types with a <see cref="TinyhandObjectAttribute"/>, and the types of their members are registered automatically. Register other closed generic types with <see cref="TinyhandRegisterAttribute"/>.<br/>
/// The types of a library are registered when code of the library is used for the first time. Before that, their identifiers are unknown, unless your own source code uses the types.<br/>
/// The <c>Try...</c> methods throw no exceptions, and return the default value if the operation fails.<br/>
/// An identifier can select every registered type. If it comes from a network or a user, accept only the identifiers that you expect, and use <see cref="TinyhandSerializerOptions.Security"/>.
/// </remarks>
/// <example>
/// <code>
/// object value = person;
/// uint id = TinyhandTypeIdentifier.GetTypeIdentifier(value.GetType());
/// var (_, body) = TinyhandTypeIdentifier.TrySerialize(id, value);
/// object? copy = TinyhandTypeIdentifier.TryDeserialize(id, body);
/// </code>
/// </example>
public static class TinyhandTypeIdentifier
{
    private static readonly ConcurrentDictionary<uint, MethodClass> Methods = new();
    private static readonly ThreadSafeTypeKeyHashtable<uint> TypeToTypeIdentifier = new();

    static TinyhandTypeIdentifier()
    {
        Resolvers.BuiltinResolver.Instance.RegisterInstantiableTypes();
    }

    // One statically compiled adapter per registered type replaces nine compiled
    // expression delegates. Generic calls bypass this adapter to avoid boxing.
    private abstract class MethodClass
    {
        public abstract Type Type { get; }

        public abstract byte[] Serialize(object value, TinyhandSerializerOptions? options);

        public abstract BytePool.RentedMemory SerializeRentMemory(object value, TinyhandSerializerOptions? options);

        public abstract void SerializeWriter(ref TinyhandWriter writer, object value, TinyhandSerializerOptions? options);

        public abstract object? Deserialize(ReadOnlySpan<byte> source, TinyhandSerializerOptions? options);

        public abstract object? DeserializeReader(ref TinyhandReader reader, TinyhandSerializerOptions? options);

        public abstract object? DeserializeFromString(ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options);

        public abstract object? ParseOrDeserializeFromString(ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options);

        public abstract object? Reconstruct(TinyhandSerializerOptions? options);
    }

    private sealed class MethodClass<T> : MethodClass
    {
        internal static readonly MethodClass<T> Instance = new();

        internal Func<ReadOnlySpan<char>, TinyhandSerializerOptions?, object?>? Parser; // Returns null if the text is not valid.

        public override Type Type => typeof(T);

        public override byte[] Serialize(object value, TinyhandSerializerOptions? options) => TinyhandSerializer.Serialize((T)value, options);

        public override BytePool.RentedMemory SerializeRentMemory(object value, TinyhandSerializerOptions? options) => TinyhandSerializer.SerializeToRentMemory((T)value, options);

        public override void SerializeWriter(ref TinyhandWriter writer, object value, TinyhandSerializerOptions? options) => TinyhandSerializer.Serialize(ref writer, (T)value, options);

        public override object? Deserialize(ReadOnlySpan<byte> source, TinyhandSerializerOptions? options) => TinyhandSerializer.Deserialize<T>(source, options);

        public override object? DeserializeReader(ref TinyhandReader reader, TinyhandSerializerOptions? options) => TinyhandSerializer.Deserialize<T>(ref reader, options);

        public override object? DeserializeFromString(ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options) => TinyhandSerializer.DeserializeFromString<T>(utf16, options);

        public override object? ParseOrDeserializeFromString(ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options)
        {
            var parser = Volatile.Read(ref this.Parser);
            return parser is null ? TinyhandSerializer.DeserializeFromString<T>(utf16, options) : parser(utf16, options);
        }

        public override object? Reconstruct(TinyhandSerializerOptions? options) => TinyhandSerializer.Reconstruct<T>(options);
    }

    private static class TypeCache<T>
    {
        internal static readonly uint Identifier = GetTypeIdentifier(typeof(T));
        internal static bool Registered;
    }

    /// <summary>
    /// Determines whether a type is registered.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <returns><see langword="true"/> if it is registered; otherwise, <see langword="false"/>.</returns>
    public static bool IsRegistered<T>()
    {
        return Volatile.Read(ref TypeCache<T>.Registered);
    }

    /// <summary>
    /// Determines whether a type is registered.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns><see langword="true"/> if it is registered; otherwise, <see langword="false"/>.</returns>
    public static bool IsRegistered(Type type)
    {
        return Methods.TryGetValue(GetTypeIdentifier(type), out var methods) && methods.Type == type;
    }

    /// <summary>
    /// Determines whether there is a registered type for an identifier.
    /// </summary>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <returns><see langword="true"/> if it is registered; otherwise, <see langword="false"/>.</returns>
    public static bool IsRegistered(uint typeIdentifier)
    {
        return Methods.ContainsKey(typeIdentifier);
    }

    /// <summary>
    /// Serializes a value to text.
    /// </summary>
    /// <typeparam name="T">The type of the value. The type of the variable is used, not the type of the object.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The identifier of the type and the text, or (0, null) if the type is not registered or the value cannot be serialized.</returns>
    public static (uint TypeIdentifier, string? Utf16) TrySerializeToString<T>(T value, TinyhandSerializerOptions? options = null)
    {
        if (!IsRegistered<T>())
        {
            return default;
        }

        try
        {
            return (GetTypeIdentifier<T>(), TinyhandSerializer.SerializeToString(value, options));
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Serializes a value to binary data.
    /// </summary>
    /// <typeparam name="T">The type of the value. The type of the variable is used, not the type of the object. If they differ, use the overload with an identifier.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The identifier of the type and the data, or (0, null) if the type is not registered or the value cannot be serialized.</returns>
    public static (uint TypeIdentifier, byte[]? ByteArray) TrySerialize<T>(T value, TinyhandSerializerOptions? options = null)
    {
        if (!IsRegistered<T>())
        {
            return default;
        }

        try
        {
            var byteArray = TinyhandSerializer.Serialize(value, options);
            return (GetTypeIdentifier<T>(), byteArray);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Serializes a value to binary data.
    /// </summary>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <param name="value">The value. It must have the type of the identifier.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The identifier of the type and the data, or (0, null) if the type is not registered or the value cannot be serialized.</returns>
    public static (uint TypeIdentifier, byte[]? ByteArray) TrySerialize(uint typeIdentifier, object value, TinyhandSerializerOptions? options = null)
    {
        if (!Methods.TryGetValue(typeIdentifier, out var methodClass))
        {
            return default;
        }

        try
        {
            var byteArray = methodClass.Serialize(value!, options);
            return (typeIdentifier, byteArray);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Serializes a value to pooled memory.
    /// </summary>
    /// <typeparam name="T">The type of the value. The type of the variable is used, not the type of the object. If they differ, use the overload with an identifier.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The identifier of the type and the data, or the default value if the type is not registered or the value cannot be serialized. Call <c>Return()</c> of the data after use, and do not use the memory after that.</returns>
    public static (uint TypeIdentifier, BytePool.RentedMemory RentMemory) TrySerializeRentMemory<T>(T value, TinyhandSerializerOptions? options = null)
    {
        if (!IsRegistered<T>())
        {
            return default;
        }

        try
        {
            var rentMemory = TinyhandSerializer.SerializeToRentMemory(value, options);
            return (GetTypeIdentifier<T>(), rentMemory);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Serializes a value to pooled memory.
    /// </summary>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <param name="value">The value. It must have the type of the identifier.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The identifier of the type and the data, or the default value if the type is not registered or the value cannot be serialized. Call <c>Return()</c> of the data after use, and do not use the memory after that.</returns>
    public static (uint TypeIdentifier, BytePool.RentedMemory RentMemory) TrySerializeRentMemory(uint typeIdentifier, object value, TinyhandSerializerOptions? options = null)
    {
        if (!Methods.TryGetValue(typeIdentifier, out var methodClass))
        {
            return default;
        }

        try
        {
            var rentMemory = methodClass.SerializeRentMemory(value!, options);
            return (typeIdentifier, rentMemory);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Serializes a value to a writer. The identifier is not written.
    /// </summary>
    /// <param name="writer">The writer. If the operation fails, it can contain a part of the data.</param>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <param name="value">The value. It must have the type of the identifier.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns><see langword="true"/> if the value was written; otherwise, <see langword="false"/>.</returns>
    public static bool TrySerialize(ref TinyhandWriter writer, uint typeIdentifier, object value, TinyhandSerializerOptions? options = null)
    {
        if (!Methods.TryGetValue(typeIdentifier, out var methodClass))
        {
            return false;
        }

        try
        {
            methodClass.SerializeWriter(ref writer, value!, options);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Deserializes text.
    /// </summary>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <param name="utf16">The text.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value, or null if the type is not registered or the text is not valid.</returns>
    public static object? TryDeserializeFromString(uint typeIdentifier, ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options = null)
    {
        if (!Methods.TryGetValue(typeIdentifier, out var methodClass))
        {
            return default;
        }

        try
        {
            return methodClass.DeserializeFromString(utf16, options);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Converts text to a value. If the type implements <see cref="IStringConvertible{T}"/>, text in the format of the type is also accepted.
    /// </summary>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <param name="utf16">The text.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value, or null if the type is not registered or the text is not valid. Extra text after the format of the type is ignored.</returns>
    public static object? TryParseOrDeserializeFromString(uint typeIdentifier, ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options = null)
    {
        if (!Methods.TryGetValue(typeIdentifier, out var methodClass))
        {
            return default;
        }

        try
        {
            return methodClass.ParseOrDeserializeFromString(utf16, options);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Deserializes binary data.
    /// </summary>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <param name="source">The binary data.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The value, or null if the type is not registered or the data is not valid.</returns>
    public static object? TryDeserialize(uint typeIdentifier, ReadOnlySpan<byte> source, TinyhandSerializerOptions? options = null)
    {
        if (!Methods.TryGetValue(typeIdentifier, out var methodClass))
        {
            return default;
        }

        try
        {
            return methodClass.Deserialize(source, options);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Deserializes a value from a reader.
    /// </summary>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <param name="reader">The reader at the start of the value. If the operation fails, its position is undefined.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The value, or null if the type is not registered or the data is not valid.</returns>
    public static object? TryDeserialize(uint typeIdentifier, ref TinyhandReader reader, TinyhandSerializerOptions? options = null)
    {
        if (!Methods.TryGetValue(typeIdentifier, out var methodClass))
        {
            return default;
        }

        try
        {
            return methodClass.DeserializeReader(ref reader, options);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Creates a value with default member values. See <see cref="TinyhandSerializer.Reconstruct{T}(TinyhandSerializerOptions?)"/>.
    /// </summary>
    /// <param name="typeIdentifier">The identifier of the type.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializer.DefaultOptions"/>.</param>
    /// <returns>The new value, or null if the type is not registered or the value cannot be created.</returns>
    public static object? TryReconstruct(uint typeIdentifier, TinyhandSerializerOptions? options = null)
    {
        if (!Methods.TryGetValue(typeIdentifier, out var methodClass))
        {
            return default;
        }

        try
        {
            return methodClass.Reconstruct(options);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Registers a type. Generated code and <see cref="Resolvers.GeneratedResolver.SetFormatter{T}(ITinyhandFormatter{T})"/> call this method.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <exception cref="InvalidOperationException">Another type has the same identifier.</exception>
    public static void Register<T>()
    {
        if (Volatile.Read(ref TypeCache<T>.Registered))
        {
            return;
        }

        var registeredType = Methods.GetOrAdd(TypeCache<T>.Identifier, MethodClass<T>.Instance).Type;
        if (registeredType != typeof(T))
        {// Types which differ only in the assembly have the same identifier, so the assemblies are part of the message.
            throw new InvalidOperationException($"Type identifier collision: {typeof(T).AssemblyQualifiedName} and {registeredType.AssemblyQualifiedName}.");
        }

        Volatile.Write(ref TypeCache<T>.Registered, true);
    }

    /// <summary>
    /// Registers a type that implements <see cref="IStringConvertible{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    public static void RegisterStringConvertible<T>()
        where T : ITinyhandSerializable<T>, IStringConvertible<T>
    {
        Register<T>();
        Volatile.Write(ref MethodClass<T>.Instance.Parser, static (utf16, options) => TinyhandSerializer.TryParseOrDeserializeFromString<T>(utf16, out var value, options) ? (object?)value : null);
    }

    /// <summary>
    /// Gets the identifier of a type. The type does not need to be registered.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <returns>The identifier.</returns>
    /// <remarks>
    /// The identifier is calculated from the names of the type and its type arguments, including namespaces. It does not depend on the versions of .NET and assemblies, but it changes if a type is renamed or moved to another namespace.
    /// </remarks>
    public static uint GetTypeIdentifier<T>()
        => TypeCache<T>.Identifier;

    /// <summary>
    /// Gets the identifier of a type. The type does not need to be registered.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The identifier.</returns>
    /// <remarks>
    /// The identifier is calculated from the names of the type and its type arguments, including namespaces. It does not depend on the versions of .NET and assemblies, but it changes if a type is renamed or moved to another namespace.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetTypeIdentifier(Type type)
        => TypeToTypeIdentifier.GetOrAdd(type, static x => (uint)Arc.Crypto.FarmHash.Hash64(x.ToString())); // Not Type.FullName, which contains the assembly versions of the type arguments.
}
