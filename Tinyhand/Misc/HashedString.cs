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
/// Stores and retrieves localized strings by their identifier hashes.
/// </summary>
public static class HashedString
{
    public const int MaxKeyLength = 256; // The maximum length of a key.
    public const int MaxStringLength = 16 * 1024; // The maximum length of a string.
    public const int MaxTinyhandLength = 4 * 1024 * 1024; // The maximum length of tinyhand file.

    /// <summary>
    /// Get a string that matches the value of enum.
    /// </summary>
    /// <typeparam name="T">The type of enum.</typeparam>
    /// <param name="enumValue">The enum value.</param>
    /// <returns>The matched string. If no string is found, the return value is the error message.</returns>
    public static string FromEnum<T>(T enumValue)
        where T : Enum
    {
        Span<char> identifier = stackalloc char[MaxKeyLength];
        return identifier.TryWrite($"{typeof(T).Name}.{enumValue}", out var written)
            ? GetInternal(Arc.Crypto.FarmHash.Hash64(identifier.Slice(0, written)), NotFoundMessage)
            : GetOrAlternative($"{typeof(T).Name}.{enumValue.ToString()}", NotFoundMessage);
    }

    public static ulong IdentifierToHash(string identifier) => Arc.Crypto.FarmHash.Hash64(identifier);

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

    public static string NotFoundMessage { get; set; } = "No KeyString"; // Error message.

    /// <summary>
    /// Gets the current culture. This is <see cref="CultureInfo.InvariantCulture"/> if the runtime does not know the culture, as in the globalization-invariant mode.
    /// </summary>
    public static CultureInfo CurrentCulture => currentCultureInfo;

    /// <summary>
    /// Gets the name of the current culture.
    /// </summary>
    /// <returns>The name of the current culture.</returns>
    public static string CurrentCultureName => currentCultureName;

    /// <summary>
    /// Tries to get the string value associated with the specified identifier.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    /// <param name="result">When this method returns, contains the string value associated with the specified hash, if the hash is found; otherwise, null.</param>
    /// <returns>true if the hash is found in the current culture table or the default culture table; otherwise, false.</returns>
    public static bool TryGet(string identifier, [MaybeNullWhen(false)] out string result)
        => TryGet(IdentifierToHash(identifier), out result);

    /// <summary>
    /// Tries to get the string value associated with the specified hash.
    /// </summary>
    /// <param name="hash">The hash value.</param>
    /// <param name="result">When this method returns, contains the string value associated with the specified hash, if the hash is found; otherwise, null.</param>
    /// <returns>true if the hash is found in the current culture table or the default culture table; otherwise, false.</returns>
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
    /// Get a string that matches the hash.<br/>
    /// Current culture -> Default culture -> Error message, if not found.
    /// </summary>
    /// <param name="hash"><see cref="ulong"/> hash.</param>
    /// <returns>Returns a string. If no string is found, the return value is the error message.</returns>
    public static string Get(ulong hash) => GetInternal(hash, NotFoundMessage);

    /// <summary>
    /// Get(hash) + <see cref="string.Format(string, object)"/>.
    /// </summary>
    /// <param name="hash"><see cref="ulong"/> hash.</param>
    /// <param name="arg0">The object to format.</param>
    /// <returns>Returns a string. If no string is found, the return value is the error message.</returns>
    public static string Get(ulong hash, object arg0) => string.Format(GetInternal(hash, NotFoundMessage), arg0);

    /// <summary>
    /// Get(hash) + <see cref="string.Format(string, object)"/>.
    /// </summary>
    /// <param name="hash"><see cref="ulong"/> hash.</param>
    /// <param name="arg0">The object to format.</param>
    /// <param name="arg1">The second object to format.</param>
    /// <returns>Returns a string. If no string is found, the return value is the error message.</returns>
    public static string Get(ulong hash, object arg0, object arg1) => string.Format(GetInternal(hash, NotFoundMessage), arg0, arg1);

    /// <summary>
    /// Get(hash) + <see cref="string.Format(string, object)"/>.
    /// </summary>
    /// <param name="hash"><see cref="ulong"/> hash.</param>
    /// <param name="arg0">The object to format.</param>
    /// <param name="arg1">The second object to format.</param>
    /// <param name="arg2">The third object to format.</param>
    /// <returns>Returns a string. If no string is found, the return value is the error message.</returns>
    public static string Get(ulong hash, object arg0, object arg1, object arg2) => string.Format(GetInternal(hash, NotFoundMessage), arg0, arg1, arg2);

