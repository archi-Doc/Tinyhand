// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arc.Threading;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

#pragma warning disable SA1107 // Code should not contain multiple statements on one line

namespace XUnitTest.Tests;

public enum ReplayColor : byte
{
    Red,
    Green = 5,
    Blue = 200,
}

public enum ReplaySigned : long
{
    Min = long.MinValue,
    Zero = 0,
    Max = long.MaxValue,
}

public enum ReplayInt8 : sbyte
{
    Min = sbyte.MinValue,
    Zero = 0,
    Max = sbyte.MaxValue,
}

public enum ReplayInt16 : short
{
    Min = short.MinValue,
    Zero = 0,
    Max = short.MaxValue,
}

public enum ReplayUInt16 : ushort
{
    Zero,
    Max = ushort.MaxValue,
}

public enum ReplayUInt32 : uint
{
    Zero,
    Max = uint.MaxValue,
}

public enum ReplayUInt64 : ulong
{
    Zero,
    Max = ulong.MaxValue,
}

[TinyhandObject(Structural = true)]
public partial class ReplayUnderlyingTypes
{
    [Key(0)]
    public partial ReplayInt8 Int8 { get; set; }

    [Key(1)]
    public partial ReplayInt16 Int16 { get; set; }

    [Key(2)]
    public partial ReplayUInt16 UInt16 { get; set; }

    [Key(3)]
    public partial ReplayUInt32 UInt32 { get; set; }

    [Key(4)]
    public partial ReplayUInt64 UInt64 { get; set; }
}

[TinyhandObject]
public readonly partial record struct ReplayPoint([property: Key(0)] int X, [property: Key(1)] int Y);

[TinyhandObject(Structural = true)]
public partial class ReplayMembers
{
    [Key(0, PropertyName = "Number")]
    private int number;

    [Key(1, PropertyName = "Text")]
    private string text = "init";

    [Key(2, PropertyName = "NullableText")]
    private string? nullableText;

    [Key(3, PropertyName = "Color")]
    private ReplayColor color;

    [Key(4, PropertyName = "Signed")]
    private ReplaySigned signed;

    [Key(5, PropertyName = "NullableNumber")]
    private int? nullableNumber;

    [Key(6, PropertyName = "Time")]
    private DateTime time;

    [Key(7, PropertyName = "Id")]
    private Guid id;

    [Key(8, PropertyName = "Money")]
    private decimal money;

    [Key(9, PropertyName = "Bytes")]
    private byte[] bytes = [];

    [Key(10, PropertyName = "Numbers")]
    private int[]? numbers;

    [Key(11, PropertyName = "Texts")]
    private List<string>? texts;

    [Key(12, PropertyName = "Map")]
    private Dictionary<int, string>? map;

    [Key(13, PropertyName = "Point")]
    private ReplayPoint point;

    [Key(14, PropertyName = "NullablePoint")]
    private ReplayPoint? nullablePoint;

    [Key(15, PropertyName = "Child")]
    private ReplayChild child = new();

    [Key(16, PropertyName = "Optional")]
    private ReplayChild? optional;

    [Key(17, PropertyName = "NullableColor")]
    private ReplayColor? nullableColor;

    [Key(18)]
    public partial Guid PartialId { get; set; }

    [Key(19)]
    public partial List<int>? PartialNumbers { get; set; }

    [Key(20)]
    public partial ReplayChild PartialChild { get; set; } = new();

    [Key(21, PropertyName = "Data")]
    private ReplayData data = new();

    [Key(22, PropertyName = "StructData")]
    private ReplayStructData structData;

    [Key(25, PropertyName = "Far")]
    private int far = 7;
}

[TinyhandObject(Structural = true)]
public partial class ReplayChild
{
    [Key(0, PropertyName = "Value")]
    private int value;

    [Key(1, PropertyName = "Text")]
    private string text = string.Empty;

    [Key(2, PropertyName = "Grandchild")]
    private ReplayGrandchild grandchild = new();

    [Key(3, PropertyName = "Note")]
    private string? note;

    [Key(4, PropertyName = "OptionalGrandchild")]
    private ReplayGrandchild? optionalGrandchild;
}

[TinyhandObject]
public partial class ReplayData
{
    [Key(0)]
    public string? Name { get; set; }

