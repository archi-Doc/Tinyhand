// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Threading;
using Arc.Collections;
using Tinyhand.Tree;

namespace Tinyhand;

/// <summary>
/// Loads localized strings from Tinyhand text, and finds them by identifier or hash. A string is searched for in the current culture first, and then in the default culture (<c>en-US</c>).
/// </summary>
/// <remarks>
/// The text contains assignments of strings: <c>Hello = "Hello"</c>. The strings in a group get the name of the group: <c>Dialog = { Ok = "OK" }</c> defines <c>Dialog.Ok</c>. The first definition of an identifier is used.
/// Values without quotation marks, names in quotation marks, and strings longer than <see cref="MaxStringLength"/> are ignored.<br/>
/// <see cref="TinyhandGenerateHashAttribute"/> generates static properties with the hashes, such as <c>Strings.Dialog.Ok</c>. All methods can be called from several threads.
/// </remarks>
/// <example>
/// <code>
/// HashedString.LoadFile("en-US", "strings-en.tinyhand");
/// HashedString.LoadFile("ja-JP", "strings-ja.tinyhand");
/// HashedString.TrySetCurrentCulture("ja-JP");
/// string ok = HashedString.Get("Dialog.Ok");
/// </code>
/// </example>
public static class HashedString
{
    /// <summary>
    /// The size of the buffer for identifiers in <see cref="FromEnum{T}(T)"/>, in characters. Longer identifiers are also supported.
    /// </summary>
    public const int MaxKeyLength = 256; // The maximum length of a key.

    /// <summary>
    /// The maximum length of a string, in characters. Longer strings are ignored when they are loaded.
    /// </summary>
    public const int MaxStringLength = 16 * 1024; // The maximum length of a string.

    /// <summary>
    /// The maximum length of the text that is loaded at once, in bytes.
    /// </summary>
    public const int MaxTinyhandLength = 4 * 1024 * 1024; // The maximum length of tinyhand file.

    /// <summary>
    /// Gets the string for a value of an enum. The identifier is <c>EnumName.ValueName</c>, such as <c>DayOfWeek.Friday</c>.
    /// </summary>
    /// <typeparam name="T">The type of the enum.</typeparam>
    /// <param name="enumValue">The value.</param>
    /// <returns>The string, or <see cref="NotFoundMessage"/> if it is not found.</returns>
    public static string FromEnum<T>(T enumValue)
        where T : Enum
    {
        Span<char> identifier = stackalloc char[MaxKeyLength];
        return identifier.TryWrite($"{typeof(T).Name}.{enumValue}", out var written)
            ? GetInternal(Arc.Crypto.FarmHash.Hash64(identifier.Slice(0, written)), NotFoundMessage)
            : GetOrAlternative($"{typeof(T).Name}.{enumValue.ToString()}", NotFoundMessage);
    }

    /// <summary>
    /// Gets the hash of an identifier. The properties that <see cref="TinyhandGenerateHashAttribute"/> generates have the same values.
    /// </summary>
    /// <param name="identifier">The identifier, such as <c>Dialog.Ok</c>.</param>
    /// <returns>The hash.</returns>
    public static ulong IdentifierToHash(string identifier) => Arc.Crypto.FarmHash.Hash64(identifier);

    /// <summary>
    /// Converts a short name of a culture to the full name: <c>en</c> to <c>en-US</c>, and <c>ja</c> to <c>ja-JP</c>.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The full name. Other names are returned unchanged.</returns>
    public static string ShortNameToCultureName(string name) => name switch
    {
        "ja" => "ja-JP",
        "en" => "en-US",
        _ => name,
    };

    static HashedString()
    {
        var table = new UInt64Hashtable<string>();
        currentCultureTable = table;
        defaultCultureTable = table;
        defaultCultureName = "en-US";
        currentCultureName = defaultCultureName;
        currentCultureInfo = GetCultureInfo(defaultCultureName) ?? CultureInfo.InvariantCulture;

        cultureTable = new();
        cultureTable.TryAdd(defaultCultureName, table);
    }

