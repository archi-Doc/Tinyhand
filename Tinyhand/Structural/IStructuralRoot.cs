// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Tinyhand.IO;

namespace Tinyhand;

/// <summary>
/// Stores the journal of a tree of <see cref="IStructuralObject"/>. Implement it to save changes. <see cref="JournalTester"/> is a simple implementation for tests.
/// </summary>
/// <remarks>
/// Implement also <see cref="IStructuralObject"/>, so that <see cref="IStructuralObject.SetupStructure(IStructuralObject?, int)"/> can connect objects to the root.
/// Its <see cref="IStructuralObject.StructuralRoot"/> must return the root itself. Otherwise, nothing is recorded, without an error.
/// </remarks>
/// <example>
/// <code>
/// public sealed class JournalRoot : IStructuralRoot, IStructuralObject
/// {
///     private readonly MemoryStream journal = new();
///
///     IStructuralRoot? IStructuralObject.StructuralRoot { get =&gt; this; set { } }
///
///     IStructuralObject? IStructuralObject.StructuralParent { get =&gt; null; set { } }
///
///     int IStructuralObject.StructuralKey { get =&gt; -1; set { } }
///
///     public byte[] GetJournal() =&gt; this.journal.ToArray();
///
///     public bool TryGetJournalWriter(JournalType journalType, out TinyhandWriter writer)
///     {
///         writer = TinyhandWriter.CreateFromBytePool();
///         writer.WriteRawUInt32((uint)journalType); // Header: length (3 bytes) and type (1 byte).
///         return true;
///     }
///
///     public ulong AddJournalAndDispose(ref TinyhandWriter writer)
///     {
///         byte[] entry = writer.FlushAndGetArray();
///         writer.Dispose();
///         int length = entry.Length - 4;
///         entry[0] = (byte)(length &gt;&gt; 16);
///         entry[1] = (byte)(length &gt;&gt; 8);
///         entry[2] = (byte)length;
///         this.journal.Write(entry);
///         return (ulong)this.journal.Length;
///     }
///
///     public void AddToSaveQueue(int delaySeconds = 0)
///     {
///     }
/// }
/// </code>
/// </example>
public interface IStructuralRoot
{
    /// <summary>
    /// Creates a writer for a new entry of the journal, and writes the header of the entry (4 bytes). See <see cref="JournalHelper"/> for the format.
    /// </summary>
    /// <param name="journalType">The type of the entry.</param>
    /// <param name="writer">The writer. The caller writes the record, and passes the writer to <see cref="AddJournalAndDispose(ref TinyhandWriter)"/>.</param>
    /// <returns><see langword="true"/> to record the entry; <see langword="false"/> if no journal is recorded.</returns>
    bool TryGetJournalWriter(JournalType journalType, out TinyhandWriter writer);

    /// <summary>
    /// Completes the header, adds the entry to the journal, and disposes the writer.
    /// </summary>
    /// <remarks>
    /// Generated properties call this method directly after the new value has been assigned. So data that is serialized after its position in the journal was obtained contains all changes before this position.
    /// </remarks>
    /// <param name="writer">The writer from <see cref="TryGetJournalWriter(JournalType, out TinyhandWriter)"/>.</param>
    /// <returns>The position of the journal after the entry.</returns>
    ulong AddJournalAndDispose(ref TinyhandWriter writer);

    /// <summary>
    /// Requests that the data of the tree is saved later. Generated properties call this method after every change.
    /// </summary>
    /// <param name="delaySeconds">The delay in seconds, or 0 to use the default delay of the implementation.</param>
    void AddToSaveQueue(int delaySeconds = 0);
}
