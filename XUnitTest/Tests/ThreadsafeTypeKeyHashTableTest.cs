// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Linq;
using Tinyhand;
using Xunit;

namespace Tinyhand.Tests;

public class ThreadsafeTypeKeyHashTableTest
{
    [Fact]
    public void Test1()
    {
        var table = new ThreadSafeTypeKeyHashtable<int>();
        table.TryAdd(typeof(int), 1);
        table.TryAdd(typeof(string), 2);

        table.TryGetValue(typeof(int), out var value).IsTrue();
        value.Is(1);
        table.TryGetValue(typeof(string), out value).IsTrue();
        value.Is(2);

        var keys = table.Keys;
        keys.Length.Is(2);
        keys.Contains(typeof(int)).IsTrue();
        keys.Contains(typeof(string)).IsTrue();

        var values = table.Values;
        values.Length.Is(2);
        values.Contains(1).IsTrue();
        values.Contains(2).IsTrue();

        var kv = table.ToArray();
        kv.Length.Is(2);
        kv.Contains(new(typeof(int), 1)).IsTrue();
        kv.Contains(new(typeof(string), 2)).IsTrue();
    }

    [Fact]
    public void FactoryCanAddEntries()
    {
        var table = new ThreadSafeTypeKeyHashtable<int>();
        var types = typeof(int).Assembly.GetTypes().Where(x => !x.IsGenericTypeDefinition && !x.IsByRefLike && x != typeof(void)).Take(400).ToArray();
        foreach (var x in types)
        {
            table.GetOrAdd(x, type => table.GetOrAdd(type.MakeArrayType(), type => 1) + 1).Is(2);
            table.TryAdd(x, type => throw new InvalidOperationException()).IsFalse(); // The key exists.
        }

        table.Keys.OrderBy(x => x.FullName).SequenceEqual(types.Concat(types.Select(x => x.MakeArrayType())).OrderBy(x => x.FullName)).IsTrue();
        foreach (var x in types)
        {
            table.TryGetValue(x, out var value).IsTrue();
            value.Is(2);
            table.TryGetValue(x.MakeArrayType(), out value).IsTrue();
            value.Is(1);
        }

        // The factory adds its own key.
        table.TryAdd(typeof(System.Text.StringBuilder), type => table.GetOrAdd(type, x => 5) + 1).IsFalse();
        table.GetOrAdd(typeof(System.Text.StringBuilder), x => 0).Is(5);
    }
}
