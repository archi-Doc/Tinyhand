// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Arc;
using Tinyhand;
using Tinyhand.IO;
using Xunit;
using XUnitTest.Tests.Shapes;

#pragma warning disable CS0612 // Obsolete
#pragma warning disable CS0618 // Obsolete
#pragma warning disable CS8981 // The type name only contains lower-cased ascii characters.
#pragma warning disable SA1300 // Element should begin with an uppercase letter
#pragma warning disable SA1402 // File may only contain a single type
#pragma warning disable SA1403 // File may only contain a single namespace
#pragma warning disable SA1405 // Debug.Assert should provide message text
#pragma warning disable SA1502 // Element should not be on a single line
#pragma warning disable TG057 // SemaphoreLock is recommended

namespace XUnitTest.Tests.Shapes
{
    // A nullable struct which is written as a string.
    [TinyhandObject]
    public partial struct ShapeId : IStringConvertible<ShapeId>
    {
        [Key(0)]
        public int Value { get; set; }

        static int IStringConvertible<ShapeId>.MaxStringLength => 12;

        static bool IStringConvertible<ShapeId>.TryParse(ReadOnlySpan<char> source, out ShapeId @object, out int charsRead, IConversionOptions? conversionOptions)
        {
            charsRead = source.Length;
            @object = default;
            if (source.Length == 0 || source[0] != '#' || !int.TryParse(source.Slice(1), out var value))
            {
                return false;
            }

            @object = new() { Value = value };
            return true;
        }

        readonly int IStringConvertible<ShapeId>.GetStringLength() => -1;

        readonly bool IStringConvertible<ShapeId>.TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions)
            => destination.TryWrite($"#{this.Value}", out charsWritten);
    }

    [TinyhandObject(ImplicitMemberNameAsKey = true)]
    public partial class ShapeNullableMembers
    {
        public ShapeId? Id { get; set; }

        public List<ShapeId?> Ids { get; set; } = [];

        public ShapeId?[] Array { get; set; } = [];

        public DayOfWeek? Day { get; set; }
    }

    // Members which hide another member.
    [TinyhandObject]
    public partial class ShapeHiddenBase
    {
        [Key("a")]
        public int X { get; set; } = 3;

        [Key("c")]
        public ShapeChild Child { get; set; } = new() { Value = 4 };
    }

    [TinyhandObject]
    public partial class ShapeHidden : ShapeHiddenBase
    {
        [Key("b")]
        public new string X { get; set; } = "x";

        [Key("d")]
        public new int Child { get; set; } = 8;
    }

    [TinyhandObject]
    public partial class ShapeChild
    {
        [Key(0)]
        public int Value { get; set; } = 5;
    }

    // Private members of a base class.
    [TinyhandObject]
    public partial class ShapePrivateBase<T>
    {
        [Key("c")]
        private ShapeChild Child { get; init; } = new();

        [Key("i")]
        private ShapeId id;

        [Key("t")]
        private T? value;

        public void Set(T value)
        {
            this.Child.Value = 9;
            this.id = new() { Value = 8 };
            this.value = value;
        }

        public string GetText() => $"{this.Child?.Value} {this.id.Value} {this.value}";
    }

    [TinyhandObject]
    public partial class ShapePrivateDerived : ShapePrivateBase<string>
    {
        [Key("d")]
        public int X { get; set; }
    }

    [TinyhandObject(Structural = true)]
    public partial class ShapeStructuralChild
    {
        [Key(0)]
        public partial int Value { get; set; }
    }

    [TinyhandObject(Structural = true)]
    public partial class ShapeStructuralBase
    {
        [Key(0)]
        private ShapeStructuralChild child = new();

        [IgnoreMember]
        public ShapeStructuralChild Child => this.child;
    }

    [TinyhandObject(Structural = true)]
    public partial class ShapeStructuralDerived : ShapeStructuralBase
    {
        [Key(1)]
        public partial int X { get; set; }
    }

    // DeleteData() awaits the children, so it cannot use these locks.
    [TinyhandObject(Structural = true, LockMemberName = "lockObject")]
    public partial class ShapeStructuralLock
    {
        private readonly Lock lockObject = new();

        [Key(0)]
        public partial ShapeStructuralChild Child { get; set; } = new();
    }

    [TinyhandObject(Structural = true, LockMemberName = "lockObject")]
    public partial class ShapeStructuralObjectLock
    {
        private readonly object lockObject = new();

        [Key(0)]
        public partial ShapeStructuralChild Child { get; set; } = new();
    }

    // Properties without a backing field.
    [TinyhandObject]
    public partial class ShapeManualProperty<T>
    {
        private T? x;
        private List<T>? list;
        private int count;

        [Key(0)]
        public T? X { get => this.x; init => this.x = value; }

        [Key(1)]
        public List<T>? List { get => this.list; private set => this.list = value; }

        [Key(2)]
        private int Count { get => this.count - 1; set => this.count = value + 1; }

        public void Set(T value, int count)
        {
            this.List = [value];
            this.Count = count;
        }

        public string GetText() => $"{this.x} {this.list?.Count} {this.count}";
    }

    [TinyhandObject]
    public partial class ShapeManualPropertyDerived : ShapeManualProperty<int>
    {
        [Key(3)]
        public int Y { get; set; }
    }

    [TinyhandObject]
    public partial class ShapeManualPropertyDerived3<T> : ShapeManualProperty<T>
        where T : struct
    {
        [Key(3)]
        public int Y { get; set; }
    }

    [TinyhandObject]
    public partial class ShapeManualPropertyDerived2<T> : ShapeManualProperty<List<T>>
        where T : class
    {
        [Key(3)]
        public int Y { get; set; }
    }

    [TinyhandObject(ImplicitMemberNameAsKey = true)]
    public partial struct ShapeManualPropertyStruct
    {
        private int x;

        public int X { readonly get => this.x; init => this.x = value; }

        public string Text { get => field ?? "?"; init => field = value; }
    }

    // Null in a member that is not nullable.
