// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Text;

namespace Tinyhand;

/// <summary>
/// A string that is stored as UTF-8 bytes. It is serialized as a normal string, but it is not converted to UTF-16. Use it for text that is only passed on or compared.
/// </summary>
/// <remarks>
/// The constructors do not validate the bytes. When a value is read, invalid UTF-8 is rejected if <see cref="TinyhandSecurity.ValidateStringValues"/> is set; otherwise the bytes are kept as they are. Binary data is accepted too, but its bytes are not validated. The default value is an empty string.
/// </remarks>
public readonly struct Utf8String : IEquatable<Utf8String>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Utf8String"/> struct that is empty.
    /// </summary>
    public Utf8String()
    {
        this.Value = Array.Empty<byte>();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Utf8String"/> struct. The array is not copied, so do not change it.
    /// </summary>
    /// <param name="utf8">The UTF-8 text.</param>
    public Utf8String(byte[] utf8)
    {
        this.Value = utf8;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Utf8String"/> struct with a copy of the bytes of another instance.
    /// </summary>
    /// <param name="utf8">The instance to copy.</param>
    public Utf8String(Utf8String utf8)
    {
        this.Value = utf8.Span.ToArray();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Utf8String"/> struct with a copy of the bytes.
    /// </summary>
    /// <param name="utf8">The UTF-8 text.</param>
    public Utf8String(ReadOnlySpan<byte> utf8)
    {
        this.Value = utf8.ToArray();
    }

    /// <summary>
    /// The UTF-8 text. Do not change it. It is null for the default value, so <see cref="Span"/> is safer.
    /// </summary>
    public readonly byte[] Value;

    /// <summary>
    /// Gets the UTF-8 text. It is empty for the default value.
    /// </summary>
    public ReadOnlySpan<byte> Span => this.Value; // A null array becomes an empty span.

    /// <summary>
    /// Determines whether two strings have the same bytes.
    /// </summary>
    /// <param name="left">The first string.</param>
    /// <param name="right">The second string.</param>
    /// <returns><see langword="true"/> if the bytes are equal; otherwise, <see langword="false"/>.</returns>
    public static bool operator ==(Utf8String left, Utf8String right) => left.Equals(right);

    /// <summary>
    /// Determines whether two strings have different bytes.
    /// </summary>
    /// <param name="left">The first string.</param>
    /// <param name="right">The second string.</param>
    /// <returns><see langword="true"/> if the bytes are different; otherwise, <see langword="false"/>.</returns>
    public static bool operator !=(Utf8String left, Utf8String right) => !left.Equals(right);

    /// <summary>
    /// Determines whether another string has the same bytes.
    /// </summary>
    /// <param name="other">The other string.</param>
    /// <returns><see langword="true"/> if the bytes are equal; otherwise, <see langword="false"/>.</returns>
    public bool Equals(Utf8String other)
        => this.Span.SequenceEqual(other.Span);

    /// <inheritdoc/>
    public override bool Equals(object? obj)
        => obj is Utf8String other && this.Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {// (int)FarmHash.Hash64(this.Value);
        return unchecked((int)Arc.Crypto.XxHash3.Hash64(this.Span)); // Every byte counts: strings often differ only in the middle.
    }

    /// <summary>
    /// Converts the text to a <see cref="string"/>. Invalid bytes are replaced.
    /// </summary>
    /// <returns>The string.</returns>
    public override string ToString() => Encoding.UTF8.GetString(this.Span);
}
