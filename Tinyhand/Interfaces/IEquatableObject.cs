// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Tinyhand;

/// <summary>
/// Compares the content of two objects. Implement it for types whose equal objects can have different binary data, such as collections without a fixed order.
/// </summary>
/// <remarks>
/// Tinyhand itself does not call this method. It is intended for libraries that compare objects by their serialized data: they call it instead if a type implements it.
/// </remarks>
public interface IEquatableObject
{
    /// <summary>
    /// Determines whether this object and another object have the same content.
    /// </summary>
    /// <param name="otherObject">The object to compare.</param>
    /// <returns><see langword="true"/> if the objects are equal; otherwise, <see langword="false"/>.</returns>
    bool ObjectEquals(object? otherObject);
}
