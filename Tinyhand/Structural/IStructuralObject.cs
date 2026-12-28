// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Tinyhand.IO;

#pragma warning disable SA1202 // Elements should be ordered by access

namespace Tinyhand;

/// <summary>
/// An object in a tree whose changes are recorded in a journal. Set <see cref="TinyhandObjectAttribute.Structural"/> to generate the implementation.
/// </summary>
/// <remarks>
/// Connect the top object to a root with <see cref="SetupStructure(IStructuralObject?, int)"/>. After that, setting a generated property adds a record to the journal of the root. <see cref="JournalHelper.ReplayJournal(IStructuralObject, ReadOnlyMemory{byte})"/> applies a journal to an object.<br/>
/// Child objects are connected if they are members with an integer key. Objects in a collection are not connected, and adding or removing elements is not recorded:
/// assign a new collection to a generated property instead.
/// </remarks>
/// <example>
/// <code>
/// var root = new JournalTester();
/// var node = new Node(); // [TinyhandObject(Structural = true)]
/// ((IStructuralObject)node).SetupStructure(root);
/// node.Number = 5; // [Key(0)] public partial int Number { get; set; }
///
/// var copy = new Node();
/// bool success = JournalHelper.ReplayJournal(copy, root.GetJournal());
/// </code>
/// </example>
public interface IStructuralObject // TinyhandGenerator, ValueLinkGenerator
{
    /// <summary>
    /// Gets or sets the root that stores the journal. The root of the top object is used for all objects of the tree.
    /// </summary>
    IStructuralRoot? StructuralRoot { get; set; }

    /// <summary>
    /// Gets or sets the parent. The parent of the top object is the root that was passed to <see cref="SetupStructure(IStructuralObject?, int)"/>. It is null if the object is not connected.
    /// </summary>
    IStructuralObject? StructuralParent { get; set; }

    /// <summary>
    /// Gets or sets the integer key of the member of the parent that contains this object. If it is negative, <see cref="WriteLocator(ref TinyhandWriter)"/> identifies the object instead.
    /// </summary>
    int StructuralKey { get; set; }

    /// <summary>
    /// Connects this object to a parent or a root. Generated code also connects the child objects.
    /// </summary>
    /// <param name="parent">The parent, or null to disconnect the object. A root that implements <see cref="IStructuralObject"/> can also be the parent.</param>
    /// <param name="key">The integer key of the member that contains this object, or -1 if there is no such member.</param>
    public void SetupStructure(IStructuralObject? parent, int key = -1)
    {
        this.StructuralRoot = parent?.StructuralRoot;
        this.StructuralParent = parent;
        this.StructuralKey = key;
    }

    /// <summary>
    /// Sets the parent, the key, and the root of this object only. Use <see cref="SetupStructure(IStructuralObject?, int)"/> to connect also the child objects.
    /// </summary>
    /// <param name="parent">The parent, or null to disconnect the object.</param>
    /// <param name="key">The integer key of the member that contains this object, or -1 if there is no such member.</param>
    public sealed void SetParentAndKey(IStructuralObject? parent, int key = -1)
    {
        this.StructuralRoot = parent?.StructuralRoot;
        this.StructuralParent = parent;
        this.StructuralKey = key;
    }

    /// <summary>
    /// Stores the data of this object.
    /// </summary>
    /// <param name="storeMode">The value that specifies whether the data stays in memory.</param>
    /// <returns>A task that returns <see langword="true"/> if the data was stored; otherwise, <see langword="false"/>.</returns>
    /// <remarks>
    /// Tinyhand itself does not store data. Generated code calls this method of the child objects, and the default implementation returns <see langword="true"/>.
    /// </remarks>
    Task<bool> StoreData(StoreMode storeMode)
        => Task.FromResult(true);

    /// <summary>
    /// Deletes the stored data of this object.
    /// </summary>
    /// <param name="forceDeleteAfter">The UTC time after which the data is deleted even if it is in use. With the default value, the method waits until the data is no longer used.</param>
    /// <param name="writeJournal"><see langword="true"/> to record the deletion in the journal.</param>
    /// <returns>A task that represents the operation.</returns>
    /// <remarks>
    /// Tinyhand itself does not store data. Generated code calls this method of the child objects, and the default implementation does nothing.
    /// </remarks>
    Task DeleteData(DateTime forceDeleteAfter = default, bool writeJournal = true)
        => Task.CompletedTask;

