// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

#pragma warning disable SA1011 // Closing square brackets should be spaced correctly
#pragma warning disable SA1201 // Elements should appear in the correct order
#pragma warning disable SA1307 // Accessible fields should begin with upper-case letter
#pragma warning disable SA1401 // Fields should be private
#pragma warning disable SA1602 // Enumeration items should be documented

namespace Tinyhand.Tree;

/// <summary>
/// Specifies the type of an <see cref="Element"/>.
/// </summary>
public enum ElementType
{
    /// <summary>
    /// The element has no type.
    /// </summary>
    None,

    /// <summary>
    /// A <see cref="Tree.Value"/>: an identifier, a string, a number, and so on.
    /// </summary>
    Value,

    /// <summary>
    /// An <see cref="Tree.Assignment"/>: <c>left = right</c>.
    /// </summary>
    Assignment,

    /// <summary>
    /// A <see cref="Tree.Group"/>: <c>{ ... }</c>.
    /// </summary>
    Group,

    /// <summary>
    /// A <see cref="Tree.Modifier"/>, such as <c>&amp;i32</c>.
    /// </summary>
    Modifier,

    /// <summary>
    /// A <see cref="Tree.LineFeed"/>. It is contextual information.
    /// </summary>
    LineFeed,

    /// <summary>
    /// A <see cref="Tree.Comment"/>. It is contextual information.
    /// </summary>
    Comment,
}

/// <summary>
/// Specifies the type of a <see cref="Value"/>.
/// </summary>
public enum ValueElementType
{
    /// <summary>
    /// An <see cref="IdentifierValue"/>, such as <c>name</c>.
    /// </summary>
    Identifier, // objectA

    /// <summary>
    /// An <see cref="IdentifierValue"/> that starts with <c>@</c>.
    /// </summary>
    SpecialIdentifier, // @mode

    /// <summary>
    /// A <see cref="BinaryValue"/>, such as <c>b"AQID"</c>.
    /// </summary>
    Binary, // b"Base64"

    /// <summary>
    /// A <see cref="StringValue"/>, such as <c>"text"</c>.
    /// </summary>
    String, // "text"

    /// <summary>
    /// A <see cref="LongValue"/>, such as <c>-123</c>.
    /// </summary>
    Long, // -123(long)

    /// <summary>
    /// A <see cref="ULongValue"/>: an integer that is too large for a <see cref="long"/>.
    /// </summary>
    ULong, // 123(ulong)

    /// <summary>
    /// A <see cref="DoubleValue"/>, such as <c>1.23</c>.
    /// </summary>
    Double, // 1.23(double)

    /// <summary>
    /// A <see cref="NullValue"/>: <c>null</c>.
    /// </summary>
    Null, // null

    /// <summary>
    /// A <see cref="BoolValue"/>: <c>true</c> or <c>false</c>.
    /// </summary>
    Bool, // true/false
}

/// <summary>
/// A modifier, such as <c>&amp;i32</c>. Modifiers are parsed and written, but they have no effect when text is converted directly to a value.
/// In a syntax tree, a modifier after an equals sign is the right side of the assignment, and the value is a separate element. Such a tree cannot be converted to a value.
/// </summary>
public class Modifier : Element
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Modifier"/> class without a name.
    /// </summary>
    public Modifier()
        : this(Array.Empty<byte>())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Modifier"/> class.
    /// </summary>
    /// <param name="modifierUtf8">The name without <c>&amp;</c>, as UTF-8 text. The array is not copied.</param>
    public Modifier(byte[] modifierUtf8)
        : base(ElementType.Modifier)
    {
        this.utf8 = modifierUtf8;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Modifier"/> class.
    /// </summary>
    /// <param name="valueStringUtf16">The name without <c>&amp;</c>.</param>
    public Modifier(string valueStringUtf16)
        : base(ElementType.Modifier)
    {
        this.utf16 = valueStringUtf16;
    }

    /// <inheritdoc/>
    public override object DeepCopy()
    {
        var instance = (Modifier)base.DeepCopy();
        instance.utf8 = (byte[]?)this.utf8?.Clone();
        return instance;
    }

    /// <inheritdoc/>
    public override string ToString() => "Modifier: " + this.Utf16;

    private byte[]? utf8;

    /// <summary>
    /// Gets or sets the name without <c>&amp;</c>, as UTF-8 text. Setting it also changes <see cref="Utf16"/>.
    /// </summary>
    public byte[] Utf8
    {
        get
        {
            return this.utf8 ??= Encoding.UTF8.GetBytes(this.utf16!);
        }

        set
        {
            this.utf8 = value;
            this.utf16 = null;
        }
    }

    private string? utf16;

    /// <summary>
    /// Gets or sets the name without <c>&amp;</c>. Setting it also changes <see cref="Utf8"/>.
    /// </summary>
    public string Utf16
    {
        get
        {
            return this.utf16 ??= Encoding.UTF8.GetString(this.utf8!);
        }

        set
        {
            this.utf8 = null;
            this.utf16 = value;
        }
    }
}

