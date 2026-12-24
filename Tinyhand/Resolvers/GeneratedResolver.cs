// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Threading;

#pragma warning disable SA1401 // The containing resolver accesses the generic cache.

namespace Tinyhand.Resolvers;

/// <summary>
/// Stores the formatters of generated types and collections, and the formatters that you add with <see cref="SetFormatter{T}(ITinyhandFormatter{T})"/>. The default resolver searches the built-in formatters first, and then this resolver.
/// </summary>
/// <remarks>
/// The <c>Register...</c> methods are called by generated code. To register a closed generic type, use <see cref="TinyhandRegisterAttribute"/> instead.
/// </remarks>
/// <example>
/// <code>
/// GeneratedResolver.Instance.SetFormatter(new PointFormatter()); // PointFormatter : ITinyhandFormatter&lt;Point&gt;
/// </code>
/// </example>
public sealed partial class GeneratedResolver : IFormatterResolver
{
    /// <summary>
    /// The shared instance.
    /// </summary>
    public static readonly GeneratedResolver Instance = new();

    private GeneratedResolver()
    {
    }

    /// <inheritdoc/>
    public ITinyhandFormatter<T>? TryGetFormatter<T>() => Volatile.Read(ref FormatterCache<T>.Formatter);

    /// <summary>
    /// Does nothing. The type identifiers are registered together with the formatters.
    /// </summary>
    public void RegisterInstantiableTypes()
    {
    }

    /// <summary>
    /// Adds or replaces the formatter for a type. Call this method at startup, before the type is used.
    /// </summary>
    /// <typeparam name="T">The type to serialize.</typeparam>
    /// <param name="formatter">The formatter. Several threads can use it at the same time.</param>
    /// <exception cref="ArgumentNullException">The formatter is null.</exception>
    /// <exception cref="InvalidOperationException">Another type has the same type identifier. See <see cref="TinyhandTypeIdentifier"/>.</exception>
    /// <remarks>
    /// The built-in formatters, such as those for numbers and strings, cannot be replaced. For a type with a <see cref="TinyhandObjectAttribute"/>, also set <see cref="TinyhandObjectAttribute.UseResolver"/>.
    /// </remarks>
    public void SetFormatter<T>(ITinyhandFormatter<T> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        Volatile.Write(ref FormatterCache<T>.Formatter, formatter);
        TinyhandTypeIdentifier.Register<T>();
    }

    private static void Register<T, TFormatter>()
        where TFormatter : ITinyhandFormatter<T>, new()
    {
        if (BuiltinResolver.Instance.TryGetFormatter<T>() is null && FormatterCache<T>.Formatter is null)
        {
            Interlocked.CompareExchange(ref FormatterCache<T>.Formatter, new TFormatter(), null);
            TinyhandTypeIdentifier.Register<T>();
        }
    }

    private static class FormatterCache<T>
    {
        internal static ITinyhandFormatter<T>? Formatter;
    }
}
