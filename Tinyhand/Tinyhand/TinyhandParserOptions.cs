// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Tinyhand;

/// <summary>
/// Specifies how <see cref="TinyhandParser"/> creates a syntax tree. The options are immutable.
/// </summary>
public record TinyhandParserOptions
{
    /// <summary>
    /// Gets the default options. Comments and line breaks are not kept.
    /// </summary>
    public static TinyhandParserOptions Standard { get; } = new TinyhandParserOptions();

    /// <summary>
    /// Gets the options that keep comments and line breaks. Write the tree with <see cref="TinyhandComposeOption.UseContextualInformation"/> to preserve them.
    /// </summary>
    /// <remarks>
    /// A comment belongs to the element in front of it. To keep the comment, change the value of the existing element instead of replacing the element.
    /// </remarks>
    public static TinyhandParserOptions ContextualInformation { get; } = Standard with { ParseContextualInformation = true, };

    /// <summary>
    /// Gets the options with <see cref="IsTextSerializationMode"/>. At present, they have the same effect as <see cref="Standard"/>.
    /// </summary>
    public static TinyhandParserOptions TextSerialization { get; } = Standard with { IsTextSerializationMode = true, };

    /// <summary>
    /// Gets a value indicating whether comments and line breaks are kept in the syntax tree. The default is false.
    /// </summary>
    public bool ParseContextualInformation { get; init; } = false;

    /// <summary>
    /// Gets a value indicating whether the tree is created for text serialization. The default is false.
    /// </summary>
    /// <remarks>
    /// This setting has no effect at present. Names in quotation marks are always read as <see cref="Tree.StringValue"/>.
    /// </remarks>
    public bool IsTextSerializationMode { get; init; } = false;
}
