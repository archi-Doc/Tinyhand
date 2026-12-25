// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

public enum JournalOrderKind : byte
{
    None,
    First,
}

[TinyhandObject(Structural = true)]
public partial class JournalOrderChild
{
    [Key(0)]
    public partial int Value { get; set; }

    [IgnoreMember]
    public bool FailsToSerialize { get; set; }

    [TinyhandOnSerializing]
    private void OnSerializing()
    {
        if (this.FailsToSerialize)
        {
            throw new InvalidOperationException();
        }
    }
}

[TinyhandObject(Structural = true)]
public partial class JournalOrderClass : ITinyhandCustomJournal
{
    [Key(0)]
    public partial int Number { get; set; }

    [Key(1)]
    [MaxLength(3)]
    public partial string Text { get; set; } = string.Empty;

    [Key(2)]
    public partial JournalOrderKind Kind { get; set; }

    [Key(3)]
    public partial int[] Array { get; set; } = [];

    [Key(4)]
    public partial JournalOrderChild? Child { get; set; }

    [Key(5, PropertyName = "Field")]
    private int journaled; // The generated code has local variables named 'journaled', 'root', and 'writer'.

    [Key(6, PropertyName = "Root")]
    private int root;

    [Key(7, PropertyName = "Writer")]
    private int writer;

    public void WriteCustomLocator(ref TinyhandWriter writer)
    {
        writer.Write(JournalRecordType.AddCustom);
        writer.Write(this.Number);
    }

    public bool ReadCustomRecord(ref TinyhandReader reader)
        => false;
}

[TinyhandObject(Structural = true, LockMemberName = "lockObject")]
public sealed partial class JournalOrderLockedClass
{
    [MemberNameAsKey]
    public partial int Number { get; set; }

    private readonly Lock lockObject = new();

    public bool IsLocked => this.lockObject.IsHeldByCurrentThread;
}

/// <summary>
/// The data at the time when a record is added to the journal must contain the change. Otherwise, a save at this time could omit a change that is not replayed after a crash.
/// </summary>
public class JournalOrderTest
{
    [Fact]
    public void ValueIsAssignedBeforeTheRecordIsAdded()
    {
        var values = new List<object?>();
        var data = new JournalOrderClass();
        var child = new JournalOrderChild { Value = 1, };
        int[] array = [1, 2,];
        Func<object?> getter = () => null;
        var root = new Root(() => values.Add(getter()));
        ((IStructuralObject)data).SetupStructure(root);

        Set(() => data.Number, () => data.Number = 1);
        Set(() => data.Text, () => data.Text = "abcdef");
        Set(() => data.Kind, () => data.Kind = JournalOrderKind.First);
        Set(() => data.Array, () => data.Array = array);
        Set(() => data.Child, () => data.Child = child);
        Set(() => data.Field, () => data.Field = 2);
        Set(() => data.Root, () => data.Root = 3);
        Set(() => data.Writer, () => data.Writer = 4);
        Set(() => data.Child, () => data.Child = null);
        Assert.Equal([1, "abc", JournalOrderKind.First, array, child, 2, 3, 4, null,], values);

        void Set(Func<object?> get, Action set)
        {
            getter = get;
            set();
        }
    }

    [Fact]
    public void ValueIsAssignedBeforeTheRecordIsAddedInALock()
    {
        var data = new JournalOrderLockedClass();
        var values = new List<(int Number, bool IsLocked)>();
        ((IStructuralObject)data).SetupStructure(new Root(() => values.Add((data.Number, data.IsLocked))));
        data.Number = 1;
        data.Number = 1; // Unchanged
        data.Number = 2;
        Assert.Equal([(1, true), (2, true),], values);
    }

    [Fact]
    public void RecordContainsThePreviousLocator()
    {
        var data = new JournalOrderClass { Number = 1, };
        var root = new Root();
        ((IStructuralObject)data).SetupStructure(root);
        data.Number = 2;

        var reader = new TinyhandReader(root.GetJournal());
        Assert.True(reader.TryReadJournalHeader(out _, out _));
        Assert.True(reader.TryReadJournalRecord(out var recordType));
        Assert.Equal(JournalRecordType.AddCustom, recordType);
        Assert.Equal(1, reader.ReadInt32()); // The object is found with the value before the change.
        reader.ReadKeyRecord();
        Assert.Equal(0, reader.ReadInt32());
        Assert.True(reader.TryReadJournalRecord(out recordType));
        Assert.Equal(JournalRecordType.Value, recordType);
        Assert.Equal(2, reader.ReadInt32());
        Assert.True(reader.End);
    }

    [Fact]
    public void ValueThatCannotBeSerializedIsNotAssigned()
    {
        var root = new Root();
        var child = new JournalOrderChild { Value = 1, };
        var data = new JournalOrderClass { Child = child, };
        ((IStructuralObject)data).SetupStructure(root);
        Assert.ThrowsAny<Exception>(() => data.Child = new() { Value = 2, FailsToSerialize = true, });
        Assert.Same(child, data.Child);
        Assert.Empty(root.GetJournal());

        child.Value = 3; // The child is still connected.
        Assert.NotEmpty(root.GetJournal());
    }

    [Fact]
    public void ChangesOfTheNewObjectFollowItsRecord()
    {
        var root = new Root();
        var data = new JournalOrderNode();
        ((IStructuralObject)data).SetupStructure(root);
        var previous = new JournalOrderChild { Value = 1, };
        var child = new JournalOrderChild { Value = 2, };
        data.Child = previous;
        data.Child = child;
        child.Value = 3;
        previous.Value = 4; // No longer connected

        var copy = new JournalOrderNode();
        Assert.True(JournalHelper.ReplayJournal(copy, root.GetJournal()));
        Assert.Equal(3, copy.Child!.Value);
        Assert.Equal(3, root.NumberOfRecords);
    }

    private sealed class Root(Action? adding = null) : IStructuralRoot, IStructuralObject
    {
        private readonly JournalTester journal = new();

        public int NumberOfRecords { get; private set; }

        IStructuralRoot? IStructuralObject.StructuralRoot
        {
            get => this;
            set { }
        }

        IStructuralObject? IStructuralObject.StructuralParent
        {
            get => null;
            set { }
        }

        int IStructuralObject.StructuralKey
        {
            get => -1;
            set { }
        }

        public byte[] GetJournal()
            => this.journal.GetJournal();

        bool IStructuralRoot.TryGetJournalWriter(JournalType journalType, out TinyhandWriter writer)
            => this.journal.TryGetJournalWriter(journalType, out writer);

        ulong IStructuralRoot.AddJournalAndDispose(ref TinyhandWriter writer)
        {
            adding?.Invoke();
            this.NumberOfRecords++;
            return this.journal.AddJournalAndDispose(ref writer);
        }

        void IStructuralRoot.AddToSaveQueue(int delaySeconds)
        {
        }
    }
}

[TinyhandObject(Structural = true)]
public partial class JournalOrderNode
{
    [Key(0)]
    public partial JournalOrderChild? Child { get; set; }
}
