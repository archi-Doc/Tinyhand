// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Tinyhand.IO;

namespace Tinyhand.Formatters;

/// <summary>
/// The formatter for types with generated or custom serialization methods. Generated code registers it automatically.
/// </summary>
/// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
public class TinyhandObjectFormatter<T> : ITinyhandFormatter<T>
    where T : ITinyhandSerializable<T>, ITinyhandReconstructable<T>, ITinyhandCloneable<T>
{
    /// <inheritdoc/>
    public void Serialize(ref TinyhandWriter writer, T? value, TinyhandSerializerOptions options)
        => T.Serialize(ref writer, ref value, options);

    /// <inheritdoc/>
    public void Deserialize(ref TinyhandReader reader, ref T? value, TinyhandSerializerOptions options)
        => T.Deserialize(ref reader, ref value, options);

    /// <inheritdoc/>
    public T Reconstruct(TinyhandSerializerOptions options)
    {
        var v = default(T);
        T.Reconstruct(ref v, options);
        return v;
    }

    /// <inheritdoc/>
    public T? Clone(T? value, TinyhandSerializerOptions options)
        => T.Clone(ref value, options);
}