    /// <summary>
    /// Gets or sets the text that is returned if a string is not found. The default is <c>No KeyString</c>.
    /// </summary>
    public static string NotFoundMessage { get; set; } = "No KeyString"; // Error message.

    /// <summary>
    /// Gets the current culture. It is <see cref="CultureInfo.InvariantCulture"/> if .NET does not know the name of the culture.
    /// </summary>
    public static CultureInfo CurrentCulture => currentCultureInfo;

    /// <summary>
    /// Gets the name of the current culture. The default is <c>en-US</c>.
    /// </summary>
    public static string CurrentCultureName => currentCultureName;

    /// <summary>
    /// Tries to get a string.
    /// </summary>
    /// <param name="identifier">The identifier, such as <c>Dialog.Ok</c>.</param>
    /// <param name="result">The string, or null if it is not found.</param>
    /// <returns><see langword="true"/> if the string is found; otherwise, <see langword="false"/>.</returns>
    public static bool TryGet(string identifier, [MaybeNullWhen(false)] out string result)
        => TryGet(IdentifierToHash(identifier), out result);

    /// <summary>
    /// Tries to get a string.
    /// </summary>
    /// <param name="hash">The hash of the identifier. See <see cref="IdentifierToHash(string)"/>.</param>
    /// <param name="result">The string, or null if it is not found.</param>
    /// <returns><see langword="true"/> if the string is found; otherwise, <see langword="false"/>.</returns>
    public static bool TryGet(ulong hash, [MaybeNullWhen(false)] out string result)
    {
        var currentTable = Volatile.Read(ref currentCultureTable); // The culture can be changed at any time, so each table is read once.
        if (currentTable.TryGetValue(hash, out result))
        {// Found in the current culture table.
            return true;
        }

        var defaultTable = Volatile.Read(ref defaultCultureTable);
        return currentTable != defaultTable && defaultTable.TryGetValue(hash, out result); // Search the default culture table.
    }

    /// <summary>
    /// Gets a string.
    /// </summary>
    /// <param name="hash">The hash of the identifier. See <see cref="IdentifierToHash(string)"/>.</param>
    /// <returns>The string, or <see cref="NotFoundMessage"/> if it is not found.</returns>
    public static string Get(ulong hash) => GetInternal(hash, NotFoundMessage);

    /// <summary>
    /// Gets a string, and inserts values with <see cref="string.Format(string, object[])"/>. The string contains placeholders, such as <c>{0}</c>.
    /// </summary>
    /// <param name="hash">The hash of the identifier. See <see cref="IdentifierToHash(string)"/>.</param>
    /// <param name="arg0">The value for <c>{0}</c>.</param>
    /// <returns>The string with the values, or <see cref="NotFoundMessage"/> if it is not found.</returns>
    /// <exception cref="FormatException">The string is not a valid format, or contains a placeholder without a value.</exception>
    public static string Get(ulong hash, object arg0) => string.Format(GetInternal(hash, NotFoundMessage), arg0);

    /// <summary>
    /// Gets a string, and inserts values with <see cref="string.Format(string, object[])"/>. The string contains placeholders, such as <c>{0}</c>.
    /// </summary>
    /// <param name="hash">The hash of the identifier. See <see cref="IdentifierToHash(string)"/>.</param>
    /// <param name="arg0">The value for <c>{0}</c>.</param>
    /// <param name="arg1">The value for <c>{1}</c>.</param>
    /// <returns>The string with the values, or <see cref="NotFoundMessage"/> if it is not found.</returns>
    /// <exception cref="FormatException">The string is not a valid format, or contains a placeholder without a value.</exception>
    public static string Get(ulong hash, object arg0, object arg1) => string.Format(GetInternal(hash, NotFoundMessage), arg0, arg1);