/// <summary>
/// The base class of the nodes of a syntax tree. Create a tree with <see cref="TinyhandParser"/>, and convert it to text with <see cref="TinyhandComposer"/>.
/// </summary>
/// <remarks>
/// An element has at most one parent. If it is added to another element, it is removed from its former parent.
/// </remarks>
public class Element
{
    internal Element? parent;
    internal Element? contextualChain;

    /// <summary>
    /// Initializes a new instance of the <see cref="Element"/> class.
    /// </summary>
    /// <param name="type">The type of the element.</param>
    public Element(ElementType type)
    {
        this.Type = type;
    }

    /// <summary>
    /// Removes a child from this element.
    /// </summary>
    /// <param name="child">The child. Nothing happens if it does not belong to this element.</param>
    public virtual void RemoveChild(Element child)
    {
    }

    /// <summary>
    /// Copies this element, its children, and their comments and line breaks. The copy has no parent.
    /// </summary>
    /// <returns>The copy. It has the same type as this element.</returns>
    public virtual object DeepCopy()
    {
        var instance = (Element)this.MemberwiseClone();
        instance.parent = null;
        instance.contextualChain = null;

        // The chain has one element per comment or line feed, so it can be long: copy it without recursion.
        var last = instance;
        for (var source = this.contextualChain; source is not null; source = source.contextualChain)
        {
            last.contextualChain = source.CopyWithoutChain();
            last = last.contextualChain;
        }

        return instance;
    }

    /// <summary>
    /// Moves the comments and line breaks that follow this element to another element.
    /// </summary>
    /// <param name="destination">The element that receives them.</param>
    /// <param name="prepend"><see langword="true"/> to put them before those of the destination; <see langword="false"/> to put them after.</param>
    public void MoveContextualChainTo(Element destination, bool prepend = false)
    {
        if (this.contextualChain == null || destination == this)
        {
            return;
        }

        if (prepend)
        { // Add to the first chain.
            var last = this.contextualChain;
            while (last.contextualChain != null)
            {
                last = last.contextualChain;
            }

            last.contextualChain = destination.contextualChain;
            destination.contextualChain = this.contextualChain;
            this.contextualChain = null;
        }
        else
        { // Add to the last chain.
            var last = destination.contextualChain;
            if (last == null)
            {
                destination.contextualChain = this.contextualChain;
                this.contextualChain = null;
                return;
            }

            while (last.contextualChain != null)
            {
                last = last.contextualChain;
            }

            last.contextualChain = this.contextualChain;
            this.contextualChain = null;
        }
    }

    /// <summary>
    /// Gets the position of the element for messages.
    /// </summary>
    /// <returns>The text, such as <c>Line:2 BytePosition:5</c>.</returns>
    public string GetLinePositionString() => $"Line:{this.LineNumber} BytePosition:{this.BytePositionInLine}";

    /// <summary>
    /// Gets the parent, or null if the element does not belong to another element.
    /// </summary>
    public Element? Parent => this.parent;

