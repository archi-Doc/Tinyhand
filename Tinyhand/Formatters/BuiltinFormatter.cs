// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tinyhand.IO;

#pragma warning disable SA1204 // Static elements should appear before instance elements

namespace Tinyhand.Formatters;

/// <summary>
/// Writes and reads arrays and lists of basic types, and copies the arrays. The methods are called by generated code.
/// </summary>
/// <remarks>
/// A null array or list is written as nil, and nil is read as null.<br/>
/// The reading methods do not apply a security policy: they enforce only the limits and checks that the reader already has (see <see cref="TinyhandReader.ApplySecurity(TinyhandSecurity)"/>).<br/>
/// <see cref="SerializeUInt8Array"/> and <see cref="SerializeUInt8List"/> write an array of integers. The serializer writes <c>byte[]</c> and <c>List&lt;byte&gt;</c> as binary data instead, and neither format can be read as the other.
/// </remarks>
public static partial class Builtin
{
    /// <summary>
    /// Writes an array of strings.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeStringArray(ref TinyhandWriter writer, string[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            writer.WriteArrayHeader(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                writer.Write(value[i]);
            }
        }
    }

    /// <summary>
    /// Reads an array of strings. Nil elements become empty strings.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string[]? DeserializeStringArray(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null;
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<string>(len);
            var value = len == 0 ? Array.Empty<string>() : new string[len];
            for (int i = 0; i < value.Length; i++)
            {
                value[i] = reader.ReadString() ?? string.Empty;
            }

            return value;
        }
    }

    /// <summary>
    /// Copies an array of strings. Null elements are kept.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string[]? CloneStringArray(string?[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<string>();
            }

            var array = new string[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of strings. Generated code calls it for <c>string[]?</c>; the data is the same as that of <see cref="SerializeStringArray"/>, and null elements are written as nil.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SerializeNullableStringArray(ref TinyhandWriter writer, string?[]? value) => SerializeStringArray(ref writer, value!);

    /// <summary>
    /// Reads an array of strings. Generated code calls it for <c>string[]?</c>; like <see cref="DeserializeStringArray"/>, it turns nil elements into empty strings, not null.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string[]? DeserializeNullableStringArray(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new string[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<string>(len);
            var array = len == 0 ? Array.Empty<string>() : new string[len];
            for (int i = 0; i < array.Length; i++)
            {
                array[i] = reader.ReadString() ?? string.Empty;
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of strings.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeStringList(ref TinyhandWriter writer, List<string>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            var span = CollectionsMarshal.AsSpan(value);
            writer.WriteArrayHeader(span.Length);
            for (int i = 0; i < span.Length; i++)
            {
                writer.Write(span[i]);
            }
        }
    }

    /// <summary>
    /// Reads a list of strings. Nil elements become empty strings.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<string>? DeserializeStringList(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null;
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<string>(len);
            var value = new List<string>(len);
            for (int i = 0; i < len; i++)
            {
                value.Add(reader.ReadString() ?? string.Empty);
            }

            return value;
        }
    }

    // Writes the same data as SerializeCharArray(), for Memory<char> and ReadOnlyMemory<char>.
    internal static void SerializeCharSpan(ref TinyhandWriter writer, ReadOnlySpan<char> value) => WriteCharSpan(ref writer, value);
}

internal sealed class StringFormatter : ITinyhandFormatter<string>
{
    public static readonly StringFormatter Instance = new();

    private StringFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, string? value, TinyhandSerializerOptions options)
    {
        writer.Write(value);
    }

    public void Deserialize(ref TinyhandReader reader, ref string? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = reader.ReadString(); // Always consume the value, even when an existing value is passed (same as the generated code).
    }

    public string Reconstruct(TinyhandSerializerOptions options)
    {
        return string.Empty;
    }

    public string? Clone(string? value, TinyhandSerializerOptions options)
    {
        return value;
    }
}

internal sealed class StringArrayFormatter : ITinyhandFormatter<string[]>
{
    public static readonly StringArrayFormatter Instance = new();

    private StringArrayFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, string[]? value, TinyhandSerializerOptions options) => Tinyhand.Formatters.Builtin.SerializeStringArray(ref writer, value);

    public void Deserialize(ref TinyhandReader reader, ref string[]? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = Tinyhand.Formatters.Builtin.DeserializeStringArray(ref reader);
    }

    public string[] Reconstruct(TinyhandSerializerOptions options)
    {
        return Array.Empty<string>();
    }

    public string[]? Clone(string[]? value, TinyhandSerializerOptions options) => Tinyhand.Formatters.Builtin.CloneStringArray(value);
}

internal sealed class StringListFormatter : ITinyhandFormatter<List<string>>
{
    public static readonly StringListFormatter Instance = new();

    private StringListFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, List<string>? value, TinyhandSerializerOptions options) => Tinyhand.Formatters.Builtin.SerializeStringList(ref writer, value);

    public void Deserialize(ref TinyhandReader reader, ref List<string>? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = Tinyhand.Formatters.Builtin.DeserializeStringList(ref reader);
    }

    public List<string> Reconstruct(TinyhandSerializerOptions options)
    {
        return new List<string>();
    }

    public List<string>? Clone(List<string>? value, TinyhandSerializerOptions options) => value == null ? null : new List<string>(value);
}

internal sealed class ByteArrayFormatter : ITinyhandFormatter<byte[]>
{
    public static readonly ByteArrayFormatter Instance = new();

    private ByteArrayFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, byte[]? value, TinyhandSerializerOptions options)
    {
        writer.Write(value);
    }

    public void Deserialize(ref TinyhandReader reader, ref byte[]? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadBytes(out var span))
        {
            value = span.ToArray();
        }
    }

    public byte[] Reconstruct(TinyhandSerializerOptions options)
    {
        return Array.Empty<byte>();
    }

    public byte[]? Clone(byte[]? value, TinyhandSerializerOptions options) => Tinyhand.Formatters.Builtin.CloneUInt8Array(value);
}

internal sealed class ByteListFormatter : ITinyhandFormatter<List<byte>>
{
    public static readonly ByteListFormatter Instance = new();

    private ByteListFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, List<byte>? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            writer.Write(CollectionsMarshal.AsSpan(value));
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref List<byte>? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadBytes(out var span))
        {
            value = new List<byte>(span.Length);
            CollectionsMarshal.SetCount(value, span.Length);
            span.CopyTo(CollectionsMarshal.AsSpan(value));
        }
    }

    public List<byte> Reconstruct(TinyhandSerializerOptions options)
    {
        return new List<byte>();
    }

    public List<byte>? Clone(List<byte>? value, TinyhandSerializerOptions options) => value == null ? null : new List<byte>(value);
}
