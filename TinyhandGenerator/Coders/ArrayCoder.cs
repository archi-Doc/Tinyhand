// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Arc.Visceral;
using Tinyhand.Generator;

namespace Tinyhand.Coders;

/// <summary>
/// Provides coders for one-dimensional arrays.
/// </summary>
public sealed class ArrayResolver : ICoderResolver
{
    /// <summary>
    /// The singleton instance that can be used.
    /// </summary>
    public static readonly ArrayResolver Instance = new();

    public ITinyhandCoder? TryGetCoder(WithNullable<TinyhandObject> withNullable)
    {
        if (withNullable.Object.Array_Rank == 1)
        {// T[]
            var element = withNullable.Array_ElementWithNullable;
            if (element == null)
            {
                return null;
            }
            else if (element.Object.DependsOnTypeParameter)
            {// The methods for arrays are not generic.
                return new GenericArrayCoder(withNullable.GlobalName, withNullable.Nullable);
            }

            var elementCoder = withNullable.Object.Body.CoderResolver.TryGetCoder(element);
            var arrayCoder = new ArrayCoder(withNullable.GlobalNameWithNullable.TrimEnd('?'), element, elementCoder, withNullable.Nullable);
            return element.Object.IsAccessibleInAssembly ? arrayCoder : new GenericArrayCoder(withNullable.GlobalName, withNullable.Nullable, element.Object.ContainsEnum ? arrayCoder : null);
        }

        return null;
    }
}

/// <summary>
/// Generates the code for an array, which calls the generated methods for the array type.
/// </summary>
public class ArrayCoder : ITinyhandCoder
{
    public ArrayCoder(string arrayName, WithNullable<TinyhandObject> element, ITinyhandCoder? elementCoder, NullableAnnotation nullableAnnotation)
    {
        this.arrayName = arrayName;
        this.element = element;
        this.elementCoder = elementCoder;
        this.nullableAnnotation = nullableAnnotation;
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        // if (this.block == null) // XUnitTest static issue
        {
            this.GenerateMethod(info);
        }

        ssb.AppendLine($"{info.GeneratedClassFullName}.SerializeArray_{this.block!.SerialNumber:0000}(ref writer, {ssb.FullObject}, options);");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        // if (this.block == null) // XUnitTest static issue
        {
            this.GenerateMethod(info);
        }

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
            ssb.AppendLine($"{ssb.FullObject} = {info.GeneratedClassFullName}.DeserializeArray_{this.block!.SerialNumber:0000}(ref reader, options);");
        }