#nullable disable
    [TinyhandObject]
    public partial class ShapeEmptyArray
    {
        [Key(0)]
        public int[] X { get; set; } = [];

        [Key(1)]
        public string[] Y { get; set; } = [];
    }
#nullable restore

    // The operators of the user are ambiguous for null.
    [TinyhandObject]
    public partial class ShapeOperator
    {
        public static bool operator ==(ShapeOperator? left, ShapeOperator? right) => throw new InvalidOperationException();

        public static bool operator !=(ShapeOperator? left, ShapeOperator? right) => throw new InvalidOperationException();

        public static bool operator ==(ShapeOperator? left, string? right) => throw new InvalidOperationException();

        public static bool operator !=(ShapeOperator? left, string? right) => throw new InvalidOperationException();

        [Key(0)]
        public ShapeOperator? Next { get; set; } = null;

        [Key(1)]
        public int Value { get; set; }

        public override bool Equals(object? obj) => throw new InvalidOperationException();

        public override int GetHashCode() => throw new InvalidOperationException();
    }

    // A constant which is converted by an operator.
    public class ShapeText
    {
        public string Text { get; init; } = string.Empty;

        public static implicit operator ShapeText(string text) => new() { Text = text };
    }

    [TinyhandObject]
    public partial class ShapeConvertedDefault
    {
        [Key(0, IgnoreKeyReservation = true)]
        public int X { get; set; }

        [IgnoreMember]
        public ShapeText Text { get; set; } = "abc";

        [Key(1)]
        public ShapeConverted Converted { get; set; } = 3;
    }

    [TinyhandObject]
    public partial class ShapeConverted
    {
        [Key(0)]
        public int Value { get; set; }

        public static implicit operator ShapeConverted(int value) => new() { Value = value };
    }

    // The copy constructor has fewer parameters than the other one.
    [TinyhandObject]
    public partial record ShapeRecordBase
    {
        protected ShapeRecordBase(int x, int y)
        {
            this.X = x;
            this.Y = y;
        }

        [Key(0)]
        public int X { get; set; }

        [Key(1)]
        public int Y { get; set; }
    }

    [TinyhandObject]
    public partial record ShapeRecord : ShapeRecordBase
    {
        public ShapeRecord(int x, int y)
            : base(x, y)
        {
        }

        [Key(2)]
        public int Z { get; set; }
    }

    [TinyhandObject]
    public partial class ShapeExplicitDefault : ITinyhandDefault
    {
        [Key(0)]
        public int Value { get; set; }

        bool ITinyhandDefault.CanSkipSerialization() => this.Value == 0;
    }

    [TinyhandObject]
    public partial class ShapeExplicitDefaultOwner
    {
        [Key(0)]
        public ShapeExplicitDefault X { get; set; } = new();

        [Key(1)]
        public ShapeExplicitDefault? Y { get; set; }
    }

    // The modifiers of partial properties.
    [TinyhandObject]
    public partial class ShapePartialBase
    {
        [Key(0)]
        public virtual partial int V { get; set; }

        [Key(1)]
        public int N { get; set; }

        [Key(2)]
        public virtual partial string S { get; set; } = "s";
    }

    [TinyhandObject]
    public partial class ShapePartial : ShapePartialBase
    {
        [Key(3)]
        public new partial int N { get; set; }

        [Key(4)]
        public partial (int First, string? Second) Tuple { get; set; }

        [Key(5)]
        public required partial Dictionary<string, (int A, int B)?>? Map { get; set; }
    }

    // Immutable wrappers.
    [TinyhandObject(AddImmutable = true)]
    public partial class ShapeImmutable<T>
    {
        [Key(0)]
        public T? X { get; set; }

        [Key(1)]
        private int p = 3;

        [Key(2)]
        public int Hidden { get; set; }

        protected int P => this.p;
    }

    [TinyhandObject(AddImmutable = true)]
    public partial class ShapeImmutableDerived : ShapeImmutable<int>
    {
        [Key(3)]
        public new string Hidden { get; set; } = "h";
    }

    [TinyhandObject]
    public partial class ShapeEnumDefault
    {
        [Key("i")]
        public int I { get; set; } = 3;

        [Key("e")]
        public DayOfWeek E { get; set; } = DayOfWeek.Friday;

        [Key("n")]
        public DayOfWeek? N { get; set; } = DayOfWeek.Monday;
    }

    [TinyhandObject]
    public partial struct ShapeEnumDefaultStruct
    {
        public ShapeEnumDefaultStruct()
        {
        }

        [Key("e")]
        public DayOfWeek E { get; set; } = DayOfWeek.Friday;
    }

    // A union target in a closed generic class.
    [TinyhandObject]
    [TinyhandUnion(0, typeof(ShapeHolder<int>.Item))]
    [TinyhandUnion(1, typeof(ShapeHolder<string>.Item))]
    public partial interface IShapeUnion
    {
    }

    [TinyhandObject]
    public partial class ShapeHolder<T>
    {
        [TinyhandObject]
        public partial class Item : IShapeUnion
        {
            [Key(0)]
            public T? Value { get; set; }
        }
    }

    // A member with the name of the derived type.
    [TinyhandObject]
    public partial class ShapeEntity
    {
        [Key(0)]
        public string ShapeItem { get; private set; } = string.Empty;

        public void Set(string value) => this.ShapeItem = value;
    }

    [TinyhandObject]
    public partial class ShapeItem : ShapeEntity
    {
        [Key(1)]
        public int V { get; init; }
    }

    // Elements of a private type.
    [TinyhandObject]
    public partial class ShapePrivateElement
    {
        [Key(0)]
        private List<Inner> list = [];

        [Key(1)]
        private Inner[] array = [];

        [Key(2)]
        private List<Inner?[]>? nested;

        public void Set(int value)
        {
            this.list = [new() { V = value }];
            this.array = [new() { V = value + 1 }, new()];
            this.nested = [[null, new() { V = value + 2 }]];
        }

        public string GetText() => $"{this.list[0].V} {this.array[0].V} {this.array.Length} {this.nested?[0][1]?.V}";

        [TinyhandObject]
        private partial class Inner
        {
            [Key(0)]
            public int V { get; set; }
        }
    }

    [TinyhandObject]
    public partial class ShapeRequired
    {
        [Key(0, PropertyName = "X", PropertyAccessibility = PropertyAccessibility.GetterOnly)]
        public required int x;

        [Key(1, PropertyName = "Y", PropertyAccessibility = PropertyAccessibility.ProtectedSetter)]
        public required int y;

        [Key(2, PropertyName = "Z")]
        private int z;
    }

    public interface IShapeName
    {
        string Name { get; set; }
    }

    [TinyhandObject(ImplicitMemberNameAsKey = true, IncludePrivateMembers = true)]
    public partial class ShapeIndexer : IShapeName
    {
        public int X { get; set; }

        string IShapeName.Name { get; set; } = "name";

        public int this[int i]
        {
            get => this.X;
            set => this.X = value;
        }
    }

    [TinyhandObject(Structural = true, EnumAsString = true, ImplicitMemberNameAsKey = true)]
    public partial class ShapeMemberNames
    {
        public readonly string R = "r";

        public int Unsafe { get; set; }

        public DayOfWeek Enum { get; set; }

        public partial DayOfWeek Day { get; set; }

        public int Tinyhand { get; set; }

        public int System { get; set; }
    }

    [TinyhandObject]
    public partial class ShapeObsolete
    {
        [Obsolete]
        [Key(0)]
        public int A { get; set; }

        [Obsolete("text")]
        [Key(1)]
        public string? B { get; init; }
    }
}

