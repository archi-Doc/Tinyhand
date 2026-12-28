// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Generic;
using Arc.Visceral;
using Tinyhand.Generator;

#pragma warning disable SA1401 // Fields should be private
#pragma warning disable SA1509 // Opening braces should not be preceded by blank line

namespace Tinyhand.Coders;

/// <summary>
/// Provides coders for the types that the generated code handles without a formatter, such as primitive types, strings, and their arrays and lists.
/// </summary>
public sealed class BuiltinResolver : ICoderResolver
{
    /// <summary>
    /// The singleton instance that can be used.
    /// </summary>
    public static readonly BuiltinResolver Instance = new BuiltinResolver();

    public readonly Dictionary<string, ITinyhandCoder> NameToCoder = new()
    {
        // Primitive
        { "bool", BooleanCoder.Instance },
        { "bool?", NullableBooleanCoder.Instance },
        { "bool[]", BooleanArrayCoder.Instance },
        { "bool[]?", NullableBooleanArrayCoder.Instance },
        { "System.Collections.Generic.List<bool>", BooleanListCoder.Instance },
        { "System.Collections.Generic.List<bool>?", NullableBooleanListCoder.Instance },

        { "sbyte", Int8Coder.Instance },
        { "sbyte?", NullableInt8Coder.Instance },
        { "sbyte[]", Int8ArrayCoder.Instance },
        { "sbyte[]?", NullableInt8ArrayCoder.Instance },
        { "System.Collections.Generic.List<sbyte>", Int8ListCoder.Instance },
        { "System.Collections.Generic.List<sbyte>?", NullableInt8ListCoder.Instance },

        { "byte", UInt8Coder.Instance },
        { "byte?", NullableUInt8Coder.Instance },
        { "byte[]", UInt8ArrayCoder.Instance },
        { "byte[]?", NullableUInt8ArrayCoder.Instance },
        { "System.Collections.Generic.List<byte>", UInt8ListCoder.Instance },
        { "System.Collections.Generic.List<byte>?", NullableUInt8ListCoder.Instance },

        { "short", Int16Coder.Instance },
        { "short?", NullableInt16Coder.Instance },
        { "short[]", Int16ArrayCoder.Instance },
        { "short[]?", NullableInt16ArrayCoder.Instance },
        { "System.Collections.Generic.List<short>", Int16ListCoder.Instance },
        { "System.Collections.Generic.List<short>?", NullableInt16ListCoder.Instance },

        { "ushort", UInt16Coder.Instance },
        { "ushort?", NullableUInt16Coder.Instance },
        { "ushort[]", UInt16ArrayCoder.Instance },
        { "ushort[]?", NullableUInt16ArrayCoder.Instance },
        { "System.Collections.Generic.List<ushort>", UInt16ListCoder.Instance },
        { "System.Collections.Generic.List<ushort>?", NullableUInt16ListCoder.Instance },

        { "int", Int32Coder.Instance },
        { "int?", NullableInt32Coder.Instance },
        { "int[]", Int32ArrayCoder.Instance },
        { "int[]?", NullableInt32ArrayCoder.Instance },
        { "System.Collections.Generic.List<int>", Int32ListCoder.Instance },
        { "System.Collections.Generic.List<int>?", NullableInt32ListCoder.Instance },

        { "uint", UInt32Coder.Instance },
        { "uint?", NullableUInt32Coder.Instance },
        { "uint[]", UInt32ArrayCoder.Instance },
        { "uint[]?", NullableUInt32ArrayCoder.Instance },
        { "System.Collections.Generic.List<uint>", UInt32ListCoder.Instance },
        { "System.Collections.Generic.List<uint>?", NullableUInt32ListCoder.Instance },

        { "long", Int64Coder.Instance },
        { "long?", NullableInt64Coder.Instance },
        { "long[]", Int64ArrayCoder.Instance },
        { "long[]?", NullableInt64ArrayCoder.Instance },
        { "System.Collections.Generic.List<long>", Int64ListCoder.Instance },
        { "System.Collections.Generic.List<long>?", NullableInt64ListCoder.Instance },

        { "ulong", UInt64Coder.Instance },
        { "ulong?", NullableUInt64Coder.Instance },
        { "ulong[]", UInt64ArrayCoder.Instance },
        { "ulong[]?", NullableUInt64ArrayCoder.Instance },
        { "System.Collections.Generic.List<ulong>", UInt64ListCoder.Instance },
        { "System.Collections.Generic.List<ulong>?", NullableUInt64ListCoder.Instance },

        { "float", SingleCoder.Instance },
        { "float?", NullableSingleCoder.Instance },
        { "float[]", SingleArrayCoder.Instance },
        { "float[]?", NullableSingleArrayCoder.Instance },
        { "System.Collections.Generic.List<float>", SingleListCoder.Instance },
        { "System.Collections.Generic.List<float>?", NullableSingleListCoder.Instance },

        { "double", DoubleCoder.Instance },
        { "double?", NullableDoubleCoder.Instance },
        { "double[]", DoubleArrayCoder.Instance },
        { "double[]?", NullableDoubleArrayCoder.Instance },
        { "System.Collections.Generic.List<double>", DoubleListCoder.Instance },
        { "System.Collections.Generic.List<double>?", NullableDoubleListCoder.Instance },

        { "char", CharCoder.Instance },
        { "char?", NullableCharCoder.Instance },
        { "char[]", CharArrayCoder.Instance },
        { "char[]?", NullableCharArrayCoder.Instance },
        { "System.Collections.Generic.List<char>", CharListCoder.Instance },
        { "System.Collections.Generic.List<char>?", NullableCharListCoder.Instance },

        { "string", StringCoder.Instance },
        { "string?", NullableStringCoder.Instance },
        { "string[]", StringArrayCoder.Instance },
        { "string[]?", NullableStringArrayCoder.Instance },
        { "System.Collections.Generic.List<string>", StringListCoder.Instance },
        { "System.Collections.Generic.List<string>?", NullableStringListCoder.Instance },

        { "System.DateTime", DateTimeCoder.Instance },
        { "System.DateTime?", NullableDateTimeCoder.Instance },
        { "System.DateTime[]", DateTimeArrayCoder.Instance },
        { "System.DateTime[]?", NullableDateTimeArrayCoder.Instance },
        { "System.Collections.Generic.List<System.DateTime>", DateTimeListCoder.Instance },
        { "System.Collections.Generic.List<System.DateTime>?", NullableDateTimeListCoder.Instance },

        { "System.Int128", Int128Coder.Instance },
        { "System.Int128?", NullableInt128Coder.Instance },
        { "System.Int128[]", Int128ArrayCoder.Instance },
        { "System.Int128[]?", NullableInt128ArrayCoder.Instance },
        { "System.Collections.Generic.List<System.Int128>", Int128ListCoder.Instance },
        { "System.Collections.Generic.List<System.Int128>?", NullableInt128ListCoder.Instance },

        { "System.UInt128", UInt128Coder.Instance },
        { "System.UInt128?", NullableUInt128Coder.Instance },
        { "System.UInt128[]", UInt128ArrayCoder.Instance },
        { "System.UInt128[]?", NullableUInt128ArrayCoder.Instance },
        { "System.Collections.Generic.List<System.UInt128>", UInt128ListCoder.Instance },
        { "System.Collections.Generic.List<System.UInt128>?", NullableUInt128ListCoder.Instance },

        { "Tinyhand.Utf8String", Utf8StringCoder.Instance },
        { "Tinyhand.Utf8String?", NullableUtf8StringCoder.Instance },
        { "Arc.Struct128", Struct128Coder.Instance },
        // { "Arc.Struct256", Struct256Coder.Instance }, // Slow...
    };

