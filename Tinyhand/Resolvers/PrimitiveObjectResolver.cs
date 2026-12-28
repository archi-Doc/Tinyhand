// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Tinyhand.Formatters;

namespace Tinyhand.Resolvers;

/// <summary>
/// Resolves <see cref="PrimitiveObjectFormatter"/> for <see cref="object"/>, and no formatter for other types.
/// </summary>
internal sealed class PrimitiveObjectResolver : IFormatterResolver
{
    /// <summary>
    /// The singleton instance that can be used.
    /// </summary>
    public static readonly PrimitiveObjectResolver Instance = new();

    private PrimitiveObjectResolver()
    {
    }

    public ITinyhandFormatter<T>? TryGetFormatter<T>()
    {
        return FormatterCache<T>.Formatter;
    }

    public void RegisterInstantiableTypes()
    {
    }

    private static class FormatterCache<T>
    {
        public static readonly ITinyhandFormatter<T>? Formatter;

        static FormatterCache()
        {
            Formatter = (typeof(T) == typeof(object))
                ? (ITinyhandFormatter<T>)(object)PrimitiveObjectFormatter.Instance
                : null;
        }
    }
}
