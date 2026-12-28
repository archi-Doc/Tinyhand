// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using Arc.IO;
using Tinyhand.Tree;

#pragma warning disable SA1513 // Closing brace should be followed by blank line
#pragma warning disable SA1602 // Enumeration items should be documented

namespace Tinyhand;

/// <summary>
/// Specifies the layout of Tinyhand text.
/// </summary>
public enum TinyhandComposeOption
{
    /// <summary>
    /// Text with line breaks and indentation, for configuration files and people.
    /// </summary>
    Standard,

    /// <summary>
    /// Text with the comments and line breaks of the original text. Use it for a syntax tree that was parsed with <see cref="TinyhandParserOptions.ContextualInformation"/>.
    /// </summary>
    /// <remarks>
    /// The rest of the layout can change: indented groups are written with braces, and line breaks are written as <c>\n</c>.
    /// A syntax tree without comments and line breaks is written on one line. Objects and binary data are written as with <see cref="Standard"/>.
    /// </remarks>
    UseContextualInformation,

    /// <summary>
    /// Text on one line. The braces around the whole text are omitted for types with a <see cref="TinyhandObjectAttribute"/>.
    /// </summary>
    /// <remarks>
    /// When an object or binary data is converted, string keys are written in quotation marks, such as <c>"Id"=1</c>. The other layouts omit the quotation marks where possible.
    /// </remarks>
    Simple,

    /// <summary>
    /// Text on one line, including the braces around the whole text. Read the text with the same options.
    /// </summary>
    Strict,
}

