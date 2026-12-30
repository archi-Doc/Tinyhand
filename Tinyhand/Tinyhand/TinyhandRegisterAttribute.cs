// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;

namespace Tinyhand;

/// <summary>
/// Registers a closed type and the types that it depends on, such as <c>[assembly: TinyhandRegister(typeof(Dictionary&lt;string, Person&gt;))]</c>.
/// </summary>
/// <remarks>
/// The generator automatically registers your objects, and the types that your source code hands to Tinyhand or to a library that uses Tinyhand: directly, through your own generic methods and types, or with <c>typeof</c>.
/// Use this attribute for an enum, an array, a collection or a generic type that is only used inside a method of another assembly or in the code of another source generator, or that another assembly gets as an <c>object</c>,
/// and therefore causes a <see cref="FormatterNotRegisteredException"/>.<br/>
/// If the type is implemented by another generator (<see cref="TinyhandObjectAttribute.External"/>) and its implementation is not visible,
/// only the types that it depends on are registered. The other generator must register the type itself.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class TinyhandRegisterAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandRegisterAttribute"/> class.
    /// </summary>
    /// <param name="type">The type to register. It must be closed: <c>List&lt;int&gt;</c>, not <c>List&lt;&gt;</c>.</param>
    public TinyhandRegisterAttribute(Type type)
    {
        this.Type = type;
    }

    /// <summary>
    /// Gets the type to register.
    /// </summary>
    public Type Type { get; }
}
