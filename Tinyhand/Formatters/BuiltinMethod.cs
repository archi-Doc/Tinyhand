// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

/* THIS (.cs) FILE IS GENERATED. DO NOT CHANGE IT.
 * CHANGE THE .tt FILE INSTEAD. */

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tinyhand.IO;

#pragma warning disable SA1649 // File name should match first type name

namespace Tinyhand.Formatters;

/// <content>
/// Provides generated array and list operations for built-in element types.
/// </content>
public static partial class Builtin
{
    /// <summary>
    /// Writes an array of <see cref="byte"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt8Array(ref TinyhandWriter writer, byte[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt8Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="byte"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static byte[]? DeserializeUInt8Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new byte[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<byte>(len);
            var array = len == 0 ? Array.Empty<byte>() : new byte[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadUInt8();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="byte"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt8List(ref TinyhandWriter writer, List<byte>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt8Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="byte"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<byte>? DeserializeUInt8List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<byte>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<byte>(len);
            var list = new List<byte>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadUInt8());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="byte"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static byte[]? CloneUInt8Array(byte[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<byte>();
            }

            var array = new byte[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="sbyte"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt8Array(ref TinyhandWriter writer, sbyte[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt8Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="sbyte"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static sbyte[]? DeserializeInt8Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new sbyte[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<sbyte>(len);
            var array = len == 0 ? Array.Empty<sbyte>() : new sbyte[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadInt8();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="sbyte"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt8List(ref TinyhandWriter writer, List<sbyte>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt8Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="sbyte"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<sbyte>? DeserializeInt8List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<sbyte>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<sbyte>(len);
            var list = new List<sbyte>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadInt8());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="sbyte"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static sbyte[]? CloneInt8Array(sbyte[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<sbyte>();
            }

            var array = new sbyte[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="ushort"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt16Array(ref TinyhandWriter writer, ushort[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt16Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="ushort"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ushort[]? DeserializeUInt16Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new ushort[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<ushort>(len);
            var array = len == 0 ? Array.Empty<ushort>() : new ushort[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadUInt16();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="ushort"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt16List(ref TinyhandWriter writer, List<ushort>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt16Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="ushort"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<ushort>? DeserializeUInt16List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<ushort>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<ushort>(len);
            var list = new List<ushort>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadUInt16());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="ushort"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ushort[]? CloneUInt16Array(ushort[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<ushort>();
            }

            var array = new ushort[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="short"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt16Array(ref TinyhandWriter writer, short[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt16Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="short"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static short[]? DeserializeInt16Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new short[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<short>(len);
            var array = len == 0 ? Array.Empty<short>() : new short[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadInt16();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="short"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt16List(ref TinyhandWriter writer, List<short>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt16Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="short"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<short>? DeserializeInt16List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<short>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<short>(len);
            var list = new List<short>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadInt16());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="short"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static short[]? CloneInt16Array(short[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<short>();
            }

            var array = new short[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="uint"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt32Array(ref TinyhandWriter writer, uint[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt32Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="uint"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static uint[]? DeserializeUInt32Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new uint[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<uint>(len);
            var array = len == 0 ? Array.Empty<uint>() : new uint[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadUInt32();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="uint"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt32List(ref TinyhandWriter writer, List<uint>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt32Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="uint"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<uint>? DeserializeUInt32List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<uint>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<uint>(len);
            var list = new List<uint>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadUInt32());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="uint"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static uint[]? CloneUInt32Array(uint[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<uint>();
            }

            var array = new uint[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="int"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt32Array(ref TinyhandWriter writer, int[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt32Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="int"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int[]? DeserializeInt32Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new int[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<int>(len);
            var array = len == 0 ? Array.Empty<int>() : new int[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadInt32();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="int"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt32List(ref TinyhandWriter writer, List<int>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt32Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="int"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<int>? DeserializeInt32List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<int>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<int>(len);
            var list = new List<int>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadInt32());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="int"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int[]? CloneInt32Array(int[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<int>();
            }

            var array = new int[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="ulong"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt64Array(ref TinyhandWriter writer, ulong[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt64Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="ulong"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ulong[]? DeserializeUInt64Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new ulong[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<ulong>(len);
            var array = len == 0 ? Array.Empty<ulong>() : new ulong[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadUInt64();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="ulong"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt64List(ref TinyhandWriter writer, List<ulong>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt64Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="ulong"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<ulong>? DeserializeUInt64List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<ulong>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<ulong>(len);
            var list = new List<ulong>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadUInt64());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="ulong"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ulong[]? CloneUInt64Array(ulong[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<ulong>();
            }

            var array = new ulong[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="long"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt64Array(ref TinyhandWriter writer, long[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt64Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="long"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long[]? DeserializeInt64Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new long[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<long>(len);
            var array = len == 0 ? Array.Empty<long>() : new long[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadInt64();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="long"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt64List(ref TinyhandWriter writer, List<long>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt64Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="long"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<long>? DeserializeInt64List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<long>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<long>(len);
            var list = new List<long>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadInt64());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="long"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long[]? CloneInt64Array(long[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<long>();
            }

            var array = new long[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="float"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeSingleArray(ref TinyhandWriter writer, float[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteSingleSpan(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="float"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static float[]? DeserializeSingleArray(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new float[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<float>(len);
            var array = len == 0 ? Array.Empty<float>() : new float[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadSingle();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="float"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeSingleList(ref TinyhandWriter writer, List<float>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteSingleSpan(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="float"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<float>? DeserializeSingleList(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<float>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<float>(len);
            var list = new List<float>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadSingle());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="float"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static float[]? CloneSingleArray(float[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<float>();
            }

            var array = new float[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="double"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeDoubleArray(ref TinyhandWriter writer, double[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteDoubleSpan(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="double"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double[]? DeserializeDoubleArray(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new double[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<double>(len);
            var array = len == 0 ? Array.Empty<double>() : new double[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadDouble();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="double"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeDoubleList(ref TinyhandWriter writer, List<double>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteDoubleSpan(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="double"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<double>? DeserializeDoubleList(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<double>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<double>(len);
            var list = new List<double>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadDouble());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="double"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double[]? CloneDoubleArray(double[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<double>();
            }

            var array = new double[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="bool"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeBooleanArray(ref TinyhandWriter writer, bool[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteBooleanSpan(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="bool"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool[]? DeserializeBooleanArray(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new bool[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<bool>(len);
            var array = len == 0 ? Array.Empty<bool>() : new bool[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadBoolean();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="bool"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeBooleanList(ref TinyhandWriter writer, List<bool>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteBooleanSpan(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="bool"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<bool>? DeserializeBooleanList(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<bool>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<bool>(len);
            var list = new List<bool>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadBoolean());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="bool"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool[]? CloneBooleanArray(bool[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<bool>();
            }

            var array = new bool[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="char"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeCharArray(ref TinyhandWriter writer, char[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteCharSpan(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="char"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static char[]? DeserializeCharArray(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new char[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<char>(len);
            var array = len == 0 ? Array.Empty<char>() : new char[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadChar();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="char"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeCharList(ref TinyhandWriter writer, List<char>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteCharSpan(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="char"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<char>? DeserializeCharList(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<char>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<char>(len);
            var list = new List<char>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadChar());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="char"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static char[]? CloneCharArray(char[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<char>();
            }

            var array = new char[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="DateTime"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeDateTimeArray(ref TinyhandWriter writer, DateTime[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteDateTimeSpan(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="DateTime"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static DateTime[]? DeserializeDateTimeArray(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new DateTime[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<DateTime>(len);
            var array = len == 0 ? Array.Empty<DateTime>() : new DateTime[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadDateTime();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="DateTime"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeDateTimeList(ref TinyhandWriter writer, List<DateTime>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteDateTimeSpan(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="DateTime"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<DateTime>? DeserializeDateTimeList(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<DateTime>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<DateTime>(len);
            var list = new List<DateTime>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadDateTime());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="DateTime"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static DateTime[]? CloneDateTimeArray(DateTime[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<DateTime>();
            }

            var array = new DateTime[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="Int128"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt128Array(ref TinyhandWriter writer, Int128[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt128Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="Int128"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Int128[]? DeserializeInt128Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new Int128[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<Int128>(len);
            var array = len == 0 ? Array.Empty<Int128>() : new Int128[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadInt128();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="Int128"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeInt128List(ref TinyhandWriter writer, List<Int128>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteInt128Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="Int128"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<Int128>? DeserializeInt128List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<Int128>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<Int128>(len);
            var list = new List<Int128>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadInt128());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="Int128"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Int128[]? CloneInt128Array(Int128[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<Int128>();
            }

            var array = new Int128[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    /// <summary>
    /// Writes an array of <see cref="UInt128"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The array, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt128Array(ref TinyhandWriter writer, UInt128[]? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt128Span(ref writer, value);
        }
    }

    /// <summary>
    /// Reads an array of <see cref="UInt128"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The array, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static UInt128[]? DeserializeUInt128Array(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new UInt128[0];
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<UInt128>(len);
            var array = len == 0 ? Array.Empty<UInt128>() : new UInt128[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadUInt128();
            }

            return array;
        }
    }

    /// <summary>
    /// Writes a list of <see cref="UInt128"/> as a MessagePack array.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The list, or null.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SerializeUInt128List(ref TinyhandWriter writer, List<UInt128>? value)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            WriteUInt128Span(ref writer, CollectionsMarshal.AsSpan(value));
        }
    }

    /// <summary>
    /// Reads a list of <see cref="UInt128"/> from a MessagePack array.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The list, or null if the value is nil.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<UInt128>? DeserializeUInt128List(ref TinyhandReader reader)
    {
        if (reader.TryReadNil())
        {
            return null; // new List<UInt128>();
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<UInt128>(len);
            var list = new List<UInt128>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(reader.ReadUInt128());
            }

            return list;
        }
    }

    /// <summary>
    /// Copies an array of <see cref="UInt128"/>.
    /// </summary>
    /// <param name="value">The array, or null.</param>
    /// <returns>The copy, or null if the array is null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static UInt128[]? CloneUInt128Array(UInt128[]? value)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            if (value.Length == 0)
            {
                return Array.Empty<UInt128>();
            }

            var array = new UInt128[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }

    private static void WriteUInt8Span(ref TinyhandWriter writer, ReadOnlySpan<byte> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 2);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, byte value) => writer.Write(value);

    private static void WriteInt8Span(ref TinyhandWriter writer, ReadOnlySpan<sbyte> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 2);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, sbyte value) => writer.Write(value);

    private static void WriteUInt16Span(ref TinyhandWriter writer, ReadOnlySpan<ushort> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 3);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, ushort value) => writer.Write(value);

    private static void WriteInt16Span(ref TinyhandWriter writer, ReadOnlySpan<short> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 3);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, short value) => writer.Write(value);

    private static void WriteUInt32Span(ref TinyhandWriter writer, ReadOnlySpan<uint> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 5);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, uint value) => writer.Write(value);

    private static void WriteInt32Span(ref TinyhandWriter writer, ReadOnlySpan<int> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 5);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, int value) => writer.Write(value);

    private static void WriteUInt64Span(ref TinyhandWriter writer, ReadOnlySpan<ulong> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 9);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, ulong value) => writer.Write(value);

    private static void WriteInt64Span(ref TinyhandWriter writer, ReadOnlySpan<long> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 9);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, long value) => writer.Write(value);

    private static void WriteSingleSpan(ref TinyhandWriter writer, ReadOnlySpan<float> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 5);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, float value) => writer.Write(value);

    private static void WriteDoubleSpan(ref TinyhandWriter writer, ReadOnlySpan<double> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 9);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, double value) => writer.Write(value);

    private static void WriteBooleanSpan(ref TinyhandWriter writer, ReadOnlySpan<bool> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length);
            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    private static void WriteCharSpan(ref TinyhandWriter writer, ReadOnlySpan<char> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 3);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, char value) => writer.Write(value);

    private static void WriteDateTimeSpan(ref TinyhandWriter writer, ReadOnlySpan<DateTime> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 10);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, DateTime value) => writer.Write(value);

    private static void WriteInt128Span(ref TinyhandWriter writer, ReadOnlySpan<Int128> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 18);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, Int128 value) => writer.Write(value);

    private static void WriteUInt128Span(ref TinyhandWriter writer, ReadOnlySpan<UInt128> value)
    {
        writer.WriteArrayHeader(value.Length);
        while (value.Length > 0)
        {
            var span = writer.GetSpan(1); // The rest of the current buffer.
            var count = Math.Min(value.Length, span.Length / 18);
            if (count == 0)
            {// The end of the buffer. The writer requests exactly the size of the element.
                WriteElement(ref writer, value[0]);
                value = value.Slice(1);
                continue;
            }

            ref var start = ref MemoryMarshal.GetReference(span);
            ref var destination = ref start;
            for (var i = 0; i < count; i++)
            {
                destination = ref BuiltinEncoder.Write(ref destination, value[i]);
            }

            writer.Advance((int)Unsafe.ByteOffset(ref start, ref destination));
            value = value.Slice(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Rarely called. The loop above becomes slower if this is inlined.
    private static void WriteElement(ref TinyhandWriter writer, UInt128 value) => writer.Write(value);
}
