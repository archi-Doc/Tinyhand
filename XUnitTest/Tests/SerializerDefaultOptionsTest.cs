// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.IO;
using System.Threading.Tasks;
using Tinyhand;
using Xunit;

#pragma warning disable xUnit1051 // The overloads without a CancellationToken are tested.

namespace XUnitTest;

[TinyhandObject]
public partial class DefaultOptionsClass
{
    [Key(0)]
    public int X { get; set; }
}

[CollectionDefinition("SerializerDefaults", DisableParallelization = true)]
public class SerializerDefaultsCollection;

[Collection("SerializerDefaults")]
public class SerializerDefaultOptionsTest
{
    [Fact]
    public void ParameterlessDeserializationHonorsDefaultCompression()
    {
        var original = TinyhandSerializer.DefaultOptions;
        try
        {
            TinyhandSerializer.DefaultOptions = TinyhandSerializerOptions.Lz4;
            var value = new string('x', 1024);
            var bytes = TinyhandSerializer.Serialize(value);
            Assert.Equal(value, TinyhandSerializer.Deserialize<string>(bytes));
            Assert.Equal(value, TinyhandSerializer.Deserialize<string>(bytes, options: null));
            Assert.True(TinyhandSerializer.TryDeserialize<string>(bytes, out var copy));
            Assert.Equal(value, copy);
            Assert.Equal(123, TinyhandSerializer.Deserialize<int>(TinyhandSerializer.Serialize(123)));
        }
        finally
        {
            TinyhandSerializer.DefaultOptions = original;
        }
    }

    [Fact]
    public async Task OverloadsWithoutOptionsHonorTheDefaultSecurity()
    {
        var original = TinyhandSerializer.DefaultOptions;
        try
        {
            TinyhandSerializer.DefaultOptions = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData };
            var bytes = TinyhandSerializer.SerializeObject(new DefaultOptionsClass() { X = 5 });
            byte[] invalid = [.. bytes, 0xc0]; // Data after the value.

            var value = new DefaultOptionsClass();
            TinyhandSerializer.DeserializeObject(bytes, ref value);
            Assert.Equal(5, value!.X);
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeObject(invalid, ref value));

            Assert.Equal(5, (await TinyhandSerializer.DeserializeAsync<DefaultOptionsClass>(new MemoryStream(bytes)))!.X);
            var stream = new MemoryStream(invalid);
            Assert.Equal(5, (await TinyhandSerializer.DeserializeAsync<DefaultOptionsClass>(stream))!.X); // A stream may contain more values.
            Assert.Equal(bytes.Length, stream.Position);
        }
        finally
        {
            TinyhandSerializer.DefaultOptions = original;
        }
    }
}