    public ITinyhandCoder? TryGetCoder(WithNullable<TinyhandObject> withNullable)
    {
        /*var nameWithNullable = withNullable.Object.FullName;
        if (withNullable.Object.Kind.IsReferenceType() && withNullable.Nullable != NullableAnnotation.NotAnnotated)
        {
            nameWithNullable += "?";
        }*/

        /*if (withNullable.Object?.KeyAttribute?.Utf8String == true)
        {
            if (withNullable.FullNameWithNullable == "byte[]")
            {
                return Utf8StringCoder.Instance;
            }
            else if (withNullable.FullNameWithNullable == "byte[]?")
            {
                return NullableUtf8StringCoder.Instance;
            }
        }*/

        this.NameToCoder.TryGetValue(withNullable.FullNameWithNullable, out var coder);
        return coder;
    }
}

/// <summary>
/// Generates the code for <c>Struct128</c>.
/// </summary>
public sealed class Struct128Coder : ITinyhandCoder
{
    public static readonly Struct128Coder Instance = new();

    private Struct128Coder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"writer.Write({ssb.FullObject}.AsSpan());");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = Tinyhand.Formatters.Struct128Formatter.DeserializeValue(ref reader, options);");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} = default;");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject};");
    }
}

/*/// <summary>
/// Generates the code for <c>Struct256</c>.
/// </summary>
public sealed class Struct256Coder : ITinyhandCoder
{
    public static readonly Struct256Coder Instance = new();

    private Struct256Coder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"writer.Write({ssb.FullObject}.AsSpan());");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = Tinyhand.Formatters.Struct256Formatter.DeserializeValue(ref reader, options);");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} = default;");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject};");
    }
}*/

