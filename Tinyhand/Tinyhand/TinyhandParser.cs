// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Arc.IO;
using Tinyhand.Tree;

#pragma warning disable SA1011 // Closing square brackets should be spaced correctly
#pragma warning disable SA1201 // Elements should appear in the correct order

namespace Tinyhand;

/// <summary>
/// Converts Tinyhand text to a syntax tree, to inspect or edit it without a model type. To convert text to an object, use <see cref="TinyhandSerializer.DeserializeFromUtf8{T}(ReadOnlySpan{byte}, TinyhandSerializerOptions?)"/>.
/// </summary>
/// <remarks>
/// The result is always a <see cref="Group"/> with the top-level elements. If the text is one group in braces, the result is that group.<br/>
/// Unclosed braces and text with more than 48 nested groups are rejected.
/// </remarks>
/// <example>
/// <code>
/// var tree = (Group)TinyhandParser.Parse("Name = \"Ada\""u8);
/// foreach (Element element in tree)
/// {
///     if (element.TryGetRightStringValue("Name", out var name))
///     {
///         Console.WriteLine(name.Utf16); // Ada
///     }
/// }
/// </code>
/// </example>
public static class TinyhandParser
{
    private const int MaxNestedAssignments = TinyhandGroupStack.MaxDepth;

    internal class ParserCore
    {
        public ParserCore(TinyhandParserOptions options, bool ignoreModifiers = false)
        {
            this.Options = options;
            this.IgnoreModifiers = ignoreModifiers;
            this.ElementStack.Push(this.Root);
        }

        public TinyhandParserOptions Options { get; }

        /// <summary>
        /// Gets a value indicating whether modifiers are left out. They have no binary representation, but as an element they would take the place of a key or a value.
        /// </summary>
        public bool IgnoreModifiers { get; }

        public Stack<Group> ElementStack { get; set; } = new Stack<Group>();

        public Stack<Element?> PreviousElementStack { get; set; } = new Stack<Element?>();

        public Group Root { get; set; } = new Group();

        public Element Parse(ref TinyhandUtf8Reader reader)
        {
            var root = this.ParseRoot(ref reader);
            if (root.ElementList.Count == 1 && root.ElementList[0].Type == ElementType.Group)
            {
                var group = (Group)root.ElementList[0];
                if (root.forwardContextual?.contextualChain is not null)
                {// Comments before the brace.
                    root.forwardContextual.MoveContextualChainTo(group.GetOrCreateForwardContextual(), true);
                }

                root = group;
            }

            return root;
        }