        void CodeDeserializerNonNullable()
        {
            ssb.AppendLine($"{ssb.FullObject} = {info.GeneratedClassFullName}.DeserializeArray_{this.block!.SerialNumber:0000}(ref reader, options) ?? [];");
        }
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= [];");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = options.Resolver.GetFormatter<{this.arrayName}>().Clone({sourceObject}, options)!;");
    }

    // int -> new int[len], int[]?[] -> new int[len][][], int[,] -> new int[len][,], List<int[]> -> new List<int[]>[len]
    private static string ArrayCreation(WithNullable<TinyhandObject> element)
    {
        var ranks = string.Empty;
        while (element.Object.Array_Rank > 0 && element.Array_ElementWithNullable is { } next)
        {
            ranks += $"[{new string(',', element.Object.Array_Rank - 1)}]";
            element = next;
        }

        return $"new {element.GlobalNameWithNullable}[len]{ranks}";
    }

    private void GenerateMethod(GenerationContext info)
    {
        var key = this.element.FullNameWithNullable;
        /*if (this.element.Object.Kind.IsReferenceType())
        {
            key = key.TrimEnd('?');
        }*/

        // The element coder depends on EnumAsString of the object being generated, so the helper is shared only among the same setting.
        if (!info.GetOrCreateBlock(info.EnumAsString ? $"Array::{key}::EnumAsString" : $"Array::{key}", out this.block))
        {// Already exists.
            return;
        }

        this.GenerateSerializer(this.block.Ssb, info);
        this.GenerateDeserializer(this.block.Ssb, info);
        this.block.Ssb.AppendLine();
    }

    private void GenerateSerializer(ScopingStringBuilder ssb, GenerationContext info)
    {
        using (var m = ssb.ScopeBrace($"internal static void SerializeArray_{this.block!.SerialNumber:0000}(ref TinyhandWriter writer, {this.arrayName}? value, TinyhandSerializerOptions options)"))
        using (var v = ssb.ScopeObject("value"))
        {
            ssb.AppendLine($"if ({ssb.FullObject} == null) writer.WriteNil();");
            using (var e = ssb.ScopeBrace("else"))
            {
                if (this.elementCoder == null)
                {// use option.Resolver.GetFormatter<T>()
                    ssb.AppendLine($"var formatter = options.Resolver.GetFormatter<{this.element.GlobalName}>();");
                }

                ssb.AppendLine($"writer.WriteArrayHeader({ssb.FullObject}.Length);");
                using (var b = ssb.ScopeBrace($"for (int i = 0; i < {ssb.FullObject}.Length; i++)"))
                {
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
                }
            }
        }
    }

    private void GenerateDeserializer(ScopingStringBuilder ssb, GenerationContext info)
    {
        using (var m = ssb.ScopeBrace($"internal static {this.arrayName}? DeserializeArray_{this.block!.SerialNumber:0000}(ref TinyhandReader reader, TinyhandSerializerOptions options)"))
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
                ssb.AppendLine($"var array = len == 0 ? global::System.Array.Empty<{this.element.GlobalNameWithNullable}>() : {ArrayCreation(this.element)};");

                using (var c2 = ssb.ScopeBrace("for (int i = 0; i < array.Length; i++)"))
                {
                    // ssb.AppendLine("#nullable disable");
                    using (var element = ssb.ScopeObject("array[i]", false))
                    {
                        if (this.elementCoder == null)
                        {// use option.Resolver.GetFormatter<T>()
                            if (this.element.Object.ObjectFlags.HasFlag(TinyhandObjectFlags.HasIStringConvertible))
                            {
                                if (this.element.Nullable == NullableAnnotation.NotAnnotated)
                                {
                                    ssb.AppendLine($"TinyhandSerializer.ReadStringConvertibleOrDeserializeObject(ref reader, ref {element.FullObject}, options);");
                                }
                                else
                                {
                                    ssb.AppendLine($"TinyhandSerializer.ReadStringConvertibleOrDeserializeAndReconstructObject(ref reader, ref {element.FullObject}, options);");
                                }
                            }
                            else
                            {
                                if (this.element.Nullable == NullableAnnotation.NotAnnotated)
                                {
                                    ssb.AppendLine($"{element.FullObject} = formatter.Deserialize(ref reader, options)!;");
                                }
                                else
                                {
                                    ssb.AppendLine($"{element.FullObject} = formatter.Deserialize(ref reader, options) ?? formatter.Reconstruct(options);");
                                }
                            }
                        }
                        else
                        {// use coder
                            this.elementCoder.CodeDeserialize(ssb, info);
                        }
                    }

                    // ssb.AppendLine("#nullable restore");
                }

                ssb.AppendLine("return array;");
            }

            using (var scopeSecurityFinally = ssb.ScopeBrace("finally"))
            {
                ssb.AppendLine("reader.Depth--;");
            }
        }
    }

    private GeneratorBlock? block;
    private string arrayName;
    private WithNullable<TinyhandObject> element;
    private ITinyhandCoder? elementCoder;
    private NullableAnnotation nullableAnnotation;
}

/// <summary>
/// Generates the code for an array or a list whose element type depends on a type parameter, or cannot be accessed by the class of the generated methods. The code calls the formatter of the type.
/// </summary>
public class GenericArrayCoder : ITinyhandCoder
{
    public GenericArrayCoder(string arrayName, NullableAnnotation nullableAnnotation, ITinyhandCoder? enumAsStringCoder = null)
    {
        this.arrayName = arrayName;
        this.nullableAnnotation = nullableAnnotation;
        this.enumAsStringCoder = enumAsStringCoder;
    }

    public bool RequiresRefValue => false;

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked = false)
    {
        if (info.EnumAsString && this.enumAsStringCoder is not null)
        {// The formatters write the numbers.
            this.enumAsStringCoder.CodeDeserialize(ssb, info, nilChecked);
        }
        else if (this.nullableAnnotation != NullableAnnotation.NotAnnotated)
        {// Nullable
            ssb.AppendLine($"{ssb.FullObject} = options.Resolver.GetFormatter<{this.arrayName}>().Deserialize(ref reader, options);");
        }
        else
        {// Non-nullable
            ssb.AppendLine($"{ssb.FullObject} = options.DeserializeAndReconstruct<{this.arrayName}>(ref reader);");
        }
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= [];");
    }

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        if (info.EnumAsString && this.enumAsStringCoder is not null)
        {// The formatters write the numbers.
            this.enumAsStringCoder.CodeSerialize(ssb, info);
            return;
        }

        ssb.AppendLine($"options.Resolver.GetFormatter<{this.arrayName}>().Serialize(ref writer, {ssb.FullObject}, options);");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = options.Resolver.GetFormatter<{this.arrayName}>().Clone({sourceObject}, options)!;");
    }

    private string arrayName;
    private NullableAnnotation nullableAnnotation;
    private ITinyhandCoder? enumAsStringCoder;
}