/// <summary>
/// Generates the code for <see cref="string"/>.
/// </summary>
public sealed class StringCoder : ITinyhandCoder
{
    public static readonly StringCoder Instance = new();

    private StringCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"writer.Write({ssb.FullObject});");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = reader.ReadString() ?? string.Empty;");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= string.Empty;");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject}!;");
    }
}

/// <summary>
/// Generates the code for a nullable <see cref="string"/>.
/// </summary>
public sealed class NullableStringCoder : ITinyhandCoder
{
    public static readonly NullableStringCoder Instance = new();

    private NullableStringCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"writer.Write({ssb.FullObject});");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = reader.ReadString();");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        // ssb.AppendLine($"{ssb.FullObject} ??= string.Empty;");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject};");
    }
}

/// <summary>
/// Generates the code for an array of <see cref="string"/>.
/// </summary>
public sealed class StringArrayCoder : ITinyhandCoder
{
    public static readonly StringArrayCoder Instance = new();

    private StringArrayCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"global::Tinyhand.Formatters.Builtin.SerializeStringArray(ref writer, {ssb.FullObject});");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = global::Tinyhand.Formatters.Builtin.DeserializeStringArray(ref reader) ?? [];");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= [];");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = global::Tinyhand.Formatters.Builtin.CloneStringArray({sourceObject})!;");
    }
}

/// <summary>
/// Generates the code for a nullable array of <see cref="string"/>.
/// </summary>
public sealed class NullableStringArrayCoder : ITinyhandCoder
{
    public static readonly NullableStringArrayCoder Instance = new();

    private NullableStringArrayCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"global::Tinyhand.Formatters.Builtin.SerializeNullableStringArray(ref writer, {ssb.FullObject});");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = global::Tinyhand.Formatters.Builtin.DeserializeNullableStringArray(ref reader);");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        // ssb.AppendLine($"{ssb.FullObject} = new string[0];");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = global::Tinyhand.Formatters.Builtin.CloneStringArray({sourceObject});");
    }
}

/// <summary>
/// Generates the code for a list of <see cref="string"/>.
/// </summary>
public sealed class StringListCoder : ITinyhandCoder
{
    public static readonly StringListCoder Instance = new();

    private StringListCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"global::Tinyhand.Formatters.Builtin.SerializeStringList(ref writer, {ssb.FullObject});");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = global::Tinyhand.Formatters.Builtin.DeserializeStringList(ref reader) ?? [];");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= [];");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject} == null ? null! : new List<string>({sourceObject});");
    }
}

/// <summary>
/// Generates the code for a nullable list of <see cref="string"/>.
/// </summary>
public sealed class NullableStringListCoder : ITinyhandCoder
{
    public static readonly NullableStringListCoder Instance = new();

    private NullableStringListCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"global::Tinyhand.Formatters.Builtin.SerializeStringList(ref writer, {ssb.FullObject});");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = global::Tinyhand.Formatters.Builtin.DeserializeStringList(ref reader);");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        // ssb.AppendLine($"{ssb.FullObject} = new List<string>();");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject} == null ? null : new List<string>({sourceObject});");
    }
}

/// <summary>
/// Generates the code for an array of <see cref="byte"/>, which is written as binary data.
/// </summary>
public sealed class UInt8ArrayCoder : ITinyhandCoder
{
    public static readonly UInt8ArrayCoder Instance = new();

    private UInt8ArrayCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"writer.Write({ssb.FullObject});");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = reader.ReadBytesToArray();");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= [];");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = global::Tinyhand.Formatters.Builtin.CloneUInt8Array({sourceObject})!;");
    }
}

/// <summary>
/// Generates the code for a nullable array of <see cref="byte"/>, which is written as binary data.
/// </summary>
public sealed class NullableUInt8ArrayCoder : ITinyhandCoder
{
    public static readonly NullableUInt8ArrayCoder Instance = new();

    private NullableUInt8ArrayCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"writer.Write({ssb.FullObject});");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        ssb.AppendLine($"{ssb.FullObject} = reader.ReadBytesToNullableArray();");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        // ssb.AppendLine($"{ssb.FullObject} = Array.Empty<byte>();");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = global::Tinyhand.Formatters.Builtin.CloneUInt8Array({sourceObject});");
    }
}

