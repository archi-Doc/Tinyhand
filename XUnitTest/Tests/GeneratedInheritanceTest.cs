// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Tinyhand;
using Xunit;

#pragma warning disable SA1300 // Element should begin with upper-case letter
#pragma warning disable SA1307 // Accessible fields should begin with upper-case letter

namespace XUnitTest.Tests;

// The members cannot be set directly, so the generated code accesses the fields of the base class.
[TinyhandObject]
public partial class InheritedGenericBase<T>
{
    [Key(0)]
    public T Value { get; init; } = default!;

    [Key(1)]
    public T? Nullable { get; private set; }

    [Key(2)]
    private T? field;

    [Key(3)]
    public T[] Array { get; init; } = [];

    [Key(4)]
    public Dictionary<int, List<T>?>? Map { get; private set; }

    [Key(5)]
    public int Number { get; init; }

    public void Set(T value)
    {
        this.Nullable = value;
        this.field = value;
        this.Map = new() { [1] = [value], [2] = null };
    }

    public T? GetField() => this.field;
}

[TinyhandObject]
public partial class InheritedGenericInt : InheritedGenericBase<int>
{
    [Key(6)]
    public string Name { get; init; } = string.Empty;
}

[TinyhandObject]
public partial class InheritedGenericItem : InheritedGenericBase<InheritedItem>
{
}

// The type parameters of the derived class are the same as those of the base class.
[TinyhandObject]
public partial class InheritedGenericSame<T, T2> : InheritedGenericBase<T>
{
    [Key(6)]
    public T2? Other { get; init; }
}

// The type parameters of the derived class are different from those of the base class.
[TinyhandObject]
public partial class InheritedGenericSwap<T1, T> : InheritedGenericBase<T1>
{
    [Key(6)]
    public T? Other { get; init; }
}

[TinyhandObject]
public partial class InheritedGenericSwap2<T> : InheritedGenericSwap<string, T>
{
    [Key(7)]
    public T? Last { get; init; }
}

[TinyhandObject]
public partial class InheritedGenericSwap3 : InheritedGenericSwap2<double>
{
}

[TinyhandObject]
public partial record InheritedItem
{
    [Key(0)]
    public int Id { get; set; }
}

[TinyhandObject]
public partial class InheritedConstraint<TKey, TValue, TItem>
    where TKey : notnull
    where TValue : struct, IComparable<TValue>
    where TItem : class, IEquatable<TItem>, new()
{
    [Key(0)]
    public SortedDictionary<TKey, TValue> Map { get; init; } = [];

    [Key(1)]
    public TValue? NullableValue { get; init; }

    [Key(2)]
    public TItem Item { get; init; } = new();
}

[TinyhandObject]
public partial class InheritedConstraintClass : InheritedConstraint<string, long, InheritedItem>
{
}

public partial class InheritedOuter<TOuter>
{
    [TinyhandObject]
    public partial class Inner<T>
    {
        [Key(0)]
        public TOuter? Outer { get; init; }

        [Key(1)]
        public KeyValuePair<T, TOuter?> Pair { get; init; }
    }

    [TinyhandObject]
    public partial class Derived : Inner<int>
    {
        [Key(2)]
        public TOuter? Last { get; init; }
    }
}

[TinyhandObject]
public partial class InheritedInner : InheritedOuter<string>.Inner<int>
{
}

public partial class InheritedPrivateContainer
{
    [TinyhandObject]
    private partial class PrivateBase<T>
    {
        [Key(0)]
        public T? Value { get; init; }
    }

    [TinyhandObject]
    private partial class PrivateDerived : PrivateBase<int>
    {
        [Key(1)]
        public string Name { get; init; } = string.Empty;
    }

    [TinyhandObject]
    private partial class PrivateGeneric<T> : PrivateBase<T>
    {
    }

    public static void Check()
    {
        var x = GeneratedInheritanceTest.Copy(new PrivateDerived() { Value = 1, Name = "a", });
        Assert.All(x, y => Assert.Equal((1, "a"), (y.Value, y.Name)));
        Assert.All(GeneratedInheritanceTest.Copy(new PrivateGeneric<string>() { Value = "b", }), y => Assert.Equal("b", y.Value));
    }
}

