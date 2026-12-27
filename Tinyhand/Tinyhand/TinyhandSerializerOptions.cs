// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Tinyhand.IO;
using Tinyhand.Resolvers;

namespace Tinyhand;

/// <summary>
/// Provides methods that read a value with the formatter of the options, and create a default value if the data is nil. Custom formatters use them to read nested values.
/// </summary>
public static class TinyhandSerializerOptionsExtensions
{
    /// <summary>
    /// Reads a value, and creates a default value if the data is nil.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="options">The options that provide the formatter.</param>
    /// <param name="reader">The reader that provides the data. It is positioned after the value when the method returns.</param>
    /// <returns>The value. It is not null.</returns>
    /// <exception cref="FormatterNotRegisteredException">The type is not supported.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T DeserializeAndReconstruct<T>(this TinyhandSerializerOptions options, ref TinyhandReader reader)
    {
        reader.ApplySecurity(options.Security);
        ITinyhandFormatter<T>? formatter;

        formatter = options.Resolver.TryGetFormatter<T>();
        if (formatter == null)
        {
            Throw(typeof(T), options.Resolver);
        }

        return formatter!.Deserialize(ref reader, options) ?? formatter!.Reconstruct(options);
    }

    /// <summary>
    /// Reads data into an existing value, and creates a default value if the result is null.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="options">The options that provide the formatter.</param>
    /// <param name="reader">The reader that provides the data. It is positioned after the value when the method returns.</param>
    /// <param name="value">The existing value, or null. It is not null when the method returns.</param>
    /// <exception cref="FormatterNotRegisteredException">The type is not supported.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DeserializeAndReconstruct<T>(this TinyhandSerializerOptions options, ref TinyhandReader reader, ref T value)
    {
        reader.ApplySecurity(options.Security);
        ITinyhandFormatter<T>? formatter;

        formatter = options.Resolver.TryGetFormatter<T>();
        if (formatter == null)
        {
            Throw(typeof(T), options.Resolver);
        }

        formatter!.Deserialize(ref reader, ref value!, options);
        value ??= formatter!.Reconstruct(options);
    }

    private static void Throw(Type t, IFormatterResolver resolver)
    {
        throw new FormatterNotRegisteredException(t.FullName + " is not registered in resolver: " + resolver.GetType());
    }
}

/// <summary>
/// Specifies the format, compression, and security of serialization. The options are immutable: start with a static property, and change settings with <c>with</c>.
/// </summary>
/// <remarks>
/// Use the same format options for writing and reading.
/// </remarks>
/// <example>
/// <code>
/// var options = TinyhandSerializerOptions.Lz4 with { Security = TinyhandSecurity.UntrustedData };
/// Person? person = TinyhandSerializer.Deserialize&lt;Person&gt;(bytes, options);
/// </code>
/// </example>
public record TinyhandSerializerOptions
{
    /// <summary>
    /// Specifies which members are serialized.
    /// </summary>
    public enum Mode
    {
        /// <summary>
        /// All members with keys are serialized.
        /// </summary>
        Default,

        /// <summary>
        /// Members with <see cref="KeyAttribute.Exclude"/> are left out.
        /// </summary>
        Exclude,

        /// <summary>
        /// Creates the source of a hash or a digital signature. The data cannot be deserialized. Use <see cref="TinyhandSerializer.SerializeSignature{T}(T, int)"/>.
        /// </summary>
        Signature,

        /// <summary>
        /// The same as <see cref="Default"/> for generated code. Custom serialization code can check <see cref="IsSpecialMode"/> and write different data.
        /// </summary>
        Special,
    }

    /// <summary>
    /// Specifies additional processing of the serialized data.
    /// </summary>
    [Flags]
    public enum SerializationFlags
    {
        /// <summary>
        /// Compresses binary data with LZ4.
        /// </summary>
        Lz4Compress = 1 << 0,

        /// <summary>
        /// Creates data for text. Members whose types implement <see cref="Arc.IStringConvertible{T}"/> are written as strings, and alternate keys are used.
        /// </summary>
        ConvertToString = 1 << 1,
    }

    /// <summary>
    /// Gets the options for binary data without compression. This is the initial value of <see cref="TinyhandSerializer.DefaultOptions"/>.
    /// </summary>
    public static TinyhandSerializerOptions Standard { get; } = new TinyhandSerializerOptions(StandardResolver.Instance);

    /// <summary>
    /// Gets the options for binary data with LZ4 compression. They can also read uncompressed data, but compressed data can be read only with these options.
    /// </summary>
    /// <remarks>
    /// Integers up to 64 bits, <see cref="float"/>, <see cref="double"/>, <see cref="bool"/>, and <see cref="char"/> values that are serialized alone are not compressed. Methods for text ignore the compression.
    /// </remarks>
    public static TinyhandSerializerOptions Lz4 { get; } = Standard with { Flags = SerializationFlags.Lz4Compress, };