    /// <summary>
    /// Gets the type of the element.
    /// </summary>
    public ElementType Type { get; }

    /// <summary>
    /// Gets or sets the number of the line where the element starts. The first line is 1. The value is 0 if the position is unknown, as for elements that you create.
    /// </summary>
    public int LineNumber { get; set; }

    /// <summary>
    /// Gets or sets the position in the line where the element starts, in UTF-8 bytes. The first byte is 1. For an assignment, it is the position of the equals sign.
    /// </summary>
    public int BytePositionInLine { get; set; }

    /// <summary>
    /// Copies an element of a contextual chain (a comment or a line feed) without the elements that follow it.
    /// </summary>
    /// <returns>The copy.</returns>
    private protected virtual Element CopyWithoutChain()
    {
        var instance = (Element)this.MemberwiseClone();
        instance.parent = null;
        instance.contextualChain = null;
        return instance;
    }
}

/// <summary>
/// The base class of identifiers, strings, numbers, and other single values.
/// </summary>
public class Value : Element
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Value"/> class.
    /// </summary>
    /// <param name="valueType">The type of the value.</param>
    public Value(ValueElementType valueType)
        : base(ElementType.Value)
    {
        this.ValueType = valueType;
    }

    /// <summary>
    /// Gets or sets the type of the value.
    /// </summary>
    public ValueElementType ValueType { get; set; }
}

/// <summary>
/// A line break. The parser keeps line breaks only with <see cref="TinyhandParserOptions.ContextualInformation"/>.
/// </summary>
/// <remarks>
/// Line breaks are stored and written like comments. See <see cref="Comment"/>.
/// </remarks>
public class LineFeed : Element
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LineFeed"/> class.
    /// </summary>
    public LineFeed()
        : base(ElementType.LineFeed)
    {
    }

    /// <inheritdoc/>
    public override string ToString() => "LF";
}

/// <summary>
/// A comment. The parser keeps comments only with <see cref="TinyhandParserOptions.ContextualInformation"/>.
/// </summary>
/// <remarks>
/// The comments and line breaks of parsed text are not in <see cref="Group.ElementList"/>, and cannot be enumerated. They stay with the element in front of them, or with their group if they are at its start, and are written with <see cref="TinyhandComposeOption.UseContextualInformation"/>.
/// A comment that you add to a group is written with this option only.
/// </remarks>
public class Comment : Element
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Comment"/> class.
    /// </summary>
    /// <param name="commentUtf8">The comment as UTF-8 text, including <c>//</c>, <c>#</c>, or <c>/* */</c>. The array is not copied.</param>
    public Comment(byte[] commentUtf8)
        : base(ElementType.Comment)
    {
        this.commentUtf8 = commentUtf8;
    }

    /// <inheritdoc/>
    public override object DeepCopy()
    {
        var instance = (Comment)base.DeepCopy();
        instance.commentUtf8 = (byte[]?)this.commentUtf8?.Clone();
        return instance;
    }

    private byte[]? commentUtf8;

    /// <summary>
    /// Gets or sets the comment as UTF-8 text, including <c>//</c>, <c>#</c>, or <c>/* */</c>. Setting it also changes <see cref="Utf16"/>.
    /// </summary>
    public byte[] Utf8
    {
        get
        {
            return this.commentUtf8 ??= Encoding.UTF8.GetBytes(this.commentUtf16!);
        }

        set
        {
            this.commentUtf8 = value;
            this.commentUtf16 = null;
        }
    }

    /// <inheritdoc/>
    public override string ToString() => "Comment: " + this.Utf16;

    private string? commentUtf16;

    /// <summary>
    /// Gets or sets the comment, including <c>//</c>, <c>#</c>, or <c>/* */</c>. Setting it also changes <see cref="Utf8"/>.
    /// </summary>
    public string Utf16
    {
        get
        {
            return this.commentUtf16 ??= Encoding.UTF8.GetString(this.commentUtf8!);
        }

        set
        {
            this.commentUtf8 = null;
            this.commentUtf16 = value;
        }
    }

    private protected override Element CopyWithoutChain()
    {
        var instance = (Comment)base.CopyWithoutChain();
        instance.commentUtf8 = (byte[]?)this.commentUtf8?.Clone();
        return instance;
    }
}

