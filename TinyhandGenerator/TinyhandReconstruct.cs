// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Generic;
using Arc.Visceral;

#pragma warning disable SA1602 // Enumeration items should be documented

namespace Tinyhand.Generator;

/// <summary>
/// Specifies whether a member can be reconstructed, or why it cannot.
/// </summary>
public enum ReconstructCondition
{
    None,
    Reconstructable,
    CircularDependency,
    NoDefaultConstructor,
    NotReferenceType,
}

internal static class TinyhandReconstruct
{
    internal static ReconstructCondition GetReconstructCondition(TinyhandObject obj)
    {
        var typeObject = obj.TypeObject;
        if (typeObject == null)
        {
            return ReconstructCondition.NotReferenceType;
        }
        else if (typeObject.Kind == VisceralObjectKind.Error)
        {// Error type
            return ReconstructCondition.Reconstructable;
        }

        if (typeObject.Kind == VisceralObjectKind.Interface && typeObject.ObjectAttribute != null)
        {
            return ReconstructCondition.NoDefaultConstructor;
        }

        if (typeObject.ObjectAttribute != null || typeObject.Kind.IsType())
        {// TinyhandObject or Reference/Value type, check circular dependency.
            if (CheckCircular(typeObject))
            {
                return ReconstructCondition.CircularDependency;
            }

            if (typeObject.ObjectAttribute != null)
            {// TinyhandObject
                return ReconstructCondition.Reconstructable;
            }
        }

        if (obj.TypeObjectWithNullable != null && obj.Body.CoderResolver.TryGetCoder(obj.TypeObjectWithNullable) != null)
        {// Coder found
            return ReconstructCondition.Reconstructable;
        }

        if (typeObject.Kind.IsReferenceType())
        {// Reference type
            var hasDefaultConstructor = typeObject.TypeObject?.HasDefaultConstructor() == true;
            if (!hasDefaultConstructor)
            {
                return ReconstructCondition.NoDefaultConstructor;
            }

            return ReconstructCondition.Reconstructable;
        }
        else if (typeObject.Kind.IsValueType())
        {// Value type
            return ReconstructCondition.Reconstructable;
        }

        return ReconstructCondition.NotReferenceType;
    }

    /*internal static bool IsBuiltinReconstructable(string simpleName) => simpleName switch
    {
        "string" => true,
        "string" => true,
        "string" => true,
        "string" => true,
        "string" => true,
        "string" => true,
        "string" => true,
        "string" => true,
        "string" => true,
        "string" => true,
    }*/

    /// <summary>
    /// Check circular dependency.
    /// </summary>
    /// <param name="obj">The object to check.</param>
    /// <returns>Returns true if circular dependency detected.</returns>
    internal static bool CheckCircular(TinyhandObject obj)
    {
        var ret = false;
        var circularCheck = new Stack<TinyhandObject>();
        var completed = new HashSet<TinyhandObject>(); // Types without a circular dependency. The number of paths grows exponentially.

        CheckCircularCore(obj);

        return ret;

        void CheckCircularCore(TinyhandObject obj)
        {
            var typeObject = obj.TypeObject;
            if (typeObject == null)
            {
                return;
            }

            circularCheck.Push(typeObject);

            try
            {
                foreach (var x in typeObject.Members)
                {
                    if (ret)
                    {
                        return;
                    }
                    else if (x.TypeObject == null)
                    {
                        continue;
                    }
                    else if (completed.Contains(x.TypeObject))
                    {
                        continue;
                    }
                    else if (circularCheck.Contains(x.TypeObject))
                    {// Circular dependency
                        ret = true;
                        return;
                    }
                    else
                    {
                        CheckCircularCore(x);
                    }
                }
            }
            finally
            {
                circularCheck.Pop();
                completed.Add(typeObject);
            }
        }
    }
}
