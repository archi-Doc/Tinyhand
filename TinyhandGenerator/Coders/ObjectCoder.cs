// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Generic;
using Arc.Visceral;
using Tinyhand.Generator;

namespace Tinyhand.Coders;

/// <summary>
/// Provides coders for the types for which Tinyhand generates serialization code.
/// </summary>
public sealed class ObjectResolver : ICoderResolver
{
    public ObjectResolver()
    {
    }

    public bool IsCoderOrFormatterAvailable(WithNullable<TinyhandObject> withNullable)
    {
        if (this.stringToCoder.ContainsKey(withNullable.FullNameWithNullable))
        {// Found
            return true;
        }

        return false;
    }

    public ITinyhandCoder? TryGetCoder(WithNullable<TinyhandObject> withNullable)
    {
        this.stringToCoder.TryGetValue(withNullable.FullNameWithNullable, out var value);
        return value;
    }

    public ITinyhandCoder AddCoder(string fullNameWithNullable, string globalName, bool nonNullableReference, bool isStringConvertible)
    {
        if (!this.stringToCoder.TryGetValue(fullNameWithNullable, out var coder))
        {
            coder = new ObjectCoder(globalName, nonNullableReference, isStringConvertible);
            this.stringToCoder[fullNameWithNullable] = coder;
        }

        return coder;
    }

    public ITinyhandCoder? AddCoder(WithNullable<TinyhandObject> withNullable)
    {
        if (!withNullable.Object.Kind.IsType())
        {
            return null;
        }

        var isStringConvertible = withNullable.Object.ObjectFlags.HasFlag(TinyhandObjectFlags.HasIStringConvertible);
        if (withNullable.Object.Kind.IsReferenceType())
        {// Reference type
            var fullName = withNullable.FullNameWithNullable.TrimEnd('?');
            var globalName = withNullable.GlobalNameWithNullable.TrimEnd('?');
            var c = this.AddCoder(fullName, globalName, true, isStringConvertible); // T (non-nullable)
            var c2 = this.AddCoder(fullName + "?", globalName, false, isStringConvertible); // T?

            if (withNullable.Nullable == NullableAnnotation.NotAnnotated)
            {// T
                return c;
            }
            else
            {// T?, None
                return c2;
            }
        }
        else
        {// Value type
            return this.AddCoder(withNullable.FullNameWithNullable, withNullable.GlobalNameWithNullable.TrimEnd('?'), false, isStringConvertible); // T
        }
    }

    private Dictionary<string, ITinyhandCoder> stringToCoder = new();
}

internal class ObjectCoder : ITinyhandCoder
{
    public ObjectCoder(string globalName, bool nonNullableReference, bool isStringConvertible)
    {
        this.GlobalName = globalName;
        this.NonNullableReference = nonNullableReference;
        this.IsStringConvertible = isStringConvertible;
    }

    public bool RequiresRefValue => true;

    public string GlobalName { get; }

    public bool NonNullableReference { get; }

    public bool IsStringConvertible { get; }

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        if (this.IsStringConvertible)
        {
            ssb.AppendLine($"if (options.HasConvertToStringFlag) writer.WriteStringConvertible({ssb.FullObject});");
            ssb.AppendLine($"else TinyhandSerializer.SerializeObject(ref writer, {ssb.FullObject}, options);");
        }
        else
        {
            ssb.AppendLine($"TinyhandSerializer.SerializeObject(ref writer, {ssb.FullObject}, options);");
        }
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        if (this.IsStringConvertible)
        {
            if (!this.NonNullableReference)
            {// Value type or Nullable reference type
                ssb.AppendLine($"TinyhandSerializer.ReadStringConvertibleOrDeserializeObject(ref reader, ref {ssb.FullObject}, options);");
            }
            else
            {// Non-nullable reference type
                ssb.AppendLine($"TinyhandSerializer.ReadStringConvertibleOrDeserializeAndReconstructObject(ref reader, ref {ssb.FullObject}, options);");
            }
        }
        else
        {
            if (!this.NonNullableReference)
            {// Value type or Nullable reference type
                ssb.AppendLine($"TinyhandSerializer.DeserializeObject<{this.GlobalName}>(ref reader, ref {ssb.FullObject}, options);");
            }
            else
            {// Non-nullable reference type
                ssb.AppendLine($"TinyhandSerializer.DeserializeAndReconstructObject<{this.GlobalName}>(ref reader, ref {ssb.FullObject}, options);");
            }
        }
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= TinyhandSerializer.ReconstructObject<{this.GlobalName}>(options);");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = TinyhandSerializer.CloneObject<{this.GlobalName}>({sourceObject}, options)!;");
        // ssb.AppendLine($"{ssb.FullObject} = options.Resolver.GetFormatter<{this.FullNameWithNullable}>().Clone({sourceObject}, options)!;");
    }
}
