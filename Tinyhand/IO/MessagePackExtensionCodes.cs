// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Tinyhand;

/// <summary>
/// Defines the type codes of the MessagePack extension values that Tinyhand uses. Other MessagePack libraries do not know them. Do not use them for your own extension values.
/// </summary>
public static class MessagePackExtensionCodes
{
    /// <summary>
    /// A <see cref="System.DateTime"/>: 8 bytes, the big-endian value of <see cref="System.DateTime.ToBinary"/>.
    /// </summary>
    public const byte DateTime = 99;

    /// <summary>
    /// The header of data that is compressed with LZ4. It is the first element of an array, and contains the uncompressed length of each block as a MessagePack integer. The compressed blocks follow as binary values in the same array.
    /// </summary>
    public const byte Lz4BlockArray = 98;

    /// <summary>
    /// An identifier as UTF-8 text, always in the ext 32 format. It is converted to text without quotation marks, or in quotation marks if it is not valid as an identifier.
    /// </summary>
    public const byte Identifier = 97;

    /// <summary>
    /// A <see cref="System.Int128"/> outside the range of <see cref="long"/>: 16 bytes, big-endian.
    /// </summary>
    public const byte Int128 = 96;

    /// <summary>
    /// A <see cref="System.UInt128"/> that does not fit in 64 bits: 16 bytes, big-endian.
    /// </summary>
    public const byte UInt128 = 95;
}