    [Key(1)]
    public int Value { get; set; }
}

[TinyhandObject]
public partial struct ReplayStructData
{
    [Key(0)]
    public string? Name { get; set; }

    [Key(1)]
    public int Value { get; set; }
}

[TinyhandObject(Structural = true)]
public partial class ReplayGrandchild
{
    [Key("Value", PropertyName = "Value")]
    private int value;

    [Key("quote\" backslash\\ line\n tab\t 日本", PropertyName = "Escaped")]
    private string escaped = string.Empty;
}

[TinyhandObject(Structural = true, EnumAsString = true)]
public partial class ReplayEnumAsString
{
    [Key(0, PropertyName = "Color")]
    private ReplayColor color;

    [Key(1, PropertyName = "Signed")]
    private ReplaySigned signed;

    [Key(2, PropertyName = "NullableColor")]
    private ReplayColor? nullableColor;

    [Key(3, PropertyName = "Colors")]
    private ReplayColor[] colors = [];

    [Key(4, PropertyName = "ColorList")]
    private List<ReplayColor> colorList = [];
}

[TinyhandObject(Structural = true)]
public partial class ReplayBase
{
    [Key(0, PropertyName = "BaseChild")]
    private ReplayChild baseChild = new();

    [Key(1, PropertyName = "BaseId")]
    private Guid baseId;

    [Key(2)]
    public partial Guid BasePartial { get; set; }
}

[TinyhandObject(Structural = true)]
public partial class ReplayDerived : ReplayBase
{
    [Key(3, PropertyName = "Text")]
    private string text = string.Empty;

    [Key(4)]
    public partial Guid DerivedPartial { get; set; }
}

[TinyhandObject(Structural = true)]
public partial class ReplayGeneric<T>
{
    [Key(0)]
    public partial T Value { get; set; } = default!;

    [Key(1, PropertyName = "Values")]
    private List<T>? values;
}

[TinyhandObject(Structural = true, LockMemberName = "lockObject")]
public partial class ReplaySemaphoreLock
{
    [Key(0, PropertyName = "Number")]
    private int number;

    [Key(1)]
    public partial Guid Id { get; set; }

    [Key(2, PropertyName = "Child")]
    private ReplayChild child = new();

    [Key(3, PropertyName = "Optional")]
    private ReplayChild? optional;

    [Key(4)]
    [MaxLength(2, 3)]
    public partial string?[]? Names { get; set; }

    [Key(5)]
    public ReplayChild Plain { get; set; } = new();

    protected SemaphoreLock lockObject = new();
}

[TinyhandObject(Structural = true, LockMemberName = "lockObject")]
public partial class ReplaySemaphoreLockDerived : ReplaySemaphoreLock
{
    [Key(6, PropertyName = "Extra")]
    private string extra = string.Empty;
}

[TinyhandObject(Structural = true, LockMemberName = "lockObject")]
public partial class ReplaySemaphoreLockStringKey
{
    [Key("Number", PropertyName = "Number")]
    private int number;

    [Key("Id")]
    public partial Guid Id { get; set; }

    private SemaphoreLock lockObject = new();
}

// The members of the base class have the type of the type argument.
[TinyhandObject(Structural = true)]
public partial class ReplayGenericDerived : ReplayGeneric<int>
{
    [Key(2)]
    public partial string? Text { get; set; }
}

[TinyhandObject(Structural = true)]
public sealed partial class ReplayGenericChild<T1, T2> : ReplayGeneric<T2>
{
    [Key(2)]
    public partial T1? Other { get; set; }
}

[TinyhandObject(Structural = true, LockMemberName = "lockObject")]
public partial class ReplaySemaphoreLockGeneric<T>
{
    [Key(0)]
    public partial T? Value { get; set; }

    protected SemaphoreLock lockObject = new();
}

[TinyhandObject(Structural = true, LockMemberName = "lockObject")]
public partial class ReplaySemaphoreLockGenericDerived : ReplaySemaphoreLockGeneric<int>
{
    [Key(1)]
    public partial Guid Id { get; set; }
}

[TinyhandObject(Structural = true, ImplicitMemberNameAsKey = true)]
public partial class ReplayImplicitKey
{
    public partial int Number { get; set; }