/// <summary>
/// An identifier. It is a name on the left side of an assignment, and otherwise a string without quotation marks.
/// </summary>
/// <remarks>
/// The text is written without a check and without quotation marks. Use a <see cref="StringValue"/> for a name with spaces or special characters.
/// </remarks>
public class IdentifierValue : Value
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IdentifierValue"/> class.
    /// </summary>
    /// <param name="isSpecial"><see langword="true"/> for an identifier that starts with <c>@</c>.</param>
    /// <param name="identifierUtf8">The identifier without <c>@</c>, as UTF-8 text. The array is not copied.</param>
    public IdentifierValue(bool isSpecial, byte[] identifierUtf8)
        : base(isSpecial ? ValueElementType.SpecialIdentifier : ValueElementType.Identifier)
    {
        this.IsSpecial = isSpecial;
        this.utf8 = identifierUtf8;
    }

    /// <inheritdoc/>
    public override object DeepCopy()
    {
        var instance = (IdentifierValue)base.DeepCopy();
        instance.utf8 = (byte[]?)this.utf8?.Clone();
        return instance;
    }

    /// <summary>
    /// Gets a value indicating whether the identifier starts with <c>@</c>.
    /// </summary>
    public bool IsSpecial { get; }

    private byte[]? utf8;

    /// <summary>
    /// Gets or sets the identifier without <c>@</c>, as UTF-8 text. Setting it also changes <see cref="Utf16"/>.
    /// </summary>
    public byte[] Utf8
    {
        get
        {
            return this.utf8 ??= Encoding.UTF8.GetBytes(this.utf16!);
        }

        set
        {
            this.utf8 = value;
            this.utf16 = null;
        }
    }

    private string? utf16;

    /// <summary>
    /// Gets or sets the identifier without <c>@</c>. Setting it also changes <see cref="Utf8"/>.
    /// </summary>
    public string Utf16
    {
        get
        {
            return this.utf16 ??= Encoding.UTF8.GetString(this.utf8!);
        }

        set
        {
            this.utf8 = null;
            this.utf16 = value;
        }
    }

    /// <inheritdoc/>
    public override string ToString() => "Identifier: " + this.Utf16;
}

/// <summary>
/// A Boolean value.
/// </summary>
public class BoolValue : Value
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BoolValue"/> class with the value <see langword="false"/>.
    /// </summary>
    public BoolValue()
        : base(ValueElementType.Bool)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BoolValue"/> class.
    /// </summary>
    /// <param name="valueBool">The value.</param>
    public BoolValue(bool valueBool)
        : this()
    {
        this.ValueBool = valueBool;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the element is <c>true</c>.
    /// </summary>
    public bool ValueBool { get; set; }

    /// <inheritdoc/>
    public override string ToString() => "Bool: " + this.ValueBool.ToString();
}

/// <summary>
/// The value <c>null</c>.
/// </summary>
public class NullValue : Value
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NullValue"/> class.
    /// </summary>
    public NullValue()
        : base(ValueElementType.Null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NullValue"/> class that replaces another element.
    /// </summary>
    /// <param name="original">The element whose comments and line breaks are copied, or null.</param>
    public NullValue(Element? original)
        : base(ValueElementType.Null)
    {
        this.contextualChain = (Element?)original?.contextualChain?.DeepCopy();
    }

    /// <inheritdoc/>
    public override string ToString() => "Null";
}

/// <summary>
/// An integer.
/// </summary>
public class LongValue : Value
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LongValue"/> class with the value 0.
    /// </summary>
    public LongValue()
        : base(ValueElementType.Long)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LongValue"/> class.
    /// </summary>
    /// <param name="valueLong">The value.</param>
    public LongValue(long valueLong)
        : this()
    {
        this.ValueLong = valueLong;
    }

    /// <inheritdoc/>
    public override string ToString() => "Long: " + this.ValueLong.ToString();

    /// <summary>
    /// Gets or sets the value.
    /// </summary>
    public long ValueLong { get; set; }
}