        public Group ParseRoot(ref TinyhandUtf8Reader reader)
        {
            Element? currentElement = null;
            Element? previousElement = null;
            var contextualElement = this.GetForwardContextual(this.Root); // {

            while (true)
            {
                currentElement = this.ReadElement(ref reader, this.Options.ParseContextualInformation);
                if (this.Options.ParseContextualInformation)
                { // Parse Comment/LineFeed.
                    if (currentElement != null)
                    {
                        if (currentElement.Type == ElementType.Comment || currentElement.Type == ElementType.LineFeed)
                        { // Comment or LineFeed
                          // Add to the previous element's contextual chain.
                            contextualElement!.contextualChain = currentElement;
                            contextualElement = currentElement;
                            currentElement = null;
                        }
                        else
                        { // Other
                            contextualElement = currentElement;
                        }
                    }
                }

                if (reader.AtomType == TinyhandAtomType.None)
                { // No data is left.
                    break;
                }
                else if (reader.AtomType == TinyhandAtomType.EndGroup)
                { // }
                    // Previous Element
                    ProcessPreviousElement();

                    if (this.PreviousElementStack.Count == 0)
                    {
                        reader.ThrowException("Close brace without a matching open brace.");
                    }

                    previousElement = this.PreviousElementStack.Pop();
                    currentElement = this.ElementStack.Pop();
                    contextualElement = currentElement;

                    // Previous Element
                    ProcessPreviousElement();

                    continue;
                }
                else if (currentElement == null)
                { // Separator, Comment, LineFeed
                    if (reader.AtomType == TinyhandAtomType.Separator)
                    {
                        // Previous Element
                        ProcessPreviousElement();
                    }

                    continue;
                }

                currentElement.LineNumber = reader.AtomLineNumber;
                currentElement.BytePositionInLine = reader.AtomBytePositionInLine;

                if (reader.AtomType == TinyhandAtomType.StartGroup && currentElement is Group currentGroup)
                { // {
                    this.PreviousElementStack.Push(previousElement);

                    previousElement = null;
                    currentElement = null;
                    contextualElement = this.GetForwardContextual(currentGroup);
                    this.ElementStack.Push(currentGroup);

                    continue;
                }

                if (reader.AtomType == TinyhandAtomType.Assignment && currentElement is Assignment currentAssignment)
                { // =, If the current element is TinyhandAssignment, set LeftElement.
                    if (previousElement != null)
                    {
                        if (previousElement.Type == ElementType.Assignment)
                        {// a = b = c
                            CheckNestedAssignments(previousElement, currentAssignment);
                        }

                        currentAssignment.LeftElement = previousElement;
                    }
                }

                // Previous Element
                ProcessPreviousElement();
            }

            // Previous Element
            ProcessPreviousElement();

            if (this.ElementStack.Count != 1)
            {// The groups that are opened by the indentation have been closed, so the innermost group has the open brace.
                var group = this.ElementStack.Peek();
                throw new TinyhandException($"Line: {group.LineNumber}, Byte Position: {group.BytePositionInLine}, Open brace without a matching close brace.");
            }

            return this.ElementStack.Peek();

            void ProcessPreviousElement()
            {
                var previousAssignment = previousElement as Assignment;

                if (previousAssignment != null)
                { // If the previous element is TinyhandAssignment, set RightElement.
                    if (currentElement is Assignment)
                    {
                        if (previousAssignment.RightElement == null)
                        { // Double equal (= =) is not supported.
                            throw new TinyhandException($"Line: {currentElement.LineNumber}, Byte Position: {currentElement.BytePositionInLine}, Invalid Tinyhand syntax: double equals (==).");
                        }
                        else
                        {
                            previousElement = currentElement;
                            return;
                        }
                    }

                    if (previousAssignment.RightElement == null)
                    {
                        if (currentElement != null)
                        {
                            previousAssignment.RightElement = currentElement;
                            return;
                        }
                    }
                    else
                    { // RightElement is already set.
                    }
                }

                if (previousElement != null && previousElement.Parent == null)
                { // Add the previous element to the upper group.
                    var group = this.ElementStack.Peek();
                    group.Add(previousElement);
                }

                // Update previous element.
                previousElement = currentElement;
            }
        }