    public partial string Text { get; set; } = string.Empty;

    [Key("child")]
    public partial ReplayChild? Child { get; set; }
}

[TinyhandObject(Structural = true, LockMemberName = "lock")]
public partial class ReplayKeyword
{
    [Key(0)]
    public partial int @event { get; set; }

    [Key(1, PropertyName = "Delegate")]
    private string? @delegate;

    private SemaphoreLock @lock = new();
}

[TinyhandObject(LockMemberName = "lockObject")]
public partial class SetterWithSemaphoreLock
{
    [Key(0, PropertyName = "Number")]
    private int number;

    [Key(1)]
    public partial Guid Id { get; set; }

    private SemaphoreLock lockObject = new();
}

[TinyhandObject(LockMemberName = "lockObject")]
public partial class SetterWithLock
{
    [Key(0, PropertyName = "Number")]
    private int number;

    [Key(1)]
    public partial Guid Id { get; set; }

    private Lock lockObject = new();
}

[TinyhandObject(LockMemberName = "lockObject")]
public partial class SetterWithObjectLock
{
    [Key(0, PropertyName = "Number")]
    private int number;

    [Key(1)]
    public partial Guid Id { get; set; }

    private object lockObject = new();
}

public class JournalReplayTest
{
    private static readonly Guid TestGuid = new("00112233-4455-6677-8899-aabbccddeeff");

    private static readonly Dictionary<string, Action<ReplayMembers>> Changes = new()
    {
        ["int"] = x => x.Number = 5,
        ["int to default"] = x => { x.Number = 5; x.Number = 0; },
        ["string"] = x => x.Text = "日本語 \"quoted\"",
        ["string to empty"] = x => x.Text = string.Empty,
        ["nullable string"] = x => x.NullableText = "a",
        ["nullable string to null"] = x => { x.NullableText = "a"; x.NullableText = null; },
        ["enum"] = x => x.Color = ReplayColor.Blue,
        ["enum long"] = x => { x.Signed = ReplaySigned.Max; x.Signed = ReplaySigned.Min; },
        ["nullable enum"] = x => x.NullableColor = ReplayColor.Green,
        ["nullable enum to null"] = x => { x.NullableColor = ReplayColor.Green; x.NullableColor = null; },
        ["nullable int"] = x => x.NullableNumber = 9,
        ["nullable int to null"] = x => { x.NullableNumber = 9; x.NullableNumber = null; },
        ["DateTime"] = x => x.Time = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        ["Guid"] = x => x.Id = TestGuid,
        ["decimal"] = x => x.Money = 12345.6789m,
        ["byte[]"] = x => x.Bytes = [1, 2, 3],
        ["int[]"] = x => x.Numbers = [1, 2, 3],
        ["int[] to null"] = x => { x.Numbers = [1, 2, 3]; x.Numbers = null; },
        ["List"] = x => { x.Texts = ["a", "b"]; x.Texts = ["c"]; },
        ["List to null"] = x => { x.Texts = ["a", "b"]; x.Texts = null; },
        ["Dictionary"] = x => { x.Map = new() { [1] = "a", [2] = "b" }; x.Map = new() { [3] = "c" }; },
        ["Dictionary to null"] = x => { x.Map = new() { [1] = "a" }; x.Map = null; },
        ["struct"] = x => x.Point = new(3, 4),
        ["nullable struct"] = x => x.NullablePoint = new(3, 4),
        ["nullable struct to null"] = x => { x.NullablePoint = new(3, 4); x.NullablePoint = null; },
        ["partial Guid"] = x => x.PartialId = TestGuid,
        ["partial List"] = x => x.PartialNumbers = [1, 2],
        ["partial List to null"] = x => { x.PartialNumbers = [1, 2]; x.PartialNumbers = null; },
        ["partial child member"] = x => x.PartialChild.Value = 3,
        ["partial child replaced"] = x => { x.PartialChild = new() { Value = 8 }; x.PartialChild.Value = 9; },
        ["child member"] = x => { x.Child.Value = 3; x.Child.Text = "c"; },
        ["child replaced"] = x => x.Child = new() { Value = 8, Text = "s" },
        ["child replaced and changed"] = x => { x.Child = new() { Value = 8, Text = "s" }; x.Child.Value = 9; },
        ["grandchild of a replaced child"] = x => { x.Child = new() { Value = 8 }; x.Child.Grandchild.Value = 9; x.Child.Grandchild.Escaped = "t"; },
        ["grandchild replaced"] = x => { x.Child.Grandchild = new() { Value = 1 }; x.Child.Grandchild.Value = 2; },
        ["optional child"] = x => { x.Optional = new() { Value = 8 }; x.Optional.Value = 10; x.Optional.Text = "q"; },
        ["optional child to null"] = x => { x.Optional = new() { Value = 8 }; x.Optional = null; },
        ["child without the values of the previous one"] = x =>
        {
            x.Child.Note = "previous";
            x.Child.OptionalGrandchild = new() { Value = 1 };
            x.Child = new() { Value = 2 };
        },
        ["object"] = x => x.Data = new() { Name = "a", Value = 1 },
        ["object without the values of the previous one"] = x => { x.Data = new() { Name = "a", Value = 1 }; x.Data = new() { Value = 2 }; },
        ["struct without the values of the previous one"] = x => { x.StructData = new() { Name = "a", Value = 1 }; x.StructData = new() { Value = 2 }; },
        ["far key"] = x => x.Far = 70000,
    };