// The names of the generated files differ only in case, or contain @.
namespace XUnitTest.Tests.Shapes.IO
{
    [TinyhandObject]
    public partial class ShapeNamespace
    {
        [Key(0)]
        public int X { get; set; }
    }
}

namespace XUnitTest.Tests.Shapes.Io
{
    [TinyhandObject]
    public partial class ShapeNamespace
    {
        [Key(0)]
        public string X { get; set; } = string.Empty;
    }
}

namespace XUnitTest.Tests.Shapes.Tinyhand
{
    [TinyhandObject(Structural = true)]
    public partial class ShapeNamespace
    {
        [Key(0)]
        public partial int X { get; set; }
    }
}

namespace XUnitTest.Tests.Shapes.@event.@int
{
    [TinyhandObject]
    public partial struct @struct
    {
        [Key(0)]
        public int @for { readonly get; init; }
    }

    [TinyhandObject]
    public partial class @new<@in>
    {
        [Key(0)]
        public @in? @is { get; init; }

        [TinyhandObject]
        public partial class @base
        {
            [Key(0)]
            public @in? @as { get; init; }
        }
    }

    [TinyhandObject]
    public partial class @class : @new<int>
    {
        [Key(1)]
        public List<@struct> @params { get; init; } = [];

        [Key(2)]
        public @struct? @void { get; set; }

