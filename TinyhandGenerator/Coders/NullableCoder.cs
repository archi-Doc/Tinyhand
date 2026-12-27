// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Arc.Visceral;
using Tinyhand.Generator;

namespace Tinyhand.Coders;

/// <summary>
/// Provides coders for nullable value types.
/// </summary>
public sealed class NullableResolver : ICoderResolver
{
    /// <summary>
    /// The singleton instance that can be used.
    /// </summary>
    public static readonly NullableResolver Instance = new();

    public ITinyhandCoder? TryGetCoder(WithNullable<TinyhandObject> withNullable)
    {
        if (withNullable.Object == null)
        {
            return null;
        }

        if (withNullable.Object.Generics_Kind == VisceralGenericsKind.ClosedGeneric && withNullable.Object.OriginalDefinition is { } baseObject)
        {// Generics
            var arguments = withNullable.Generics_ArgumentsWithNullable;
            if (baseObject.FullName == "T?")
            {
                if (arguments.Length == 1)
                {
                    var elementCoder = withNullable.Object.Body.CoderResolver.TryGetCoder(arguments[0]);
                    return new NullableCoder(arguments[0], elementCoder);
                }
            }
        }

        return null;
    }
}

/// <summary>
/// Generates the code for a nullable value type, which uses the coder of the underlying type.
/// </summary>
public class NullableCoder : ITinyhandCoder
{
    public NullableCoder(WithNullable<TinyhandObject> element, ITinyhandCoder? elementCoder)
    {
        this.element = element;
        this.elementCoder = elementCoder;
    }

    public bool RequiresRefValue => true;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"if (!{ssb.FullObject}.HasValue) writer.WriteNil();");
        using (var scopeElse = ssb.ScopeBrace("else"))
        using (var v = ssb.ScopeObject("!.Value", false))
        {
            if (this.elementCoder == null)
            {// use option.Resolver.GetFormatter<T>()
                ssb.AppendLine($"options.Resolver.GetFormatter<{this.element.GlobalNameWithNullable}>().Serialize(ref writer, {ssb.FullObject}, options);");
            }
            else
            {// use Coder
                this.elementCoder.CodeSerialize(ssb, info);
            }
        }
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        if (nilChecked)
        {// Nil already checked.
            CodeDeserializerCore();
        }
        else
        {
            using (var b = ssb.ScopeBrace("if (reader.TryReadNil())"))
            {
                ssb.AppendLine($"{ssb.FullObject} = default;");
            }

            using (var b = ssb.ScopeBrace($"else"))
            {
                CodeDeserializerCore();
            }
        }

        void CodeDeserializerCore()
        {
            if (this.elementCoder is EnumCoder)
            {// The enum coder writes the value (a name with EnumAsString), so it reads the value as well.
                this.elementCoder.CodeDeserialize(ssb, info, true);
                return;
            }
            else if (this.elementCoder is ObjectCoder)
            {// The object coder may write a string, so it reads the string as well.
                using (ssb.ScopeBrace(string.Empty))
                {
                    ssb.AppendLine($"{this.element.GlobalNameWithNullable} nv = default;");
                    using (ssb.ScopeFullObject("nv"))
                    {
                        this.elementCoder.CodeDeserialize(ssb, info, true);
                    }

                    ssb.AppendLine($"{ssb.FullObject} = nv;");
                }

                return;
            }

            ssb.AppendLine($"options.Resolver.GetFormatter<{this.element.GlobalNameWithNullable}?>().Deserialize(ref reader, ref {ssb.FullObject}, options);");

            /*if (this.elementCoder == null)
            {// use option.Resolver.GetFormatter<T>()
                ssb.AppendLine($"{ssb.FullObject} = options.Resolver.GetFormatter<{this.element.FullNameWithNullable}>().Deserialize(ref reader, options)!;");
            }
            else
            {// use Coder
                this.elementCoder.CodeDeserialize(ssb, info);
            }*/
        }
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        // ssb.AppendLine($"{ssb.FullObject} = default;");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        if (this.elementCoder is EnumCoder)
        {
            ssb.AppendLine($"{ssb.FullObject} = {sourceObject};");
            return;
        }

        ssb.AppendLine($"{ssb.FullObject} = options.Resolver.GetFormatter<{this.element.GlobalNameWithNullable}?>().Clone({sourceObject}, options)!;");
    }

    private WithNullable<TinyhandObject> element;
    private ITinyhandCoder? elementCoder;
}
