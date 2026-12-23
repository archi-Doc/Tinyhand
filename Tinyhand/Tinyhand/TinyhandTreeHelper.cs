// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Tinyhand.Tree;

namespace Tinyhand;

/// <summary>
/// Queries assignments, identifiers, and values in Tinyhand syntax trees.
/// </summary>
public static class TinyhandTreeHelper
{
    /// <summary>
    /// Determines whether the element belongs to an assignment.
    /// </summary>
    /// <param name="element">Tinyhand element.</param>
    /// <returns><see langword="true"/> if the parent is an <see cref="Assignment"/>; otherwise, <see langword="false"/>.</returns>
    public static bool IsAssigned(this Element element)
    {
        return element.Parent?.Type == ElementType.Assignment;
    }

    public static bool IsTrue(this Value element)
    {
        switch (element)
        {
            case BoolValue b:
                return b.ValueBool;

            case DoubleValue d:
                return d.ValueDouble > 0;

            case LongValue l:
                return l.ValueLong > 0;

            case ULongValue ul:
                return ul.ValueULong > 0;

            case StringValue s:
                var c = s.Utf8;
                if (c.Length == 4 && (c[0] == (byte)'t' || c[0] == (byte)'T') &&
                    (c[1] == (byte)'r' || c[1] == (byte)'R') &&
                    (c[2] == (byte)'u' || c[2] == (byte)'U') &&
                    (c[3] == (byte)'e' || c[3] == (byte)'E'))
                {
                    return true;
                }

                return false;

            default:
                return false;
        }
    }

    public static bool IsFalse(this Value element)
    {
        switch (element)
        {
            case BoolValue b:
                return !b.ValueBool;

            case DoubleValue d:
                return d.ValueDouble == 0;

            case LongValue l:
                return l.ValueLong == 0;

            case ULongValue ul:
                return ul.ValueULong == 0;

            case StringValue s:
                var c = s.Utf8;
                if (c.Length == 5 && (c[0] == (byte)'f' || c[0] == (byte)'F') &&
                    (c[1] == (byte)'a' || c[1] == (byte)'A') &&
                    (c[2] == (byte)'l' || c[2] == (byte)'L') &&
                    (c[3] == (byte)'s' || c[3] == (byte)'S') &&
                    (c[4] == (byte)'e' || c[4] == (byte)'E'))
                {
                    return true;
                }

                return false;

            default:
                return false;
        }
    }

    public static bool TryGetLeftIdentifierUtf8(this Element element, [MaybeNullWhen(false)] out byte[] identifier)
    { // identifier = right : get identifier
        if (element is Assignment assignment)
        {
            var left = assignment.LeftElement;
            if (left is IdentifierValue i)
            {
                identifier = i.Utf8;
                return true;
            }
        }

        identifier = null;
        return false;
    }

    public static bool TryGetLeftIdentifierUtf16(this Element element, [MaybeNullWhen(false)] out string identifier)
    { // identifier = right : get identifier
        if (element is Assignment assignment)
        {
            var left = assignment.LeftElement;
            if (left is IdentifierValue i)
            {
                identifier = i.Utf16;
                return true;
            }
        }

        identifier = null;
        return false;
    }

    public static bool TryGetRightGroup(this Element element, [MaybeNullWhen(false)] out Group value)
    { // left = group : Get group
        value = (element as Assignment)?.RightElement as Group;
        return value != null;
    }

    public static bool TryGetRightValue(this Element element, [MaybeNullWhen(false)] out Value value)
    { // left = value : Get value
        value = (element as Assignment)?.RightElement as Value;
        return value != null;
    }

    public static bool TryGetRightStringValue(this Element element, [MaybeNullWhen(false)] out StringValue value)
    { // left = "valueString" : Get valueString
        value = (element as Assignment)?.RightElement as StringValue;
        return value != null;
    }

    public static bool TryGetRightLongValue(this Element element, [MaybeNullWhen(false)] out LongValue value)
    { // left = "valueString" : Get valueString
        value = (element as Assignment)?.RightElement as LongValue;
        return value != null;
    }

    public static bool TryGetRightValue(this Element element, string identifier, [MaybeNullWhen(false)] out Value value)
    { // identifier = value : Get value if the identifiers are identical.
        if (element is Assignment assignment)
        {
            if (assignment.LeftElement is IdentifierValue i)
            {
                if (identifier == i.Utf16)
                {
                    value = assignment.RightElement as Value;
                    return value != null;
                }
            }
        }

        value = null;
        return false;
    }

    public static bool TryGetRightStringValue(this Element element, string identifier, [MaybeNullWhen(false)] out StringValue value)
    { // identifier = "valueString" : Get value if the identifiers are identical.
        value = null;
        if (element.TryGetRightValue(identifier, out var v))
        {
            value = v as StringValue;
        }

        return value != null;
    }

    public static bool TryGetRightLongValue(this Element element, string identifier, [MaybeNullWhen(false)] out LongValue value)
    { // identifier = "valueString" : Get value if the identifiers are identical.
        value = null;
        if (element.TryGetRightValue(identifier, out var v))
        {
            value = v as LongValue;
        }

        return value != null;
    }

    public static bool TryGetStringValueInRightGroup(this Element element, string? identifier, [MaybeNullWhen(false)] out StringValue value)
    { // left = { identifier = "valueString"} : Get valueString
        // left = "valueString" or left = {"valueString"} : If identifier is null.
        if (TryGetValueInRightGroup(element, identifier, out var v))
        {
            return (value = v as StringValue) != null;
        }
        else
        {
            value = null;
            return false;
        }
    }

    public static bool TryGetValueInRightGroup(this Element element, string? identifier, [MaybeNullWhen(false)] out Value value)
    { // left = { identifier = value} : Get value
        // left = value or left = {value} : If identifier is null.
        value = null;

        var assignment = element as Assignment;
        if (assignment == null)
        {
            return false;
        }

        var right = assignment.RightElement;
        if (right == null)
        {
            return false;
        }

        if (identifier == null)
        {
            value = right as Value;
            if (value != null)
            {
                return true;
            }
        }

        var group = right as Group;
        if (group == null)
        {
            return false;
        }

        if (identifier == null)
        {
            foreach (var x in group.ElementList)
            {
                if (x is Value v)
                {
                    value = v;
                    return true;
                }
            }
        }
        else
        {
            foreach (var x in group.ElementList)
            {
                if (x.TryGetRightValue(identifier, out value))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
