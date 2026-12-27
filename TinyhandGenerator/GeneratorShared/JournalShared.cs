// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Linq;
using Arc.Visceral;
using Microsoft.CodeAnalysis.CSharp;
using Tinyhand.Generator;

namespace Tinyhand.Generator;

internal static class JournalShared
{
    public static void GenerateValue_MaxLength(ScopingStringBuilder ssb, TinyhandObject x, MaxLengthAttributeData attribute)
    {
        if (x.TypeObject is not { } typeObject)
        {
            return;
        }

        if (typeObject.FullName == "string")
        {// string
            if (attribute.MaxLength >= 0)
            {
                using (var scopeIf = ssb.ScopeBrace($"if (value is {{ Length: > {attribute.MaxLength} }})"))
                {// text = text.Substring(0, MaxLength);
                    ssb.AppendLine($"value = value.Substring(0, {attribute.MaxLength});");
                }
            }
        }
        else if (typeObject.Array_Rank == 1)
        {// T[]
            if (attribute.MaxLength >= 0)
            {
                using (var scopeIf = ssb.ScopeBrace($"if (value is {{ Length: > {attribute.MaxLength} }})"))
                {// array = array[..MaxLength];
                    ssb.AppendLine($"value = value[..{attribute.MaxLength}];");
                }
            }

            if (attribute.MaxChildLength >= 0)
            {
                if (typeObject.Array_Element?.FullName == "string")
                {// string[]
                    GenerateValue_MaxChildLength(ssb, "Length", "value[..]", $".Substring(0, {attribute.MaxChildLength})", attribute.MaxChildLength); // text = text.Substring(0, MaxLength);
                }
                else if (typeObject.Array_Element?.Array_Rank == 1)
                {// T[][]
                    GenerateValue_MaxChildLength(ssb, "Length", "value[..]", $"[..{attribute.MaxChildLength}]", attribute.MaxChildLength);
                }
            }
        }
        else if (typeObject.Generics_Kind == VisceralGenericsKind.ClosedGeneric &&
            typeObject.OriginalDefinition is { } baseObject &&
            baseObject.FullName == "System.Collections.Generic.List<T>" &&
            typeObject.Generics_Arguments.Length == 1)
        {// List<T>
            if (attribute.MaxLength >= 0)
            {
                using (var scopeIf = ssb.ScopeBrace($"if (value is {{ Count: > {attribute.MaxLength} }})"))
                {// list = list.GetRange(0, MaxLength);
                    ssb.AppendLine($"value = value.GetRange(0, {attribute.MaxLength});");
                }
            }

            if (attribute.MaxChildLength >= 0)
            {
                if (typeObject.Generics_Arguments[0].FullName == "string")
                {// List<string>
                    GenerateValue_MaxChildLength(ssb, "Count", "value.GetRange(0, value.Count)", $".Substring(0, {attribute.MaxChildLength})", attribute.MaxChildLength); // text = text.Substring(0, MaxLength);
                }
                else if (typeObject.Generics_Arguments[0].Array_Rank == 1)
                {// List<T[]>
                    GenerateValue_MaxChildLength(ssb, "Count", "value.GetRange(0, value.Count)", $"[..{attribute.MaxChildLength}]", attribute.MaxChildLength);
                }
            }
        }
    }

    public static string? CodeWriteKey(this TinyhandObject obj)
    {
        int intKey = -1;
        string? stringKey = null;

        foreach (var x in obj.AllAttributes)
        {
            if (x.FullName == KeyAttributeData.FullName)
            {// KeyAttribute
                var val = x.ConstructorArguments[0];
                if (val is int i)
                {
                    intKey = i;
                    break;
                }
                else if (val is string s)
                {
                    stringKey = s;
                    break;
                }
            }
            else if (x.FullName == MemberNameAsKeyAttributeData.FullName)
            {// KeyAsNameAttribute
                stringKey = obj.SimpleName;
                break;
            }
        }

        if (intKey < 0 && stringKey is null)
        {// ImplicitMemberNameAsKey
            stringKey = obj.KeyAttribute?.StringKey;
        }

        if (intKey >= 0)
        {
            return $"writer.Write({intKey.ToString()});";
        }
        else if (stringKey is not null)
        {
            return $"writer.WriteString({SymbolDisplay.FormatLiteral(stringKey, true)}u8);";
        }
        else
        {
            return null;
        }
    }