    /// <summary>
    /// Gets a string, and inserts values with <see cref="string.Format(string, object[])"/>. The string contains placeholders, such as <c>{0}</c>.
    /// </summary>
    /// <param name="hash">The hash of the identifier. See <see cref="IdentifierToHash(string)"/>.</param>
    /// <param name="arg0">The value for <c>{0}</c>.</param>
    /// <param name="arg1">The value for <c>{1}</c>.</param>
    /// <param name="arg2">The value for <c>{2}</c>.</param>
    /// <returns>The string with the values, or <see cref="NotFoundMessage"/> if it is not found.</returns>
    /// <exception cref="FormatException">The string is not a valid format, or contains a placeholder without a value.</exception>
    public static string Get(ulong hash, object arg0, object arg1, object arg2) => string.Format(GetInternal(hash, NotFoundMessage), arg0, arg1, arg2);

    /// <summary>
    /// Gets a string, or an empty string if it is not found.
    /// </summary>
    /// <param name="hash">The hash of the identifier. See <see cref="IdentifierToHash(string)"/>.</param>
    /// <returns>The string.</returns>
    public static string GetOrEmpty(ulong hash) => GetInternal(hash, string.Empty);

    /// <summary>
    /// Gets a string, or another string if it is not found.
    /// </summary>
    /// <param name="hash">The hash of the identifier. See <see cref="IdentifierToHash(string)"/>.</param>
    /// <param name="alternative">The string to return if the hash is not found.</param>
    /// <returns>The string.</returns>
    public static string GetOrAlternative(ulong hash, string alternative) => GetInternal(hash, alternative);

    /// <summary>
    /// Gets a string.
    /// </summary>
    /// <param name="identifier">The identifier, such as <c>Dialog.Ok</c>.</param>
    /// <returns>The string, or <see cref="NotFoundMessage"/> if it is not found.</returns>
    public static string Get(string identifier) => GetInternal(IdentifierToHash(identifier), NotFoundMessage);

    /// <summary>
    /// Gets a string, or the identifier itself if it is not found.
    /// </summary>
    /// <param name="identifier">The identifier, such as <c>Dialog.Ok</c>.</param>
    /// <returns>The string.</returns>
    public static string GetOrIdentifier(string identifier) => GetInternal(IdentifierToHash(identifier), identifier ?? string.Empty);

    /// <summary>
    /// Gets a string, or an empty string if it is not found.
    /// </summary>
    /// <param name="identifier">The identifier, such as <c>Dialog.Ok</c>.</param>
    /// <returns>The string.</returns>
    public static string GetOrEmpty(string identifier) => GetInternal(IdentifierToHash(identifier), string.Empty);

    /// <summary>
    /// Gets a string, or another string if it is not found.
    /// </summary>
    /// <param name="identifier">The identifier, such as <c>Dialog.Ok</c>.</param>
    /// <param name="alternative">The string to return if the identifier is not found.</param>
    /// <returns>The string.</returns>
    public static string GetOrAlternative(string identifier, string alternative) => GetInternal(IdentifierToHash(identifier), alternative);

    /// <summary>
    /// Sets the culture whose strings are used if the current culture does not have a string. The default is <c>en-US</c>.
    /// </summary>
    /// <param name="cultureName">The name of the culture, such as <c>en-US</c>.</param>
    public static void SetDefaultCulture(string cultureName)
    {
        ArgumentNullException.ThrowIfNull(cultureName);
        cultureName = NormalizeCultureName(cultureName);

        using (lockObject.EnterScope())
        {
            defaultCultureName = cultureName;

            UInt64Hashtable<string>? table = null;
            if (!cultureTable.TryGetValue(cultureName, out table))
            {
                table = new();
                cultureTable.TryAdd(cultureName, table); // Register it so that TrySetCurrentCulture()/LoadFile() see the same table.
            }

            Volatile.Write(ref defaultCultureTable, table);
        }
    }