    public static TheoryData<string> ChangeNames => new(Changes.Keys);

    [Theory]
    [MemberData(nameof(ChangeNames))]
    public void ReplayRestoresTheChange(string name)
        => TestReplay(Changes[name]);

    [Fact]
    public void ReplayRestoresAllChangesInOrder()
        => TestReplay<ReplayMembers>(x =>
        {
            foreach (var change in Changes.Values)
            {
                change(x);
            }
        });

    [Fact]
    public void EnumAsStringMembersAreReplayed()
    {
        TestReplay<ReplayEnumAsString>(x => x.Color = ReplayColor.Green);
        TestReplay<ReplayEnumAsString>(x => x.Color = (ReplayColor)77);
        TestReplay<ReplayEnumAsString>(x => x.Signed = ReplaySigned.Max);
        TestReplay<ReplayEnumAsString>(x => x.NullableColor = ReplayColor.Blue);
        TestReplay<ReplayEnumAsString>(x => x.Colors = [ReplayColor.Green, ReplayColor.Blue]);
        TestReplay<ReplayEnumAsString>(x => x.ColorList = [ReplayColor.Green, ReplayColor.Blue]);

        // The data still contains the names.
        TinyhandSerializer.SerializeToString(new ReplayEnumAsString() { Color = ReplayColor.Green, Colors = [ReplayColor.Blue], }).Contains("Green").IsTrue();
    }

    [Fact]
    public void UnderlyingTypesOfEnumsAreReplayed()
    {
        TestReplay<ReplayUnderlyingTypes>(x => { x.Int8 = ReplayInt8.Min; x.Int16 = ReplayInt16.Min; });
        TestReplay<ReplayUnderlyingTypes>(x =>
        {
            x.Int8 = ReplayInt8.Max;
            x.Int16 = ReplayInt16.Max;
            x.UInt16 = ReplayUInt16.Max;
            x.UInt32 = ReplayUInt32.Max;
            x.UInt64 = ReplayUInt64.Max;
        });
    }

    [Fact]
    public void MembersOfTheBaseClassAreReplayed()
    {
        TestReplay<ReplayDerived>(x =>
        {
            x.BaseChild.Value = 1;
            x.BaseId = TestGuid;
            x.BasePartial = TestGuid;
            x.Text = "derived";
            x.DerivedPartial = TestGuid;
        });

        TestReplay<ReplayDerived>(x =>
        {
            x.BaseChild = new() { Value = 2 };
            x.BaseChild.Text = "replaced";
        });
    }

