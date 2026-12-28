// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Tinyhand.IO;

#pragma warning disable SA1121 // Use built-in type alias

namespace Tinyhand.Formatters;

internal sealed class GenericEnumFormatter<T> : ITinyhandFormatter<T>
    where T : Enum
{
    public GenericEnumFormatter()
    {
        _ = typeof(T).GetEnumUnderlyingType(); // Throws if T is not an enum type.
    }

    // The underlying type is a constant in the code that is compiled for an enum type, so only one branch remains.
    // Without the inlining, a list of enums is deserialized 1.5 times slower.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Serialize(ref TinyhandWriter writer, T? value, TinyhandSerializerOptions options)
    {
        if (typeof(T).GetEnumUnderlyingType() == typeof(Int32))
        {
            writer.Write(Unsafe.As<T, Int32>(ref value!));
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(Byte))
        {
            writer.Write(Unsafe.As<T, Byte>(ref value!));
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(Int16))
        {
            writer.Write(Unsafe.As<T, Int16>(ref value!));
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(Int64))
        {
            writer.Write(Unsafe.As<T, Int64>(ref value!));
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(SByte))
        {
            writer.Write(Unsafe.As<T, SByte>(ref value!));
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(UInt16))
        {
            writer.Write(Unsafe.As<T, UInt16>(ref value!));
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(UInt32))
        {
            writer.Write(Unsafe.As<T, UInt32>(ref value!));
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(UInt64))
        {
            writer.Write(Unsafe.As<T, UInt64>(ref value!));
        }

        // Other underlying types, which C# cannot declare, write nothing.
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Deserialize(ref TinyhandReader reader, ref T? value, TinyhandSerializerOptions options)
    {
        if (typeof(T).GetEnumUnderlyingType() == typeof(Int32))
        {
            var v = reader.ReadInt32();
            value = Unsafe.As<Int32, T>(ref v);
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(Byte))
        {
            var v = reader.ReadUInt8();
            value = Unsafe.As<Byte, T>(ref v);
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(Int16))
        {
            var v = reader.ReadInt16();
            value = Unsafe.As<Int16, T>(ref v);
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(Int64))
        {
            var v = reader.ReadInt64();
            value = Unsafe.As<Int64, T>(ref v);
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(SByte))
        {
            var v = reader.ReadInt8();
            value = Unsafe.As<SByte, T>(ref v);
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(UInt16))
        {
            var v = reader.ReadUInt16();
            value = Unsafe.As<UInt16, T>(ref v);
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(UInt32))
        {
            var v = reader.ReadUInt32();
            value = Unsafe.As<UInt32, T>(ref v);
        }
        else if (typeof(T).GetEnumUnderlyingType() == typeof(UInt64))
        {
            var v = reader.ReadUInt64();
            value = Unsafe.As<UInt64, T>(ref v);
        }
        else
        {
            value = default;
        }
    }

    public T Reconstruct(TinyhandSerializerOptions options) => default!;

    public T? Clone(T? value, TinyhandSerializerOptions options) => value;
}
