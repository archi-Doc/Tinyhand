// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Arc.Visceral;
using Tinyhand.Generator;

namespace Tinyhand.Coders;

/// <summary>
/// Provides coders for lists.
/// </summary>
public sealed class ListResolver : ICoderResolver
{
    /// <summary>
    /// The singleton instance that can be used.
    /// </summary>
    public static readonly ListResolver Instance = new();

    public ITinyhandCoder? TryGetCoder(WithNullable<TinyhandObject> withNullable)
    {
        if (withNullable.Object == null)
        {
            return null;
        }

        if (withNullable.Object.Generics_Kind == VisceralGenericsKind.ClosedGeneric && withNullable.Object.OriginalDefinition is { } baseObject)
        {// Generics
            var arguments = withNullable.Generics_ArgumentsWithNullable;
            if (baseObject.FullName == "System.Collections.Generic.List<T>")
            {
                if (arguments.Length == 1)
                {
                    var element = arguments[0];
                    if (element.Object.DependsOnTypeParameter)
                    {// The methods for lists are not generic.
                        return null;
                    }

                    var elementCoder = withNullable.Object.Body.CoderResolver.TryGetCoder(element);
                    var listCoder = new ListCoder(element, elementCoder, withNullable.Nullable);
                    return element.Object.IsAccessibleInAssembly ? listCoder : new GenericArrayCoder(withNullable.GlobalName, withNullable.Nullable, element.Object.ContainsEnum ? listCoder : null);
                }
            }
        }

        return null;
    }
}

