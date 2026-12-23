// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;

namespace Arc.Visceral;

/// <summary>
/// Reads UTF-8 key fragments used by generated string-key lookups.
/// </summary>
public static class VisceralTrieHelper
{
    /// <summary>
    /// Reads up to 8 bytes as a little-endian integer and removes them from the span.
    /// </summary>
    /// <param name="span">The rest of the key. This must not be empty.</param>
    /// <returns>The integer. Missing high-order bytes are 0.</returns>
    public static ulong ReadKey(ref ReadOnlySpan<byte> span)
    {
        ulong key;
        var length = span.Length;
        if (length >= 8)
        {
            key = BinaryPrimitives.ReadUInt64LittleEndian(span);
            span = span.Slice(8);
            return key;
        }

        // The first and the last part overlap if the length is not 4 or 2: the shared bytes have the same position in the key.
        if (length >= 4)
        {
            key = BinaryPrimitives.ReadUInt32LittleEndian(span) | ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(length - 4)) << ((length - 4) * 8));
        }
        else if (length >= 2)
        {
            key = BinaryPrimitives.ReadUInt16LittleEndian(span) | ((ulong)BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(length - 2)) << ((length - 2) * 8));
        }
        else if (length == 1)
        {
            key = span[0];
        }
        else
        {
            throw new Exception("Not Supported Length");
        }

        span = default;
        return key;
    }
}