/// <summary>
/// An integer that is too large for a <see cref="long"/>.
/// </summary>
public class ULongValue : Value
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ULongValue"/> class with the value 0.
    /// </summary>
    public ULongValue()
        : base(ValueElementType.ULong)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ULongValue"/> class.
    /// </summary>
    /// <param name="valueULong">The value.</param>
    public ULongValue(ulong valueULong)
        : this()
    {
        this.ValueULong = valueULong;
    }

    /// <inheritdoc/>
    public override string ToString() => "ULong: " + this.ValueULong.ToString();

    /// <summary>
    /// Gets or sets the value.
    /// </summary>
    public ulong ValueULong { get; set; }
}

/// <summary>
/// A floating-point number.
/// </summary>
/// <remarks>
/// A whole number such as 1.0 is written as <c>1</c>, and the parser reads this text as a <see cref="LongValue"/>: check for both classes when you read a number.
/// Values that are not finite are written as <c>double.NaN</c>, <c>double.PositiveInfinity</c>, and <c>double.NegativeInfinity</c>.
/// </remarks>
public class DoubleValue : Value
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DoubleValue"/> class with the value 0.
    /// </summary>
    public DoubleValue()
        : base(ValueElementType.Double)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DoubleValue"/> class.
    /// </summary>
    /// <param name="valueDouble">The value.</param>
    public DoubleValue(double valueDouble)
        : this()
    {
        this.ValueDouble = valueDouble;
    }

    /// <inheritdoc/>
    public override string ToString() => "Double: " + this.ValueDouble.ToString(CultureInfo.InvariantCulture) + "d";

    /// <summary>
    /// Gets or sets the value.
    /// </summary>
    public double ValueDouble { get; set; }
}

