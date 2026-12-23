// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using Tinyhand;
using Xunit;

namespace XUnitTest.Tests
{
    [TinyhandObject]
    public partial class MemberTypeClass
    {
        [Key(0)]
        public SortedSet<int> SortedSet { get; set; } = [];

        [Key(1)]
        public SortedSet<string>? NullableSortedSet { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [Key(2)]
        public List<SortedSet<MemberTypeItem>> SortedSetList { get; set; } = [];

        [Key(3)]
        public object[] Objects { get; set; } = [];

        [Key(4)]
        public object?[] NullableObjects { get; set; } = [];

        [Key(5)]
        public List<object?>? NullableObjectList { get; set; }

        [Key(6)]
        public MemberTypeNames.Object Object { get; set; } = new();

        [Key(7)]
        public MemberTypeNames.Object? NullableObject { get; set; }

        [Key(8)]
        public List<MemberTypeNames.String> Strings { get; set; } = [];
    }

    [TinyhandObject]
    public partial record MemberTypeItem : IComparable<MemberTypeItem>
    {
        [Key(0)]
        public int Value { get; set; }

        public int CompareTo(MemberTypeItem? other) => this.Value.CompareTo(other?.Value ?? 0);
    }

    [TinyhandObject]
    public partial class MemberTypeSet<T>
    {
        [Key(0)]
        public SortedSet<T> Values { get; set; } = [];
    }

    /// <summary>
    /// Checks the types of members for which the generator has to find a formatter.
    /// </summary>
    public class GeneratedMemberTypeTest
    {
        [Fact]
        public void MembersAreRestored()
        {
            var source = new MemberTypeClass()
            {
                SortedSet = [3, 1, 2],
                SortedSetList = [[new() { Value = 2 }, new() { Value = 1 }], []],
                Objects = [1, "a"],
                NullableObjects = [null, 2.5],
                NullableObjectList = [null, "b"],
                Object = new() { Value = 1 },
                NullableObject = new() { Value = 2 },
                Strings = [new() { Value = 3 }],
            };
            source.NullableSortedSet!.Add("a");

            Check(TinyhandSerializer.Deserialize<MemberTypeClass>(TinyhandSerializer.Serialize(source))!);
            Check(TinyhandSerializer.DeserializeFromUtf8<MemberTypeClass>(TinyhandSerializer.SerializeToUtf8(source))!);
            Check(TinyhandSerializer.Clone(source)!);

            var set = new MemberTypeSet<double>() { Values = [2, 1] };
            Assert.Equal([1d, 2d], TinyhandSerializer.Deserialize<MemberTypeSet<double>>(TinyhandSerializer.Serialize(set))!.Values);

            static void Check(MemberTypeClass value)
            {
                Assert.Equal([1, 2, 3], value.SortedSet);
                Assert.Contains("A", value.NullableSortedSet!); // The comparer of the initializer is kept.
                Assert.Equal([new() { Value = 1 }, new() { Value = 2 }], value.SortedSetList[0]);
                Assert.Empty(value.SortedSetList[1]);
                Assert.Equal(["1", "a"], Array.ConvertAll(value.Objects, x => x.ToString()));
                Assert.Equal([null, 2.5], value.NullableObjects);
                Assert.Equal([null, "b"], value.NullableObjectList!);
                Assert.Equal(1, value.Object.Value);
                Assert.Equal(2, value.NullableObject!.Value);
                Assert.Equal(3, Assert.Single(value.Strings).Value);
            }
        }
    }
}

#pragma warning disable SA1403 // File may only contain a single namespace

namespace MemberTypeNames
{
    /// <summary>
    /// Has the name of a primitive type.
    /// </summary>
    [TinyhandObject]
    public partial class Object
    {
        [Key(0)]
        public int Value { get; set; }
    }

    [TinyhandObject]
    public partial class String
    {
        [Key(0)]
        public int Value { get; set; }
    }
}
