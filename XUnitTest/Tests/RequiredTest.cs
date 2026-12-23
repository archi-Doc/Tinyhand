// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Tinyhand;
using Xunit;

namespace XUnitTest.Tests;

[TinyhandObject]
public partial class RequiredBaseClass
{
    public RequiredBaseClass(int x)
    {
    }
}

[TinyhandObject]
public partial class RequiredTestClass : RequiredBaseClass
{
    [SetsRequiredMembers]
    public RequiredTestClass(int x, string text)
        : base(2)
    {
        this.X = x;
        this.Text = text;
    }

    public RequiredTestClass()
        : base(2)
    {
    }

    [Key(0)]
    public required int X { get; set; } = 49;

    [Key(1)]
    public required string Text { get; set; } = "Test";
}

[TinyhandObject]
public partial record class RequiredTestClass2([property: Key(2)] int Y)
{// Primary ctor (int), required true
    [Key(0)]
    public required int X { get; set; } = 49;

    [Key(1)]
    public required partial string Text2 { get; set; } = "Test";
}

// The default constructor is not declared, but it must be available as usual.
[TinyhandObject]
public partial class RequiredImplicitClass
{
    [Key(0)]
    public required int X { get; set; }
}

[TinyhandObject]
public partial class RequiredImplicitDerived : RequiredImplicitClass
{
    [Key(1)]
    public string Text { get; set; } = string.Empty;
}

[TinyhandObject]
public sealed partial record RequiredImplicitRecord
{
    [Key(0)]
    public required int X { get; init; }

    [Key(1)]
    public required string? Text { get; init; }
}

[TinyhandObject]
public abstract partial class RequiredAbstractBase<T>
{
    [Key(0)]
    public required T Value { get; init; }
}

[TinyhandObject]
public partial class RequiredAbstractDerived : RequiredAbstractBase<int>
{
    [Key(1)]
    public required partial string Text { get; set; }
}

// Primary constructor and base class.
[TinyhandObject]
public partial class RequiredPrimaryDerived(string text) : RequiredAbstractBase<string>
{
    [Key(1)]
    public string Text { get; set; } = text;
}

[TinyhandObject]
public partial record struct RequiredPrimaryStruct([property: Key(0)] int X)
{
    [Key(1)]
    public required int Y { get; set; }
}

// The base class has no default constructor.
[TinyhandObject]
public partial class RequiredWithoutDefaultConstructor : RequiredBaseClass2
{
    [Key(0)]
    public required int X { get; set; }
}

public class RequiredBaseClass2(int number)
{
    public int Number => number;
}

public class RequiredTest
{
    [Fact]
    public void DefaultConstructorIsAvailable()
    {
        Assert.All(GeneratedInheritanceTest.Copy(new RequiredImplicitClass() { X = 1, }), x => Assert.Equal(1, x.X));
        Assert.All(GeneratedInheritanceTest.Copy(new RequiredImplicitDerived() { X = 1, Text = "a", }), x => Assert.Equal((1, "a"), (x.X, x.Text)));
        Assert.All(GeneratedInheritanceTest.Copy(new RequiredImplicitRecord() { X = 1, Text = null, }), x => Assert.Equal((1, null), (x.X, x.Text)));
        Assert.All(GeneratedInheritanceTest.Copy(new RequiredAbstractDerived() { Value = 1, Text = "a", }), x => Assert.Equal((1, "a"), (x.Value, x.Text)));
    }

    [Fact]
    public void PrimaryConstructorIsCalled()
    {
        Assert.All(GeneratedInheritanceTest.Copy(new RequiredPrimaryDerived("a") { Value = "b", }), x => Assert.Equal(("b", "a"), (x.Value, x.Text)));
        Assert.All(GeneratedInheritanceTest.Copy(new RequiredPrimaryStruct(1) { Y = 2, }), x => Assert.Equal((1, 2), (x.X, x.Y)));
    }

    [Fact]
    public void BaseClassWithoutDefaultConstructorIsSupported()
    {
        var x = RequiredWithoutDefaultConstructor.UnsafeConstructor();
        x.X = 1;
        Assert.All(GeneratedInheritanceTest.Copy(x), y => Assert.Equal((1, 0), (y.X, y.Number)));
        Assert.DoesNotContain(typeof(RequiredWithoutDefaultConstructor).GetConstructors(), y => y.GetParameters().Length == 0);
    }

    [Fact]
    public void Test1()
    {
        var a = new RequiredTestClass(1, "a");
        a.X.Is(1);
        a.Text.Is("a");

        a = TinyhandSerializer.Deserialize<RequiredTestClass>(TinyhandSerializer.Serialize(a));
        a.X.Is(1);
        a.Text.Is("a");

        var b = RequiredTestClass.UnsafeConstructor();
        b.X.Is(49);
        b.Text.Is("Test");

        b = new()
        {
            X = 2,
            Text = "b",
        };

        b.X.Is(2);
        b.Text.Is("b");
    }
}