    public static void CodeJournal(this TinyhandObject obj, ScopingStringBuilder ssb, TinyhandObject? locator)
    {// The record is written before the assignment: its locators can contain the previous value, and the member stays unchanged if the value cannot be serialized. CodeJournal_Add() adds the record after the assignment.
        ssb.AppendLine($"var journaled = (({TinyhandBody.IStructuralObjectName})this).TryGetJournalWriter(out var root, out var writer, true);");
        using (var journalScope = ssb.ScopeBrace("if (journaled)"))
        {
            if (obj.ContainingObject is { } containingObject)
            {
                if (!containingObject.IsSealed || containingObject.AllInterfaces.Any(x => x == TinyhandBody.ITinyhandCustomJournalFullName))
                {// Custom locator
                    using (var customScope = ssb.ScopeBrace($"if (this is global::{TinyhandBody.ITinyhandCustomJournalFullName} custom)"))
                    {
                        ssb.AppendLine("custom.WriteCustomLocator(ref writer);");
                    }
                }
            }

            // Locator
            if (locator is not null &&
                obj.CodeWriter($"this.{locator.SimpleName}") is { } writeLocator)
            {
                ssb.AppendLine("writer.WriteLocatorRecord();");
                ssb.AppendLine(writeLocator);
            }

            // Key
            var writeKey = obj.CodeWriteKey();
            if (writeKey is not null)
            {
                ssb.AppendLine("writer.WriteKeyRecord();");
                ssb.AppendLine(writeKey);
            }

            // Value
            var writeValue = obj.CodeWriter("value"); // ssb.FullObject "this.id" -> "value"
            if (writeValue is not null)
            {
                ssb.AppendLine("writer.WriteValueRecord();");
                ssb.AppendLine(writeValue);
            }
        }
    }

    public static void CodeJournal_Add(ScopingStringBuilder ssb)
    {// The record is added after the assignment: data that is saved at a position of the journal must contain all changes that were recorded before this position.
        ssb.AppendLine("if (journaled) root!.AddJournalAndDispose(ref writer);");
    }

    public static string? CodeReader(this TinyhandObject obj)
    {
        var coder = obj.FullName switch
        {
            "bool" => "reader.ReadBoolean()",
            "byte" => "reader.ReadUInt8()",
            "sbyte" => "reader.ReadInt8()",
            "ushort" => "reader.ReadUInt16()",
            "short" => "reader.ReadInt16()",
            "uint" => "reader.ReadUInt32()",
            "int" => "reader.ReadInt32()",
            "ulong" => "reader.ReadUInt64()",
            "long" => "reader.ReadInt64()",

            "char" => "reader.ReadChar()",
            "string" => "reader.ReadString()",
            "float" => "reader.ReadSingle()",
            "double" => "reader.ReadDouble()",
            "System.DateTime" => "reader.ReadDateTime()",

            _ => null,
        };

        if (coder is not null)
        {
            return coder;
        }

        if (obj.AllAttributes.Any(x => x.FullName == TinyhandObjectAttributeData.FullName))
        {// TinyhandObject
            return $"TinyhandSerializer.DeserializeAndReconstructObject<{obj.FullName}>(ref reader)";
        }

        return $"TinyhandSerializer.Deserialize<{obj.FullName}>(ref reader)";
    }

    public static string? CodeWriter(this TinyhandObject obj, string valueString)
    {
        var name = obj.TypeObject?.FullName;
        if (name is null)
        {
            return null;
        }
        else if (name == "bool" || name == "byte" || name == "sbyte" || name == "ushort" ||
            name == "short" || name == "uint" || name == "int" || name == "ulong" ||
            name == "long" || name == "char" || name == "string" || name == "float" ||
            name == "double" || name == "System.DateTime")
        {
            return $"writer.Write({valueString});";
        }
        else if (obj.TypeObject?.Kind == VisceralObjectKind.Enum)
        {
            var coder = obj.TypeObject.Enum_UnderlyingTypeObject?.FullName switch
            {
                "sbyte" => $"var ev = {valueString}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{name}, sbyte>(ref ev));",
                "byte" => $"var ev = {valueString}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{name}, byte>(ref ev));",
                "short" => $"var ev = {valueString}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{name}, short>(ref ev));",
                "ushort" => $"var ev = {valueString}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{name}, ushort>(ref ev));",
                "int" => $"var ev = {valueString}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{name}, int>(ref ev));",
                "uint" => $"var ev = {valueString}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{name}, uint>(ref ev));",
                "long" => $"var ev = {valueString}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{name}, long>(ref ev));",
                "ulong" => $"var ev = {valueString}; writer.Write(global::System.Runtime.CompilerServices.Unsafe.As<{name}, ulong>(ref ev));",
                _ => null,
            };

            if (coder is not null)
            {
                return coder;
            }
        }

        if (obj.AllAttributes.Any(x => x.FullName == TinyhandObjectAttributeData.FullName))
        {// TinyhandObject
            return $"TinyhandSerializer.SerializeObject(ref writer, {valueString});";
        }

        return $"TinyhandSerializer.Serialize(ref writer, {valueString});";
    }

    private static void GenerateValue_MaxChildLength(ScopingStringBuilder ssb, string lengthName, string copyExpression, string truncation, int maxChildLength)
    {
        using (var scopeValue = ssb.ScopeBrace($"if (value is {{ {lengthName}: > 0 }})"))
        {
            ssb.AppendLine("var copied = false; // The collection of the caller is not modified.");
            using (var scopeFor = ssb.ScopeBrace($"for (var i = 0; i < value.{lengthName}; i++)"))
            using (var scopeChild = ssb.ScopeBrace($"if (value[i] is {{ Length: > {maxChildLength} }} child)"))
            {
                ssb.AppendLine($"if (!copied) {{ value = {copyExpression}; copied = true; }}");
                ssb.AppendLine($"value[i] = child{truncation};");
            }
        }
    }
}
