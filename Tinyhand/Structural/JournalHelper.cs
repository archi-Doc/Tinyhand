// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace Tinyhand.IO;

/// <summary>
/// Applies journals to objects, and provides extension methods that read and write journal records.
/// </summary>
/// <remarks>
/// A journal is a sequence of entries. An entry has a header of 4 bytes, and a record: the length of the record (3 bytes, big-endian), a <see cref="JournalType"/> (1 byte), and the record.<br/>
/// The record of a changed property contains <see cref="JournalRecordType.Key"/> and the key for each level of the tree, and then <see cref="JournalRecordType.Value"/> and the new value.
/// </remarks>
public static class JournalHelper
{
    /// <summary>
    /// Applies the records of a journal to an object, in order.
    /// </summary>
    /// <param name="target">The object, usually with the state at the start of the journal.</param>
    /// <param name="data">The journal.</param>
    /// <returns><see langword="true"/> if all records were applied; <see langword="false"/> if the journal is incomplete, or if a record could not be applied.</returns>
    /// <remarks>
    /// No exception is thrown for a record that cannot be applied, and the following records are still applied. An incomplete entry at the end is ignored. Entries other than <see cref="JournalType.Record"/> are skipped.
    /// </remarks>
    public static bool ReplayJournal(IStructuralObject target, ReadOnlyMemory<byte> data)
    {
        var reader = new TinyhandReader(data.Span);
        var success = true;

        while (reader.Consumed < data.Length)
        {
            if (!reader.TryReadJournalHeader(out var length, out var journalType))
            {
                return false;
            }

            if (length > reader.Remaining)
            {// The journal is truncated. Do not apply a partial record.
                return false;
            }

            var recordReader = reader.CreateSubReader(reader.ReadRaw(length));
            try
            {
                if (journalType == JournalType.Record)
                {
                    if (!target.ProcessJournalRecord(ref recordReader))
                    {// Failure
                        success = false;
                    }
                }
            }
            catch
            {
                success = false;
            }
        }

        return success;
    }

    /// <summary>
    /// Reads the header of a journal entry.
    /// </summary>
    /// <param name="reader">The reader at the start of an entry.</param>
    /// <param name="length">The length of the record after the header, in bytes. It is not checked against the size of the data.</param>
    /// <param name="journalType">The type of the entry.</param>
    /// <returns><see langword="true"/> if the header was read; <see langword="false"/> if fewer than 4 bytes are left.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadJournalHeader(this ref TinyhandReader reader, out int length, out JournalType journalType)
    {
        if (reader.Remaining < 4)
        {
            length = 0;
            journalType = default;
            return false;
        }

        reader.TryRead(out byte b0);
        reader.TryRead(out byte b1);
        reader.TryRead(out byte b2);
        reader.TryRead(out byte code);
        length = (b0 << 16) | (b1 << 8) | b2;
        journalType = (JournalType)code;
        return true;
    }

    /// <summary>
    /// Writes the type of a journal record (1 byte).
    /// </summary>
    /// <param name="writer">The writer of the record.</param>
    /// <param name="journalRecord">The type of the record.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Write(ref this TinyhandWriter writer, JournalRecordType journalRecord)
        => writer.WriteRawUInt8((byte)journalRecord); // Not Write(byte): MessagePack needs two bytes for 128 or more, and the readers take one.

    /// <summary>
    /// Writes <see cref="JournalRecordType.Locator"/>.
    /// </summary>
    /// <param name="writer">The writer of the record.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteLocatorRecord(ref this TinyhandWriter writer)
        => writer.WriteRawUInt8((byte)JournalRecordType.Locator);

    /// <summary>
    /// Writes <see cref="JournalRecordType.Key"/>.
    /// </summary>
    /// <param name="writer">The writer of the record.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteKeyRecord(ref this TinyhandWriter writer)
        => writer.WriteRawUInt8((byte)JournalRecordType.Key);

    /// <summary>
    /// Writes <see cref="JournalRecordType.Value"/>.
    /// </summary>
    /// <param name="writer">The writer of the record.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteValueRecord(ref this TinyhandWriter writer)
        => writer.WriteRawUInt8((byte)JournalRecordType.Value);

    /// <summary>
    /// Reads the type of a journal record (1 byte).
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="journalRecord">The type of the record.</param>
    /// <returns><see langword="true"/> if it was read; <see langword="false"/> at the end of the record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadJournalRecord(ref this TinyhandReader reader, out JournalRecordType journalRecord)
    {
        var result = reader.TryRead(out byte b);
        journalRecord = (JournalRecordType)b;
        return result;
    }

