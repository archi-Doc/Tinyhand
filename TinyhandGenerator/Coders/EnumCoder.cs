// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Arc.Visceral;
using Tinyhand.Generator;

namespace Tinyhand.Coders;

/// <summary>
/// Provides coders for enums.
/// </summary>
public sealed class EnumResolver : ICoderResolver
{
    /// <summary>
    /// The singleton instance that can be used.
    /// </summary>
    public static readonly EnumResolver Instance = new EnumResolver();

    public ITinyhandCoder? TryGetCoder(WithNullable<TinyhandObject> withNullable)
    {
        if (withNullable.Object?.Kind == VisceralObjectKind.Enum)
        {// Enum
            return new EnumCoder(withNullable.Object);
        }

        return null;
    }
}

/// <summary>
/// Generates the code for an enum, which is written as a value of its underlying type, or as a string.
/// </summary>
public class EnumCoder : ITinyhandCoder
{
    public EnumCoder(TinyhandObject enumType)
    {
        this.SerializeFormat = "writer.WriteNil();";
        this.DeserializeFormat = "reader.Skip();";
        this.enumTypeObject = enumType;

        var underlying = enumType.Enum_UnderlyingTypeObject;
        if (underlying == null)
        {
            return;
        }

        switch (underlying.FullName)
        {
            case "sbyte":
                this.SerializeFormat = $"var ev = {{0}}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{enumType.GlobalName}, sbyte>(ref ev));";
                this.DeserializeFormat = $"var ev = reader.ReadInt8(); {{0}} = global::System.Runtime.CompilerServices.Unsafe.As<sbyte, {enumType.GlobalName}>(ref ev);";
                break;
            case "byte":
                this.SerializeFormat = $"var ev = {{0}}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{enumType.GlobalName}, byte>(ref ev));";
                this.DeserializeFormat = $"var ev = reader.ReadUInt8(); {{0}} = global::System.Runtime.CompilerServices.Unsafe.As<byte, {enumType.GlobalName}>(ref ev);";
                break;
            case "short":
                this.SerializeFormat = $"var ev = {{0}}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{enumType.GlobalName}, short>(ref ev));";
                this.DeserializeFormat = $"var ev = reader.ReadInt16(); {{0}} = global::System.Runtime.CompilerServices.Unsafe.As<short, {enumType.GlobalName}>(ref ev);";
                break;
            case "ushort":
                this.SerializeFormat = $"var ev = {{0}}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{enumType.GlobalName}, ushort>(ref ev));";
                this.DeserializeFormat = $"var ev = reader.ReadUInt16(); {{0}} = global::System.Runtime.CompilerServices.Unsafe.As<ushort, {enumType.GlobalName}>(ref ev);";
                break;
            case "int":
                this.SerializeFormat = $"var ev = {{0}}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{enumType.GlobalName}, int>(ref ev));";
                this.DeserializeFormat = $"var ev = reader.ReadInt32(); {{0}} = global::System.Runtime.CompilerServices.Unsafe.As<int, {enumType.GlobalName}>(ref ev);";
                break;
            case "uint":
                this.SerializeFormat = $"var ev = {{0}}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{enumType.GlobalName}, uint>(ref ev));";
                this.DeserializeFormat = $"var ev = reader.ReadUInt32(); {{0}} = global::System.Runtime.CompilerServices.Unsafe.As<uint, {enumType.GlobalName}>(ref ev);";
                break;
            case "long":
                this.SerializeFormat = $"var ev = {{0}}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{enumType.GlobalName}, long>(ref ev));";
                this.DeserializeFormat = $"var ev = reader.ReadInt64(); {{0}} = global::System.Runtime.CompilerServices.Unsafe.As<long, {enumType.GlobalName}>(ref ev);";
                break;
            case "ulong":
                this.SerializeFormat = $"var ev = {{0}}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{enumType.GlobalName}, ulong>(ref ev));";
                this.DeserializeFormat = $"var ev = reader.ReadUInt64(); {{0}} = global::System.Runtime.CompilerServices.Unsafe.As<ulong, {enumType.GlobalName}>(ref ev);";
                break;

            default:
                break;
        }
    }

    public bool RequiresRefValue => false;

    public void CodeSerialize(ScopingStringBuilder ssb, GenerationContext info)
    {
        if (info.EnumAsString)
        {// Serialize as string
            ssb.AppendLine($"writer.WriteIdentifier({ssb.FullObject}.ToString());"); // Write
        }
        else
        {
            ssb.Append("{ ");
            ssb.Append(string.Format(this.SerializeFormat, ssb.FullObject), false);
            ssb.AppendLine(" }", false);
        }
    }

    public void CodeDeserialize(ScopingStringBuilder ssb, GenerationContext info, bool nilChecked)
    {
        if (info.EnumAsString)
        {
            ssb.AppendLine($"{{ if (!global::System.Enum.TryParse<{this.enumTypeObject.GlobalName}>(reader.ReadIdentifierUtf16(), true, out var ev) && options.Security.ValidateStringValues) throw new TinyhandException(\"Invalid enum name.\"); {ssb.FullObject} = ev; }}");
        }
        else
        {
            ssb.AppendLine(string.Format(this.DeserializeFormat, ssb.FullObject));
        }
    }

    public void CodeReconstruct(ScopingStringBuilder ssb, GenerationContext info)
    {
        ssb.AppendLine($"{ssb.FullObject} = default;");
    }

    public void CodeClone(ScopingStringBuilder ssb, GenerationContext info, string sourceObject)
    {
        ssb.AppendLine($"{ssb.FullObject} = {sourceObject};");
    }

    public string SerializeFormat { get; }

    public string DeserializeFormat { get; }

    private TinyhandObject enumTypeObject;
}
