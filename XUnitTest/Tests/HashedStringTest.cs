// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Tinyhand.Tests;

[TinyhandGenerateHash("..\\Resources\\strings.tinyhand")]
[TinyhandGenerateHash("../Resources/strings2.tinyhand")]
public static partial class Hashed
{
}

public class HashedStringTest
{
    public string Data1 = "a = \"A\", b = \"BB\", c = \"CCC\", d = \"DDDD\"";
    public string Data2 = "a = \"A\", b = null, c = \"111\", e = \"22222\"";
    public string Data3 = "a = \"あ\", e = null";

    [Fact]
    public void Test1()
    {
        using var ms1 = new MemoryStream(Encoding.UTF8.GetBytes(Data1));
        using var ms2 = new MemoryStream(Encoding.UTF8.GetBytes(Data2));
        using var ms3 = new MemoryStream(Encoding.UTF8.GetBytes(Data3));

        HashedString.LoadStream("en", ms1);
        ms1.Position = 0;

        HashedString.Get("a").Is("A");
        HashedString.Get("b").Is("BB");
        HashedString.Get("c").Is("CCC");
        HashedString.Get("d").Is("DDDD");
        HashedString.Get("e").Is(HashedString.NotFoundMessage);

        HashedString.LoadStream("en", ms2, true);
        ms2.Position = 0;

        HashedString.Get("a").Is("A");
        HashedString.Get("b").Is(HashedString.NotFoundMessage);
        HashedString.Get("c").Is("111");
        HashedString.Get("d").Is(HashedString.NotFoundMessage);
        HashedString.Get("e").Is("22222");

        HashedString.LoadStream("en", ms1, true);
        ms1.Position = 0;
        HashedString.LoadStream("en", ms2);
        ms2.Position = 0;

        HashedString.Get("a").Is("A");
        HashedString.Get("b").Is("BB");
        HashedString.Get("c").Is("CCC"); // Not overwritten
        HashedString.Get("d").Is("DDDD");
        HashedString.Get("e").Is("22222");

        HashedString.LoadStream("ja", ms3);
        ms3.Position = 0;
        HashedString.TrySetCurrentCulture("ja");

        HashedString.Get("a").Is("あ"); // Overwritten
        HashedString.Get("b").Is("BB");
        HashedString.Get("c").Is("CCC");
        HashedString.Get("d").Is("DDDD");
        HashedString.Get("e").Is("22222");
    }

    [Fact]
    public void Test2()
    {
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        HashedString.LoadAssembly(null, asm, "Resources.strings.tinyhand");
        HashedString.LoadAssembly(null, asm, "Resources.strings2.tinyhand");

        HashedString.Get(Hashed.NameA).Is("a");
        HashedString.Get(Hashed.NameA).IsNot("A");
        HashedString.Get(Hashed.NameB).Is("b");
        HashedString.Get(Hashed.NameD).Is("d");
        HashedString.Get(Hashed.GroupA.NameX).Is("&X");
        HashedString.Get(Hashed.GroupA.NameY).Is("Y");

        HashedString.Get("NameA").Is("a");
        HashedString.Get("Namea").IsNot("a");
        HashedString.Get("GroupA.NameX").Is("&X");
    }

    [Fact]
    public void CultureNamesAreNormalized()
    {
        using var restore = new RestoreCulture();
        Load("fr-fr", "NormalizedA = \"un\"");
        Load("FR-FR", "NormalizedB = \"deux\"");

        Assert.True(HashedString.TrySetCurrentCulture("Fr-fR"));
        Assert.Equal("fr-FR", HashedString.CurrentCultureName);
        Assert.Equal("fr-FR", HashedString.CurrentCulture.Name);
        Assert.Equal("un", HashedString.Get("NormalizedA"));
        Assert.Equal("deux", HashedString.Get("NormalizedB"));

        Load("JA", "NormalizedC = \"c\"");
        Assert.True(HashedString.TrySetCurrentCulture("ja-jp"));
        Assert.Equal("ja-JP", HashedString.CurrentCultureName);
        Assert.Equal("c", HashedString.Get("NormalizedC"));
    }