/// <summary>
/// A string in quotation marks. It can also be a name on the left side of an assignment, such as <c>"key 2" = 2</c>.
/// </summary>
public class StringValue : Value
{
    /// <summary>
    /// Initializes a new instance of the <see cref="StringValue"/> class with an empty string.
    /// </summary>
    public StringValue()
        : this(Array.Empty<byte>())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StringValue"/> class.
    /// </summary>
    /// <param name="valueStringUtf8">The string as UTF-8 text, without quotation marks and escape sequences. The array is not copied.</param>
    public StringValue(byte[] valueStringUtf8)
        : base(ValueElementType.String)
    {
        this.utf8 = valueStringUtf8;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StringValue"/> class that replaces another element.
    /// </summary>
    /// <param name="original">The element whose comments and line breaks are copied.</param>
    /// <param name="valueStringUtf8">The string as UTF-8 text, without quotation marks and escape sequences. The array is not copied.</param>
    public StringValue(Element original, byte[] valueStringUtf8)
        : base(ValueElementType.String)
    {
        this.contextualChain = (Element?)original?.contextualChain?.DeepCopy();
        this.utf8 = valueStringUtf8;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StringValue"/> class.
    /// </summary>
    /// <param name="valueStringUtf16">The string without quotation marks and escape sequences.</param>
    public StringValue(string valueStringUtf16)
        : base(ValueElementType.String)
    {
        this.utf16 = valueStringUtf16;
    }

    /// <inheritdoc/>
    public override object DeepCopy()
    {
        var instance = (StringValue)base.DeepCopy();
        instance.utf8 = (byte[]?)this.utf8?.Clone();
        return instance;
    }

    /// <inheritdoc/>
    public override string ToString() => "String: " + this.Utf16;

    /// <summary>
    /// Gets or sets a value indicating whether the string is written as <c>"""text"""</c>. A normal string is written if the text cannot be written this way, or if it has a line break and the layout is on one line (<see cref="TinyhandComposeOption.Simple"/>, <see cref="TinyhandComposeOption.Strict"/>).
    /// </summary>
    public bool IsTripleQuoted { get; set; }

    private byte[]? utf8;

    /// <summary>
    /// Gets or sets the string as UTF-8 text, without quotation marks and escape sequences. Setting it also changes <see cref="Utf16"/>.
    /// </summary>
    public byte[] Utf8
    {
        get
        {
            return this.utf8 ??= Encoding.UTF8.GetBytes(this.utf16!);
        }

        set
        {
            this.utf8 = value;
            this.utf16 = null;
        }
    }

    private string? utf16;

    /// <summary>
    /// Gets or sets the string without quotation marks and escape sequences. Setting it also changes <see cref="Utf8"/>.
    /// </summary>
    public string Utf16
    {
        get
        {
            return this.utf16 ??= Encoding.UTF8.GetString(this.utf8!);
        }

        set
        {
            this.utf8 = null;
            this.utf16 = value;
        }
    }

    /// <summary>
    /// Determines whether the string contains three quotation marks in a row. Such a string cannot be written with triple quotation marks.
    /// </summary>
    /// <returns><see langword="true"/> if it does; otherwise, <see langword="false"/>.</returns>
    public bool HasTripleQuote() => this.Utf8.AsSpan().IndexOf("\"\"\""u8) >= 0;
}

/// <summary>
/// Binary data. It is written as Base64Url text: <c>b"AQID"</c>.
/// </summary>
public class BinaryValue : Value
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BinaryValue"/> class without data.
    /// </summary>
    public BinaryValue()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BinaryValue"/> class.
    /// </summary>
    /// <param name="valueBinary">The data. Null is the same as an empty array. The array is not copied.</param>
    public BinaryValue(byte[]? valueBinary)
        : base(ValueElementType.Binary)
    {
        this.ValueBinary = valueBinary ?? Array.Empty<byte>();
    }

    /// <inheritdoc/>
    public override object DeepCopy()
    {
        var instance = (BinaryValue)base.DeepCopy();
        instance.ValueBinary = (byte[])this.ValueBinary.Clone();
        return instance;
    }

    /// <inheritdoc/>
    public override string ToString() => "Binary";

    /// <summary>
    /// Gets or sets the data.
    /// </summary>
    public byte[] ValueBinary { get; set; }
}

/// <summary>
/// An assignment: <c>left = right</c>. A member of an object has its name on the left side and its value on the right side.
/// </summary>
public class Assignment : Element
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Assignment"/> class without elements.
    /// </summary>
    public Assignment()
        : this(null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Assignment"/> class.
    /// </summary>
    /// <param name="leftElement">The left side, usually an <see cref="IdentifierValue"/>.</param>
    /// <param name="rightElement">The right side: a <see cref="Value"/> or a <see cref="Group"/>.</param>
    public Assignment(Element? leftElement, Element? rightElement)
        : base(ElementType.Assignment)
    {
        if (leftElement != null)
        {
            this.LeftElement = leftElement;
        }

        if (rightElement != null)
        {
            this.RightElement = rightElement;
        }
    }

    /// <inheritdoc/>
    public override void RemoveChild(Element child)
    {
        if (child.parent == this)
        {
            child.parent = null;
        }

        if (this.leftElement == child)
        {
            this.leftElement = null;
        }

        if (this.rightElement == child)
        {
            this.rightElement = null;
        }
    }

    /// <inheritdoc/>
    public override object DeepCopy()
    {
        var instance = (Assignment)base.DeepCopy();

        if (this.leftElement != null)
        {
            instance.leftElement = (Element)this.leftElement.DeepCopy();
            instance.leftElement.parent = instance;
        }

        if (this.rightElement != null)
        {
            instance.rightElement = (Element)this.rightElement.DeepCopy();
            instance.rightElement.parent = instance;
        }

        return instance;
    }

    /// <inheritdoc/>
    public override string ToString() => (this.LeftElement == null ? "Null" : this.LeftElement.ToString()) +
        " = " + (this.RightElement == null ? "Null" : this.RightElement.ToString());

    private Element? leftElement;

    /// <summary>
    /// Gets or sets the left side, usually an <see cref="IdentifierValue"/>. A new element is removed from its former parent.
    /// </summary>
    public Element? LeftElement
    {
        get
        {
            return this.leftElement;
        }

        set
        {
            if (this.leftElement != null)
            {
                this.leftElement.parent = null;
            }

            value?.parent?.RemoveChild(value);
            this.leftElement = value;
            if (value != null)
            {
                value.parent = this;
            }
        }
    }

    private Element? rightElement;

    /// <summary>
    /// Gets or sets the right side: a <see cref="Value"/> or a <see cref="Group"/>. A new element is removed from its former parent.
    /// </summary>
    public Element? RightElement
    {
        get
        {
            return this.rightElement;
        }

        set
        {
            if (this.rightElement != null)
            {
                this.rightElement.parent = null;
            }

            value?.parent?.RemoveChild(value);
            this.rightElement = value;
            if (value != null)
            {
                value.parent = this;
            }
        }
    }
}

/// <summary>
/// A list of elements: <c>{ ... }</c>. A group with assignments represents an object or a map, and a group with other elements represents an array.
/// </summary>
/// <remarks>
/// A group can contain both, such as <c>{ "file", path = "a" }</c>, but then it cannot be converted to a value or to binary data.
/// </remarks>
/// <example>
/// <code>
/// var group = new Group();
/// group.Add(new Assignment(new IdentifierValue(false, "Name"u8.ToArray()), new StringValue("Ada")));
/// string text = TinyhandComposer.ComposeToString(group); // Name="Ada"
/// </code>
/// </example>
public class Group : Element, IEnumerable<Element>
{
    /// <summary>
    /// A shared group without elements. Do not add elements to it.
    /// </summary>
    public static Group Empty = new Group();

