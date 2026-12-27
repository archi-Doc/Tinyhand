// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using Arc.Visceral;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Tinyhand.Tree;

#pragma warning disable SA1108

namespace Tinyhand.Generator;

internal class TinyhandGenerateMemberGroup
{
    public const int MaxSummaryLength = 128;

    public TinyhandGenerateMemberGroup(string identifier)
    {
        this.Identifier = identifier;
    }

    public void Process(TinyhandGenerateMemberBody body, Location location, Element element, bool generateHash)
    {
        if (element is not Group group)
        {
            return;
        }

        foreach (var x in group)
        {
            if (x is Assignment assignment)
            {
                if (assignment.LeftElement is IdentifierValue i)
                {// Get the left element [Identifier]
                    var identifier = i.Utf16;
                    if (!VisceralHelper.IsValidIdentifier(identifier))
                    {// Invalid identifier
                        body.AddDiagnostic(TinyhandBody.Warning_InvalidGenerateMemberIdentifier, location, identifier, i.GetLinePositionString());
                        continue;
                    }

                    if (assignment.RightElement is Group subgroup)
                    {// Group
                        if (!this.Groups.TryGetValue(identifier, out var g))
                        {
                            g = new TinyhandGenerateMemberGroup(identifier);
                            this.Groups.Add(identifier, g);
                        }

                        g.Process(body, location, subgroup, generateHash);
                    }
                    else // if (assignment.RightElement is StringValue valueString)
                    {
                        this.Items.Add(new(generateHash, identifier, assignment.RightElement));
                    }
                }
            }
        }
    }

    public void Generate(TinyhandGenerateMemberObject generateMemberObject, ScopingStringBuilder ssb, string groupName)
    {
        if (this.Groups.Count == 0 && this.Items.Count == 0)
        {
            return;
        }

        var name = string.IsNullOrEmpty(this.Identifier) ? generateMemberObject.LocalName : VisceralHelper.ToIdentifier(this.Identifier);
        var partial = string.IsNullOrEmpty(this.Identifier) ? "partial " : string.Empty;
        using (var cls = ssb.ScopeBrace($"{generateMemberObject.AccessibilityName} static {partial}{generateMemberObject.KindName} {name}"))
        {
            if (string.IsNullOrEmpty(groupName))
            {// "group"
                groupName = this.Identifier;
            }
            else
            {// "group.group2"
                groupName += "." + this.Identifier;
            }

            var firstFlag = true;
            foreach (var x in this.Items)
            {
                firstFlag = false;

                if (x.GenerateHash)
                {// Define members and set hashes generated from identifiers.
                    string identifier;
                    if (string.IsNullOrEmpty(groupName))
                    {
                        identifier = x.Identifier;
                    }
                    else
                    {
                        identifier = groupName + "." + x.Identifier;
                    }

                    // Comment
                    var y = this.ElementToTypeValue(x.Element);
                    if (y.Value != null)
                    {
                        ssb.AppendLine($"/// <summary>{this.GetCommentSafeString(y.Value)}</summary>");
                    }

                    // Property
                    var hash = FarmHash.Hash64(identifier);
                    ssb.AppendLine($"public static ulong {VisceralHelper.ToIdentifier(x.Identifier)} => 0x{hash.ToString("x")}ul;");
                }
                else
                {// Define members and set values.
                    var y = this.ElementToTypeValue(x.Element);
                    if (y.Type != null && y.Value != null)
                    {
                        if (y.Type == "string")
                        {
                            ssb.AppendLine($"public static {y.Type} {VisceralHelper.ToIdentifier(x.Identifier)} => {SymbolDisplay.FormatLiteral(y.Value, quote: true)};");
                        }
                        else
                        {
                            ssb.AppendLine($"public static {y.Type} {VisceralHelper.ToIdentifier(x.Identifier)} => {y.Value};");
                        }
                    }
                }
            }

            foreach (var x in this.Groups.Values)
            {
                if (!firstFlag)
                {
                    ssb.AppendLine();
                }

                firstFlag = false;
                x.Generate(generateMemberObject, ssb, groupName);
            }
        }
    }

    public string Identifier { get; }