    /// <summary>
    /// Gets the options that leave out members with <see cref="KeyAttribute.Exclude"/>. Read the data with the same options, because integer keys change their positions.
    /// </summary>
    public static TinyhandSerializerOptions Exclude { get; } = Standard with { SerializationMode = Mode.Exclude, };

    /// <summary>
    /// Gets the options that are used by <see cref="TinyhandSerializer.SerializeSignature{T}(T, int)"/>. The data cannot be deserialized.
    /// </summary>
    public static TinyhandSerializerOptions Signature { get; } = Standard with { SerializationMode = Mode.Signature, };

    /// <summary>
    /// Gets the options for binary data that custom serialization code can write differently. See <see cref="IsSpecialMode"/>.
    /// </summary>
    public static TinyhandSerializerOptions Special { get; } = Standard with { SerializationMode = Mode.Special, };

    /// <summary>
    /// Gets the options for text with line breaks and indentation. This is the default of the methods for text.
    /// </summary>
    public static TinyhandSerializerOptions ConvertToString { get; } = Standard with { Flags = SerializationFlags.ConvertToString, };

    /// <summary>
    /// Gets the options for text on one line. The braces around the whole text are omitted for types with a <see cref="TinyhandObjectAttribute"/>.
    /// </summary>
    public static TinyhandSerializerOptions ConvertToSimpleString { get; } = Standard with { Flags = SerializationFlags.ConvertToString, Compose = TinyhandComposeOption.Simple, };

    /// <summary>
    /// Gets the options for text on one line, including the braces around the whole text. Read the text with the same options.
    /// </summary>
    public static TinyhandSerializerOptions ConvertToStrictString { get; } = Standard with { Flags = SerializationFlags.ConvertToString, Compose = TinyhandComposeOption.Strict, };

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandSerializerOptions"/> class. To change settings, use <c>with</c> instead.
    /// </summary>
    /// <param name="resolver">The resolver that provides the formatters.</param>
    protected internal TinyhandSerializerOptions(IFormatterResolver resolver)
    {
        this.Resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    /// <summary>
    /// Gets the resolver that provides the formatters. The default resolver supports built-in types and generated types.
    /// </summary>
    public IFormatterResolver Resolver { get; init => field = value ?? throw new ArgumentNullException(nameof(value)); }

    /// <summary>
    /// Gets the flags for compression and conversion to strings.
    /// </summary>
    public SerializationFlags Flags { get; init; }

    /// <summary>
    /// Gets the limits and checks for deserialization. The default is <see cref="TinyhandSecurity.TrustedData"/>. Use <see cref="TinyhandSecurity.UntrustedData"/> for data from a network or a user.
    /// </summary>
    public TinyhandSecurity Security { get; init; } = TinyhandSecurity.TrustedData;

    /// <summary>
    /// Gets the layout of text. The default is <see cref="TinyhandComposeOption.Standard"/>.
    /// </summary>
    public TinyhandComposeOption Compose { get; init; } = TinyhandComposeOption.Standard;

    /*/// <summary>
    /// Gets the serialization plane.
    /// </summary>
    public uint Plane { get; init; }*/

    /// <summary>
    /// Gets the mode that selects the members to serialize. The default is <see cref="Mode.Default"/>.
    /// </summary>
    public Mode SerializationMode { get; init; } = Mode.Default;

    /// <summary>
    /// Gets a value indicating whether the mode is <see cref="Mode.Default"/>.
    /// </summary>
    public bool IsDefaultMode => this.SerializationMode == Mode.Default;

    /// <summary>
    /// Gets a value indicating whether the mode is <see cref="Mode.Exclude"/>.
    /// </summary>
    public bool IsExcludeMode => this.SerializationMode == Mode.Exclude;

    /// <summary>
    /// Gets a value indicating whether the mode is <see cref="Mode.Signature"/>.
    /// </summary>
    public bool IsSignatureMode => this.SerializationMode == Mode.Signature;

    /// <summary>
    /// Gets a value indicating whether the mode is <see cref="Mode.Special"/>. Custom serialization code can check it to write or read different data.
    /// </summary>
    public bool IsSpecialMode => this.SerializationMode == Mode.Special;

    /// <summary>
    /// Gets a value indicating whether <see cref="Resolver"/> is the default resolver.
    /// </summary>
    public bool UsesStandardResolver => this.Resolver == StandardResolver.Instance;

    /// <summary>
    /// Gets a value indicating whether binary data is compressed with LZ4.
    /// </summary>
    public bool HasLz4CompressFlag => (this.Flags & SerializationFlags.Lz4Compress) != 0;

    /// <summary>
    /// Gets a value indicating whether the data is created for text. See <see cref="SerializationFlags.ConvertToString"/>.
    /// </summary>
    public bool HasConvertToStringFlag => (this.Flags & SerializationFlags.ConvertToString) != 0;
}