    /*/// <summary>
    /// Attempts to peek at the next journal record in the reader and determines if it should be processed by this object or delegated to descendant objects.<br/>
    /// If the next record is <see cref="JournalRecordType.Value"/> or <see cref="JournalRecordType.Delete"/>, advances the reader by one byte, sets <paramref name="journalRecord"/>, and returns <c>false</c>.<br/>
    /// Otherwise, sets <paramref name="journalRecord"/> and returns <c>true</c>.<br/>
    /// If there are no remaining bytes, sets <paramref name="journalRecord"/> to <see cref="JournalRecordType.Invalid"/> and returns <c>false</c>.
    /// </summary>
    /// <param name="reader">The <see cref="TinyhandReader"/> to read from.</param>
    /// <param name="journalRecord">When this method returns, contains the journal record that was peeked or <see cref="JournalRecordType.Invalid"/> if none was found.</param>
    /// <returns>
    /// <c>true</c> if the next journal record is intended to be processed by descendant objects; <c>false</c> if it is intended to be processed by this object or if no record is found.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadJournalRecord_PeekIDelegated(ref this TinyhandReader reader, out JournalRecordType journalRecord)
    {
        if (reader.Remaining > 0)
        {
            journalRecord = (JournalRecordType)reader.NextCode;
            if (journalRecord == JournalRecordType.Value ||
                journalRecord == JournalRecordType.Delete)
            {// Journal is intended to be processed by this object.
                reader.Advance(1);
                return false;
            }
            else
            {// Journal is intended to be processed by descendant objects.
                return true;
            }
        }

        journalRecord = JournalRecordType.Invalid;
        return false;
    }*/

    /// <summary>
    /// Gets the type of the next journal record without reading it.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="journalRecord">The type of the record, or <see cref="JournalRecordType.Invalid"/> at the end of the record.</param>
    /// <returns><see langword="true"/> if there is a next type; <see langword="false"/> at the end of the record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryPeekJournalRecord(ref this TinyhandReader reader, out JournalRecordType journalRecord)
    {
        if (reader.Remaining > 0)
        {
            journalRecord = (JournalRecordType)reader.NextCode;
            return true;
        }
        else
        {
            journalRecord = JournalRecordType.Invalid;
            return false;
        }
    }

    /// <summary>
    /// Reads <see cref="JournalRecordType.Locator"/>, and throws an exception for other types.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <exception cref="InvalidDataException">The next type is not <see cref="JournalRecordType.Locator"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadLocatorRecord(ref this TinyhandReader reader)
    {
        if (!reader.TryReadJournalRecord(out JournalRecordType record) || record != JournalRecordType.Locator)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Reads <see cref="JournalRecordType.Key"/>, and throws an exception for other types.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <exception cref="InvalidDataException">The next type is not <see cref="JournalRecordType.Key"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadKeyRecord(ref this TinyhandReader reader)
    {
        if (!reader.TryReadJournalRecord(out JournalRecordType record) || record != JournalRecordType.Key)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Reads <see cref="JournalRecordType.Value"/>, and throws an exception for other types.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <exception cref="InvalidDataException">The next type is not <see cref="JournalRecordType.Value"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadValueRecord(ref this TinyhandReader reader)
    {
        if (!reader.TryReadJournalRecord(out JournalRecordType record) || record != JournalRecordType.Value)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Determines whether the next type is <see cref="JournalRecordType.Key"/>.
    /// </summary>
    /// <param name="reader">The reader. Its position does not change.</param>
    /// <returns><see langword="true"/> if it is; <see langword="false"/> if it is another type, or at the end of the record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNextKeyRecord(ref this TinyhandReader reader)
    {
        return reader.Remaining > 0 && reader.NextCode == (byte)JournalRecordType.Key;
    }

    /// <summary>
    /// Determines whether there is a next type that is not <see cref="JournalRecordType.Value"/>.
    /// </summary>
    /// <param name="reader">The reader. Its position does not change.</param>
    /// <returns><see langword="true"/> if there is; <see langword="false"/> if the next type is <see cref="JournalRecordType.Value"/>, or at the end of the record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNextNonValueRecord(ref this TinyhandReader reader)
    {
        return reader.Remaining > 0 && reader.NextCode != (byte)JournalRecordType.Value;
    }
}