[TinyhandObject]
public partial struct InheritedStruct
{
    [Key(0)]
    public int Id { get; set; }

    [Key(1)]
    public string? Name { get; set; }
}

[TinyhandObject]
public partial class InheritedPrivateBase
{
    [Key(0)]
    private InheritedStruct Struct { get; set; }

    [Key(1)]
    private DateTime Time { get; set; }

    [Key(2)]
    private List<int>? List { get; set; }

    public void Set(int id)
    {
        this.Struct = new() { Id = id, Name = "a", };
        this.Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        this.List = [id];
    }

    public (int Id, string? Name, DateTime Time, int Count) Get() => (this.Struct.Id, this.Struct.Name, this.Time, this.List?.Count ?? 0);
}

[TinyhandObject]
public partial class InheritedPrivateClass : InheritedPrivateBase
{
}

[TinyhandObject]
public partial struct InitInterfaceStruct
{
    public InitInterfaceStruct()
    {
    }

    [Key(0)]
    public IList<int> List { get; init; } = [];

    [Key(1)]
    public IReadOnlyDictionary<int, string>? Map { get; init; }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class InitInterfaceClass
{
    public IList<int> List { get; init; } = [];

    public IReadOnlyDictionary<int, string> Map { get; init; } = new Dictionary<int, string>();

    public ISet<int>? Set { get; init; }
}

[TinyhandObject]
public partial class NullableElementClass<T>
{
    [Key(0)]
    public T[] Array { get; set; } = [];

    [Key(1)]
    public T?[] NullableArray { get; set; } = [];

    [Key(2)]
    public List<T?>? NullableList { get; set; }

    [Key(3)]
    public List<T> List { get; set; } = [];
}

[TinyhandObject]
public partial class NullableElementStruct<T>
    where T : struct
{
    [Key(0)]
    public T[] Array { get; set; } = [];

    [Key(1)]
    public T?[] NullableArray { get; set; } = [];
}

[TinyhandUnion(0, typeof(InterfaceElementA))]
[TinyhandUnion(1, typeof(InterfaceElementB))]
public partial interface IInterfaceElement
{
}

[TinyhandObject]
public partial record InterfaceElementA : IInterfaceElement
{
    [Key(0)]
    public int A { get; set; }
}

[TinyhandObject]
public partial record InterfaceElementB : IInterfaceElement
{
    [Key(0)]
    public string B { get; set; } = string.Empty;
}

[TinyhandObject(Structural = true)]
public partial class InterfaceElementClass
{
    [Key(0)]
    public IInterfaceElement?[] Array { get; set; } = [];

    [Key(1)]
    public List<IInterfaceElement?> List { get; set; } = [];

    [Key(2)]
    public partial IInterfaceElement? Property { get; set; }

