// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Arc.IO;

#pragma warning disable SA1011 // Closing square brackets should be spaced correctly
#pragma warning disable SA1201 // Elements should appear in the correct order
#pragma warning disable SA1202
#pragma warning disable SA1401 // Fields should be private

namespace Tinyhand;

/// <summary>
/// Writes braces, line breaks, and indentation when binary data is converted to text. It is needed only for <see cref="TinyhandTreeConverter.FromReaderToUtf8"/>.
/// </summary>
/// <remarks>
/// Layouts with indentation postpone the start and the end of a group until the next value, and then write line breaks and <c>+ </c> markers. Pass the writer by reference, and do not copy it.
/// </remarks>
public ref struct TinyhandGroupWriter
{
    /// <summary>
    /// The maximum number of bytes <see cref="FlushCore"/> can write: a line feed, an indent, "+ " markers, and another line feed with an indent.
    /// </summary>
    internal const int MaxFlushLength = 1 + (MaxIndent * 2) + (MaxIndent * 2) + 1 + (MaxIndent * 2);

    private const int MaxIndent = TinyhandGroupStack.MaxDepth;

    /// <summary>
    /// The layout of the text.
    /// </summary>
    public readonly TinyhandComposeOption ComposeOption;

    private readonly bool enableIndent;
    private int indents;
    private int closes;
    private int opens;
    private int lfCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandGroupWriter"/> struct.
    /// </summary>
    /// <param name="composeOption">The layout of the text.</param>
    public TinyhandGroupWriter(TinyhandComposeOption composeOption)
    {
        this.ComposeOption = composeOption;
        this.enableIndent = composeOption == TinyhandComposeOption.Standard || composeOption == TinyhandComposeOption.UseContextualInformation;
    }

    /// <summary>
    /// Gets a value indicating whether the layout uses line breaks and indentation.
    /// </summary>
    public bool IsIndentEnabled => this.enableIndent;

    /// <summary>
    /// Gets the current number of indentation levels.
    /// </summary>
    public int IndentLevel => this.indents;

    /// <summary>
    /// Gets a value indicating whether <see cref="Flush(ref TinyhandRawWriter)"/> has something to write.
    /// </summary>
    internal bool HasPending => (this.closes | this.opens | this.lfCount) != 0;

    /// <summary>
    /// Adds a line break. <see cref="Flush(ref TinyhandRawWriter)"/> writes it before the next value, and writes several pending line breaks as one.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddLineFeed()
    {
        this.lfCount++;
    }

    /// <summary>
    /// Adds a pending opening bracket (indented modes only).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AddOpen()
    {
        this.opens++;
    }

    /// <summary>
    /// Adds a pending closing bracket (indented modes only). The converter calls it after a value of the group was written, so no opening bracket is pending.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AddClose()
    {
        this.closes++;
    }

    /// <summary>
    /// Starts a group. Without indentation, <c>{</c> is written immediately.
    /// </summary>
    /// <param name="writer">The writer that receives the text.</param>
    public void ProcessStartGroup(ref TinyhandRawWriter writer)
    {
        if (!this.enableIndent)
        {
            writer.WriteUInt8(TinyhandConstants.OpenBrace);
            return;
        }

        this.opens++;
    }

    /// <summary>
    /// Ends a group. Without indentation, <c>}</c> is written immediately.
    /// </summary>
    /// <param name="writer">The writer that receives the text.</param>
    public void ProcessEndGroup(ref TinyhandRawWriter writer)
    {
        if (!this.enableIndent)
        {
            writer.WriteUInt8(TinyhandConstants.CloseBrace);
            return;
        }

        if (this.opens == 0)
        {
            this.closes++;
        }
        else
        {// An opening bracket directly followed by a closing bracket: an empty group, which the converter never produces.
            this.opens--;
            this.Flush(ref writer);
            writer.WriteUInt16(TinyhandConstants.OpenCloseBrace);
        }
    }

    /// <summary>
    /// Writes the postponed line breaks and the indentation.
    /// </summary>
    /// <param name="writer">The writer that receives the text.</param>
    /// <exception cref="TinyhandException">More than 48 groups are nested in a layout with indentation.</exception>
    public void Flush(ref TinyhandRawWriter writer)
    {
        if (!this.HasPending)
        {
            return;
        }

        var span = writer.GetSpan(MaxFlushLength);
        writer.Advance(this.FlushCore(span));
    }

    /// <summary>
    /// Writes the pending brackets and line feed to <paramref name="span"/>, which must be at least <see cref="MaxFlushLength"/> bytes long.
    /// </summary>
    /// <param name="span">The destination.</param>
    /// <returns>The number of bytes written.</returns>
    internal int FlushCore(Span<byte> span)
    {
        var position = 0;
        var opens = this.opens;
        var closes = this.closes;

        if ((opens | closes) != 0)
        {
            if (this.indents - closes + opens > MaxIndent)
            {// Checked here for all the groups, because the "+ " markers are not part of the indent.
                TinyhandGroupStack.ThrowIndentationDepthException();
            }

            span[position++] = TinyhandConstants.LineFeed;
            this.lfCount--;

            if (closes == 0)
            {// {, {{, {{{ -> LF + indent, or LF + indent + "+ "
                this.indents += opens;
                if (opens > 1)
                {
                    position = WriteIndent(span, position, this.indents - 1);
                    span[position++] = TinyhandConstants.Plus;
                    span[position++] = TinyhandConstants.Space;
                }
                else
                {
                    position = WriteIndent(span, position, this.indents);
                }
            }
            else
            {// }}} -> LF + indent, or }}}{{ -> LF + indent + "+ + "
                this.indents -= closes;
                position = WriteIndent(span, position, this.indents);
                if (opens > 0)
                {
                    for (var i = 0; i < opens; i++)
                    {
                        span[position++] = TinyhandConstants.Plus;
                        span[position++] = TinyhandConstants.Space;
                    }

                    this.indents += opens;
                }
            }

            this.opens = 0;
            this.closes = 0;
        }

        if (this.lfCount > 0)
        {
            span[position++] = TinyhandConstants.LineFeed;
            position = WriteIndent(span, position, this.indents);
        }

        this.lfCount = 0;
        return position;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteIndent(Span<byte> span, int position, int indents)
    {
        if ((uint)indents > MaxIndent)
        {
            TinyhandGroupStack.ThrowIndentationDepthException();
        }

        var length = indents * 2;
        if (length <= Vector128<byte>.Count && Vector128.IsHardwareAccelerated)
        {// The bytes behind the indent are overwritten later.
            Vector128.Create(TinyhandConstants.Space).CopyTo(span.Slice(position));
        }
        else
        {
            span.Slice(position, length).Fill(TinyhandConstants.Space);
        }

        return position + length;
    }
}