    // { <-forwardContextual  } <-contextualChain
    internal Element? forwardContextual; // Created on demand, because it is only needed for comments and line feeds.

    /// <summary>
    /// Initializes a new instance of the <see cref="Group"/> class without elements.
    /// </summary>
    public Group()
        : base(ElementType.Group)
    {
        this.ElementList = new();
    }

    /// <inheritdoc/>
    public override string ToString() => "Group(" + this.ElementList.Count + ")";

    /// <summary>
    /// Initializes a new instance of the <see cref="Group"/> class without elements.
    /// </summary>
    /// <param name="capacity">The number of elements that can be added without allocating memory again.</param>
    public Group(int capacity)
        : base(ElementType.Group)
    {
        this.ElementList = new(capacity);
    }

    /// <inheritdoc/>
    public override void RemoveChild(Element child)
    {
        if (child.parent == this)
        {
            child.parent = null;
            this.ElementList.Remove(child);
        }
    }

    /// <inheritdoc/>
    public override object DeepCopy()
    {
        var instance = (Group)base.DeepCopy();
        instance.forwardContextual = (Element?)this.forwardContextual?.DeepCopy();
        instance.ElementList = new List<Element>(this.ElementList.Count);
        foreach (var x in this.ElementList)
        {
            var item = (Element)x.DeepCopy();
            item.parent = instance;
            instance.ElementList.Add(item);
        }

        return instance;
    }

    /// <summary>
    /// Gets the elements. Use <see cref="Add(Element)"/> and <see cref="RemoveChild(Element)"/> to change them, so that the parents are also updated.
    /// </summary>
    public List<Element> ElementList { get; private set; }

    /// <summary>
    /// Adds an element to the end of the group. It is removed from its former parent.
    /// </summary>
    /// <param name="element">The element.</param>
    public virtual void Add(Element element)
    {
        element.parent?.RemoveChild(element);
        this.ElementList.Add(element);
        element.parent = this;
    }

    /// <summary>
    /// Gets an enumerator for the elements. Do not change the group during the enumeration.
    /// </summary>
    /// <returns>The enumerator.</returns>
    public IEnumerator<Element> GetEnumerator() => ((IEnumerable<Element>)this.ElementList).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable)this.ElementList).GetEnumerator();

    internal Element GetOrCreateForwardContextual() => this.forwardContextual ??= new Element(ElementType.None);
}