    [Fact]
    public void MembersOfGenericClassAreReplayed()
    {
        TestReplay<ReplayGeneric<int>>(x => { x.Value = 1; x.Values = [2, 3]; });
        TestReplay<ReplayGeneric<string>>(x => { x.Value = "1"; x.Values = ["2", "3"]; });
        TestReplay<ReplayGeneric<Guid>>(x => { x.Value = TestGuid; x.Values = [TestGuid]; });

        TestReplay<ReplayGenericDerived>(x => { x.Value = 1; x.Values = [2, 3]; x.Text = "a"; });
        TestReplay<ReplayGenericChild<int, string>>(x => { x.Value = "1"; x.Values = ["2", "3"]; x.Other = 4; });
        TestReplay<ReplayGenericChild<string, int>>(x => { x.Value = 1; x.Values = [2, 3]; x.Other = "4"; });
    }

    [Fact]
    public void ImplicitKeysAreReplayed()
    {
        TestReplay<ReplayImplicitKey>(x => { x.Number = 1; x.Text = "a"; });
        TestReplay<ReplayImplicitKey>(x => { x.Child = new() { Value = 1 }; x.Text = "b"; });
    }

    [Fact]
    public async Task ObjectsWithLockAreReplayed()
    {
        await Limit(() => TestReplay<ReplaySemaphoreLock>(ChangeSemaphoreLock));
        await Limit(() => TestReplay<ReplaySemaphoreLockDerived>(x => { ChangeSemaphoreLock(x); x.Extra = "extra"; }));
        await Limit(() => TestReplay<ReplaySemaphoreLockStringKey>(x => { x.Number = 1; x.Id = TestGuid; }));
        await Limit(() => TestReplay<ReplaySemaphoreLockGenericDerived>(x => { x.Value = 1; x.Id = TestGuid; }));
        await Limit(() => TestReplay<ReplayKeyword>(x => { x.@event = 1; x.Delegate = "a"; }));
    }

    [Fact]
    public async Task ObjectsWithLockAreDeserializedWithoutAllMembers()
    {// The members which are not in the data are reconstructed while the lock is held.
        await Limit(() =>
        {
            var x = TinyhandSerializer.DeserializeFromString<ReplaySemaphoreLockStringKey>("Number=1")!;
            Assert.Equal((1, default), (x.Number, x.Id));
            x.Id = TestGuid; // The lock has been released.

            var y = TinyhandSerializer.Deserialize<ReplaySemaphoreLock>([0x91, 0x01])!;
            Assert.Equal((1, default), (y.Number, y.Id));
            y.Id = TestGuid;
        });
    }

    [Fact]
    public async Task ObjectsWithLockAreDeserialized()
    {
        await Limit(() => TestDeserialize<ReplaySemaphoreLock>(ChangeSemaphoreLock));
        await Limit(() => TestDeserialize<ReplaySemaphoreLockDerived>(x => { ChangeSemaphoreLock(x); x.Extra = "extra"; }));
        await Limit(() => TestDeserialize<ReplaySemaphoreLockStringKey>(x => { x.Number = 1; x.Id = TestGuid; }));
        await Limit(() => TestDeserialize<ReplaySemaphoreLockGenericDerived>(x => { x.Value = 1; x.Id = TestGuid; }));
        await Limit(() => TestDeserialize<ReplayKeyword>(x => { x.@event = 1; x.Delegate = "a"; }));
        await Limit(() => TestDeserialize<SetterWithSemaphoreLock>(x => { x.Number = 1; x.Id = TestGuid; }));
        await Limit(() => TestDeserialize<SetterWithLock>(x => { x.Number = 1; x.Id = TestGuid; }));
        await Limit(() => TestDeserialize<SetterWithObjectLock>(x => { x.Number = 1; x.Id = TestGuid; }));
    }

    [Fact]
    public async Task LockIsReleasedWhenDeserializationFails()
    {
        var source = new ReplaySemaphoreLock();
        ChangeSemaphoreLock(source);
        var data = TinyhandSerializer.SerializeObject(source);
        await Limit(() =>
        {
            var target = new ReplaySemaphoreLock();
            for (var length = 1; length < data.Length; length++)
            {
                try
                {
                    var reader = new TinyhandReader(data.AsSpan(0, length));
                    TinyhandSerializer.DeserializeObject(ref reader, ref target!);
                }
                catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
                {
                }

                target!.Number++; // Enters the lock.
            }
        });
    }