        internal Element? ReadElement(ref TinyhandUtf8Reader reader, bool parseContextualInformation)
        {
            reader.Read();
            switch (reader.AtomType)
            {
                case TinyhandAtomType.None: // No atom
                case TinyhandAtomType.Separator: // Separator
                    return null;

                case TinyhandAtomType.LineFeed:
                    return parseContextualInformation ? new LineFeed() : null;

                case TinyhandAtomType.StartGroup: // {
                    return new Group();
                case TinyhandAtomType.EndGroup: // }
                    return null;

                case TinyhandAtomType.Identifier: // objectA
                case TinyhandAtomType.SpecialIdentifier: // @mode
                    var identifier = new IdentifierValue(reader.AtomType == TinyhandAtomType.SpecialIdentifier, reader.ValueSpan.ToArray());
                    return identifier;

                case TinyhandAtomType.Modifier: // i32: key(1): required
                    return this.IgnoreModifiers ? null : new Modifier(reader.ValueSpan.ToArray());

                case TinyhandAtomType.Assignment: // =
                    var assignment = new Assignment();
                    return assignment;

                case TinyhandAtomType.Comment: // // comment
                    return parseContextualInformation ? new Comment(reader.ValueSpan.ToArray()) : null;

                case TinyhandAtomType.Binary: // b"Base64"
                    var valueBinary = new BinaryValue(reader.ValueBinary);
                    return valueBinary;

                case TinyhandAtomType.String: // "text"
                    var valueString = new StringValue(reader.ValueSpan.ToArray());
                    valueString.IsTripleQuoted = reader.ValueLong != 0;
                    return valueString;

                case TinyhandAtomType.Long: // -123(long)
                    var valueLong = new LongValue();
                    valueLong.ValueLong = reader.ValueLong;
                    return valueLong;

                case TinyhandAtomType.ULong: // 123(ulong)
                    var valueULong = new ULongValue();
                    valueULong.ValueULong = reader.ValueULong;
                    return valueULong;

                case TinyhandAtomType.Double: // 1.23(double)
                    var valueDouble = new DoubleValue();
                    valueDouble.ValueDouble = reader.ValueDouble;
                    return valueDouble;

                case TinyhandAtomType.Null: // null
                    return new NullValue();

                case TinyhandAtomType.True: // true
                    var valueTrue = new BoolValue();
                    valueTrue.ValueBool = true;
                    return valueTrue;

                case TinyhandAtomType.False: // false
                    var valueFalse = new BoolValue();
                    valueFalse.ValueBool = false;
                    return valueFalse;

                default:
                    return null;
            }
        }

        /// <summary>
        /// Limits the nesting of assignments like that of groups, because the methods that process the tree are recursive.
        /// </summary>
        private static void CheckNestedAssignments(Element? left, Assignment assignment)
        {
            for (var count = 1; left is Assignment nested; left = nested.LeftElement, count++)
            {
                if (count >= MaxNestedAssignments)
                {
                    throw new TinyhandException($"Line: {assignment.LineNumber}, Byte Position: {assignment.BytePositionInLine}, The maximum number of nested assignments ({MaxNestedAssignments}) has been reached.");
                }
            }
        }

        private Element? GetForwardContextual(Group group)
            => this.Options.ParseContextualInformation ? group.GetOrCreateForwardContextual() : null;
    }

    /// <summary>
    /// Parses a UTF-8 text file.
    /// </summary>
    /// <param name="fileName">The path of the file.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandParserOptions.Standard"/>.</param>
    /// <returns>The syntax tree. It is always a <see cref="Group"/>.</returns>
    /// <exception cref="TinyhandException">The text is not valid. The message contains the line and the byte position in most cases.</exception>
    public static Element ParseFile(string fileName, TinyhandParserOptions? options = null)
    {
        options ??= TinyhandParserOptions.Standard;
        using var fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Parse(fs, options);
    }

    /// <summary>
    /// Parses a UTF-8 text file. The file is read asynchronously.
    /// </summary>
    /// <param name="fileName">The path of the file.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandParserOptions.Standard"/>.</param>
    /// <returns>A task that returns the syntax tree. It is always a <see cref="Group"/>.</returns>
    /// <exception cref="TinyhandException">The text is not valid. The message contains the line and the byte position in most cases.</exception>
    public static async Task<Element> ParseFileAsync(string fileName, TinyhandParserOptions? options = null)
    {
        options ??= TinyhandParserOptions.Standard;
        using var fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = checked((int)fs.Length);
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            await fs.ReadExactlyAsync(buffer.AsMemory(0, length)).ConfigureAwait(false);
            return Parse(buffer.AsSpan(0, length), options);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Parses UTF-8 text.
    /// </summary>
    /// <param name="utf8">The text. The syntax tree does not refer to it.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandParserOptions.Standard"/>.</param>
    /// <returns>The syntax tree. It is always a <see cref="Group"/>.</returns>
    /// <exception cref="TinyhandException">The text is not valid. The message contains the line and the byte position in most cases.</exception>
    public static Element Parse(ReadOnlySpan<byte> utf8, TinyhandParserOptions? options = null)
    {
        options ??= TinyhandParserOptions.Standard;
        var reader = new TinyhandUtf8Reader(utf8, options.ParseContextualInformation); // Comments and line feeds are contextual information.
        var core = new ParserCore(options);

        return core.Parse(ref reader);
    }

    /// <summary>
    /// Parses UTF-8 text from the current position to the end of a stream. The stream stays open.
    /// </summary>
    /// <param name="stream">The stream. It does not need to support seeking.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandParserOptions.Standard"/>.</param>
    /// <returns>The syntax tree. It is always a <see cref="Group"/>.</returns>
    /// <exception cref="TinyhandException">The text is not valid. The message contains the line and the byte position in most cases.</exception>
    public static Element Parse(Stream stream, TinyhandParserOptions? options = null)
    {
        options ??= TinyhandParserOptions.Standard;

        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> streamBuffer))
        {// MemoryStream
            var span = streamBuffer.AsSpan((int)Math.Min(ms.Position, streamBuffer.Count)); // The position can be beyond the end.
            ms.Seek(span.Length, SeekOrigin.Current);
            return Parse(span, options);
        }

