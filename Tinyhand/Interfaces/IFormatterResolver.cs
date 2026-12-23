// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Tinyhand.Resolvers;

namespace Tinyhand;

/// <summary>
/// Allows querying for a formatter for serializing or deserializing a particular <see cref="Type" />.
/// </summary>
public interface IFormatterResolver
{
    /// <summary>
    /// Gets an <see cref="ITinyhandFormatter{T}"/> instance that can serialize or deserialize some type <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The type of value to be serialized or deserialized.</typeparam>
    /// <returns>A formatter, if this resolver supplies one for type <typeparamref name="T"/>; otherwise <c>null</c>.</returns>
    ITinyhandFormatter<T>? TryGetFormatter<T>();

    /// <summary>
    /// Registers type identifiers for the concrete types known to this resolver.
    /// </summary>
    void RegisterInstantiableTypes();
}

/// <summary>
/// Retrieves required formatters and reports missing registrations.
/// </summary>
public static class FormatterResolverExtensions
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ITinyhandFormatter<T> GetFormatter<T>(this IFormatterResolver resolver)
    {
        // A generic method of an interface is slow to call, so the resolver used by the standard options is called directly.
        var formatter = ReferenceEquals(resolver, StandardResolver.Instance) ? StandardResolver.Instance.TryGetFormatter<T>() : resolver.TryGetFormatter<T>();
        if (formatter == null)
        {
            Throw(typeof(T), resolver);
        }

        return formatter!;
    }

    private static void Throw(Type t, IFormatterResolver resolver)
    {
        throw new FormatterNotRegisteredException(t.FullName + " is not registered in resolver: " + resolver.GetType());
    }
}

/// <summary>
/// Indicates that a resolver has no formatter for the requested type.
/// </summary>
public class FormatterNotRegisteredException : Exception
{
    public FormatterNotRegisteredException(string message)
        : base(message)
    {
    }
}
