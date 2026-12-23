// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using Tinyhand;
using Xunit;

namespace XUnitTest.Tests;

[TinyhandObject]
public partial class ArrayMemberItem
{
    [Key(0)]
    public int Value { get; set; }
}

[TinyhandObject]
public partial class ArrayMembers
{
    [Key(0)]
    public int[]?[] NullableArrays { get; set; } = [];

    [Key(1)]
    public List<int[]>[] Lists { get; set; } = [];

    [Key(2)]
    public Dictionary<string, int[]>[] Dictionaries { get; set; } = [];

    [Key(3)]
    public KeyValuePair<int, byte[]>[] Pairs { get; set; } = [];

    [Key(4)]
    public Tuple<int[]>[] Tuples { get; set; } = [];

    [Key(5)]
    public ArrayMemberItem[]?[] Items { get; set; } = [];

    [Key(6)]
    public int[][] Jagged { get; set; } = [];

    [Key(7)]
    public List<int>[][] JaggedLists { get; set; } = [];

    [Key(8)]
    public List<int[]?> NullableArrayList { get; set; } = [];

    [Key(9)]
    public int[]?[]? Nullable { get; set; }

    [Key(10)]
    public int[][]?[] Deep { get; set; } = [];

    [Key(11)]
    public string?[][] NullableTexts { get; set; } = [];

    [Key(12)]
    public int?[][] NullableValues { get; set; } = [];

    [Key(13)]
    public (int Number, int[] Array)[] ValueTuples { get; set; } = [];

    [Key(14)]
    public List<int[]?>?[] NullableLists { get; set; } = [];

    [Key(15)]
    public int[][,] MultiDimensional { get; set; } = [];
}

[TinyhandObject]
public partial class GenericArrayMembers<T>
{
    [Key(0)]
    public T[][] Jagged { get; set; } = [];

    [Key(1)]
    public List<T[]>[] Lists { get; set; } = [];

    [Key(2)]
    public List<T[]> ArrayList { get; set; } = [];

    [Key(3)]
    public Nested[] NestedArray { get; set; } = [];

    [Key(4)]
    public List<Nested> NestedList { get; set; } = [];

    [Key(5)]
    public T[][,]? MultiDimensional { get; set; }

    [TinyhandObject]
    public partial class Nested
    {
        [Key(0)]
        public T Value { get; set; } = default!;
    }
}

public class GeneratedArrayMemberTest
{
    private static readonly int[,] MultiDimensionalArray =
    {
        { 1, 2 },
        { 3, 4 },
    };

    [Fact]
    public void ArraysOfCollectionsAreRestored()
    {
        var source = new ArrayMembers()
        {
            NullableArrays = [[1, 2], null, []],
            Lists = [[[1], [2, 3]], []],
            Dictionaries = [new() { ["a"] = [1], }, []],
            Pairs = [new(1, [2, 3]), new(4, [])],
            Tuples = [new([1, 2]), new([])],
            Items = [[new() { Value = 1 }], null],
            Jagged = [[1], [], [2, 3]],
            JaggedLists = [[[1, 2], []], []],
            NullableArrayList = [[1], null],
            Nullable = [[1], null],
            Deep = [[[1], [2, 3]], null, []],
            NullableTexts = [["a", null], []],
            NullableValues = [[1, null], []],
            ValueTuples = [(1, [2]), (3, [])],
            NullableLists = [[[1], null], null],
            MultiDimensional = [MultiDimensionalArray],
        };

        var result = TinyhandSerializer.Deserialize<ArrayMembers>(TinyhandSerializer.Serialize(source))!;
        Check(result);
        Check(TinyhandSerializer.DeserializeFromString<ArrayMembers>(TinyhandSerializer.SerializeToString(source))!);
        Check(TinyhandSerializer.Clone(source)!);
        Assert.Equal(TinyhandSerializer.Serialize(source), TinyhandSerializer.Serialize(result));

        static void Check(ArrayMembers x)
        {
            Assert.Equal([[1, 2], null, []], x.NullableArrays);
            Assert.Equal([1], x.Lists[0][0]);
            Assert.Equal([2, 3], x.Lists[0][1]);
            Assert.Empty(x.Lists[1]);
            Assert.Equal([1], x.Dictionaries[0]["a"]);
            Assert.Empty(x.Dictionaries[1]);
            Assert.Equal(1, x.Pairs[0].Key);
            Assert.Equal([2, 3], x.Pairs[0].Value);
            Assert.Empty(x.Pairs[1].Value);
            Assert.Equal([1, 2], x.Tuples[0].Item1);
            Assert.Equal(1, x.Items[0]![0].Value);
            Assert.Null(x.Items[1]);
            Assert.Equal([[1], [], [2, 3]], x.Jagged);
            Assert.Equal([1, 2], x.JaggedLists[0][0]);
            Assert.Empty(x.JaggedLists[1]);
            Assert.Equal([[1], null], x.NullableArrayList);
            Assert.Equal([[1], null], x.Nullable);
            Assert.Equal([2, 3], x.Deep[0]![1]);
            Assert.Null(x.Deep[1]);
            Assert.Empty(x.Deep[2]!);
            Assert.Equal(["a", null], x.NullableTexts[0]);
            Assert.Equal([1, null], x.NullableValues[0]);
            Assert.Equal(1, x.ValueTuples[0].Number);
            Assert.Equal([2], x.ValueTuples[0].Array);
            Assert.Equal([[1], null], x.NullableLists[0]);
            Assert.Null(x.NullableLists[1]);
            Assert.Equal(4, x.MultiDimensional[0][1, 1]);
        }
    }

    [Fact]
    public void ArraysOfTypeParametersAreRestored()
    {
        var texts = new GenericArrayMembers<string>()
        {
            Jagged = [["a"], []],
            Lists = [[["b"], []]],
            ArrayList = [["c"], []],
            NestedArray = [new() { Value = "d" }],
            NestedList = [new() { Value = "e" }],
            MultiDimensional = [new string[1, 2]],
        };

        texts.MultiDimensional[0][0, 0] = "f";
        texts.MultiDimensional[0][0, 1] = "g";
        var texts2 = TinyhandSerializer.Deserialize<GenericArrayMembers<string>>(TinyhandSerializer.Serialize(texts))!;
        Assert.Equal([["a"], []], texts2.Jagged);
        Assert.Equal(["b"], texts2.Lists[0][0]);
        Assert.Equal([["c"], []], texts2.ArrayList);
        Assert.Equal("d", texts2.NestedArray[0].Value);
        Assert.Equal("e", texts2.NestedList[0].Value);
        Assert.Equal("g", texts2.MultiDimensional![0][0, 1]);

        var numbers = new GenericArrayMembers<int>()
        {
            Jagged = [[1], []],
            Lists = [[[2], []]],
            ArrayList = [[3], []],
            NestedArray = [new() { Value = 4 }],
            NestedList = [new() { Value = 5 }],
            MultiDimensional = [MultiDimensionalArray],
        };

        var numbers2 = TinyhandSerializer.Deserialize<GenericArrayMembers<int>>(TinyhandSerializer.Serialize(numbers))!;
        Assert.Equal([[1], []], numbers2.Jagged);
        Assert.Equal([2], numbers2.Lists[0][0]);
        Assert.Equal([[3], []], numbers2.ArrayList);
        Assert.Equal(4, numbers2.NestedArray[0].Value);
        Assert.Equal(5, numbers2.NestedList[0].Value);
        Assert.Equal(MultiDimensionalArray, numbers2.MultiDimensional![0]);
    }
}