    [Fact]
    public void ReplacedChildNoLongerWritesJournal()
    {
        var root = new JournalTester();
        var source = new ReplayMembers();
        ((IStructuralObject)source).SetupStructure(root);

        var previous = source.Child;
        source.Child = new() { Value = 1 };
        previous.Value = 100; // Must not be recorded as a change of the new child.
        source.Child.Value = 2;
        Assert.Null(((IStructuralObject)previous).StructuralParent);
        Assert.Same(source, ((IStructuralObject)source.Child).StructuralParent);

        var target = new ReplayMembers();
        Assert.True(JournalHelper.ReplayJournal(target, root.GetJournal()));
        Assert.Equal(2, target.Child.Value);

        // A child which was moved to another member belongs to the new member.
        var moved = source.Child;
        source.Optional = moved;
        source.Child = new();
        moved.Value = 3;
        Assert.Same(source, ((IStructuralObject)moved).StructuralParent);
        Assert.Equal(16, ((IStructuralObject)moved).StructuralKey);

        target = new ReplayMembers();
        Assert.True(JournalHelper.ReplayJournal(target, root.GetJournal()));
        Assert.Equal(0, target.Child.Value);
        Assert.Equal(3, target.Optional!.Value);
    }

    [Fact]
    public void MaxLengthAcceptsNullAndLeavesTheSourceUnchanged()
    {
        var x = new ReplaySemaphoreLock();
        string?[] source = ["12345", null, "1"];
        x.Names = source;
        Assert.Equal(["123", null], x.Names);
        Assert.Equal(["12345", null, "1"], source);

        source = ["12345", null];
        x.Names = source;
        Assert.Equal(["123", null], x.Names);
        Assert.Equal(["12345", null], source);

        source = ["123", null];
        x.Names = source;
        Assert.Same(source, x.Names);

        x.Names = null;
        Assert.Null(x.Names);
        x.Names = [];
        Assert.Empty(x.Names);
    }

    private static void ChangeSemaphoreLock(ReplaySemaphoreLock x)
    {
        x.Number = 1;
        x.Id = TestGuid;
        x.Child.Value = 2;
        x.Child = new() { Value = 3 };
        x.Child.Text = "child";
        x.Optional = new() { Value = 4 };
        x.Optional.Value = 5;
        x.Names = ["12345", null, "1"];
        x.Plain.Value = 6;
    }

    private static async Task Limit(Action action)
    {// A lock which is never released must not stop the test run.
        var task = Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    private static void TestReplay<T>(Action<T> change)
        where T : ITinyhandSerializable<T>, ITinyhandReconstructable<T>, IStructuralObject, new()
    {
        var sourceRoot = new JournalTester();
        var source = new T();
        source.SetupStructure(sourceRoot);
        change(source);
        var journal = sourceRoot.GetJournal();
        Assert.NotEmpty(journal);

        var targetRoot = new JournalTester();
        var target = new T();
        target.SetupStructure(targetRoot);
        Assert.True(JournalHelper.ReplayJournal(target, journal));
        Assert.Equal(TinyhandSerializer.SerializeToString(source), TinyhandSerializer.SerializeToString(target));
        Assert.Empty(targetRoot.GetJournal()); // Replaying is not a new change.

        // The structure is complete after the replay.
        Assert.True(JournalHelper.ReplayJournal(target, journal));
        Assert.Equal(TinyhandSerializer.SerializeToString(source), TinyhandSerializer.SerializeToString(target));
        Assert.Empty(targetRoot.GetJournal());
    }

    private static void TestDeserialize<T>(Action<T> change)
        where T : class, ITinyhandSerializable<T>, ITinyhandReconstructable<T>, new()
    {
        var source = new T();
        change(source);
        var data = TinyhandSerializer.SerializeObject(source);
        Assert.Equal(data, TinyhandSerializer.SerializeObject(TinyhandSerializer.DeserializeObject<T>(data)));

        // An existing object holds its lock, and the changes are recorded.
        var root = new JournalTester();
        var target = new T();
        (target as IStructuralObject)?.SetupStructure(root);
        var reader = new TinyhandReader(data);
        TinyhandSerializer.DeserializeObject(ref reader, ref target!);
        Assert.Equal(data, TinyhandSerializer.SerializeObject(target));
        Assert.Equal(target is IStructuralObject, root.GetJournal().Length > 0);

        change(target!); // The lock has been released.
    }
}