        [Key(3)]
        public @new<string>.@base? @do { get; set; }
    }
}

namespace XUnitTest.Tests
{
    /// <summary>
    /// Types for which the generated code was wrong, or could not be compiled.
    /// </summary>
    public class GeneratorShapeTest
    {
        [Fact]
        public void NullableStringConvertible()
        {
            var value = new ShapeNullableMembers() { Id = new() { Value = 6 }, Ids = [new() { Value = 7 }, null], Array = [null, new() { Value = 8 }], Day = DayOfWeek.Friday, };
            Assert.Contains("\"#6\"", TinyhandSerializer.SerializeToString(value));
            foreach (var x in Copies(value))
            {
                Assert.Equal(value.Id, x.Id);
                Assert.Equal(value.Ids, x.Ids);
                Assert.Equal(value.Array, x.Array);
                Assert.Equal(value.Day, x.Day);
            }

            Assert.Null(Copies(new ShapeNullableMembers())[0].Id);
            Assert.Equal(3, TinyhandSerializer.DeserializeFromString<ShapeNullableMembers>("Id = {3}")!.Id!.Value.Value);
        }

        [Fact]
        public void HiddenMembers()
        {
            var value = new ShapeHidden() { X = "z", Child = 7, };
            ((ShapeHiddenBase)value).X = 9;
            ((ShapeHiddenBase)value).Child.Value = 6;
            foreach (var x in Copies(value))
            {
                Assert.Equal((9, 6, "z", 7), Get(x));
            }

            // The missing members of the base class do not replace those of the derived class.
            Assert.Equal((3, 4, "y", 2), Get(TinyhandSerializer.DeserializeFromString<ShapeHidden>("b = y, d = 2")!));
            Assert.Equal((1, 4, "x", 8), Get(TinyhandSerializer.DeserializeFromString<ShapeHidden>("a = 1")!));

            static (int X, int Child, string HidingX, int HidingChild) Get(ShapeHidden x)
                => (((ShapeHiddenBase)x).X, ((ShapeHiddenBase)x).Child.Value, x.X, x.Child);
        }

