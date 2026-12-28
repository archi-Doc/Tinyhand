// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Net;
using Arc;
using Tinyhand.IO;

namespace Tinyhand.Formatters;

/// <summary>
/// The formatter for <see cref="Struct128"/>. The value is written as binary data (16 bytes).
/// </summary>
public sealed class Struct128Formatter : ITinyhandFormatter<Struct128>
{
    /// <summary>
    /// The shared instance.
    /// </summary>
    public static readonly Struct128Formatter Instance = new();

    /// <summary>
    /// Reads a value. This method is called by generated code.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="options">The options. Their security policy is applied to the reader.</param>
    /// <returns>The value, or the default value if the data is nil.</returns>
    /// <exception cref="TinyhandException">The binary data does not have 16 bytes.</exception>
    public static Struct128 DeserializeValue(ref TinyhandReader reader, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (!reader.TryReadBytes(out var span))
        {
            return default;
        }

        if (span.Length != Struct128.Length)
        {
            throw new TinyhandException("Invalid Struct128 binary length.");
        }

        return new(span);
    }

    /// <inheritdoc/>
    public void Serialize(ref TinyhandWriter writer, Struct128 value, TinyhandSerializerOptions options)
        => writer.Write(value.AsSpan());

    /// <inheritdoc/>
    public void Deserialize(ref TinyhandReader reader, ref Struct128 value, TinyhandSerializerOptions options)
    {
        value = DeserializeValue(ref reader, options);
    }

    /// <inheritdoc/>
    public Struct128 Reconstruct(TinyhandSerializerOptions options)
        => default;

    /// <inheritdoc/>
    public Struct128 Clone(Struct128 value, TinyhandSerializerOptions options)
        => value;
}

/// <summary>
/// The formatter for <see cref="Struct256"/>. The value is written as binary data (32 bytes).
/// </summary>
public sealed class Struct256Formatter : ITinyhandFormatter<Struct256>
{
    /// <summary>
    /// The shared instance.
    /// </summary>
    public static readonly Struct256Formatter Instance = new();

    /// <summary>
    /// Reads a value.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="options">The options. Their security policy is applied to the reader.</param>
    /// <returns>The value, or the default value if the data is nil.</returns>
    /// <exception cref="TinyhandException">The binary data does not have 32 bytes.</exception>
    public static Struct256 DeserializeValue(ref TinyhandReader reader, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (!reader.TryReadBytes(out var span))
        {
            return default;
        }

        if (span.Length != Struct256.Length)
        {
            throw new TinyhandException("Invalid Struct256 binary length.");
        }

        return new(span);
    }

    /// <inheritdoc/>
    public void Serialize(ref TinyhandWriter writer, Struct256 value, TinyhandSerializerOptions options)
        => writer.Write(value.AsSpan());

    /// <inheritdoc/>
    public void Deserialize(ref TinyhandReader reader, ref Struct256 value, TinyhandSerializerOptions options)
    {
        value = DeserializeValue(ref reader, options);
    }

    /// <inheritdoc/>
    public Struct256 Reconstruct(TinyhandSerializerOptions options)
        => default;

    /// <inheritdoc/>
    public Struct256 Clone(Struct256 value, TinyhandSerializerOptions options)
        => value;
}

// The following formatters are only used by commented-out code.
/*/// <summary>
/// BytePool.RentedMemory formatter.
/// </summary>
internal sealed class RentMemoryFormatter : ITinyhandFormatter<BytePool.RentedMemory>
{
    public static readonly RentMemoryFormatter Instance = new();

    private RentMemoryFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, BytePool.RentedMemory value, TinyhandSerializerOptions options)
    {
        writer.Write(value.Span);
    }

    public void Deserialize(ref TinyhandReader reader, ref BytePool.RentedMemory value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = reader.ReadBytesToRentMemory();
    }

    public BytePool.RentedMemory Reconstruct(TinyhandSerializerOptions options)
    {
        return default;
    }

    public BytePool.RentedMemory Clone(BytePool.RentedMemory value, TinyhandSerializerOptions options)
    {
        var rentMemory = BytePool.Default.Rent(value.Length).AsMemory();
        value.Span.CopyTo(rentMemory.Span);
        return rentMemory;
    }
}

/// <summary>
/// BytePool.RentedReadOnlyMemory formatter.
/// </summary>
internal sealed class RentReadOnlyMemoryFormatter : ITinyhandFormatter<BytePool.RentedReadOnlyMemory>
{
    public static readonly RentReadOnlyMemoryFormatter Instance = new();

    private RentReadOnlyMemoryFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, BytePool.RentedReadOnlyMemory value, TinyhandSerializerOptions options)
    {
        writer.Write(value.Span);
    }

    public void Deserialize(ref TinyhandReader reader, ref BytePool.RentedReadOnlyMemory value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = reader.ReadBytesToRentMemory().ReadOnly;
    }

    public BytePool.RentedReadOnlyMemory Reconstruct(TinyhandSerializerOptions options)
    {
        return default;
    }

    public BytePool.RentedReadOnlyMemory Clone(BytePool.RentedReadOnlyMemory value, TinyhandSerializerOptions options)
    {
        var rentMemory = BytePool.Default.Rent(value.Length).AsMemory();
        value.Span.CopyTo(rentMemory.Span);
        return rentMemory.ReadOnly;
    }
}*/