    [Fact]
    public void UnavailableCulturesAreRejected()
    {
        using var restore = new RestoreCulture();
        var name = HashedString.CurrentCultureName;

        Assert.False(HashedString.TrySetCurrentCulture("it-IT")); // No strings
        Assert.False(HashedString.TrySetCurrentCulture("not a culture"));
        Assert.Throws<ArgumentNullException>(() => HashedString.TrySetCurrentCulture(null!));
        Assert.Throws<ArgumentNullException>(() => HashedString.SetDefaultCulture(null!));
        Assert.Equal(name, HashedString.CurrentCultureName);

        Load(null, "AfterNullA = \"a\""); // The default culture is still valid.
        Assert.Equal("a", HashedString.Get("AfterNullA"));

        Load("not a culture", "CustomA = \"custom\""); // The name does not need to be known to the runtime.
        Assert.True(HashedString.TrySetCurrentCulture("not a culture"));
        Assert.Equal("not a culture", HashedString.CurrentCultureName);
        Assert.Equal(CultureInfo.InvariantCulture, HashedString.CurrentCulture);
        Assert.Equal("custom", HashedString.Get("CustomA"));
    }

    [Fact]
    public void DefaultCultureIsUsedForMissingStrings()
    {
        using var restore = new RestoreCulture();
        Load("de-DE", "FallbackA = \"A de\", FallbackB = \"B de\"");
        Load("es-ES", "FallbackA = \"A es\"");

        try
        {
            HashedString.SetDefaultCulture("de-de");
            Assert.True(HashedString.TrySetCurrentCulture("es-ES"));
            Assert.Equal("A es", HashedString.Get("FallbackA"));
            Assert.Equal("B de", HashedString.Get("FallbackB"));

            Load(null, "FallbackC = \"C {0} {1} {2}\"");
            Assert.Equal("C 1 2 3", HashedString.Get(HashedString.IdentifierToHash("FallbackC"), 1, 2, 3));
            Assert.True(HashedString.TryGet("FallbackC", out var text));
            Assert.Equal("C {0} {1} {2}", text);

            Assert.False(HashedString.TryGet("FallbackD", out _));
            Assert.Equal(string.Empty, HashedString.GetOrEmpty("FallbackD"));
            Assert.Equal("FallbackD", HashedString.GetOrIdentifier("FallbackD"));
            Assert.Equal("x", HashedString.GetOrAlternative("FallbackD", "x"));
            Assert.Equal("x", HashedString.GetOrAlternative(1, "x"));
            Assert.Equal(string.Empty, HashedString.GetOrEmpty(1));

            HashedString.SetDefaultCulture("pt-BR"); // No strings yet
            Assert.Equal(HashedString.NotFoundMessage, HashedString.Get("FallbackB"));
        }
        finally
        {
            HashedString.SetDefaultCulture("en");
        }
    }

    [Fact]
    public void FormatsStrings()
    {
        using var restore = new RestoreCulture();
        Load(null, "Format1 = \"<{0}>\", Format2 = \"<{0}, {1}>\", DayOfWeek = {Monday = \"Mon\"}", true);

        Assert.Equal("<1>", HashedString.Get(HashedString.IdentifierToHash("Format1"), 1));
        Assert.Equal("<1, 2>", HashedString.Get(HashedString.IdentifierToHash("Format2"), 1, 2));
        Assert.Equal("Mon", HashedString.FromEnum(DayOfWeek.Monday));
        Assert.Equal(HashedString.NotFoundMessage, HashedString.FromEnum(DayOfWeek.Friday));
        Assert.Equal(0, TestHelper.MeasureAllocation(static () => HashedString.FromEnum(DayOfWeek.Monday)));
    }

