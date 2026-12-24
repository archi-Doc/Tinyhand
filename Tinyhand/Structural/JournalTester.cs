// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Tinyhand.IO;

namespace Tinyhand;

/// <summary>
/// A root that stores the journal in memory, for tests. The size is fixed.
/// </summary>
/// <example>
/// <code>
/// var root = new JournalTester();
/// ((IStructuralObject)node).SetupStructure(root); // node: a type with [TinyhandObject(Structural = true)]
/// node.Number = 5;
/// byte[] journal = root.GetJournal();
/// </code>
/// </example>
public class JournalTester : IStructuralRoot, IStructuralObject
{
    private const int MaxJournalLength = 1024 * 1024 * 1; // 1 MB
    private const int MaxRecordLength = 1024 * 16; // 16 KB

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalTester"/> class.
    /// </summary>
    /// <param name="journalLength">The maximum size of the journal, in bytes. The default is 1 MiB.</param>
    public JournalTester(int journalLength = MaxJournalLength)
    {
        this.buffer = new byte[journalLength];
    }

    /// <summary>
    /// Gets a copy of the journal. Pass it to <see cref="JournalHelper.ReplayJournal(IStructuralObject, ReadOnlyMemory{byte})"/>.
    /// </summary>
    /// <returns>The journal.</returns>
    public byte[] GetJournal()
    {
        using (this.lockObject.EnterScope())
        {
            return this.buffer.AsSpan(0, this.position).ToArray();
        }
    }

    /// <summary>
    /// Creates a writer for a new entry of the journal, and reserves the header.
    /// </summary>
    /// <param name="journalType">The type of the entry.</param>
    /// <param name="writer">The writer. Pass it to <see cref="AddJournalAndDispose(ref TinyhandWriter)"/>.</param>
    /// <returns>Always <see langword="true"/>.</returns>
    public bool TryGetJournalWriter(JournalType journalType, out TinyhandWriter writer)
    {
        writer = TinyhandWriter.CreateFromBytePool(); // Another record can be started before this one is added, so the buffer is not shared.
        writer.Advance(3); // Size(0-16MB): byte[3]
        writer.WriteRawUInt8(Unsafe.As<JournalType, byte>(ref journalType)); // JournalRecordType: byte

        return true;
    }

    /// <summary>
    /// Completes the header, adds the entry to the journal, and disposes the writer.
    /// </summary>
    /// <param name="writer">The writer from <see cref="TryGetJournalWriter(JournalType, out TinyhandWriter)"/>.</param>
    /// <returns>The size of the journal after the entry, in bytes.</returns>
    /// <exception cref="InvalidDataException">The entry is larger than 16 KiB, or the journal is full.</exception>
    public ulong AddJournalAndDispose(ref TinyhandWriter writer)
    {
        try
        {
            writer.FlushAndGetMemory(out var memory, out _);
            if (memory.Length > MaxRecordLength)
            {
                throw new InvalidDataException($"The maximum length per record is {MaxRecordLength} bytes.");
            }

            // Size (0-16MB)
            var span = memory.Span;
            var length = memory.Length - 4;
            span[2] = (byte)length;
            span[1] = (byte)(length >> 8);
            span[0] = (byte)(length >> 16);

            using (this.lockObject.EnterScope())
            {
                if ((this.buffer.Length - this.position) < span.Length)
                {// A lost record would make the journal useless.
                    throw new InvalidDataException($"The journal is full ({this.buffer.Length} bytes).");
                }

                span.CopyTo(this.buffer.AsSpan(this.position));
                this.position += span.Length;
                return (ulong)this.position;
            }
        }
        finally
        {// The memory belongs to the writer.
            writer.Dispose();
        }
    }

    /// <summary>
    /// Does nothing.
    /// </summary>
    /// <param name="delaySeconds">The value is ignored.</param>
    public void AddToSaveQueue(int delaySeconds)
    {
    }

    /// <summary>
    /// Gets the maximum size of the journal, in bytes.
    /// </summary>
    public int JournalLength
    {
        get => this.buffer.Length;
        init => this.buffer = new byte[value];
    }

    IStructuralRoot? IStructuralObject.StructuralRoot
    {
        get => this;
        set { }
    }

    IStructuralObject? IStructuralObject.StructuralParent
    {
        get => default;
        set { }
    }

    int IStructuralObject.StructuralKey
    {
        get => 0;
        set { }
    }

    private Lock lockObject = new();
    private byte[] buffer;
    private int position;
}