/// <summary>
/// Generates the code for a list, which calls the generated methods for the list type.
/// </summary>
public class ListCoder : ITinyhandCoder
{
    public ListCoder(WithNullable<TinyhandObject> element, ITinyhandCoder? elementCoder, NullableAnnotation nullableAnnotation)
    {
        this.element = element;
        this.elementCoder = elementCoder;
        this.nullableAnnotation = nullableAnnotation;
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        this.GenerateMethod(info);

        ssb.AppendLine($"{info.GeneratedClassFullName}.SerializeList_{this.block!.SerialNumber:0000}(ref writer, {ssb.FullObject}, options);");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        this.GenerateMethod(info);

        if (this.nullableAnnotation != NullableAnnotation.NotAnnotated)
        {// Nullable
            if (nilChecked)
            {// Nil already checked.
                CodeDeserializerNullable();
            }
            else
            {
                using (var b = ssb.ScopeBrace("if (reader.TryReadNil())"))
                {
                    ssb.AppendLine($"{ssb.FullObject} = default;");
                }

                using (var b = ssb.ScopeBrace($"else"))
                {
                    CodeDeserializerNullable();
                }
            }
        }
        else
        {// Non-nullable
            if (nilChecked)
            {// Nil already checked.
                CodeDeserializerNonNullable();
            }
            else
            {
                using (var b = ssb.ScopeBrace("if (reader.TryReadNil())"))
                {
                    ssb.AppendLine($"{ssb.FullObject} = [];");
                }

                using (var b = ssb.ScopeBrace($"else"))
                {
                    CodeDeserializerNonNullable();
                }
            }
        }

        void CodeDeserializerNullable()
        {
            ssb.AppendLine($"{ssb.FullObject} = {info.GeneratedClassFullName}.DeserializeList_{this.block!.SerialNumber:0000}(ref reader, options);");
        }

        void CodeDeserializerNonNullable()
        {
            ssb.AppendLine($"{ssb.FullObject} = {info.GeneratedClassFullName}.DeserializeList_{this.block!.SerialNumber:0000}(ref reader, options) ?? [];");
        }
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= [];");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = options.Resolver.GetFormatter<global::System.Collections.Generic.List<{this.element.GlobalNameWithNullable}>>().Clone({sourceObject}, options)!;");
    }

    private void GenerateMethod(GenerationContext info)
    {
        var key = this.element.FullNameWithNullable;
        /*if (this.element.Object.Kind.IsReferenceType())
        {
            key = key.TrimEnd('?');
        }*/

        // The element coder depends on EnumAsString of the object being generated, so the helper is shared only among the same setting.
        if (!info.GetOrCreateBlock(info.EnumAsString ? $"List::{key}::EnumAsString" : $"List::{key}", out this.block))
        {// Already exists.
            return;
        }

        this.GenerateSerializer(this.block.Ssb, info);
        this.GenerateDeserializer(this.block.Ssb, info);
        this.block.Ssb.AppendLine();
    }

    private void GenerateSerializer(ScopingStringBuilder ssb, GenerationContext info)
    {
        using (var m = ssb.ScopeBrace($"internal static void SerializeList_{this.block!.SerialNumber:0000}(ref TinyhandWriter writer, global::System.Collections.Generic.List<{this.element.GlobalNameWithNullable}>? value, TinyhandSerializerOptions options)"))
        using (var v = ssb.ScopeObject("value"))
        {
            ssb.AppendLine($"if ({ssb.FullObject} == null) writer.WriteNil();");
            using (var e = ssb.ScopeBrace("else"))
            {
                if (this.elementCoder == null)
                {// use option.Resolver.GetFormatter<T>()
                    ssb.AppendLine($"var formatter = options.Resolver.GetFormatter<{this.element.GlobalName}>();");
                }

                ssb.AppendLine($"writer.WriteArrayHeader({ssb.FullObject}.Count);");
                using (var b = ssb.ScopeBrace($"for (int i = 0; i < {ssb.FullObject}.Count; i++)"))
                {
                    // ssb.AppendLine("#nullable disable", false);
                    using (var element = ssb.ScopeObject("[i]", false))
                    {
                        if (this.elementCoder == null)
                        {// use option.Resolver.GetFormatter<T>()
                            if (this.element.Object.ObjectFlags.HasFlag(TinyhandObjectFlags.HasIStringConvertible))
                            {
                                ssb.AppendLine($"if (options.HasConvertToStringFlag) writer.WriteStringConvertible({ssb.FullObject});");
                                ssb.AppendLine($"else formatter.Serialize(ref writer, {ssb.FullObject}, options);");
                            }
                            else
                            {
                                ssb.AppendLine($"formatter.Serialize(ref writer, {ssb.FullObject}, options);");
                            }
                        }
                        else
                        {// use coder
                            this.elementCoder.CodeSerialize(ssb, info);
                        }
                    }

                    // ssb.AppendLine("#nullable restore");
                }
            }
        }
    }

    private void GenerateDeserializer(ScopingStringBuilder ssb, GenerationContext info)
    {
        using (var m = ssb.ScopeBrace($"internal static global::System.Collections.Generic.List<{this.element.GlobalNameWithNullable}>? DeserializeList_{this.block!.SerialNumber:0000}(ref TinyhandReader reader, TinyhandSerializerOptions options)"))
        {
            ssb.AppendLine("reader.ApplySecurity(options.Security);");
            if (this.elementCoder == null)
            {// use option.Resolver.GetFormatter<T>()
                ssb.AppendLine($"var formatter = options.Resolver.GetFormatter<{this.element.GlobalName}>();");
            }

            ssb.AppendLine("var len = reader.ReadArrayHeader();");
            ssb.AppendLine("options.Security.IncrementDepth(ref reader);");
            using (var scopeSecurityTry = ssb.ScopeBrace("try"))
            {
                ssb.AppendLine($"reader.ReserveCollectionStorage<{this.element.GlobalNameWithNullable}>(len);");
                ssb.AppendLine($"var list = new global::System.Collections.Generic.List<{this.element.GlobalNameWithNullable}>(len);");
                using (var c2 = ssb.ScopeBrace("for (int i = 0; i < len; i++)"))
                {// list[i]
                    if (this.elementCoder == null)
                    {// use option.Resolver.GetFormatter<T>()
                        if (this.element.Object.ObjectFlags.HasFlag(TinyhandObjectFlags.HasIStringConvertible))
                        {
                            ssb.AppendLine($"{this.element.GlobalNameWithNullable} lv = default!;");
                            if (this.element.Nullable == NullableAnnotation.NotAnnotated)
                            {
                                ssb.AppendLine($"TinyhandSerializer.ReadStringConvertibleOrDeserializeObject(ref reader, ref lv, options);");
                            }
                            else
                            {
                                ssb.AppendLine($"TinyhandSerializer.ReadStringConvertibleOrDeserializeAndReconstructObject(ref reader, ref lv, options);");
                            }

                            ssb.AppendLine("list.Add(lv);");
                        }
                        else
                        {
                            ssb.AppendLine("list.Add(formatter.Deserialize(ref reader, options)!);");
                        }
                    }
                    else
                    {// use coder
                        if (this.elementCoder.RequiresRefValue)
                        {
                            ssb.AppendLine($"{this.element.GlobalNameWithNullable} lv = default!;");
                        }
                        else
                        {
                            ssb.AppendLine($"{this.element.GlobalNameWithNullable} lv;");
                        }

                        using (var listValue = ssb.ScopeObject("lv"))
                        {
                            this.elementCoder.CodeDeserialize(ssb, info);
                            ssb.AppendLine("list.Add(lv);");
                        }
                    }
                }

                ssb.AppendLine("return list;");
            }

            using (var scopeSecurityFinally = ssb.ScopeBrace("finally"))
            {
                ssb.AppendLine("reader.Depth--;");
            }
        }
    }

    private GeneratorBlock? block;
    private WithNullable<TinyhandObject> element;
    private ITinyhandCoder? elementCoder;
    private NullableAnnotation nullableAnnotation;
}
