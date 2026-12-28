// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Arc.Visceral;

#pragma warning disable SA1602 // Enumeration items should be documented

namespace Tinyhand.Generator;

// To add chain : Add ChainType, GeneratorHelper.ChainTypeToName
// If necessary: Generate_AddLink(), GenerateGoshujin_Chain()

/// <summary>
/// Specifies the type of a chain of ValueLink.
/// </summary>
public enum ChainType
{
    None,
    List,
    LinkedList,
    StackList,
    QueueList,
    Ordered,
    ReverseOrdered,
    Unordered,
    Observable,
}

/// <summary>
/// Specifies the isolation level of an object of ValueLink.
/// </summary>
public enum IsolationLevel
{
    None,
    Serializable,
    RepeatableRead,
}

/// <summary>
/// Specifies the accessibility of a member that ValueLink generates.
/// </summary>
public enum ValueLinkAccessibility
{
    PublicGetter,
    Public,
    Inherit,
}

/// <summary>
/// The data of a <c>ValueLinkObjectAttribute</c> in the source code.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = true)]
public sealed class ValueLinkObjectAttributeData : Attribute
{
    public static readonly string SimpleName = "ValueLinkObject";
    public static readonly string Name = SimpleName + "Attribute";
    public static readonly string FullName = "ValueLink." + Name;

    public string GoshujinClass { get; set; } = string.Empty;

    public string GoshujinInstance { get; set; } = string.Empty;

    public string ExplicitPropertyChanged { get; set; } = string.Empty;

    public IsolationLevel Isolation { get; set; } = IsolationLevel.None;

    public bool Restricted { get; set; } = false;

    public bool Integrality { get; set; } = false;

    public ValueLinkObjectAttributeData()
    {
    }

    public static ValueLinkObjectAttributeData FromArray(object?[] constructorArguments, KeyValuePair<string, object?>[] namedArguments)
    {
        var attribute = new ValueLinkObjectAttributeData();
        object? val;

        val = VisceralHelper.GetValue(-1, nameof(GoshujinClass), constructorArguments, namedArguments);
        if (val != null)
        {
            attribute.GoshujinClass = (string)val;
        }

        val = VisceralHelper.GetValue(-1, nameof(GoshujinInstance), constructorArguments, namedArguments);
        if (val != null)
        {
            attribute.GoshujinInstance = (string)val;
        }

        val = VisceralHelper.GetValue(-1, nameof(ExplicitPropertyChanged), constructorArguments, namedArguments);
        if (val != null)
        {
            attribute.ExplicitPropertyChanged = (string)val;
        }

        val = VisceralHelper.GetValue(-1, nameof(Isolation), constructorArguments, namedArguments);
        if (val != null)
        {
            attribute.Isolation = (IsolationLevel)val;
        }

        val = VisceralHelper.GetValue(-1, nameof(Restricted), constructorArguments, namedArguments);
        if (val != null)
        {
            attribute.Restricted = (bool)val;
        }

        val = VisceralHelper.GetValue(-1, nameof(Integrality), constructorArguments, namedArguments);
        if (val != null)
        {
            attribute.Integrality = (bool)val;
        }

        return attribute;
    }
}