    /// <summary>
    /// Applies one record of a journal to this object or to one of its children. <see cref="JournalHelper.ReplayJournal(IStructuralObject, ReadOnlyMemory{byte})"/> calls this method.
    /// </summary>
    /// <param name="reader">The reader at the start of the part of the record that belongs to this object. The header and the keys that lead to this object are already read.</param>
    /// <returns><see langword="true"/> if the record was applied; otherwise, <see langword="false"/>.</returns>
    bool ProcessJournalRecord(ref TinyhandReader reader)
        => false;

    /// <summary>
    /// Writes the data that identifies this object in its parent. It is called if <see cref="StructuralKey"/> is negative, as for an item of a collection. The default implementation writes nothing.
    /// </summary>
    /// <param name="writer">The writer of the record.</param>
    public void WriteLocator(ref TinyhandWriter writer)
    {
    }

    /// <summary>
    /// Adds a record without a value, such as <see cref="JournalRecordType.Delete"/>, to the journal. Nothing happens if there is no root.
    /// </summary>
    /// <param name="record">The type of the record.</param>
    /// <param name="includeCurrent"><see langword="true"/> if the record belongs to this object; <see langword="false"/> if it belongs to the parent.</param>
    public void AddJournalRecord(JournalRecordType record, bool includeCurrent = true)
    {
        if (this.TryGetJournalWriter(out var root, out var writer, includeCurrent))
        {
            if (this is Tinyhand.ITinyhandCustomJournal custom)
            {
                custom.WriteCustomLocator(ref writer);
            }

            writer.Write(record);
            root.AddJournalAndDispose(ref writer);
        }
    }

    /// <summary>
    /// Writes the key or locator for this object to the specified <see cref="TinyhandWriter"/>.
    /// </summary>
    /// <param name="writer">The writer to write to.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteKeyOrLocator(ref TinyhandWriter writer)
    {
        if (this.StructuralKey >= 0)
        {
            writer.WriteKeyRecord();
            writer.Write(this.StructuralKey);
        }
        else
        {
            this.WriteLocator(ref writer);
        }
    }

    /// <summary>
    /// Gets a writer for a record of this object. The keys that lead from the top object to this object are already written.
    /// </summary>
    /// <param name="root">The root. Call <see cref="IStructuralRoot.AddJournalAndDispose(ref TinyhandWriter)"/> of it after writing the record.</param>
    /// <param name="writer">The writer.</param>
    /// <param name="includeCurrent"><see langword="true"/> if the record belongs to this object; <see langword="false"/> if it belongs to the parent.</param>
    /// <returns><see langword="true"/> if the journal is available; <see langword="false"/> if there is no root, or if the root does not record a journal.</returns>
    public bool TryGetJournalWriter([NotNullWhen(true)] out IStructuralRoot? root, out TinyhandWriter writer, bool includeCurrent = true)
    {
        // The top object (the one without a parent) belongs to the root, and the objects below it are located by their keys from the top down.
        var top = this;
        while (top.StructuralParent is { } parent)
        {
            top = parent;
        }

        root = top.StructuralRoot;
        if (root is null)
        {
            writer = default;
            return false;
        }
        else if (!root.TryGetJournalWriter(JournalType.Record, out writer))
        {
            return false;
        }

        if (this.StructuralParent is { } p)
        {
            WriteLocators(p, ref writer);
            if (includeCurrent)
            {
                this.WriteKeyOrLocator(ref writer);
            }
        }

        return true;
    }

    /// <summary>
    /// Writes the keys or locators of the object and its ancestors, except the top object, from the top down.
    /// </summary>
    /// <param name="obj">The object.</param>
    /// <param name="writer">The writer to write to.</param>
    private static void WriteLocators(IStructuralObject obj, ref TinyhandWriter writer)
    {
        if (obj.StructuralParent is { } parent)
        {
            WriteLocators(parent, ref writer);
            obj.WriteKeyOrLocator(ref writer);
        }
    }
}
