// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Tinyhand.IO;

namespace Tinyhand;

/// <summary>
/// Provides an overload of <c>Deserialize</c> that returns the value.
/// </summary>
public static class TinyhandFormatterExtensions
{
    /// <summary>
    /// Reads a value into a new instance.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="formatter">The formatter of the type.</param>
    /// <param name="reader">The reader that provides the data. It is positioned after the value when the method returns.</param>
    /// <param name="options">The options.</param>
    /// <returns>The value, or null if the data is nil. For a value type that is not nullable, nil causes a <see cref="TinyhandException"/> with most formatters;
    /// some return the default value, such as an empty <see cref="System.Memory{T}"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T? Deserialize<T>(this ITinyhandFormatter<T> formatter, ref TinyhandReader reader, TinyhandSerializerOptions options)
    {
        T? value = default;
        formatter.Deserialize(ref reader, ref value, options);
        return value;
    }
}

/// <summary>
/// The common base of all formatters.
/// </summary>
public interface ITinyhandFormatter
{
}

/// <summary>
/// Serializes a type that you cannot change, such as a type of another library. For your own types, implement <see cref="ITinyhandSerializable{T}"/> instead.
/// </summary>
/// <typeparam name="T">The type to serialize.</typeparam>
/// <remarks>
/// Register an instance once at startup with <see cref="Resolvers.GeneratedResolver.SetFormatter{T}(ITinyhandFormatter{T})"/>. It is then used by all threads at the same time.<br/>
/// The type can then be serialized by itself and as an element of a collection that is serialized directly. As a member of a type with a <see cref="TinyhandObjectAttribute"/> it causes error TG016:
/// exclude the member with <see cref="IgnoreMemberAttribute"/>, and add a private property with a key that converts the value to a supported type.
/// </remarks>
/// <example>
/// <code>
/// public sealed class DirectoryInfoFormatter : ITinyhandFormatter&lt;DirectoryInfo&gt;
/// {
///     public void Serialize(ref TinyhandWriter writer, DirectoryInfo? value, TinyhandSerializerOptions options)
///         =&gt; writer.Write(value?.FullName);
///
///     public void Deserialize(ref TinyhandReader reader, ref DirectoryInfo? value, TinyhandSerializerOptions options)
///         =&gt; value = reader.ReadString() is { } path ? new(path) : null;
///
///     public DirectoryInfo Reconstruct(TinyhandSerializerOptions options) =&gt; new(".");
///
///     public DirectoryInfo? Clone(DirectoryInfo? value, TinyhandSerializerOptions options)
///         =&gt; value is null ? null : new(value.FullName);
/// }
///
/// GeneratedResolver.Instance.SetFormatter(new DirectoryInfoFormatter());
/// </code>
/// </example>
public interface ITinyhandFormatter<T> : ITinyhandFormatter
{
    /// <summary>
    /// Writes exactly one value. To write several values, start with an array or map header.
    /// </summary>
    /// <param name="writer">The writer that receives the data.</param>
    /// <param name="value">The value to write. Write nil if it is null.</param>
    /// <param name="options">The options. Pass them on when you serialize nested values.</param>
    void Serialize(ref TinyhandWriter writer, T? value, TinyhandSerializerOptions options);

    /// <summary>
    /// Reads exactly one value.
    /// </summary>
    /// <param name="reader">The reader that provides the data. It must be positioned after the value when the method returns.</param>
    /// <param name="value">The existing value, or null. The formatter can read into it, or replace it.</param>
    /// <param name="options">The options. Pass them on when you deserialize nested values.</param>
    /// <remarks>
    /// Call <see cref="TinyhandSecurity.IncrementDepth(ref TinyhandReader)"/> before you read nested values, and decrement <see cref="TinyhandReader.Depth"/> after that, in a <see langword="finally"/> block.
    /// </remarks>
    void Deserialize(ref TinyhandReader reader, ref T? value, TinyhandSerializerOptions options);

    /// <summary>
    /// Creates a default value, which is not null.
    /// </summary>
    /// <param name="options">The options. Pass them on when you create nested values.</param>
    /// <returns>The default value. It can be a shared instance if it is immutable.</returns>
    T Reconstruct(TinyhandSerializerOptions options);

    /// <summary>
    /// Creates a deep copy of a value. Immutable values can be returned as they are.
    /// </summary>
    /// <param name="value">The value to copy.</param>
    /// <param name="options">The options. Pass them on when you copy nested values.</param>
    /// <returns>The copy, or null if <paramref name="value"/> is null.</returns>
    [return: NotNullIfNotNull(nameof(value))]
    T? Clone(T? value, TinyhandSerializerOptions options);
}