    [Key(3)]
    public Dictionary<int, IInterfaceElement?> Map { get; set; } = [];
}

// The names are keywords or the names of the variables of the generated code.
[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class KeywordMemberClass
{
    public int @int { get; set; }

    public string @string { get; set; } = string.Empty;

    public List<int> @class { get; init; } = [];

    public KeywordMemberStruct? value { get; set; }

    public required int[] @event { get; set; }

    public int @default { get; private set; }

    public void Set(int value) => this.@default = value;
}

[TinyhandObject]
public partial struct KeywordMemberStruct
{
    [Key(0)]
    public int @new;

    [Key(1)]
    public int v { get; set; }

    [Key(2)]
    public int options { get; set; }

    [Key(3)]
    public int reader { get; set; }

    [Key(4)]
    public int writer { get; set; }

    [Key(5)]
    public int vd { get; set; }
}

/// <summary>
/// Checks the members which the generated code cannot simply read or assign.
/// </summary>
public class GeneratedInheritanceTest
{
    [Fact]
    public void MembersOfConstructedGenericBaseAreRestored()
    {
        var x = new InheritedGenericInt() { Value = 1, Array = [2, 3], Number = 4, Name = "a", };
        x.Set(5);
        foreach (var y in Copy(x))
        {
            CheckBase(y, 1, [2, 3], 5);
            Assert.Equal("a", y.Name);
        }

        var item = new InheritedGenericItem() { Value = new() { Id = 1, }, Array = [new() { Id = 2, }], Number = 4, };
        item.Set(new() { Id = 5, });
        Assert.All(Copy(item), y => CheckBase(y, new() { Id = 1, }, [new() { Id = 2, }], new() { Id = 5, }));

        static void CheckBase<T>(InheritedGenericBase<T> y, T value, T[] array, T other)
        {
            Assert.Equal(value, y.Value);
            Assert.Equal(array, y.Array);
            Assert.Equal(4, y.Number);
            Assert.Equal(other, y.Nullable);
            Assert.Equal(other, y.GetField());
            Assert.Equal([other], y.Map![1]!);
            Assert.Null(y.Map[2]);
        }
    }

    [Fact]
    public void MembersOfGenericBaseWithOtherTypeParametersAreRestored()
    {
        foreach (var x in Copy(new InheritedGenericSame<string, int>() { Value = "a", Array = ["b"], Other = 1, }))
        {
            Assert.Equal(("a", "b", 1), (x.Value, Assert.Single(x.Array), x.Other));
        }

        foreach (var x in Copy(new InheritedGenericSwap<string, int>() { Value = "a", Array = ["b"], Other = 1, }))
        {
            Assert.Equal(("a", "b", 1), (x.Value, Assert.Single(x.Array), x.Other));
        }

        foreach (var x in Copy(new InheritedGenericSwap<int, string>() { Value = 1, Array = [2], Other = "a", }))
        {
            Assert.Equal((1, 2, "a"), (x.Value, Assert.Single(x.Array), x.Other));
        }

        foreach (var x in Copy(new InheritedGenericSwap2<int>() { Value = "a", Other = 1, Last = 2, }))
        {
            Assert.Equal(("a", 1, 2), (x.Value, x.Other, x.Last));
        }

        foreach (var x in Copy(new InheritedGenericSwap3() { Value = "a", Other = 1.5, Last = 2.5, }))
        {
            Assert.Equal(("a", 1.5, 2.5), (x.Value, x.Other, x.Last));
        }
    }

    [Fact]
    public void ConstraintsOfGenericBaseAreSatisfied()
    {
        foreach (var x in Copy(new InheritedConstraintClass() { Map = { ["a"] = 1, }, NullableValue = 2, Item = new() { Id = 3, }, }))
        {
            Assert.Equal(KeyValuePair.Create("a", 1L), Assert.Single(x.Map));
            Assert.Equal((2, 3), (x.NullableValue, x.Item.Id));
        }

        Assert.All(Copy(new InheritedConstraintClass()), x => Assert.Null(x.NullableValue));
    }

    [Fact]
    public void NestedGenericBaseIsSupported()
    {
        foreach (var x in Copy(new InheritedInner() { Outer = "a", Pair = new(1, "b"), }))
        {
            Assert.Equal(("a", 1, "b"), (x.Outer, x.Pair.Key, x.Pair.Value));
        }

        foreach (var x in Copy(new InheritedOuter<double>.Derived() { Outer = 1.5, Pair = new(1, 2.5), Last = 3.5, }))
        {
            Assert.Equal((1.5, 1, 2.5, 3.5), (x.Outer, x.Pair.Key, x.Pair.Value, x.Last));
        }

        InheritedPrivateContainer.Check();
    }

    [Fact]
    public void PrivatePropertiesOfBaseAreRestored()
    {
        var x = new InheritedPrivateClass();
        x.Set(3);
        Assert.All(Copy(x), y => Assert.Equal((3, "a", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), 1), y.Get()));
        Assert.All(Copy(new InheritedPrivateClass()), y => Assert.Equal(0, y.Get().Id));
    }

    [Fact]
    public void InitOnlyInterfacesAreRestored()
    {
        foreach (var x in Copy(new InitInterfaceStruct() { List = [1, 2], Map = new Dictionary<int, string>() { [3] = "a", }, }))
        {
            Assert.Equal([1, 2], x.List);
            Assert.Equal("a", x.Map![3]);
        }

        foreach (var x in Copy(new InitInterfaceClass() { List = [1, 2], Map = new Dictionary<int, string>() { [3] = "a", }, Set = new HashSet<int>() { 4, }, }))
        {
            Assert.Equal([1, 2], x.List);
            Assert.Equal("a", x.Map[3]);
            Assert.Equal([4], x.Set!);
        }

        // Members which are not in the data are reconstructed (string keys).
        var empty = TinyhandSerializer.Deserialize<InitInterfaceClass>([0x80])!;
        Assert.Empty(empty.List);
        Assert.Empty(empty.Map);
        Assert.Null(empty.Set);
    }

    [Fact]
    public void ArraysOfNullableTypeParameterAreRestored()
    {
        foreach (var x in Copy(new NullableElementClass<int>() { Array = [1], NullableArray = [2, 3], NullableList = [4], List = [5], }))
        {
            Assert.Equal([1], x.Array);
            Assert.Equal([2, 3], x.NullableArray);
            Assert.Equal([4], x.NullableList!);
            Assert.Equal([5], x.List);
        }

        foreach (var x in Copy(new NullableElementClass<string>() { Array = ["1"], NullableArray = ["2", "3"], NullableList = ["4"], List = ["5"], }))
        {
            Assert.Equal(["1"], x.Array);
            Assert.Equal(["2", "3"], x.NullableArray);
            Assert.Equal(["4"], x.NullableList!);
            Assert.Equal(["5"], x.List);
        }

        foreach (var x in Copy(new NullableElementStruct<int>() { Array = [1], NullableArray = [2, null], }))
        {
            Assert.Equal([1], x.Array);
            Assert.Equal([2, null], x.NullableArray);
        }
    }

    [Fact]
    public void NullElementsOfInterfaceAreRestored()
    {
        var x = new InterfaceElementClass()
        {
            Array = [null, new InterfaceElementA() { A = 1, }, null],
            List = [new InterfaceElementB() { B = "b", }, null],
            Map = new() { [1] = null, [2] = new InterfaceElementA(), },
        };

        // An interface cannot be cloned.
        InterfaceElementClass[] copies = [TinyhandSerializer.Deserialize<InterfaceElementClass>(TinyhandSerializer.Serialize(x))!, TinyhandSerializer.DeserializeFromString<InterfaceElementClass>(TinyhandSerializer.SerializeToString(x))!];
        foreach (var y in copies)
        {
            Assert.Equal(x.Array, y.Array);
            Assert.Equal(x.List, y.List);
            Assert.Equal(x.Map, y.Map);
            Assert.Null(y.Property);
        }
    }

    [Fact]
    public void KeywordsAreValidMemberNames()
    {
        var x = new KeywordMemberClass() { @int = 1, @string = "a", @class = [2], value = new() { @new = 3, v = 4, options = 5, reader = 6, writer = 7, vd = 8, }, @event = [9], };
        x.Set(10);
        foreach (var y in Copy(x))
        {
            Assert.Equal((1, "a", 2, 9, 10), (y.@int, y.@string, Assert.Single(y.@class), Assert.Single(y.@event), y.@default));
            var s = y.value!.Value;
            Assert.Equal((3, 4, 5, 6, 7, 8), (s.@new, s.v, s.options, s.reader, s.writer, s.vd));
        }

        // The key does not contain the prefix.
        Assert.Equal(1, TinyhandSerializer.DeserializeFromString<KeywordMemberClass>("int=1, event={2}")!.@int);
    }

    internal static T[] Copy<T>(T value)
        where T : ITinyhandSerializable<T>, ITinyhandReconstructable<T>, ITinyhandCloneable<T>
        =>
        [
            TinyhandSerializer.DeserializeObject<T>(TinyhandSerializer.SerializeObject(value))!,
            TinyhandSerializer.DeserializeObjectFromUtf8<T>(TinyhandSerializer.SerializeObjectToUtf8(value))!,
            TinyhandSerializer.CloneObject(value)!,
        ];
}