        [Fact]
        public void PrivateMembersOfTheBaseClass()
        {
            var value = new ShapePrivateDerived() { X = 1 };
            value.Set("t");
            Assert.All(Copies(value), x => Assert.Equal("9 8 t", x.GetText()));
            Assert.Equal("5 0 ", TinyhandSerializer.Deserialize<ShapePrivateDerived>([0x80])!.GetText());

            var root = new JournalTester();
            var structural = new ShapeStructuralDerived();
            ((IStructuralObject)structural).SetupStructure(root);
            Assert.Same(structural, ((IStructuralObject)structural.Child).StructuralParent);
            structural.Child.Value = 5;
            structural.X = 6;

            var replayed = new ShapeStructuralDerived();
            Assert.True(JournalHelper.ReplayJournal(replayed, root.GetJournal()));
            Assert.Equal((5, 6), (replayed.Child.Value, replayed.X));
            foreach (var x in Copies(structural))
            {
                Assert.Equal((5, 6), (x.Child.Value, x.X));
            }

            var deserialized = TinyhandSerializer.Deserialize<ShapeStructuralDerived>(TinyhandSerializer.Serialize(structural))!;
            Assert.Same(deserialized, ((IStructuralObject)deserialized.Child).StructuralParent);
        }

        [Fact]
        public async Task StructuralObjectsWithSynchronousLocks()
        {
            var value = new ShapeStructuralLock();
            var value2 = new ShapeStructuralObjectLock();
            value.Child.Value = 1;
            value2.Child.Value = 2;
            Assert.True(await ((IStructuralObject)value).StoreData(StoreMode.StoreOnly));
            Assert.True(await ((IStructuralObject)value2).StoreData(StoreMode.StoreOnly));
            await ((IStructuralObject)value).DeleteData(default, true);
            await ((IStructuralObject)value2).DeleteData(default, true);
            Assert.Equal(1, Copies(value)[0].Child.Value);
            Assert.Equal(2, Copies(value2)[0].Child.Value);
        }

