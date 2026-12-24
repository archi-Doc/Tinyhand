// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;

namespace Tinyhand;

/// <summary>
/// Registers a closed type and the types that it depends on, such as <c>[assembly: TinyhandRegister(typeof(Dictionary&lt;string, Person&gt;))]</c>.
/// </summary>
/// <remarks>
/// The generator registers the types that are used in your source code automatically. Use this attribute for a generic type that is only used
/// inside a method of another assembly, and therefore causes a <see cref="FormatterNotRegisteredException"/>.<br/>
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
