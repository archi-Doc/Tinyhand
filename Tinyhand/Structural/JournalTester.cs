// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Tinyhand.IO;

namespace Tinyhand;

/// <summary>
/// Collects journal records in a fixed-size memory buffer for testing structural objects.
/// </summary>
public class JournalTester : IStructuralRoot, IStructuralObject
{
    private const int MaxJournalLength = 1024 * 1024 * 1; // 1 MB
    private const int MaxRecordLength = 1024 * 16; // 16 KB

    public JournalTester(int journalLength = MaxJournalLength)
    {
        this.buffer = new byte[journalLength];
    }

    public byte[] GetJournal()
    {
        using (this.lockObject.EnterScope())
        {
            return this.buffer.AsSpan(0, this.position).ToArray();
        }
    }

    public bool TryGetJournalWriter(JournalType journalType, out TinyhandWriter writer)
    {
        writer = TinyhandWriter.CreateFromBytePool(); // Another record can be started before this one is added, so the buffer is not shared.
        writer.Advance(3); // Size(0-16MB): byte[3]
        writer.WriteRawUInt8(Unsafe.As<JournalType, byte>(ref journalType)); // JournalRecordType: byte

        return true;
    }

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

    public void AddToSaveQueue(int delaySeconds)
    {
    }

    /// <summary>
    /// Gets the size of the journal buffer in bytes.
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