    /// <summary>
    /// Sets the current culture. Load the strings of the culture first.
    /// </summary>
    /// <param name="cultureName">The name of the culture, such as <c>ja-JP</c>.</param>
    /// <returns><see langword="true"/> if the culture was set; <see langword="false"/> if the culture is unknown: no strings have been loaded for it, and it has not been the default culture.</returns>
    public static bool TrySetCurrentCulture(string cultureName)
    {
        ArgumentNullException.ThrowIfNull(cultureName);
        cultureName = NormalizeCultureName(cultureName);
        if (cultureName == currentCultureName)
        {
            return true;
        }

        var cultureInfo = GetCultureInfo(cultureName) ?? CultureInfo.InvariantCulture;

        using (lockObject.EnterScope())
        {
            if (!cultureTable.TryGetValue(cultureName, out var table))
            {
                return false;
            }

            Volatile.Write(ref currentCultureTable, table);
            Volatile.Write(ref currentCultureInfo, cultureInfo);
            Volatile.Write(ref currentCultureName, cultureName);
        }

        return true;
    }

    /// <summary>
    /// Removes the strings of all cultures. The current and the default culture do not change.
    /// </summary>
    public static void Clear()
    {
        using (lockObject.EnterScope())
        {
            foreach (var x in cultureTable.ToArray())
            {
                x.Clear();
            }
        }
    }

    /// <summary>
    /// Loads strings from a UTF-8 text file.
    /// </summary>
    /// <param name="culture">The name of the culture, such as <c>en-US</c>, or null for the default culture. <c>en</c> and <c>ja</c> are the same as <c>en-US</c> and <c>ja-JP</c>.</param>
    /// <param name="tinyhandPath">The path of the file.</param>
    /// <param name="reset"><see langword="true"/> to remove the existing strings of the culture first; <see langword="false"/> to add new strings. Existing strings are not replaced.</param>
    /// <exception cref="System.IO.FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="System.IO.DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="TinyhandException">The text is not valid.</exception>
    /// <exception cref="OverflowException">The text is longer than <see cref="MaxTinyhandLength"/>.</exception>
    public static void LoadFile(string? culture, string tinyhandPath, bool reset = false)
    {
        using (var fs = File.OpenRead(tinyhandPath))
        {
            using (lockObject.EnterScope())
            {
                Load(culture, fs, reset);
            }
        }
    }

    /// <summary>
    /// Loads strings from UTF-8 text in a stream. The stream stays open.
    /// </summary>
    /// <param name="culture">The name of the culture, such as <c>en-US</c>. <c>en</c> and <c>ja</c> are the same as <c>en-US</c> and <c>ja-JP</c>.</param>
    /// <param name="stream">The stream. It is read from the current position to the end.</param>
    /// <param name="reset"><see langword="true"/> to remove the existing strings of the culture first; <see langword="false"/> to add new strings. Existing strings are not replaced.</param>
    /// <exception cref="TinyhandException">The text is not valid.</exception>
    /// <exception cref="OverflowException">The text is longer than <see cref="MaxTinyhandLength"/>.</exception>
    public static void LoadStream(string culture, Stream stream, bool reset = false)
    {
        using (lockObject.EnterScope())
        {
            Load(culture, stream, reset);
        }
    }

#if !NETFX_CORE
    /// <summary>
    /// Loads strings from an embedded resource (<c>EmbeddedResource</c>) of an assembly.
    /// </summary>
    /// <param name="culture">The name of the culture, such as <c>en-US</c>, or null for the default culture. <c>en</c> and <c>ja</c> are the same as <c>en-US</c> and <c>ja-JP</c>.</param>
    /// <param name="assembly">The assembly.</param>
    /// <param name="name">The name of the resource without the name of the assembly, such as <c>Resources.strings-en.tinyhand</c>. The resource must have the full name <c>AssemblyName.name</c>, which is the default if the root namespace of the project is the name of the assembly.</param>
    /// <param name="reset"><see langword="true"/> to remove the existing strings of the culture first; <see langword="false"/> to add new strings. Existing strings are not replaced.</param>
    /// <exception cref="System.IO.FileNotFoundException">The resource does not exist.</exception>
    /// <exception cref="TinyhandException">The text is not valid.</exception>
    /// <exception cref="OverflowException">The text is longer than <see cref="MaxTinyhandLength"/>.</exception>
    public static void LoadAssembly(string? culture, System.Reflection.Assembly assembly, string name, bool reset = false)
    {
        var resourceName = assembly.GetName().Name + "." + name;
        using (var stream = assembly.GetManifestResourceStream(resourceName))
        {
            if (stream == null)
            {
                throw new FileNotFoundException($"The embedded resource '{resourceName}' was not found.", resourceName);
            }

            using (lockObject.EnterScope())
            {
                Load(culture, stream, reset);
            }
        }
    }
#endif