    /// <summary>
    /// Get a string that matches the identifier.<br/>
    /// Current culture -> Default culture -> <see cref="string.Empty"/>, if not found.
    /// </summary>
    /// <param name="hash"><see cref="ulong"/> hash.</param>
    /// <returns>Returns a string. If no string is found, the return value is <see cref="string.Empty"/>.</returns>
    public static string GetOrEmpty(ulong hash) => GetInternal(hash, string.Empty);

    /// <summary>
    /// Get a string that matches the identifier.<br/>
    /// Current culture -> Default culture -> The alternative string, if not found.
    /// </summary>
    /// <param name="hash"><see cref="ulong"/> hash.</param>
    /// <param name="alternative">The alternative string.</param>
    /// <returns>Returns a string. If no string is found, the return value is the alternative string.</returns>
    public static string GetOrAlternative(ulong hash, string alternative) => GetInternal(hash, alternative);

    /// <summary>
    /// Get a string that matches the identifier.<br/>
    /// Current culture -> Default culture -> Error message, if not found.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    /// <returns>Returns a string. If no string is found, the return value is the error message.</returns>
    public static string Get(string identifier) => GetInternal(IdentifierToHash(identifier), NotFoundMessage);

    /// <summary>
    /// Get a string that matches the identifier.<br/>
    /// Current culture -> Default culture -> the identifier itself, if not found.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    /// <returns>Returns a string. If no string is found, the return value is the identifier itself.</returns>
    public static string GetOrIdentifier(string identifier) => GetInternal(IdentifierToHash(identifier), identifier ?? string.Empty);

    /// <summary>
    /// Get a string that matches the identifier.<br/>
    /// Current culture -> Default culture -> <see cref="string.Empty"/>, if not found.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    /// <returns>Returns a string. If no string is found, the return value is <see cref="string.Empty"/>.</returns>
    public static string GetOrEmpty(string identifier) => GetInternal(IdentifierToHash(identifier), string.Empty);

    /// <summary>
    /// Get a string that matches the identifier.<br/>
    /// Current culture -> Default culture -> The alternative string, if not found.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    /// <param name="alternative">The alternative string.</param>
    /// <returns>Returns a string. If no string is found, the return value is the alternative string.</returns>
    public static string GetOrAlternative(string identifier, string alternative) => GetInternal(IdentifierToHash(identifier), alternative);

    /// <summary>
    /// Set the default culture.
    /// </summary>
    /// <param name="cultureName">The name of the default culture.</param>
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
    /// Change the current culture.
    /// </summary>
    /// <param name="cultureName">The culture name.</param>
    /// <returns><see langword="true" /> if the culture change was successfully done.<br/>
    /// <see langword="false" /> if no strings have been loaded for the culture.</returns>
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
    /// Load key/string data from a tinyhand file.
    /// </summary>
    /// <param name="culture">The target culture (null for default culture).</param>
    /// <param name="tinyhandPath">The path of the tinyhand file.</param>
    /// <param name="reset"><see langword="true"/> to reset key/string data before loading.</param>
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
    /// Load key/string data from a stream.
    /// </summary>
    /// <param name="culture">The target culture.</param>
    /// <param name="stream">Stream.</param>
    /// <param name="reset"><see langword="true"/> to reset key/string data before loading.</param>
    public static void LoadStream(string culture, Stream stream, bool reset = false)
    {
        using (lockObject.EnterScope())
        {
            Load(culture, stream, reset);
        }
    }

#if !NETFX_CORE
    /// <summary>
    /// Loads localized strings from an embedded Tinyhand resource.
    /// </summary>
    /// <param name="culture">The target culture (null for default culture).</param>
    /// <param name="assembly">The assembly.</param>
    /// <param name="name">The resource name.</param>
    /// <param name="reset"><see langword="true"/> to reset key/string data before loading.</param>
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

    private static Element ParseStream(Stream stream)
    {
        if (stream.CanSeek)
        {
            ThrowIfTooLong(stream.Length - stream.Position);
            return TinyhandParser.Parse(stream);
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

        return TinyhandParser.Parse(sequence.ToReadOnlySpan());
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

    private static void LoadElement(UInt64Hashtable<string> table, string groupName, Element element)
    {
        if (element is not Group group)
        {
            return;
        }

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
