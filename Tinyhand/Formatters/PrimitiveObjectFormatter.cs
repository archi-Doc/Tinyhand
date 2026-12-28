// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using Tinyhand.IO;

#pragma warning disable SA1009 // Closing parenthesis should be spaced correctly
#pragma warning disable SA1121 // Use built-in type alias

namespace Tinyhand.Formatters;

internal sealed class PrimitiveObjectFormatter : ITinyhandFormatter<object>
{
    public static readonly ITinyhandFormatter<object> Instance = new PrimitiveObjectFormatter();

    private PrimitiveObjectFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, object? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
            return;
        }

        Type t = value.GetType();
        switch (Type.GetTypeCode(t))
        {// An enum has the type code of its underlying type.
            // When adding types whose size exceeds 32-bits, add support in TinyhandSecurity.GetHashCollisionResistantEqualityComparer<T>()
            case TypeCode.Boolean:
                writer.Write((bool)value);
                return;
            case TypeCode.Char:
                writer.Write((char)value);
                return;
            case TypeCode.SByte:
                writer.WriteInt8((sbyte)value);
                return;
            case TypeCode.Byte:
                writer.WriteUInt8((byte)value);
                return;
            case TypeCode.Int16:
                writer.WriteInt16((Int16)value);
                return;
            case TypeCode.UInt16:
                writer.WriteUInt16((UInt16)value);
                return;
            case TypeCode.Int32:
                writer.WriteInt32((Int32)value);
                return;
            case TypeCode.UInt32:
                writer.WriteUInt32((UInt32)value);
                return;
            case TypeCode.Int64:
                writer.WriteInt64((Int64)value);
                return;
            case TypeCode.UInt64:
                writer.WriteUInt64((UInt64)value);
                return;
            case TypeCode.Single:
                writer.Write((Single)value);
                return;
            case TypeCode.Double:
                writer.Write((double)value);
                return;
            case TypeCode.DateTime:
                writer.Write((DateTime)value);
                return;
            case TypeCode.String:
                writer.Write((string)value);
                return;
        }

        if (t == typeof(byte[]))
        {
            writer.Write((byte[])value);
            return;
        }
        else if (value is System.Collections.IDictionary d)
        {
            // check IDictionary first
            var remaining = d.Count;
            writer.WriteMapHeader(remaining);
            var e = d.GetEnumerator(); // Key and Value do not box a DictionaryEntry for every entry.
            try
            {
                while (e.MoveNext())
                {
                    remaining--;
                    this.Serialize(ref writer, e.Key, options);
                    this.Serialize(ref writer, e.Value, options);
                }
            }
            finally
            {
                (e as IDisposable)?.Dispose();
            }

            if (remaining != 0)
            {// The header does not match the elements.
                CollectionHelper.ThrowModified();
            }

            return;
        }
        else if (value is System.Collections.ICollection c)
        {
            var remaining = c.Count;
            writer.WriteArrayHeader(remaining);
            foreach (var item in c)
            {
                remaining--;
                this.Serialize(ref writer, item, options);
            }

            if (remaining != 0)
            {
                CollectionHelper.ThrowModified();
            }

            return;
        }

        throw new TinyhandException("Not supported primitive object resolver. type:" + t.Name);
    }

    public void Deserialize(ref TinyhandReader reader, ref object? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        MessagePackType type = reader.NextMessagePackType;
        IFormatterResolver resolver = options.Resolver;
        switch (type)
        {
            case MessagePackType.Integer:
                var code = reader.NextCode;
                if (code >= MessagePackCode.MinNegativeFixInt && code <= MessagePackCode.MaxNegativeFixInt)
                {
                    value = reader.ReadInt8();
                    return;
                }
                else if (code >= MessagePackCode.MinFixInt && code <= MessagePackCode.MaxFixInt)
                {
                    value = reader.ReadUInt8();
                    return;
                }
                else if (code == MessagePackCode.Int8)
                {
                    value = reader.ReadInt8();
                    return;
                }
                else if (code == MessagePackCode.Int16)
                {
                    value = reader.ReadInt16();
                    return;
                }
                else if (code == MessagePackCode.Int32)
                {
                    value = reader.ReadInt32();
                    return;
                }
                else if (code == MessagePackCode.Int64)
                {
                    value = reader.ReadInt64();
                    return;
                }
                else if (code == MessagePackCode.UInt8)
                {
                    value = reader.ReadUInt8();
                    return;
                }
                else if (code == MessagePackCode.UInt16)
                {
                    value = reader.ReadUInt16();
                    return;
                }
                else if (code == MessagePackCode.UInt32)
                {
                    value = reader.ReadUInt32();
                    return;
                }
                else
                {// UInt64: no other code has the type Integer.
                    value = reader.ReadUInt64();
                    return;
                }

            case MessagePackType.Boolean:
                value = reader.ReadBoolean();
                return;

            case MessagePackType.Float:
                if (reader.NextCode == MessagePackCode.Float32)
                {
                    value = reader.ReadSingle();
                    return;
                }
                else
                {
                    value = reader.ReadDouble();
                    return;
                }

            case MessagePackType.String:
                value = reader.ReadString();
                return;

            case MessagePackType.Binary:
                // We must copy the sequence returned by ReadBytes since the reader's sequence is only valid during deserialization.
                if (reader.TryReadBytes(out var span))
                {
                    value = span.ToArray();
                }

                return;

            case MessagePackType.Extension:
                ExtensionHeader ext = reader.ReadExtensionFormatHeader();
                if (ext.TypeCode == MessagePackExtensionCodes.DateTime)
                {
                    value = reader.ReadDateTime(ext);
                    return;
                }

                throw new TinyhandException("Invalid primitive bytes.");

            case MessagePackType.Array:
                {
                    var length = reader.ReadArrayHeader();
                    reader.ReserveCollectionStorage<object>(length);
                    if (length == 0)
                    {
                        value = Array.Empty<object>();
                        return;
                    }

                    ITinyhandFormatter<object> objectFormatter = resolver.GetFormatter<object>();
                    object[] array;
                    options.Security.IncrementDepth(ref reader);
                    try
                    {
                        array = new object[length];
                        for (int i = 0; i < length; i++)
                        {
                            array[i] = objectFormatter.Deserialize(ref reader, options)!;
                        }
                    }
                    finally
                    {
                        reader.Depth--;
                    }

                    value = array;
                    return;
                }

            case MessagePackType.Map:
                {
                    var length = reader.ReadMapHeaderOrEmptyArray();

                    options.Security.IncrementDepth(ref reader);
                    try
                    {
                        value = DeserializeMap(ref reader, length, options);
                        return;
                    }
                    finally
                    {
                        reader.Depth--;
                    }
                }

            case MessagePackType.Nil:
                reader.ReadNil();
                value = null;
                return;

            default:
                throw new TinyhandException("Invalid primitive bytes.");
        }
    }

    public object Reconstruct(TinyhandSerializerOptions options)
    {
        return default!;
    }

    public object? Clone(object? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return null;
        }

        Type t = value.GetType();
        if (Type.GetTypeCode(t) is not (TypeCode.Object or TypeCode.Decimal or TypeCode.DBNull))
        {// Primitive types, enums, DateTime and string are immutable.
            return value;
        }
        else if (t == typeof(byte[]))
        {
            return Builtin.CloneUInt8Array((byte[])value);
        }
        else if (value is System.Collections.IDictionary d)
        {
            var objectFormatter = options.Resolver.GetFormatter<object>();
            var dictionary = new Dictionary<object, object>(d.Count, options.Security.GetEqualityComparer<object>());
            var e = d.GetEnumerator(); // Key and Value do not box a DictionaryEntry for every entry.
            try
            {
                while (e.MoveNext())
                {
                    var k = objectFormatter.Clone(e.Key, options);
                    var v = objectFormatter.Clone(e.Value, options);
                    dictionary.Add(k!, v!);
                }
            }
            finally
            {
                (e as IDisposable)?.Dispose();
            }

            return dictionary;
        }
        else if (value is System.Collections.ICollection c)
        {
            var len = c.Count;
            var count = 0;
            var objectFormatter = options.Resolver.GetFormatter<object>();
            var array = len == 0 ? Array.Empty<object>() : new object[len];
            foreach (var item in c)
            {
                if (count == len)
                {
                    CollectionHelper.ThrowModified();
                }

                array[count++] = objectFormatter.Clone(item, options)!;
            }

            if (count != len)
            {
                CollectionHelper.ThrowModified();
            }

            return array;
        }

        throw new TinyhandException("Not supported primitive object resolver. type:" + t.Name);
    }

    private static object DeserializeMap(ref TinyhandReader reader, int length, TinyhandSerializerOptions options)
    {
        ITinyhandFormatter<object> objectFormatter = options.Resolver.GetFormatter<object>();
        reader.ReserveCollectionStorage<KeyValuePair<object, object>>(length);
        var dictionary = new Dictionary<object, object>(length, options.Security.GetEqualityComparer<object>());
        for (int i = 0; i < length; i++)
        {
            var key = objectFormatter.Deserialize(ref reader, options);
            if (key is null)
            {
                throw new TinyhandException("A map key must not be nil.");
            }

            var value = objectFormatter.Deserialize(ref reader, options);
            if (!dictionary.TryAdd(key, value!) && options.Security.RejectDuplicateKeys)
            {
                throw new TinyhandException("Duplicate map key.");
            }
        }

        return dictionary;
    }
}
