// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Tinyhand.IO;

namespace Tinyhand;

/// <summary>
/// Adds your own journal records to a type with <see cref="TinyhandObjectAttribute.Structural"/>.
/// </summary>
/// <remarks>
/// To add a record, call <see cref="IStructuralObject.TryGetJournalWriter(out IStructuralRoot?, out TinyhandWriter, bool)"/>, write the data, and call <see cref="IStructuralRoot.AddJournalAndDispose(ref TinyhandWriter)"/>.
/// </remarks>
public interface ITinyhandCustomJournal
{
    /// <summary>
    /// Writes data in front of every record of this object. The default implementation writes nothing.
    /// Generated code cannot read a record with this data, so <see cref="ReadCustomRecord(ref TinyhandReader)"/> must read the data and the rest of the record, also for generated properties.
    /// </summary>
    /// <param name="writer">The writer of the record.</param>
    void WriteCustomLocator(ref TinyhandWriter writer)
    {// Considering deprecation.
    }

    /// <summary>
    /// Reads a record that was written by your code. It is called for every record of this object when a journal is replayed.
    /// </summary>
    /// <param name="reader">A copy of the reader at the start of the record. Reading from it does not change the original reader.</param>
    /// <returns><see langword="true"/> if the record was applied; <see langword="false"/> if it is not a custom record, so that generated code reads it. An exception has the same effect as <see langword="false"/>.</returns>
    bool ReadCustomRecord(ref TinyhandReader reader);
}
