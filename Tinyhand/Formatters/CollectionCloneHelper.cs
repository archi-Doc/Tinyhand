// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using Tinyhand.IO;
using Tinyhand.Resolvers;

namespace Tinyhand.Formatters;

internal static class CollectionCloneHelper
{
    /// <summary>
    /// Gets a value indicating whether a copy of the value is the same as the result of <see cref="ITinyhandFormatter{T}.Clone"/>, so that the elements of a collection can be copied at once.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="formatter">The formatter of the elements.</param>
    /// <returns><see langword="true"/> if the elements can be copied without calling the formatter.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool CanCopy<T>(ITinyhandFormatter<T> formatter)
        => (!RuntimeHelpers.IsReferenceOrContainsReferences<T>() || typeof(T) == typeof(string)) &&
            ReferenceEquals(formatter, BuiltinResolver.Instance.TryGetFormatter<T>());

    // Reads the array that ReadOnlyMemoryFormatter<T> and the related formatters write.
    // The built-in array formatter does not ask the resolver for the formatter of T, so it is used only if that formatter is the built-in one, as in ReadOnlyMemoryFormatter<T>.Serialize().
    internal static T[]? DeserializeArray<T>(ref TinyhandReader reader, TinyhandSerializerOptions options)
    {
        var formatter = options.Resolver.GetFormatter<T>();
        var arrayFormatter = (CanCopy(formatter) ? BuiltinResolver.Instance.TryGetFormatter<T[]>() : null) ?? ArrayFormatter<T>.Instance;
        return arrayFormatter.Deserialize(ref reader, options);
    }

    internal static T[] Clone<T>(ReadOnlySpan<T> source, TinyhandSerializerOptions options)
    {
        if (source.IsEmpty)
        {
            return Array.Empty<T>();
        }

        var result = new T[source.Length];
        CloneTo(source, result, options.Resolver.GetFormatter<T>(), options);
        return result;
    }

    internal static T[] Clone<T>(in ReadOnlySequence<T> source, TinyhandSerializerOptions options)
    {
        if (source.IsEmpty)
        {
            return Array.Empty<T>();
        }

        var result = new T[checked((int)source.Length)];
        var formatter = options.Resolver.GetFormatter<T>();
        var offset = 0;
        foreach (var segment in source)
        {
            CloneTo(segment.Span, result.AsSpan(offset), formatter, options);
            offset += segment.Length;
        }

        return result;
    }

    private static void CloneTo<T>(ReadOnlySpan<T> source, Span<T> destination, ITinyhandFormatter<T> formatter, TinyhandSerializerOptions options)
    {
        if (CanCopy(formatter))
        {
            source.CopyTo(destination);
            return;
        }

        for (var i = 0; i < source.Length; i++)
        {
            destination[i] = formatter.Clone(source[i], options)!;
        }
    }

    // The built-in formatter of T[] if it reads the same data as the built-in formatter of T; otherwise, null. A byte[] has another format, and a string[] replaces nil elements.
    internal static class PrimitiveArrayFormatter<T>
    {
        internal static readonly ITinyhandFormatter<T[]>? Instance = typeof(T) == typeof(byte) || RuntimeHelpers.IsReferenceOrContainsReferences<T>() ? null : BuiltinResolver.Instance.TryGetFormatter<T[]>();
    }
}