        [Fact]
        public void PropertiesWithoutABackingField()
        {
            var value = new ShapeManualPropertyDerived() { X = 3, Y = 5 };
            value.Set(4, 7);
            Assert.Equal("3 1 8", value.GetText());
            Assert.All(Copies(value), x => Assert.Equal(("3 1 8", 5), (x.GetText(), x.Y)));

            var value2 = new ShapeManualProperty<string>() { X = "x" };
            value2.Set("y", 7);
            Assert.All(Copies(value2), x => Assert.Equal("x 1 8", x.GetText()));

            var value3 = new ShapeManualPropertyDerived2<string>() { X = ["a"] };
            value3.Set(["b"], 7);
            Assert.All(Copies(value3), x => Assert.Equal(("a", "b", 8), (x.X![0], x.List![0][0], int.Parse(x.GetText().Split(' ')[^1]))));

            var value5 = new ShapeManualPropertyDerived3<int>() { X = 3 };
            value5.Set(4, 7);
            Assert.All(Copies(value5), x => Assert.Equal("3 1 8", x.GetText()));

            var value4 = new ShapeManualPropertyStruct() { X = 4, Text = "t" };
            Assert.All(Copies(value4), x => Assert.Equal((4, "t"), (x.X, x.Text)));
        }

        [Fact]
        public void NullInsteadOfAnEmptyArray()
        {
            Assert.Equal([0x92, 0xC0, 0xC0], TinyhandSerializer.Serialize(new ShapeEmptyArray() { X = null, Y = null }));
            Assert.Equal([0x92, 0xC0, 0xC0], TinyhandSerializer.Serialize(new ShapeEmptyArray()));
            Assert.Equal([0x92, 0x91, 1, 0x91, 0xC0], TinyhandSerializer.Serialize(new ShapeEmptyArray() { X = [1], Y = [null] }));
        }

        [Fact]
        public void OperatorsOfTheUserAreNotCalled()
        {
            var value = new ShapeOperator() { Value = 1, Next = new() { Value = 2 } };
            Assert.All(Copies(value), x => Assert.Equal((1, 2, true), (x.Value, x.Next!.Value, x.Next.Next is null)));
            Assert.Null(TinyhandSerializer.Clone<ShapeOperator>(null!));

            Assert.All(Copies(new ShapeConvertedDefault()), x => Assert.Equal(3, x.Converted.Value));
        }

        [Fact]
        public void CopyConstructorOfARecordIsNotUsed()
            => Assert.All(Copies(new ShapeRecord(1, 2) { Z = 3 }), x => Assert.Equal((1, 2, 3), (x.X, x.Y, x.Z)));

        [Fact]
        public void ExplicitDefaultInterface()
        {
            Assert.Equal([0x92, 0xC0, 0xC0], TinyhandSerializer.Serialize(new ShapeExplicitDefaultOwner()));
            var value = new ShapeExplicitDefaultOwner() { X = new() { Value = 1 }, Y = new() { Value = 2 } };
            Assert.All(Copies(value), x => Assert.Equal((1, 2), (x.X.Value, x.Y!.Value)));
        }

        [Fact]
        public void ModifiersOfPartialProperties()
        {
            var value = new ShapePartial() { V = 1, N = 2, Tuple = (3, "t"), Map = new() { ["a"] = (4, 5), ["b"] = null } };
            ((ShapePartialBase)value).N = 6;
            foreach (var x in Copies(value))
            {
                Assert.Equal((1, 2, 6, "s", "t"), (x.V, x.N, ((ShapePartialBase)x).N, x.S, x.Tuple.Second));
                Assert.Equal(5, x.Map!["a"]!.Value.B);
                Assert.Null(x.Map["b"]);
            }
        }

        [Fact]
        public void ImmutableWrappers()
        {
            var value = new ShapeImmutable<string>() { X = "x" }.ToImmutable();
            Assert.Equal(("x", 3), (value.X, value.p));

            var derived = new ShapeImmutableDerived() { X = 1, Hidden = "a" }.CloneAndToImmutable();
            Assert.Equal((1, 3, "a"), (derived.X, derived.p, derived.Hidden));
            Assert.All(Copies(derived), x => Assert.Equal((1, 3, "a"), (x.X, x.p, x.Hidden)));
        }