    [Theory]
    [InlineData(HashedString.MaxKeyLength)] // The identifier fills the buffer of FromEnum().
    [InlineData(HashedString.MaxKeyLength + 1)]
    [InlineData(500)]
    public void LongEnumIdentifierIsFound(int length)
    {
        using var restore = new RestoreCulture();
        var name = new string('a', length - "LongKind.".Length);
        Load(null, $"LongKind = {{ {name} = \"{length}\" }}");

        // Such a name is too long for the source code.
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("HashedStringTest"), AssemblyBuilderAccess.Run).DefineDynamicModule("HashedStringTest");
        var builder = module.DefineEnum("LongKind", TypeAttributes.Public, typeof(int));
        builder.DefineLiteral(name, 1);
        var type = builder.CreateType();
        var fromEnum = typeof(HashedString).GetMethod(nameof(HashedString.FromEnum))!.MakeGenericMethod(type);
        Assert.Equal(length.ToString(CultureInfo.InvariantCulture), fromEnum.Invoke(null, [Enum.ToObject(type, 1)]));
        Assert.Equal(HashedString.NotFoundMessage, fromEnum.Invoke(null, [Enum.ToObject(type, 2)]));
    }

    [Fact]
    public void ReadersSeeTheStringsWhileTheyAreReloaded()
    {
        using var restore = new RestoreCulture();
        Load(null, "ReloadA = \"a\"");
        Load("fr-FR", "ReloadB = \"b\"");

        var reload = Task.Run(
            static () =>
            {
                for (var i = 0; i < 300; i++)
                {
                    Load(null, "ReloadA = \"a\"", true);
                    HashedString.TrySetCurrentCulture((i & 1) == 0 ? "fr-FR" : "en-US");
                }
            },
            TestContext.Current.CancellationToken);

        var missing = 0;
        while (!reload.IsCompleted)
        {
            missing += HashedString.TryGet("ReloadA", out _) ? 0 : 1;
            missing += HashedString.Get("ReloadA") == "a" ? 0 : 1;
        }

#pragma warning disable xUnit1031 // The task is completed.
        reload.GetAwaiter().GetResult();
#pragma warning restore xUnit1031
        Assert.Equal(0, missing);
    }

    [Fact]
    public void LoadsFilesAndStreams()
    {
        using var restore = new RestoreCulture();
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "SourceA = \"file\"");
            HashedString.LoadFile(null, path);
        }
        finally
        {
            File.Delete(path);
        }

        Assert.Equal("file", HashedString.Get("SourceA"));

        HashedString.LoadStream("en", new ForwardOnlyStream(Encoding.UTF8.GetBytes("SourceB = \"stream\"")));
        Assert.Equal("stream", HashedString.Get("SourceB"));

        var tooLong = new byte[HashedString.MaxTinyhandLength + 1];
        tooLong.AsSpan().Fill((byte)' ');
        Assert.Throws<OverflowException>(() => HashedString.LoadStream("en", new MemoryStream(tooLong)));
        Assert.Throws<OverflowException>(() => HashedString.LoadStream("en", new ForwardOnlyStream(tooLong)));
        HashedString.LoadStream("en", new MemoryStream(tooLong) { Position = 1 }); // Only the rest is read.

        var exception = Assert.Throws<FileNotFoundException>(() => HashedString.LoadAssembly(null, typeof(HashedStringTest).Assembly, "Resources.missing.tinyhand"));
        Assert.Contains("Resources.missing.tinyhand", exception.Message);
    }

    [Fact]
    public void ClearRemovesEveryString()
    {
        using var restore = new RestoreCulture();
        Load(null, "ClearA = \"a\"");
        Load("fr-FR", "ClearB = \"b\"");
        HashedString.Clear();

        Assert.False(HashedString.TryGet("ClearA", out _));
        Assert.True(HashedString.TrySetCurrentCulture("fr-FR"));
        Assert.False(HashedString.TryGet("ClearB", out _));
    }

    private static void Load(string? culture, string text, bool reset = false)
        => HashedString.LoadStream(culture!, new MemoryStream(Encoding.UTF8.GetBytes(text)), reset);

    private sealed class RestoreCulture : IDisposable
    {
        private readonly string name = HashedString.CurrentCultureName;

        public void Dispose() => HashedString.TrySetCurrentCulture(this.name);
    }

    private sealed class ForwardOnlyStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(Span<byte> buffer) => base.Read(buffer.Slice(0, Math.Min(buffer.Length, 1_000)));
    }
}
