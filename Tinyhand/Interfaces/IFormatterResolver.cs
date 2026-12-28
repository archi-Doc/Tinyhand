// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Tinyhand.Resolvers;

namespace Tinyhand;

/// <summary>
/// Provides the formatters for types. Applications usually use the default resolver, and add formatters with <see cref="GeneratedResolver.SetFormatter{T}(ITinyhandFormatter{T})"/>.
/// </summary>
/// <remarks>
/// To use another resolver, set <see cref="TinyhandSerializerOptions.Resolver"/>. It can call the default resolver (<c>TinyhandSerializerOptions.Standard.Resolver</c>) for types that it does not support.
/// Generated code writes basic types, such as numbers and strings, without a resolver.
/// </remarks>
public interface IFormatterResolver
{
    /// <summary>
    /// Gets the formatter for a type.
    /// </summary>
    /// <typeparam name="T">The type to serialize.</typeparam>
    /// <returns>The formatter, or null if the type is not supported.</returns>
    ITinyhandFormatter<T>? TryGetFormatter<T>();

    /// <summary>
    /// Registers the identifiers of the supported types. See <see cref="TinyhandTypeIdentifier"/>.
    /// Tinyhand calls this method only for its built-in resolver, so a custom resolver can leave it empty.
    /// </summary>
    void RegisterInstantiableTypes();
}

/// <summary>
/// Provides a method that gets a formatter or throws an exception.
/// </summary>
public static class FormatterResolverExtensions
{
    /// <summary>
    /// Gets the formatter for a type.
    /// </summary>
    /// <typeparam name="T">The type to serialize.</typeparam>
    /// <param name="resolver">The resolver.</param>
    /// <returns>The formatter.</returns>
    /// <exception cref="FormatterNotRegisteredException">The type is not supported.</exception>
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
/// The exception that is thrown when a type is not supported by the resolver. It is usually the <see cref="Exception.InnerException"/> of a <see cref="TinyhandException"/>.
/// </summary>
/// <remarks>
/// Add a <see cref="TinyhandObjectAttribute"/> to your own type. Add <c>[assembly: TinyhandRegister(typeof(...))]</c> for a closed generic type that is used only by generic code
/// (<see cref="TinyhandRegisterAttribute"/>). Register an <see cref="ITinyhandFormatter{T}"/> for a type of another library.
/// </remarks>
public class FormatterNotRegisteredException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FormatterNotRegisteredException"/> class.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public FormatterNotRegisteredException(string message)
        : base(message)
    {
    }
}
