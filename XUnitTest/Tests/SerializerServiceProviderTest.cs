// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using Tinyhand;
using Tinyhand.Tests;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// <see cref="TinyhandSerializer.ServiceProvider"/> belongs to the whole process, so the tests that set it are in one collection.
/// </summary>
[Collection("SerializerDefaults")]
public class SerializerServiceProviderTest
{
    [Fact]
    public void MissingServiceIsReported()
    {
        IServiceProvider? original = null;
        try
        {
            original = TinyhandSerializer.ServiceProvider;
        }
        catch (TinyhandException)
        {
            // An unset provider is a valid original state; restore it below as well.
        }

        try
        {
            TinyhandSerializer.ServiceProvider = new NullServiceProvider();
            var exception = Assert.Throws<TinyhandException>(() => TinyhandSerializer.GetService(typeof(ConstructionServiceModel)));
            Assert.Contains(nameof(ConstructionServiceModel), exception.Message, StringComparison.Ordinal);

            // This is what the user of a type sees if it is missing in the container.
            var wrapped = Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ConstructionServiceModel>([0x91, 5]));
            Assert.Equal(exception.Message, wrapped.InnerException!.Message);
        }
        finally
        {
            TinyhandSerializer.ServiceProvider = original!;
        }
    }

    private sealed class NullServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