/// <summary>
/// Generates the code for <c>Utf8String</c>.
/// </summary>
public sealed class Utf8StringCoder : ITinyhandCoder
{
    public static readonly Utf8StringCoder Instance = new();

    private Utf8StringCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"writer.WriteString({ssb.FullObject}.Value);");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        // A string is read as it is written: the reader of binary data rejects str 8. Binary data is accepted too, as it always was.
        ssb.AppendLine($"{ssb.FullObject} = reader.NextMessagePackType == global::Tinyhand.MessagePackType.Binary ? new global::Tinyhand.Utf8String(reader.ReadBytesToArray()) : new global::Tinyhand.Utf8String(reader.ReadStringSpan());");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= new();");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = new(global::Tinyhand.Formatters.Builtin.CloneUInt8Array({sourceObject}.Value)!);");
    }
}

/// <summary>
/// Generates the code for a nullable <c>Utf8String</c>.
/// </summary>
public sealed class NullableUtf8StringCoder : ITinyhandCoder
{
    public static readonly NullableUtf8StringCoder Instance = new();

    private NullableUtf8StringCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"if ({ssb.FullObject} is null) writer.WriteNil(); else writer.WriteString({ssb.FullObject}.Value!.Value);");
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        // See Utf8StringCoder.
        ssb.AppendLine($"{ssb.FullObject} = reader.TryReadNil() ? null : (reader.NextMessagePackType == global::Tinyhand.MessagePackType.Binary ? new global::Tinyhand.Utf8String(reader.ReadBytesToArray()) : new global::Tinyhand.Utf8String(reader.ReadStringSpan()));");
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        // ssb.AppendLine($"{ssb.FullObject} = new();");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"if ({sourceObject} is null) {ssb.FullObject} = null; else {ssb.FullObject} = new Utf8String({sourceObject}.Value!);");
    }
}

/// <summary>
/// Generates the code for a list of <see cref="byte"/>, which is written as binary data.
/// </summary>
public sealed class UInt8ListCoder : ITinyhandCoder
{
    public static readonly UInt8ListCoder Instance = new();

    private UInt8ListCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        using (var b = ssb.ScopeBrace($"if ({ssb.FullObject} == null)"))
        {
            ssb.AppendLine("writer.WriteNil();");
        }

        using (var b = ssb.ScopeBrace($"else"))
        {
            ssb.AppendLine($"writer.Write({ssb.FullObject}.ToArray().AsSpan());");
        }
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        if (nilChecked)
        {
            ssb.AppendLine($"{ssb.FullObject} = new List<byte>(reader.ReadBytesToArray());");
        }
        else
        {
            using (var b = ssb.ScopeBrace("if (reader.TryReadNil())"))
            {
                ssb.AppendLine($"{ssb.FullObject} = [];");
            }

            using (var b = ssb.ScopeBrace($"else"))
            {
                ssb.AppendLine($"{ssb.FullObject} = new List<byte>(reader.ReadBytesToArray());");
            }
        }
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} ??= [];");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject} == null ? null! : new List<byte>({sourceObject});");
    }
}

/// <summary>
/// Generates the code for a nullable list of <see cref="byte"/>, which is written as binary data.
/// </summary>
public sealed class NullableUInt8ListCoder : ITinyhandCoder
{
    public static readonly NullableUInt8ListCoder Instance = new();

    private NullableUInt8ListCoder()
    {
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        using (var b = ssb.ScopeBrace($"if ({ssb.FullObject} == null)"))
        {
            ssb.AppendLine("writer.WriteNil();");
        }

        using (var b = ssb.ScopeBrace($"else"))
        {
            ssb.AppendLine($"writer.Write({ssb.FullObject}.ToArray().AsSpan());");
        }
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        if (nilChecked)
        {
            ssb.AppendLine($"{ssb.FullObject} = new List<byte>(reader.ReadBytesToArray());");
        }
        else
        {
            using (var b = ssb.ScopeBrace("if (reader.TryReadNil())"))
            {
                ssb.AppendLine($"{ssb.FullObject} = default;");
            }

            using (var b = ssb.ScopeBrace($"else"))
            {
                ssb.AppendLine($"{ssb.FullObject} = new List<byte>(reader.ReadBytesToArray());");
            }
        }
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        // ssb.AppendLine($"{ssb.FullObject} = new List<byte>();");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject} == null ? null : new List<byte>({sourceObject});");
    }
}