        if (stream.CanSeek)
        {
            var length = checked((int)Math.Max(0, stream.Length - stream.Position));
            var buffer = ArrayPool<byte>.Shared.Rent(length);
            try
            {
                stream.ReadExactly(buffer.AsSpan(0, length));
                return Parse(buffer.AsSpan(0, length), options);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        using var sequence = new ByteSequence();
        int read;
        while ((read = stream.Read(sequence.GetSpan(4096))) != 0)
        {
            sequence.Advance(read);
        }

        return Parse(sequence.ToReadOnlySpan(), options);
    }

    /// <summary>
    /// Parses text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandParserOptions.Standard"/>.</param>
    /// <returns>The syntax tree. It is always a <see cref="Group"/>.</returns>
    /// <exception cref="TinyhandException">The text is not valid. The message contains the line and the byte position in most cases.</exception>
    public static Element Parse(string text, TinyhandParserOptions? options = null)
    {
        options ??= TinyhandParserOptions.Standard;

        const long ArrayPoolMaxSizeBeforeUsingNormalAlloc = 1024 * 1024;
        byte[]? tempArray = null;

        // For performance, avoid obtaining actual byte count unless memory usage is higher than the threshold.
        Span<byte> utf8 = text.Length <= (ArrayPoolMaxSizeBeforeUsingNormalAlloc / TinyhandConstants.MaxExpansionFactorWhileTranscoding)
            // Use a pooled alloc.
            ? tempArray = ArrayPool<byte>.Shared.Rent(text.Length * TinyhandConstants.MaxExpansionFactorWhileTranscoding)
            // Use a normal alloc since the pool would create a normal alloc anyway based on the threshold (per current implementation)
            // and by using a normal alloc we can avoid the Clear().
            : new byte[TinyhandHelper.GetUtf8ByteCount(text.AsSpan())];

        try
        {
            int actualByteCount = TinyhandHelper.GetUtf8FromText(text.AsSpan(), utf8);
            utf8 = utf8.Slice(0, actualByteCount);

            return Parse(utf8, options);
        }
        finally
        {
            if (tempArray != null)
            {
                utf8.Clear();
                ArrayPool<byte>.Shared.Return(tempArray);
            }
        }
    }

    /// <summary>
    /// Parses UTF-8 text into a group that contains all top level elements, without modifiers.<br/>
    /// <see cref="Parse(ReadOnlySpan{byte}, TinyhandParserOptions?)"/> returns the element itself if it is the only one and a group.
    /// </summary>
    /// <param name="utf8">The UTF-8 text.</param>
    /// <returns>The group of the top level elements.</returns>
    internal static Group ParseRoot(ReadOnlySpan<byte> utf8)
    {
        var reader = new TinyhandUtf8Reader(utf8, false);
        return new ParserCore(TinyhandParserOptions.Standard, true).ParseRoot(ref reader);
    }
}