    public SortedDictionary<string, TinyhandGenerateMemberGroup> Groups { get; } = new(); // new(StringComparer.InvariantCultureIgnoreCase);

    public SortedSet<Item> Items { get; } = new(); // new(StringComparer.InvariantCultureIgnoreCase);

    internal struct Item : IComparable<Item>
    {
        public Item(bool generateHash, string identifier, Element? element)
        {
            this.GenerateHash = generateHash;
            this.Identifier = identifier;
            this.Element = element;
        }

        public bool GenerateHash;
        public string Identifier;
        public Element? Element;

        public int CompareTo(Item other) => this.Identifier.CompareTo(other.Identifier);
    }

    private unsafe string GetCommentSafeString(string source)
    {
        var length = source.Length <= MaxSummaryLength ? source.Length : MaxSummaryLength;
        var span = source.AsSpan().Slice(0, length);

        // Count
        var count = 0;
        var change = false;
        foreach (var x in span)
        {
            switch (x)
            {
                case '\b':
                case '\f':
                case '\n':
                case '\r':
                case '\t':
                    change = true;
                    count += 2;
                    continue;

                case '<': // &lt;
                case '>': // &gt;
                    change = true;
                    count += 4;
                    continue;

                case '&': // &amp;
                    change = true;
                    count += 5;
                    continue;

                case '\u0085': // These characters end a line in C#.
                case '\u2028':
                case '\u2029':
                    change = true;
                    count++;
                    continue;

                default:
                    count++;
                    continue;
            }
        }

        if (!change)
        {// No change
            return source.Substring(0, length);
        }

        // Get safe string
        char* chars = stackalloc char[count + 1];
        count = 0;
        foreach (var x in span)
        {
            switch (x)
            {
                case '\b':
                    chars[count++] = '\\';
                    chars[count++] = 'b';
                    continue;

                case '\f':
                    chars[count++] = '\\';
                    chars[count++] = 'f';
                    continue;

                case '\n':
                    chars[count++] = '\\';
                    chars[count++] = 'n';
                    continue;

                case '\r':
                    chars[count++] = '\\';
                    chars[count++] = 'r';
                    continue;

                case '\t':
                    chars[count++] = '\\';
                    chars[count++] = 't';
                    continue;

                case '<': // &lt;
                    chars[count++] = '&';
                    chars[count++] = 'l';
                    chars[count++] = 't';
                    chars[count++] = ';';
                    continue;

                case '>': // &gt;
                    chars[count++] = '&';
                    chars[count++] = 'g';
                    chars[count++] = 't';
                    chars[count++] = ';';
                    continue;

                case '&': // &amp;
                    chars[count++] = '&';
                    chars[count++] = 'a';
                    chars[count++] = 'm';
                    chars[count++] = 'p';
                    chars[count++] = ';';
                    continue;

                case '\u0085':
                case '\u2028':
                case '\u2029':
                    chars[count++] = ' ';
                    continue;

                default:
                    chars[count++] = x;
                    continue;
            }
        }

        chars[count++] = (char)0;
        var dest = new string(chars, 0, count - 1);
        return dest;
    }

    private (string? Type, string? Value) ElementToTypeValue(Element? element)
    {
        if (element is BoolValue valueBool)
        {// bool
            return ("bool", valueBool.ValueBool ? "true" : "false");
        }
        else if (element is StringValue valueString)
        {// string
            return ("string", valueString.Utf16);
        }
        else if (element is LongValue valueLong)
        {// long
            // return ("long", "0x" + valueLong.ValueLong.ToString("x"));
            return ("long", valueLong.ValueLong.ToString(CultureInfo.InvariantCulture));
        }
        else if (element is DoubleValue valueDouble)
        {// long
            var value = valueDouble.ValueDouble;
            return ("double", double.IsNaN(value)
                ? "double.NaN"
                : double.IsPositiveInfinity(value)
                    ? "double.PositiveInfinity"
                    : double.IsNegativeInfinity(value)
                        ? "double.NegativeInfinity"
                        : value.ToString("R", CultureInfo.InvariantCulture) + "d");
        }

        return (null, null);
    }
}
