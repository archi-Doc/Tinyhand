// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using Arc;
using Arc.Collections;
using Arc.IO;
using Tinyhand.IO;
using Tinyhand.Tree;

#pragma warning disable SA1618 // Generic type parameters should be documented

namespace Tinyhand;

/// <content>
/// Provides UTF-8 and UTF-16 text serialization and syntax-tree deserialization.
/// </content>
public static partial class TinyhandSerializer
{
    /// <summary>
    /// Serializes an object to UTF-8 text by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="value">The object to serialize. Do not write null: reading its text causes an exception, or gives an object with default values.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The UTF-8 text without a byte order mark.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    public static byte[] SerializeObjectToUtf8<T>(T value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? TinyhandSerializerOptions.ConvertToString;

        // The binary is written to the second thread-static buffer and the text to the first one: no intermediate array.
        var binaryWriter = TinyhandWriter.CreateFromThreadStaticBuffer2();
        try
        {
            SerializeObjectWithoutCompression(ref binaryWriter, value, options);
            var writer = TinyhandRawWriter.CreateFromThreadStaticBuffer();
            try
            {
                ConvertToUtf8<T>(ref binaryWriter, ref writer, options);
                return writer.FlushAndGetArray();
            }
            finally
            {
                writer.Dispose();
            }
        }
        finally
        {
            binaryWriter.Dispose();
        }
    }

    /// <summary>
    /// Serializes an object to UTF-8 text in pooled memory by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="value">The object to serialize. Do not write null: reading its text causes an exception, or gives an object with default values.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The UTF-8 text without a byte order mark. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    public static BytePool.RentedMemory SerializeObjectToUtf8RentMemory<T>(T value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? TinyhandSerializerOptions.ConvertToString;

        var binaryWriter = TinyhandWriter.CreateFromThreadStaticBuffer2();
        try
        {
            SerializeObjectWithoutCompression(ref binaryWriter, value, options);
            var writer = TinyhandRawWriter.CreateFromBytePool();
            try
            {
                ConvertToUtf8<T>(ref binaryWriter, ref writer, options);
                return writer.FlushAndGetRentMemory();
            }
            finally
            {
                writer.Dispose();
            }
        }
        finally
        {
            binaryWriter.Dispose();
        }
    }

    /// <summary>
    /// Deserializes an object from UTF-8 text by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="utf8">The UTF-8 text. A byte order mark is ignored.</param>
    /// <param name="options">The options that were used to write the text, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The object. Empty text gives an object with default values, but causes an exception with <see cref="TinyhandSerializerOptions.ConvertToStrictString"/>.</returns>
    /// <exception cref="TinyhandException">The text is not valid, or has a value of a wrong type. The message, or the message of <see cref="Exception.InnerException"/>, contains the line and the byte position in most cases.</exception>
    public static T? DeserializeObjectFromUtf8<T>(ReadOnlySpan<byte> utf8, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        var value = default(T);
        DeserializeObjectFromUtf8(utf8, ref value, options);
        return value;
    }

    /// <summary>
    /// Deserializes UTF-8 text into an existing object by calling its generated code directly.
    /// </summary>
    /// <typeparam name="T">A type with a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="utf8">The UTF-8 text. A byte order mark is ignored.</param>
    /// <param name="value">The object to update. If it is null, a new object is created.</param>
    /// <param name="options">The options that were used to write the text, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <exception cref="TinyhandException">The text is not valid, or has a value of a wrong type. The message, or the message of <see cref="Exception.InnerException"/>, contains the line and the byte position in most cases.</exception>
    /// <remarks>
    /// <c>null</c> in the text keeps the current value of a member. Dictionaries and sets are cleared and filled again. Arrays, lists, and other collections are replaced by new instances.<br/>
    /// A member that is missing in the text also keeps its value if it has an integer key. If it has a string key, it can be reset to its initializer, or be replaced by a new instance.
    /// For text, the members of a type with <see cref="TinyhandObjectAttribute.AddAlternateKey"/> have string keys.<br/>
    /// See <see cref="DeserializeObject{T}(ReadOnlySpan{byte}, ref T)"/> for the exact rules, for members that are objects, and for members that are not serialized.
    /// </remarks>
    public static void DeserializeObjectFromUtf8<T>(ReadOnlySpan<byte> utf8, scoped ref T? value, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>
    {
        options = options ?? TinyhandSerializerOptions.ConvertToString;
        var omitTopLevelBracket = OmitTopLevelBracket<T>(options);

        var buffer = TinyhandTreeConverter.BinaryBuffer.Acquire();
        try
        {
            TinyhandTreeConverter.FromUtf8ToBinary(utf8, omitTopLevelBracket, ref buffer, options.Security.Limits.MaximumInputBytes);
            TinyhandReader.DeserializationBudget budget = default;
            scoped TinyhandReader reader = new(buffer.Span);

            try
            {
                reader.ApplySecurity(options.Security, ref budget);
                T.Deserialize(ref reader, ref value, options);
            }
            catch (TinyhandUnexpectedCodeException invalidCode)
            {// Invalid code
                throw CreateUnexpectedCodeException<T>(utf8, reader.Consumed, omitTopLevelBracket, invalidCode);
            }
            catch (Exception ex)
            {
                throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
            }

            if (!reader.End)
            {
                ThrowIfSeveralValues(utf8, buffer.Span);
            }
        }
        finally
        {
            buffer.Release();
        }
    }

    /// <summary>
    /// Serializes a value to UTF-8 text and writes the text to a buffer writer.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union.</typeparam>
    /// <param name="bufferWriter">The buffer writer that receives the text.</param>
    /// <param name="value">The value to serialize. Do not write a null object: reading its text causes an exception, or gives an object with default values.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// If serialization fails, for example because the value is nested too deeply for text, the buffer writer can already contain a part of the text. An exception of the buffer writer itself is not wrapped.
    /// </remarks>
    public static void SerializeToUtf8<T>(IBufferWriter<byte> bufferWriter, T value, TinyhandSerializerOptions? options = null)
    {
        options = options ?? TinyhandSerializerOptions.ConvertToString;

        // Slow
        // TinyhandTreeConverter.FromBinaryToElement(binary, out var element, options);
        // TinyhandComposer.Compose(writer, element, options.Compose);

        var binaryWriter = TinyhandWriter.CreateFromThreadStaticBuffer2();
        try
        {
            SerializeWithoutCompression(ref binaryWriter, value, options);
            var writer = new TinyhandRawWriter(bufferWriter);
            try
            {
                ConvertToUtf8<T>(ref binaryWriter, ref writer, options);
                writer.Flush(); // Commit the last segment to the buffer writer.
            }
            finally
            {
                writer.Dispose();
            }
        }
        finally
        {
            binaryWriter.Dispose();
        }
    }

    /// <summary>
    /// Serializes a value to UTF-8 text, for example to save it to a file.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union.</typeparam>
    /// <param name="value">The value to serialize. Do not write a null object: reading its text causes an exception, or gives an object with default values.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The UTF-8 text without a byte order mark.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// See <see cref="SerializeToString{T}(T, TinyhandSerializerOptions)"/> for the options.
    /// </remarks>
    public static byte[] SerializeToUtf8<T>(T value, TinyhandSerializerOptions? options = null)
    {
        options = options ?? TinyhandSerializerOptions.ConvertToString;

        // Slow
        // TinyhandTreeConverter.FromBinaryToElement(binary, out var element, options);
        // return TinyhandComposer.Compose(element, options.Compose);

        // The binary is written to the second thread-static buffer and the text to the first one: no intermediate array.
        var binaryWriter = TinyhandWriter.CreateFromThreadStaticBuffer2();
        try
        {
            SerializeWithoutCompression(ref binaryWriter, value, options);
            var writer = TinyhandRawWriter.CreateFromThreadStaticBuffer();
            try
            {
                ConvertToUtf8<T>(ref binaryWriter, ref writer, options);
                return writer.FlushAndGetArray();
            }
            finally
            {
                writer.Dispose();
            }
        }
        finally
        {
            binaryWriter.Dispose();
        }
    }

    /// <summary>
    /// Serializes a value to text.
    /// </summary>
    /// <typeparam name="T">The type of the value. Use the interface or abstract class for a union.</typeparam>
    /// <param name="value">The value to serialize. Do not write a null object: reading its text causes an exception, or gives an object with default values.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The text.</returns>
    /// <exception cref="TinyhandException">Serialization failed. <see cref="Exception.InnerException"/> is the cause.</exception>
    /// <remarks>
    /// <see cref="TinyhandSerializerOptions.ConvertToString"/> writes line breaks and indentation, and <see cref="TinyhandSerializerOptions.ConvertToSimpleString"/> writes one line.
    /// Both omit the braces around the whole text for types with a <see cref="TinyhandObjectAttribute"/>, unless the type implements <see cref="ITinyhandSerializable{T}"/> itself. <see cref="TinyhandSerializerOptions.ConvertToStrictString"/> writes one line with these braces.<br/>
    /// Members with string keys are written as <c>Name="value"</c>, or as <c>"Name"="value"</c> with <see cref="TinyhandSerializerOptions.ConvertToSimpleString"/>. Members with integer keys are written as values without names,
    /// unless <see cref="TinyhandObjectAttribute.AddAlternateKey"/> is set.<br/>
    /// Text can have up to 48 nested groups. Deeper values cause an exception with <see cref="TinyhandSerializerOptions.ConvertToString"/>.
    /// The other options write them, but the text cannot be read.
    /// </remarks>
    /// <example>
    /// <code>
    /// string text = TinyhandSerializer.SerializeToString(settings);
    /// // Host="example.com"
    /// // Port=8080
    /// Settings? copy = TinyhandSerializer.DeserializeFromString&lt;Settings&gt;(text);
    /// </code>
    /// </example>
    public static string SerializeToString<T>(T value, TinyhandSerializerOptions? options = null)
    {
        options = options ?? TinyhandSerializerOptions.ConvertToString;

        // The string is decoded from the thread-static buffer: no intermediate array.
        var binaryWriter = TinyhandWriter.CreateFromThreadStaticBuffer2();
        try
        {
            SerializeWithoutCompression(ref binaryWriter, value, options);
            var writer = TinyhandRawWriter.CreateFromThreadStaticBuffer();
            try
            {
                ConvertToUtf8<T>(ref binaryWriter, ref writer, options);
                writer.FlushAndGetReadOnlySpan(out var utf8, out _);
                if (Ascii.IsValid(utf8))
                {
                    // One UTF-16 character per byte. Decode directly into the result.
                    return string.Create(utf8.Length, utf8, static (chars, bytes) => Ascii.ToUtf16(bytes, chars, out _));
                }

                return TinyhandHelper.GetTextFromUtf8(utf8);
            }
            finally
            {
                writer.Dispose();
            }
        }
        finally
        {
            binaryWriter.Dispose();
        }
    }

    /// <summary>
    /// Deserializes a value from UTF-8 text, such as the content of a file.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="utf8">The UTF-8 text. A byte order mark is ignored.</param>
    /// <param name="options">The options that were used to write the text, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value. Empty text gives an object with default values if the type is a class or struct with a <see cref="TinyhandObjectAttribute"/>. Other types, and <see cref="TinyhandSerializerOptions.ConvertToStrictString"/>, cause an exception.</returns>
    /// <exception cref="TinyhandException">The text is not valid, or has a value of a wrong type. The message, or the message of <see cref="Exception.InnerException"/>, contains the line and the byte position in most cases.</exception>
    /// <remarks>
    /// See <see cref="DeserializeFromString{T}(ReadOnlySpan{char}, TinyhandSerializerOptions)"/> for the rules and for mistakes that are not reported.
    /// </remarks>
    public static T? DeserializeFromUtf8<T>(ReadOnlySpan<byte> utf8, TinyhandSerializerOptions? options = null)
    {
        options = options ?? TinyhandSerializerOptions.ConvertToString;
        var omitTopLevelBracket = OmitTopLevelBracket<T>(options);

        // Slow
        // var element = TinyhandParser.Parse(utf8, TinyhandParserOptions.TextSerialization);
        // return DeserializeFromElement<T>(element, options, cancellationToken);

        var buffer = TinyhandTreeConverter.BinaryBuffer.Acquire();
        try
        {
            TinyhandTreeConverter.FromUtf8ToBinary(utf8, omitTopLevelBracket, ref buffer, options.Security.Limits.MaximumInputBytes);
            TinyhandReader.DeserializationBudget budget = default;
            scoped TinyhandReader reader = new(buffer.Span);
            T? value;

            try
            {
                reader.ApplySecurity(options.Security, ref budget);
                value = options.Resolver.GetFormatter<T>().Deserialize(ref reader, options);
            }
            catch (TinyhandUnexpectedCodeException invalidCode)
            {// Invalid code
                throw CreateUnexpectedCodeException<T>(utf8, reader.Consumed, omitTopLevelBracket, invalidCode);
            }
            catch (Exception ex)
            {
                throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
            }

            if (!reader.End)
            {
                ThrowIfSeveralValues(utf8, buffer.Span);
            }

            return value;
        }
        finally
        {
            buffer.Release();
        }
    }

    /// <summary>
    /// Deserializes a value from a syntax tree. See <see cref="TinyhandParser"/>.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="element">The root of the tree, or a part of it.</param>
    /// <param name="options">The options, or null to use <see cref="DefaultOptions"/>. Types with <see cref="TinyhandObjectAttribute.AddAlternateKey"/> need <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value, or null if the element is a null value.</returns>
    /// <exception cref="TinyhandException">The tree cannot be converted, or has a value of a wrong type.</exception>
    public static T? DeserializeFromElement<T>(Element element, TinyhandSerializerOptions? options = null)
    {
        options = options ?? DefaultOptions;
        TinyhandTreeConverter.FromElementToBinary(element, out var binary, options);

        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(binary);
        try
        {
            reader.ApplySecurity(options.Security, ref budget);
            return options.Resolver.GetFormatter<T>().Deserialize(ref reader, options);
        }
        catch (TinyhandUnexpectedCodeException invalidCode)
        {// Invalid code
            var position = reader.Consumed;

            // Get the Element from which the exception was thrown.
            var e = TinyhandTreeConverter.GetElementFromPosition(element, position, options);
            TinyhandException? ex = invalidCode;

            if (e != null)
            {
                ex = new TinyhandException($"Unexpected element type, expected: {invalidCode.ExpectedType.ToString()} actual: {invalidCode.ActualType.ToString()} (Line:{e.LineNumber} BytePosition:{e.BytePositionInLine})");
            }

            throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
        }
    }

    /// <summary>
    /// Deserializes a value from UTF-8 text, such as the content of a file.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="utf8">The UTF-8 text. A byte order mark is ignored.</param>
    /// <param name="options">The options that were used to write the text, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value. Empty text gives an object with default values if the type is a class or struct with a <see cref="TinyhandObjectAttribute"/>. Other types, and <see cref="TinyhandSerializerOptions.ConvertToStrictString"/>, cause an exception.</returns>
    /// <exception cref="TinyhandException">The text is not valid, or has a value of a wrong type. The message, or the message of <see cref="Exception.InnerException"/>, contains the line and the byte position in most cases.</exception>
    /// <remarks>
    /// See <see cref="DeserializeFromString{T}(ReadOnlySpan{char}, TinyhandSerializerOptions)"/> for the rules and for mistakes that are not reported.
    /// </remarks>
    public static T? DeserializeFromUtf8<T>(byte[] utf8, TinyhandSerializerOptions? options = null) => DeserializeFromUtf8<T>(utf8.AsSpan(), options);

    /// <summary>
    /// Deserializes a value from UTF-8 text, such as the content of a file.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="utf8">The UTF-8 text. A byte order mark is ignored.</param>
    /// <param name="options">The options that were used to write the text, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value. Empty text gives an object with default values if the type is a class or struct with a <see cref="TinyhandObjectAttribute"/>. Other types, and <see cref="TinyhandSerializerOptions.ConvertToStrictString"/>, cause an exception.</returns>
    /// <exception cref="TinyhandException">The text is not valid, or has a value of a wrong type. The message, or the message of <see cref="Exception.InnerException"/>, contains the line and the byte position in most cases.</exception>
    /// <remarks>
    /// See <see cref="DeserializeFromString{T}(ReadOnlySpan{char}, TinyhandSerializerOptions)"/> for the rules and for mistakes that are not reported.
    /// </remarks>
    public static T? DeserializeFromUtf8<T>(ReadOnlyMemory<byte> utf8, TinyhandSerializerOptions? options = null) => DeserializeFromUtf8<T>(utf8.Span, options);

    /// <summary>
    /// Deserializes a value from text, and returns the default value if the text is not valid.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="utf16">The text.</param>
    /// <param name="options">The options that were used to write the text, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value, or the default value of <typeparamref name="T"/> if an error occurred.</returns>
    public static T? DeserializeFromStringOrDefault<T>(ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options = null)
    {
        try
        {
            return DeserializeFromString<T>(utf16, options);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Converts text in either format of a type that has its own string format: text in braces is deserialized, and other text is parsed with <c>T.TryParse</c>.
    /// </summary>
    /// <typeparam name="T">A type that implements <see cref="IStringConvertible{T}"/> and has a <see cref="TinyhandObjectAttribute"/>.</typeparam>
    /// <param name="utf16">The text.</param>
    /// <param name="options">The options for text in braces, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value, or the default value of <typeparamref name="T"/> if the text is not valid. Characters that <c>T.TryParse</c> does not read are ignored, so extra text at the end is not reported.</returns>
    public static T? ParseOrDeserializeFromStringOrDefault<T>(ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options = null)
        where T : ITinyhandSerializable<T>, IStringConvertible<T>
    {
        TryParseOrDeserializeFromString<T>(utf16, out var value, options);
        return value;
    }

    /// <summary>
    /// Deserializes a value from text.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="utf16">The text.</param>
    /// <param name="options">The options that were used to write the text, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns>The value. Empty text gives an object with default values if the type is a class or struct with a <see cref="TinyhandObjectAttribute"/>. Other types, and <see cref="TinyhandSerializerOptions.ConvertToStrictString"/>, cause an exception.</returns>
    /// <exception cref="TinyhandException">The text is not valid, or has a value of a wrong type. The message, or the message of <see cref="Exception.InnerException"/>, contains the line and the byte position in most cases.</exception>
    /// <remarks>
    /// Missing members keep the values of their initializers, except objects that are not reused (see <see cref="ReuseAttribute"/>).
    /// In a struct, they can have the default values of their types instead, because the constructor is not called.<br/>
    /// If a group contains a <c>=</c>, every item in it must be <c>name = value</c>, and text after the value is rejected.<br/>
    /// These mistakes are not reported: unknown names are ignored, duplicate names are accepted (see <see cref="TinyhandSecurity.RejectDuplicateKeys"/>), extra values of a type with integer keys are ignored,
    /// and unknown enum names are read as 0 (see <see cref="TinyhandObjectAttribute.EnumAsString"/> and <see cref="TinyhandSecurity.ValidateStringValues"/>).<br/>
    /// The braces around the whole text are omitted for types with a <see cref="TinyhandObjectAttribute"/>: use <c>Port=80</c>, not <c>{ Port=80 }</c>. Other types need them, such as <c>{1, 2, 3}</c>.
    /// Text that was written with <see cref="TinyhandSerializerOptions.ConvertToStrictString"/> must be read with the same options.
    /// </remarks>
    public static T? DeserializeFromString<T>(ReadOnlySpan<char> utf16, TinyhandSerializerOptions? options = null)
    {
        const int MaxSizeWithoutCounting = 1024 * 1024;
        const int StackBufferSize = 768;

        if (utf16.Length <= StackBufferSize / TinyhandConstants.MaxExpansionFactorWhileTranscoding)
        {// Very short text does not need the pool.
            Span<byte> stackBuffer = stackalloc byte[StackBufferSize];
            var written = 0;
            try
            {
                if (Ascii.FromUtf16(utf16, stackBuffer, out written) != OperationStatus.Done)
                {// Other characters, or an unpaired surrogate.
                    written = stackBuffer.Length; // Everything is cleared if an exception is thrown.
                    written = TinyhandHelper.GetUtf8FromText(utf16, stackBuffer);
                }

                return DeserializeFromUtf8<T>(stackBuffer.Slice(0, written), options);
            }
            finally
            {
                stackBuffer.Slice(0, written).Clear();
            }
        }

        // Short text uses the maximum size; the bytes of longer text are counted to avoid renting far more than necessary.
        var maximumByteCount = utf16.Length <= (MaxSizeWithoutCounting / TinyhandConstants.MaxExpansionFactorWhileTranscoding)
            ? utf16.Length * TinyhandConstants.MaxExpansionFactorWhileTranscoding
            : TinyhandHelper.GetUtf8ByteCount(utf16);
        var tempArray = ArrayPool<byte>.Shared.Rent(maximumByteCount);
        Span<byte> utf8 = tempArray;

        try
        {
            int actualByteCount = TinyhandHelper.GetUtf8FromText(utf16, utf8);
            utf8 = utf8.Slice(0, actualByteCount);
            return DeserializeFromUtf8<T>(utf8, options);
        }
        finally
        {
            utf8.Clear();
            ArrayPool<byte>.Shared.Return(tempArray);
        }
    }

    /// <summary>
    /// Deserializes text in braces, and parses other text with the parser of the type.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="utf16">The string (UTF-16) to parse or deserialize.</param>
    /// <param name="value">The value, or the value that the parser provided if the text is not valid.</param>
    /// <param name="options">The options, or <see langword="null"/> to use <see cref="TinyhandSerializerOptions.ConvertToString"/>.</param>
    /// <returns><see langword="true"/> if the text is valid.</returns>
    internal static bool TryParseOrDeserializeFromString<T>(ReadOnlySpan<char> utf16, out T? value, TinyhandSerializerOptions? options)
        where T : ITinyhandSerializable<T>, IStringConvertible<T>
    {
        if (utf16.Length >= 2 &&
            utf16[0] == TinyhandConstants.OpenBraceChar &&
            utf16[^1] == TinyhandConstants.CloseBraceChar)
        {// {Text}
            try
            {
                options ??= TinyhandSerializerOptions.ConvertToString;
                if (OmitTopLevelBracket<T>(options))
                {
                    try
                    {// The ordinary reader adds the omitted outer array/map itself.
                        value = DeserializeFromString<T>(utf16.Slice(1, utf16.Length - 2), options);
                        return true;
                    }
                    catch (TinyhandException)
                    {// White space after the opening brace is not an indentation if the braces are a part of the text.
                        options = options with { Compose = TinyhandComposeOption.Strict };
                    }
                }

                value = DeserializeFromString<T>(utf16, options);
                return true;
            }
            catch
            {
                value = default;
                return false;
            }
        }
        else
        {// text
            return T.TryParse(utf16, out value, out _);
        }
    }

    /// <summary>
    /// Serializes a value as the source of its text. The compression flag is ignored because the binary would be decompressed again.
    /// </summary>
    private static void SerializeWithoutCompression<T>(ref TinyhandWriter writer, T value, TinyhandSerializerOptions options)
    {
        try
        {
            options.Resolver.GetFormatter<T>().Serialize(ref writer, value, options);
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
        }
    }

    /// <summary>
    /// Serializes a Tinyhand object as the source of its text. The compression flag is ignored because the binary would be decompressed again.
    /// </summary>
    private static void SerializeObjectWithoutCompression<T>(ref TinyhandWriter writer, T value, TinyhandSerializerOptions options)
        where T : ITinyhandSerializable<T>
    {
        try
        {
            SerializeObject(ref writer, value, options);
        }
        catch (Exception ex)
        {
            throw new TinyhandException($"Failed to serialize {typeof(T).FullName} value.", ex);
        }
    }

    /// <summary>
    /// Converts the binary that was just serialized to text. The input limits of <see cref="TinyhandTreeConverter.FromBinaryToUtf8"/> are not applied
    /// because the binary is not external data.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ConvertToUtf8<T>(ref TinyhandWriter binaryWriter, ref TinyhandRawWriter writer, TinyhandSerializerOptions options)
    {
        binaryWriter.FlushAndGetReadOnlySpan(out var binary, out _);
        TinyhandTreeConverter.ConvertAllToUtf8(binary, ref writer, options.Compose, OmitTopLevelBracket<T>(options));
    }

    /// <summary>
    /// Creates the exception for a <see cref="TinyhandUnexpectedCodeException"/>, with the line and byte position of the offending text when available.
    /// </summary>
    private static TinyhandException CreateUnexpectedCodeException<T>(ReadOnlySpan<byte> utf8, int consumed, bool omitTopLevelBracket, TinyhandUnexpectedCodeException invalidCode)
    {
        // The reader has consumed the unexpected code, so the code starts one byte before.
        var position = consumed;
        if (position > 0)
        {
            position--;
        }

        // Get the Line/BytePosition from which the exception was thrown.
        var e = TinyhandTreeConverter.GetTextPositionFromBinaryPosition(utf8, position, omitTopLevelBracket);
        TinyhandException? ex = invalidCode;

        if (e.LineNumber != 0)
        {
            ex = new TinyhandException($"Unexpected element type, expected: {invalidCode.ExpectedType.ToString()} actual: {invalidCode.ActualType.ToString()} (Line:{e.LineNumber} BytePosition:{e.BytePositionInLine})");
        }

        return new TinyhandException($"Failed to deserialize {typeof(T).FullName} value.", ex);
    }

    /// <summary>
    /// Rejects text after the value, such as { 1, 2 }, 3. Otherwise, it would be lost without an error.<br/>
    /// Text in which the braces around the whole text are omitted is always one value.
    /// </summary>
    /// <param name="utf8">The UTF-8 text.</param>
    /// <param name="binary">The binary that has been created from the text.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowIfSeveralValues(ReadOnlySpan<byte> utf8, ReadOnlySpan<byte> binary)
    {
        var reader = new TinyhandReader(binary);
        reader.Skip();
        if (reader.End)
        {// The formatter did not read the whole value.
            return;
        }

        var position = TinyhandTreeConverter.GetTextPositionFromBinaryPosition(utf8, reader.Consumed);
        throw new TinyhandException($"Line: {position.LineNumber}, Byte Position: {position.BytePositionInLine}, The text has more than one value. Check for missing quotation marks or braces.");
    }

    private static bool OmitTopLevelBracket<T>(TinyhandSerializerOptions options)
        => options.Compose != TinyhandComposeOption.Strict && OmitTopLevelBracketCache<T>.CanOmit;

    private static class OmitTopLevelBracketCache<T>
    {
        public static readonly bool CanOmit = false;

        static OmitTopLevelBracketCache()
        {
            CanOmit = typeof(ITinyhandSingleLayoutSerializable).IsAssignableFrom(typeof(T));

            // The following code was removed because creating an object for the check has side effects.
            /*try
            {
                var value = TinyhandSerializer.Reconstruct<T>();
                var reader = new TinyhandReader(TinyhandSerializer.Serialize<T>(value));

                var code = reader.NextCode;
                if (code == MessagePackCode.Map16 || code == MessagePackCode.Map32 ||
                (code >= MessagePackCode.MinFixMap && code <= MessagePackCode.MaxFixMap))
                {// Map
                }
                else if (code == MessagePackCode.Array16 || code == MessagePackCode.Array32 ||
                (code >= MessagePackCode.MinFixArray && code <= MessagePackCode.MaxFixArray))
                {// Array
                }
                else
                {// Other
                    return;
                }

                if (reader.TrySkip() && reader.End)
                {// Single array or map.
                    CanOmit = true;
                }
            }
            catch
            {// Maybe TinyhandUnion
                CanOmit = true;
                return;
            }*/
        }
    }
}