    private static void Load(string? culture, Stream stream, bool reset)
    {
        var element = ParseStream(stream);

        culture = NormalizeCultureName(culture ?? defaultCultureName);
        if (!reset && cultureTable.TryGetValue(culture, out var table))
        {// Add to the existing strings.
            LoadElement(table, string.Empty, element);
            return;
        }

        // The table is published after it is filled: a reader sees either the previous strings or the new ones.
        table = new();
        LoadElement(table, string.Empty, element);
        cultureTable.AddOrUpdate(culture, table);

        if (culture == currentCultureName)
        {
            Volatile.Write(ref currentCultureTable, table);
        }

        if (culture == defaultCultureName)
        {
            Volatile.Write(ref defaultCultureTable, table);
        }
    }

    private static Group ParseStream(Stream stream)
    {
        if (stream.CanSeek)
        {
            ThrowIfTooLong(stream.Length - stream.Position);
            return (Group)TinyhandParser.Parse(stream); // The result is always a group.
        }

        using var sequence = new Arc.IO.ByteSequence();
        long length = 0;
        int read;
        while ((read = stream.Read(sequence.GetSpan(4096))) != 0)
        {
            sequence.Advance(read);
            length += read;
            ThrowIfTooLong(length);
        }

        return (Group)TinyhandParser.Parse(sequence.ToReadOnlySpan());
    }

    private static void ThrowIfTooLong(long length)
    {
        if (length > MaxTinyhandLength)
        {
            throw new OverflowException($"The maximum length of the localized strings is {MaxTinyhandLength} bytes.");
        }
    }

    // A culture has a single table regardless of how its name is written ("ja", "JA" and "ja-jp" are "ja-JP").
    private static string NormalizeCultureName(string name)
    {
        name = ShortNameToCultureName(name);
        return GetCultureInfo(name) is { } cultureInfo ? ShortNameToCultureName(cultureInfo.Name) : name;
    }

    // Returns null if the name is unknown. This includes every name in the globalization-invariant mode.
    private static CultureInfo? GetCultureInfo(string name)
    {
        try
        {
            return new CultureInfo(name);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private static void LoadElement(UInt64Hashtable<string> table, string groupName, Group group)
    {
        foreach (var x in group)
        {
            if (x is Assignment assignment)
            {
                if (assignment.LeftElement is IdentifierValue valueIdentifier)
                {// Identifier = ?
                    string identifier;
                    if (string.IsNullOrEmpty(groupName))
                    {
                        identifier = valueIdentifier.Utf16;
                    }
                    else
                    {
                        identifier = groupName + "." + valueIdentifier.Utf16;
                    }

                    if (assignment.RightElement is StringValue valueString)
                    {// Identifier = "String"
                        if (valueString.Utf16.Length <= MaxStringLength)
                        {
                            table.TryAdd(IdentifierToHash(identifier), valueString.Utf16);
                        }
                    }
                    else if (assignment.RightElement is Group subgroup)
                    {
                        LoadElement(table, identifier, subgroup);
                    }
                }
            }
        }
    }

    private static string GetInternal(ulong hash, string alternative)
        => TryGet(hash, out var result) ? result : alternative;

    private static Lock lockObject = new();
    private static UInt64Hashtable<string> currentCultureTable; // Current culture data (name to string).
    private static UInt64Hashtable<string> defaultCultureTable; // Default culture data (name to string).
    private static Utf16Hashtable<UInt64Hashtable<string>> cultureTable; // Culture and data (culture to Utf16Hashtable<string>).
    private static string defaultCultureName; // Default culture
    private static string currentCultureName; // Current culture
    private static CultureInfo currentCultureInfo;
}