/// <summary>
/// Converts a syntax tree to Tinyhand text. To convert an object to text, use <see cref="TinyhandSerializer.SerializeToString{T}(T, TinyhandSerializerOptions?)"/>.
/// </summary>
/// <remarks>
/// The braces of a group without a parent are not written, with every <see cref="TinyhandComposeOption"/>. A group that was parsed from text in braces keeps its braces.
/// An empty group without a parent is written as <c>{}</c>, or as empty text with <see cref="TinyhandComposeOption.UseContextualInformation"/>.
/// </remarks>
public static class TinyhandComposer
{
    /// <summary>
    /// Converts a syntax tree to a string.
    /// </summary>
    /// <param name="element">The syntax tree.</param>
    /// <param name="option">The layout of the text.</param>
    /// <returns>The text.</returns>
    public static string ComposeToString(Element element, TinyhandComposeOption option = TinyhandComposeOption.Standard)
    {
        var writer = TinyhandRawWriter.CreateFromThreadStaticBuffer();
        try
        {
            Compose(ref writer, element, option);
            writer.FlushAndGetReadOnlySpan(out var utf8, out _);
            return TinyhandHelper.GetTextFromUtf8(utf8);
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Converts a syntax tree to UTF-8 text.
    /// </summary>
    /// <param name="element">The syntax tree.</param>
    /// <param name="option">The layout of the text.</param>
    /// <returns>The text.</returns>
    public static byte[] Compose(Element element, TinyhandComposeOption option = TinyhandComposeOption.Standard)
    {
        var writer = TinyhandRawWriter.CreateFromThreadStaticBuffer();
        try
        {
            Compose(ref writer, element, option);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>
    /// Converts a syntax tree to UTF-8 text, and writes it to a buffer writer.
    /// </summary>
    /// <param name="bufferWriter">The buffer writer that receives the text.</param>
    /// <param name="element">The syntax tree.</param>
    /// <param name="option">The layout of the text.</param>
    public static void Compose(IBufferWriter<byte> bufferWriter, Element element, TinyhandComposeOption option = TinyhandComposeOption.Standard)
    {
        var writer = new TinyhandRawWriter(bufferWriter);
        try
        {
            Compose(ref writer, element, option);
            writer.Flush(); // Commit the written bytes to the buffer writer.
            return;
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static void Compose(ref TinyhandRawWriter writer, Element element, TinyhandComposeOption option)
    {
        var core = new ComposerCore(option);
        core.Compose(ref writer, element);
    }

    /// <summary>
    /// Determines whether the text can be written as a """literal""" (<see cref="StringValue.HasTripleQuote"/> is checked separately).<br/>
    /// A trailing quote would merge with the closing quotes, and the only control characters allowed are \t \n \v \f \r, and only \t in a layout on one line.
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="singleLine"><see langword="true"/> if the layout is on one line, so the text must not have a line break.</param>
    /// <returns><see langword="true"/> if the text can be written as it is.</returns>
    private static bool CanBeTripleQuoted(ReadOnlySpan<byte> utf8, bool singleLine)
    {
        if (utf8.Length > 0 && utf8[utf8.Length - 1] == TinyhandConstants.Quote)
        {
            return false;
        }

        foreach (var b in utf8)
        {
            if (b < 0x20 && (b < 0x09 || b > 0x0D || (singleLine && b != 0x09)))
            {
                return false;
            }
        }

        return true;
    }

    // A struct, so that a call allocates nothing for it. Do not copy it: the methods change its fields.
    internal struct ComposerCore
    {
        private TinyhandComposeOption option;

        private bool useContextualInformation;

        private int indent;
        private bool firstElement;
        private bool requireIndentation;
        private bool atLineStart = true;
        // private bool requireDelimiter;

        public ComposerCore(TinyhandComposeOption option)
        {
            this.option = option;
            if (option == TinyhandComposeOption.UseContextualInformation)
            {
                this.useContextualInformation = true;
            }

            this.indent = 0;
            this.firstElement = true;
        }

        public void Compose(ref TinyhandRawWriter writer, Element element, int contextualIndex = 0)
        {
            switch (element.Type)
            {
                case ElementType.Value:
                    this.ComposeIndent(ref writer);
                    this.ComposeValue(ref writer, (Value)element);
                    break;

                case ElementType.Assignment:
                    this.ComposeAssignment(ref writer, (Assignment)element);
                    contextualIndex = 1; // Already composed in ComposeAssignment()
                    break;

                case ElementType.Group:
                    var g = (Group)element;
                    this.ComposeGroup(ref writer, g);
                    break;

                case ElementType.Modifier:
                    this.ComposeModifier(ref writer, (Modifier)element);
                    break;

                case ElementType.LineFeed:
                    if (this.useContextualInformation)
                    {
                        writer.WriteLineFeed();
                        this.atLineStart = true;
                        this.requireIndentation = true;
                        // this.requireDelimiter = false;
                    }
                    break;

                case ElementType.Comment:
                    if (this.useContextualInformation)
                    {
                        if (contextualIndex == 1 && !this.firstElement && !this.atLineStart)
                        {
                            writer.WriteUInt8(TinyhandConstants.Space);
                        }
                        this.ComposeComment(ref writer, (Comment)element);
                    }
                    break;
            }

            this.firstElement = false;

            if (this.useContextualInformation && contextualIndex == 0)
            {
                this.ComposeContextualInformation(ref writer, element.contextualChain);
            }
        }

        private void ComposeContextualInformation(ref TinyhandRawWriter writer, Element? element)
        {
            var contextualNumber = 1;

            while (element != null)
            {
                this.Compose(ref writer, element, contextualNumber++);
                element = element.contextualChain;
            }
        }

        private void NewLine(ref TinyhandRawWriter writer, int indent = 0)
        {
            /*if (this.useContextualInformation && !this.requireDelimiter)
            {
                return;
            }*/

            // Only the layouts without contextual information come here.
            writer.WriteLineFeed();
            this.requireIndentation = true;
            this.indent += indent;
        }

        private void ComposeIndent(ref TinyhandRawWriter writer)
        {
            this.atLineStart = false;
            if (this.requireIndentation)
            {
                this.requireIndentation = false;
                for (var i = 0; i < this.indent; i++)
                {
                    writer.WriteRaw(TinyhandConstants.IndentSpan);
                }
            }
        }

        private void ComposeComment(ref TinyhandRawWriter writer, Comment element)
        {// A separate method, because it would enlarge the stack frame of the recursive Compose method.
            var inLine = !this.atLineStart;
            this.ComposeIndent(ref writer);
            ReadOnlySpan<byte> comment = element.Utf8;
            writer.WriteRaw(comment);
            var isBlock = comment.StartsWith("/*"u8);
            if (isBlock && !comment.Slice(2).EndsWith("*/"u8))
            {// Closed by the end of the text.
                writer.WriteRaw("*/"u8);
            }

            if (element.contextualChain?.Type == ElementType.LineFeed)
            {
                return;
            }

            if (inLine && isBlock && TinyhandTextScanner.IndexOfLineBreak(comment, out _) < 0)
            {
                writer.WriteUInt8(TinyhandConstants.Space);
            }
            else
            {// A single line comment would swallow whatever is written after it, and a block comment would count as the indentation of the line.
                writer.WriteLineFeed();
                this.atLineStart = true;
                this.requireIndentation = true;
            }
        }

        private void ComposeModifier(ref TinyhandRawWriter writer, Modifier element)
        {
            this.ComposeIndent(ref writer);
            writer.WriteUInt8(TinyhandConstants.ModifierPrefix);
            writer.WriteRaw(element.Utf8);
        }

        private void ComposeValue(ref TinyhandRawWriter writer, Value element)
        {
            switch (element.ValueType)
            {
                case ValueElementType.Identifier:
                case ValueElementType.SpecialIdentifier:
                    var i = (IdentifierValue)element;
                    if (i.IsSpecial)
                    {
                        writer.WriteUInt8(TinyhandConstants.IdentifierPrefix);
                    }
                    writer.WriteRaw(i.Utf8);
                    break;

                case ValueElementType.Binary:
                    var binary = (BinaryValue)element;
                    var encodedLength = Arc.Crypto.FastBase64Url.GetEncodedLength(binary.ValueBinary.Length);
                    var span = writer.GetSpan(encodedLength + 3);
                    span[0] = (byte)'b';
                    span[1] = TinyhandConstants.Quote;
                    Arc.Crypto.FastBase64Url.Encode(binary.ValueBinary, span.Slice(2, encodedLength));
                    span[encodedLength + 2] = TinyhandConstants.Quote;
                    writer.Advance(encodedLength + 3);
                    break;

                case ValueElementType.String:
                    var s = (StringValue)element;
                    if (!s.IsTripleQuoted || s.HasTripleQuote() || !CanBeTripleQuoted(s.Utf8, this.option is TinyhandComposeOption.Simple or TinyhandComposeOption.Strict))
                    { // Escape.
                        writer.WriteUInt8(TinyhandConstants.Quote);
                        writer.WriteEscapedUtf8(s.Utf8);
                        writer.WriteUInt8(TinyhandConstants.Quote);
                    }
                    else
                    { // """string"""
                        writer.WriteRaw(TinyhandConstants.TripleQuotesSpan);
                        writer.WriteRaw(s.Utf8);
                        writer.WriteRaw(TinyhandConstants.TripleQuotesSpan);
                    }
                    break;

                case ValueElementType.Long:
                    var l = (LongValue)element;
                    writer.TryWriteInt64Text(l.ValueLong);
                    break;

                case ValueElementType.ULong:
                    var ul = (ULongValue)element;
                    writer.TryWriteUInt64Text(ul.ValueULong);
                    break;

                case ValueElementType.Double:
                    var d = (DoubleValue)element;
                    writer.TryWriteDoubleText(d.ValueDouble);
                    // writer.WriteUInt8(TinyhandConstants.DoubleSuffix);
                    break;

                case ValueElementType.Null:
                    writer.WriteRaw(TinyhandConstants.NullSpan);
                    break;

                case ValueElementType.Bool:
                    var b = (BoolValue)element;
                    if (b.ValueBool)
                    {
                        writer.WriteRaw(TinyhandConstants.TrueSpan);
                    }
                    else
                    {
                        writer.WriteRaw(TinyhandConstants.FalseSpan);
                    }
                    break;
            }
        }

        private void ComposeAssignment(ref TinyhandRawWriter writer, Assignment element)
        {
            if (element.LeftElement != null)
            {
                this.Compose(ref writer, element.LeftElement);
            }
            else
            {
                this.ComposeIndent(ref writer);
                writer.WriteRaw(TinyhandConstants.NullSpan);
            }

            // writer.WriteRaw(TinyhandConstants.AssignmentSpan);
            this.ComposeIndent(ref writer);
            writer.WriteUInt8(TinyhandConstants.EqualsSign);

            // this.requireDelimiter = true;
            if (this.useContextualInformation)
            {// The chain has only comments and line feeds, which the other layouts leave out.
                this.ComposeContextualInformation(ref writer, element.contextualChain);
            }

            if (element.RightElement != null)
            {
                // this.requireDelimiter = true;
                this.Compose(ref writer, element.RightElement);
            }
            else
            {
                this.ComposeIndent(ref writer);
                writer.WriteRaw(TinyhandConstants.NullSpan);
            }
        }

        private void ComposeGroup(ref TinyhandRawWriter writer, Group element)
        {
            if (this.useContextualInformation)
            {
                this.ComposeContextualGroup(ref writer, element);
                return;
            }

            var newLine = true;
            var brace = false;
            if (element.Parent == null)
            {// The top level group is the document itself, so it is never braced.
                newLine = false;
            }
            else if (this.option == TinyhandComposeOption.Simple ||
                this.option == TinyhandComposeOption.Strict)
            {// These options compose a single line, which has no indentation to express nesting,
             // so a nested group is surrounded by braces instead.
                newLine = false;
                brace = element.ElementList.Count > 0;
            }
            else if (element.ElementList.Count == 0)
            {// {}
                newLine = false;
            }
            else if (element.Parent is not Assignment assignment || assignment.LeftElement == element)
            {// Indentation alone cannot separate a group from the next element of an array, or from the equals sign.
                brace = true;
            }

            if (element.ElementList.Count == 0)
            {
                this.ComposeIndent(ref writer);
                writer.WriteUInt8(TinyhandConstants.OpenBrace);
                writer.WriteUInt8(TinyhandConstants.CloseBrace);
            }

            if (brace)
            {
                this.ComposeIndent(ref writer);
                writer.WriteUInt8(TinyhandConstants.OpenBrace);
            }

            if (newLine)
            {
                this.NewLine(ref writer, 1);
            }

            var hasAssignment = false;
            if (element.ElementList.Count > 0 && element.ElementList[0] is Assignment)
            {
                hasAssignment = true;
            }

            for (var i = 0; i < element.ElementList.Count; i++)
            {
                this.Compose(ref writer, element.ElementList[i]);
                if (i == element.ElementList.Count - 1)
                {
                    // writer.WriteLineFeed();
                    break;
                }

                if (!hasAssignment ||
                    this.option == TinyhandComposeOption.Simple ||
                    this.option == TinyhandComposeOption.Strict)
                {
                    if (!this.requireIndentation)
                    {// A separator at the beginning of a line would count as indentation.
                        writer.WriteUInt16(0x2C20); // ", "
                    }
                }
                else
                {
                    this.NewLine(ref writer);
                }
            }

            if (newLine)
            {
                this.NewLine(ref writer, -1);
            }

            if (brace)
            {
                this.ComposeIndent(ref writer);
                writer.WriteUInt8(TinyhandConstants.CloseBrace);
            }
        }

        private void ComposeContextualGroup(ref TinyhandRawWriter writer, Group element)
        {
            // Original line feeds are optional; explicit braces preserve nesting in either case.
            var brace = element.Parent != null;
            if (brace)
            {
                this.ComposeIndent(ref writer);
                writer.WriteUInt8(TinyhandConstants.OpenBrace);
                this.indent++;
            }

            this.ComposeContextualInformation(ref writer, element.forwardContextual?.contextualChain);
            for (var i = 0; i < element.ElementList.Count; i++)
            {
                this.Compose(ref writer, element.ElementList[i]);
                if (i < element.ElementList.Count - 1 && !this.atLineStart)
                {
                    writer.WriteUInt16(0x2C20); // ", "
                }
            }

            if (brace)
            {
                this.indent--;
                this.ComposeIndent(ref writer);
                writer.WriteUInt8(TinyhandConstants.CloseBrace);
            }
        }

        /*private void ComposeGroup(ref TinyhandRawWriter writer, Group element)
        {
            var addBrace = true;
            if (element.Parent == null &&
                (this.option == TinyhandComposeOption.Simple ||
                this.option == TinyhandComposeOption.UseContextualInformation))
            {
                addBrace = false;
            }

            var newLine = true;
            if (this.option == TinyhandComposeOption.Simple ||
                element.ElementList.Count == 0)
            {
                newLine = false;
            }

            if (addBrace)
            {
                writer.WriteUInt8(TinyhandConstants.OpenBrace);
            }

            this.ComposeContextualInformation(ref writer, element.forwardContextual?.contextualChain);

            if (addBrace && newLine)
            {
                this.NewLine(ref writer, 1);
            }

            var hasAssignment = false;
            if (element.ElementList.Count > 0 && element.ElementList[0] is Assignment)
            {
                hasAssignment = true;
            }

            for (var i = 0; i < element.ElementList.Count; i++)
            {
                this.Compose(ref writer, element.ElementList[i]);
                if (i == element.ElementList.Count - 1)
                {
                    break;
                }

                if (!hasAssignment || this.option == TinyhandComposeOption.Simple)
                {
                    writer.WriteUInt16(0x2C20); // ", "
                }
                else
                {
                    this.NewLine(ref writer);
                }
            }

            if (addBrace)
            {
                if (newLine)
                {
                    this.NewLine(ref writer, -1);
                }

                writer.WriteUInt8(TinyhandConstants.CloseBrace);
            }
        }*/
    }
}
