// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Tinyhand;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

public class ProcessorTest : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("Tinyhand.ProcessorTest.").FullName;

    [Theory]
    [InlineData("binary")]
    [InlineData("utf8")]
    [InlineData("compressed")]
    public async Task TextConversionPreservesNonemptyLines(string format)
    {
        var path = Path.Combine(this.directory, "source.txt");
        File.WriteAllText(path, "first\n\n日本語\n \nlast\n", Encoding.UTF8);
        Assert.True(await this.Run($$"""
            process = "text to tinyhand"
            format = "{{format}}"
            "source.txt"
            """));

        var bytes = File.ReadAllBytes(Path.ChangeExtension(path, "tinyhand"));
        var lines = format == "utf8"
            ? TinyhandSerializer.DeserializeFromUtf8<string[]>(bytes)
            : TinyhandSerializer.Deserialize<string[]>(bytes, format == "binary" ? TinyhandSerializerOptions.Standard : TinyhandSerializerOptions.Lz4);
        Assert.Equal(new[] { "first", "日本語", " ", "last" }, lines);
    }

    [Fact]
    public async Task LanguageMergePreservesNullCharactersAndNullValues()
    {
        File.WriteAllText(Path.Combine(this.directory, "reference.tinyhand"), "a = \"base\" b = null c = \"base\" nested = { d = \"fallback\" e = \"unchanged\" }");
        File.WriteAllText(Path.Combine(this.directory, "target.tinyhand"), "a = \"\\u0000\" b = \"\\u0000\" c = null nested = { d = \"翻訳\" }");
        Assert.True(await this.Run("""
            destination = "output"
            process = "language file"
            reference = "reference.tinyhand"
            "target.tinyhand"
            """));

        var output = (Group)TinyhandParser.ParseFile(Path.Combine(this.directory, "output", "target.tinyhand"));
        Assert.Equal("\0", Assert.IsType<StringValue>(Assert.IsType<Assignment>(output.ElementList[0]).RightElement).Utf16);
        Assert.Equal("\0", Assert.IsType<StringValue>(Assert.IsType<Assignment>(output.ElementList[1]).RightElement).Utf16);
        Assert.IsType<NullValue>(Assert.IsType<Assignment>(output.ElementList[2]).RightElement);
        var nested = Assert.IsType<Group>(Assert.IsType<Assignment>(output.ElementList[3]).RightElement);
        Assert.Equal("翻訳", Assert.IsType<StringValue>(Assert.IsType<Assignment>(nested.ElementList[0]).RightElement).Utf16);
        Assert.Equal("unchanged", Assert.IsType<StringValue>(Assert.IsType<Assignment>(nested.ElementList[1]).RightElement).Utf16);
    }

    [Fact]
    public async Task LanguageWriteFailureIsReported()
    {
        File.WriteAllText(Path.Combine(this.directory, "reference.tinyhand"), "key = \"value\"");
        Directory.CreateDirectory(Path.Combine(this.directory, "output", "target.tinyhand"));
        Assert.False(await this.Run("""
            destination = "output"
            process = "language file"
            reference = "reference.tinyhand"
            "target.tinyhand"
            """));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidLanguageReferenceReturnsFailure(bool malformed)
    {
        if (malformed)
        {
            File.WriteAllText(Path.Combine(this.directory, "reference.tinyhand"), "{");
        }

        using var environment = new ProcessEnvironment((Group)TinyhandParser.Parse("mode = \"process\" log = \"\""u8), Path.Combine(this.directory, "process.tinyhand"));
        var core = new TinyhandProcessCore_LanguageFile();
        core.Initialize(environment);
        var assignment = ((Group)TinyhandParser.Parse("reference = \"reference.tinyhand\""u8)).ElementList[0];
        Assert.False(await core.Process(assignment));
        Assert.True(environment.FatalStatus);
    }

    [Fact]
    public async Task FolderDirectivesAreAppliedInDocumentOrder()
    {
        // A relative source placed before root is resolved against the initial root, not the later one.
        var sourceFolder = Directory.CreateDirectory(Path.Combine(this.directory, "src")).FullName;
        File.WriteAllText(Path.Combine(sourceFolder, "a.txt"), "line", Encoding.UTF8);
        var otherRoot = Directory.CreateDirectory(Path.Combine(this.directory, "other")).FullName;
        Assert.True(await this.Run($$"""
            source = "src"
            root = "{{otherRoot.Replace("\\", "\\\\")}}"
            process = "text to tinyhand"
            format = "binary"
            "a.txt"
            """));

        Assert.True(File.Exists(Path.Combine(sourceFolder, "a.tinyhand")));
    }

    [Theory]
    [InlineData("process = \"missing\"")]
    [InlineData("process = \"text to tinyhand\" \"missing.txt\"")]
    [InlineData("process = \"language file\" \"target.tinyhand\"")]
    [InlineData("process = \"language file\" reference = 123")]
    public async Task InvalidProcessInputReturnsFailure(string script)
        => Assert.False(await this.Run(script));

    [Theory]
    [InlineData("{\"file\", path=\"out\", format=\"Message\"}", "out*.txt", true)] // The extension is added.
    [InlineData("{\"file\", path=\"out.dat\", console=true}", "out*.dat", true)]
    [InlineData("{\"file\"}", "process*.txt", true)] // The name of the process file.
    [InlineData("\"console\"", "*.txt", false)]
    [InlineData("\"\"", "*.txt", false)]
    [InlineData("123", "*.txt", false)]
    public async Task ResultIsWrittenToTheSelectedOutput(string result, string pattern, bool exists)
    {
        TinyhandProcess.RegisterPlugin<ResultPlugin>("result plugin");
        Assert.False(TinyhandProcess.RegisterPlugin<ResultPlugin>("result plugin"));
        Assert.True(await this.Run($"result = {result}\nprocess = \"result plugin\"\n\"text of the result\""));

        var files = Directory.GetFiles(this.directory, pattern);
        if (!exists)
        {
            Assert.Empty(files);
            return;
        }

        var text = File.ReadAllText(Assert.Single(files));
        Assert.Contains("text of the result", text);
        Assert.Contains("Line:", text);
    }

    [Theory]
    [InlineData("file", false)]
    [InlineData("file", true)]
    public async Task ProblemsAreLogged(string type, bool console)
    {
        var script = $$"""
            mode = "other"
            root = "ignored"
            mode = "process"
            log = {"{{type}}", path="log.txt", console={{(console ? "true" : "false")}}, format="unknown"}
            result = "unknown type"
            root = "relative"
            number = 1
            process = "example"
            number = 5
            file = "name"
            "example text"
            """;
        Assert.True(await TinyhandProcess.Process(TinyhandParser.Parse(Encoding.UTF8.GetBytes(script)), Path.Combine(this.directory, "process.tinyhand")));

        var text = File.ReadAllText(Assert.Single(Directory.GetFiles(this.directory, "log*.txt")));
        Assert.Contains("Logger type \"unknown type\" is not registered.", text);
        Assert.Contains("root must be a rooted (absolute) path.", text);
        Assert.Contains("example text", text);
        Assert.Contains("Done.", text);
    }

    [Fact]
    public async Task RootedFoldersAreUsed()
    {
        var source = Directory.CreateDirectory(Path.Combine(this.directory, "from")).FullName;
        var destination = Directory.CreateDirectory(Path.Combine(this.directory, "to")).FullName;
        File.WriteAllText(Path.Combine(source, "a.txt"), "line", Encoding.UTF8);
        File.WriteAllText(Path.Combine(this.directory, "b.txt"), "line", Encoding.UTF8);
        Assert.True(await this.Run($$"""
            source = "{{Escape(source)}}"
            destination = "{{Escape(destination)}}"
            process = "text to tinyhand"
            format = "binary"
            "a.txt"
            "{{Escape(Path.Combine(this.directory, "b.txt"))}}"
            """));
        Assert.True(File.Exists(Path.Combine(source, "a.tinyhand")) || File.Exists(Path.Combine(destination, "a.tinyhand")));
        Assert.Single(Directory.GetFiles(this.directory, "b.tinyhand", SearchOption.AllDirectories));

        static string Escape(string path) => path.Replace("\\", "\\\\");
    }

    [Theory]
    [InlineData("process = \"startup time\" repeat = 1000 \"missing.exe\"")]
    [InlineData("process = \"constructor failure\"")]
    [InlineData("process = \"language file\" reference = \"reference.tinyhand\" \"malformed.tinyhand\"")]
    [InlineData("process = \"text to tinyhand\" \"locked.txt\"")]
    [InlineData("process = \"text to tinyhand\" \"directory.txt\"")]
    public async Task FailuresAreReported(string script)
    {
        TinyhandProcess.RegisterPlugin<ThrowingPlugin>("constructor failure");
        File.WriteAllText(Path.Combine(this.directory, "reference.tinyhand"), "key = \"value\"");
        File.WriteAllText(Path.Combine(this.directory, "malformed.tinyhand"), "key = {");
        File.WriteAllText(Path.Combine(this.directory, "directory.txt"), "line");
        Directory.CreateDirectory(Path.Combine(this.directory, "directory.tinyhand")); // The result cannot be written.
        using var stream = new FileStream(Path.Combine(this.directory, "locked.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        Assert.False(await this.Run(script));
    }

    [Fact]
    public async Task FilesAreProcessed()
    {
        var path = Path.Combine(this.directory, "file.tinyhand");
        Assert.False(await TinyhandProcessor.Program.Process(path)); // Not found
        File.WriteAllText(path, "mode = {");
        Assert.False(await TinyhandProcessor.Program.Process(path)); // Malformed
        File.WriteAllText(path, "mode = \"process\" log = \"\" process = \"none\" 1");
        Assert.True(await TinyhandProcessor.Program.Process(path));
        Assert.True(await TinyhandProcessor.Program.Process(Path.GetRelativePath(Directory.GetCurrentDirectory(), path)));
        Assert.False(await TinyhandProcess.Process(new StringValue("text"), path)); // Not a group
    }

    [Fact]
    public void PathsOfTheEnvironment()
    {
        var file = Path.Combine(this.directory, "process.tinyhand");
        using (var environment = new ProcessEnvironment((Group)TinyhandParser.Parse(string.Empty), file))
        {
            Assert.Equal(file, environment.GetPath(PathType.TinyhandFile));
            Assert.Equal(this.directory, environment.GetPath(PathType.RootFolder));
            Assert.Equal(this.directory, environment.GetPath(PathType.SourceFolder));
            Assert.Equal(this.directory, environment.GetPath(PathType.DestinationFolder));
            Assert.Equal(string.Empty, environment.GetPath((PathType)100));
            Assert.Equal(file, environment.CombinePath(PathType.SourceFolder, file));
            Assert.Equal(file, environment.CombinePath(PathType.SourceFolder, "process.tinyhand"));
            environment.Fatal();
            Assert.True(environment.FatalStatus);
            environment.Dispose(); // The second call has no effect.
        }

        using var environment2 = new ProcessEnvironment((Group)TinyhandParser.Parse("mode = \"process\" log = {\"file\"}"), null);
        Assert.Equal(string.Empty, environment2.TinyhandFile);
        Assert.Equal(Directory.GetCurrentDirectory(), environment2.RootFolder);
    }

    public void Dispose()
        => Directory.Delete(this.directory, recursive: true);

    private sealed class ResultPlugin : IProcessCore
    {
        public string ProcessName => "result plugin";

        public IProcessEnvironment Environment { get; private set; } = default!;

        public void Initialize(IProcessEnvironment environment) => this.Environment = environment;

        public void Uninitialize()
        {
        }

        public Task<bool> Process(Element element)
        {
            this.Environment.Result.Information(element, ((StringValue)element).Utf16);
            return Task.FromResult(true);
        }
    }

    private sealed class ThrowingPlugin : IProcessCore
    {
        public ThrowingPlugin() => throw new InvalidOperationException();

        public string ProcessName => "constructor failure";

        public IProcessEnvironment Environment => default!;

        public void Initialize(IProcessEnvironment environment)
        {
        }

        public void Uninitialize()
        {
        }

        public Task<bool> Process(Element element) => Task.FromResult(true);
    }

    private Task<bool> Run(string script)
        => TinyhandProcess.Process(TinyhandParser.Parse(Encoding.UTF8.GetBytes("mode = \"process\" log = \"\"\n" + script)), Path.Combine(this.directory, "process.tinyhand"));
}