/// <summary>
/// Serializes <see cref="Utf8String"/> in the same representation as the generated code.
/// </summary>
internal sealed class Utf8StringFormatter : ITinyhandFormatter<Utf8String>
{
    public static readonly Utf8StringFormatter Instance = new();

    private Utf8StringFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, Utf8String value, TinyhandSerializerOptions options)
        => writer.WriteString(value.Span);

    public void Deserialize(ref TinyhandReader reader, ref Utf8String value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = reader.NextMessagePackType == MessagePackType.Binary
            ? new(reader.ReadBytesToArray()) // Binary data is accepted too, as it always was.
            : new(reader.ReadStringSpan()); // A string, as it is written: the reader of binary data rejects str 8. Nil is an empty string.
    }

    public Utf8String Reconstruct(TinyhandSerializerOptions options)
        => new();

    public Utf8String Clone(Utf8String value, TinyhandSerializerOptions options)
        => new(value.Span);
}

/// <summary>
/// Serialize IPAddress.
/// </summary>
internal sealed class IPAddressFormatter : ITinyhandFormatter<IPAddress>
{
    public static readonly IPAddressFormatter Instance = new IPAddressFormatter();

    public void Serialize(ref TinyhandWriter writer, IPAddress? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
            return;
        }

        var span = writer.GetSpan(32);
        value.TryWriteBytes(span.Slice(2), out var written); // 4 or 16 bytes: the span is always large enough.
        span[0] = MessagePackCode.Bin8;
        span[1] = (byte)written;
        writer.Advance(2 + written);
    }

    public void Deserialize(ref TinyhandReader reader, ref IPAddress? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (!reader.TryReadBytes(out var span))
        {
            return;
        }

        value = new IPAddress(span);
    }

    public IPAddress Reconstruct(TinyhandSerializerOptions options)
    {
        return IPAddress.None;
    }

    public IPAddress? Clone(IPAddress? value, TinyhandSerializerOptions options) => value == null ? null : CloneAddress(value);

    internal static IPAddress CloneAddress(IPAddress value)
    {
        Span<byte> address = stackalloc byte[16];
        value.TryWriteBytes(address, out var written);
        return written == 16 ? new IPAddress(address, value.ScopeId) : new IPAddress(address.Slice(0, written));
    }
}

/// <summary>
/// Serialize IPEndPoint.
/// </summary>
internal sealed class IPEndPointFormatter : ITinyhandFormatter<IPEndPoint>
{
    public static readonly IPEndPointFormatter Instance = new IPEndPointFormatter();

    public void Serialize(ref TinyhandWriter writer, IPEndPoint? value, TinyhandSerializerOptions options)
    {// Nil or Bin8(Address, Port(4))
        if (value == null)
        {
            writer.WriteNil();
            return;
        }

        var span = writer.GetSpan(32);
        value.Address.TryWriteBytes(span.Slice(2), out var written); // 4 or 16 bytes: the span is always large enough.
        span[0] = MessagePackCode.Bin8;
        span[1] = (byte)(written + 4); // Address + Port(4)
        BitConverter.TryWriteBytes(span.Slice(2 + written), value.Port);
        writer.Advance(2 + written + 4);
    }

    public void Deserialize(ref TinyhandReader reader, ref IPEndPoint? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (!reader.TryReadBytes(out var span))
        {
            return;
        }

        if (span.Length != 8 && span.Length != 20)
        {
            throw new TinyhandException("Invalid IPEndPoint binary length.");
        }

        var port = BitConverter.ToInt32(span.Slice(span.Length - 4));
        value = new IPEndPoint(new IPAddress(span.Slice(0, span.Length - 4)), port);
    }

    public IPEndPoint Reconstruct(TinyhandSerializerOptions options)
    {
        return new IPEndPoint(IPAddress.None, 0);
    }

    public IPEndPoint? Clone(IPEndPoint? value, TinyhandSerializerOptions options) => value == null ? null : new IPEndPoint(IPAddressFormatter.CloneAddress(value.Address), value.Port);
}

/*public sealed class NativeDateTimeArrayFormatter : ITinyhandFormatter<DateTime[]>
{
    public static readonly NativeDateTimeArrayFormatter Instance = new NativeDateTimeArrayFormatter();

    public void Serialize(ref TinyhandWriter writer, DateTime[]? value, TinyhandSerializerOptions options)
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
                writer.Write(value[i].ToBinary());
            }
        }
    }

    public DateTime[]? Deserialize(ref TinyhandReader reader, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
            return null;
        }

        var len = reader.ReadArrayHeader();
        if (len == 0)
        {
            return Array.Empty<DateTime>();
        }

        var array = new DateTime[len];
        for (int i = 0; i < array.Length; i++)
        {
            var dateData = reader.ReadInt64();
            array[i] = DateTime.FromBinary(dateData);
        }

        return array;
    }

    public DateTime[] Reconstruct(TinyhandSerializerOptions options)
    {
        return new DateTime[0];
    }

    public DateTime[]? Clone(DateTime[]? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return null;
        }
        else
        {
            var array = new DateTime[value.Length];
            Array.Copy(value, array, value.Length);
            return array;
        }
    }
}*/