        [Fact]
        public void MissingEnumsAreReset()
        {
            var value = new ShapeEnumDefault() { I = 9, E = DayOfWeek.Sunday, N = null };
            var reader = new TinyhandReader([0x80]);
            TinyhandSerializer.DeserializeObject(ref reader, ref value, TinyhandSerializerOptions.Standard);
            Assert.Equal((3, DayOfWeek.Friday), (value!.I, value.E));
            Assert.Equal(DayOfWeek.Friday, TinyhandSerializer.Deserialize<ShapeEnumDefaultStruct>([0x80]).E);
            Assert.Equal(DayOfWeek.Friday, TinyhandSerializer.Reconstruct<ShapeEnumDefaultStruct>().E);
        }

        [Fact]
        public void UnionTargetInAGenericClass()
        {
            foreach (var x in Copies<IShapeUnion>(new ShapeHolder<int>.Item() { Value = 5 }, false))
            {
                Assert.Equal(5, Assert.IsType<ShapeHolder<int>.Item>(x).Value);
            }

            foreach (var x in Copies<IShapeUnion>(new ShapeHolder<string>.Item() { Value = "s" }, false))
            {
                Assert.Equal("s", Assert.IsType<ShapeHolder<string>.Item>(x).Value);
            }
        }

        [Fact]
        public void NamesInTheGeneratedCode()
        {
            var item = new ShapeItem() { V = 2 };
            item.Set("a");
            Assert.All(Copies(item), x => Assert.Equal(("a", 2), (((ShapeEntity)x).ShapeItem, x.V)));

            var element = new ShapePrivateElement();
            element.Set(1);
            Assert.All(Copies(element), x => Assert.Equal("1 2 2 3", x.GetText()));

            var required = new ShapeRequired() { x = 1, y = 2 };
            required.Z = 3;
            Assert.All(Copies(required), x => Assert.Equal((1, 2, 3), (x.X, x.Y, x.Z)));

            var indexer = new ShapeIndexer() { X = 1 };
            ((IShapeName)indexer).Name = "other";
            Assert.All(Copies(indexer), x => Assert.Equal((1, "name"), (x[0], ((IShapeName)x).Name)));

            var names = new ShapeMemberNames() { Unsafe = 1, Enum = DayOfWeek.Friday, Day = DayOfWeek.Monday, Tinyhand = 2, System = 3 };
            Assert.All(Copies(names), x => Assert.Equal((1, DayOfWeek.Friday, DayOfWeek.Monday, 2, 3, "r"), (x.Unsafe, x.Enum, x.Day, x.Tinyhand, x.System, x.R)));

            Assert.All(Copies(new ShapeObsolete() { A = 1, B = "b" }), x => Assert.Equal((1, "b"), (x.A, x.B)));

            Assert.Equal(1, Copies(new Shapes.IO.ShapeNamespace() { X = 1 })[0].X);
            Assert.Equal("a", Copies(new Shapes.Io.ShapeNamespace() { X = "a" })[0].X);
            Assert.Equal(2, Copies(new Shapes.Tinyhand.ShapeNamespace() { X = 2 })[0].X);

            var keywords = new Shapes.@event.@int.@class() { @is = 1, @params = [new() { @for = 2 }], @void = new() { @for = 3 }, @do = new() { @as = "a" } };
            Assert.All(Copies(keywords), x => Assert.Equal((1, 2, 3, "a"), (x.@is, x.@params[0].@for, x.@void!.Value.@for, x.@do!.@as)));
        }

        private static T[] Copies<T>(T value, bool clone = true)
        {
            var list = new List<T>()
            {
                TinyhandSerializer.Deserialize<T>(TinyhandSerializer.Serialize(value))!,
                TinyhandSerializer.DeserializeFromString<T>(TinyhandSerializer.SerializeToString(value))!,
            };

            if (clone)
            {
                list.Add(TinyhandSerializer.Clone(value)!);
            }

            return list.ToArray();
        }
    }
}
