// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Arc.Collections;
using Tinyhand.Formatters;

namespace Tinyhand.Resolvers;

/// <content>Statically typed entry points used by generated registration code.</content>
public sealed partial class GeneratedResolver
{
    /// <summary>
    /// Registers the formatter for <see cref="List{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterListFormatter<T1>()
        => Register<List<T1>, ListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="LinkedList{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterLinkedListFormatter<T1>()
        => Register<LinkedList<T1>, LinkedListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="Queue{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterQueueFormatter<T1>()
        => Register<Queue<T1>, QueueFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="Stack{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterStackFormatter<T1>()
        => Register<Stack<T1>, StackFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="HashSet{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterHashSetFormatter<T1>()
        => Register<HashSet<T1>, HashSetFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ReadOnlyCollection{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterReadOnlyCollectionFormatter<T1>()
        => Register<ReadOnlyCollection<T1>, ReadOnlyCollectionFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="IList{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceListFormatter<T1>()
        => Register<IList<T1>, InterfaceListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ICollection{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceCollectionFormatter<T1>()
        => Register<ICollection<T1>, InterfaceCollectionFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="IEnumerable{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceEnumerableFormatter<T1>()
        => Register<IEnumerable<T1>, InterfaceEnumerableFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="Dictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<Dictionary<T1, T2>, DictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="IDictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterInterfaceDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<IDictionary<T1, T2>, InterfaceDictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="SortedDictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterSortedDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<SortedDictionary<T1, T2>, SortedDictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="SortedList{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterSortedListFormatter<T1, T2>()
        where T1 : notnull
        => Register<SortedList<T1, T2>, SortedListFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="ILookup{TKey, TElement}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterInterfaceLookupFormatter<T1, T2>()
        where T1 : notnull
        => Register<ILookup<T1, T2>, InterfaceLookupFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="IGrouping{TKey, TElement}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterInterfaceGroupingFormatter<T1, T2>()
        => Register<IGrouping<T1, T2>, InterfaceGroupingFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="ObservableCollection{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterObservableCollectionFormatter<T1>()
        => Register<ObservableCollection<T1>, ObservableCollectionFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ReadOnlyObservableCollection{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterReadOnlyObservableCollectionFormatter<T1>()
        => Register<ReadOnlyObservableCollection<T1>, ReadOnlyObservableCollectionFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="IReadOnlyList{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceReadOnlyListFormatter<T1>()
        => Register<IReadOnlyList<T1>, InterfaceReadOnlyListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="IReadOnlyCollection{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceReadOnlyCollectionFormatter<T1>()
        => Register<IReadOnlyCollection<T1>, InterfaceReadOnlyCollectionFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ISet{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceSetFormatter<T1>()
        => Register<ISet<T1>, InterfaceSetFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="System.Collections.Concurrent.ConcurrentBag{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterConcurrentBagFormatter<T1>()
        => Register<System.Collections.Concurrent.ConcurrentBag<T1>, ConcurrentBagFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="System.Collections.Concurrent.ConcurrentQueue{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterConcurrentQueueFormatter<T1>()
        => Register<System.Collections.Concurrent.ConcurrentQueue<T1>, ConcurrentQueueFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="System.Collections.Concurrent.ConcurrentStack{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterConcurrentStackFormatter<T1>()
        => Register<System.Collections.Concurrent.ConcurrentStack<T1>, ConcurrentStackFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ReadOnlyDictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterReadOnlyDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<ReadOnlyDictionary<T1, T2>, ReadOnlyDictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="IReadOnlyDictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterInterfaceReadOnlyDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<IReadOnlyDictionary<T1, T2>, InterfaceReadOnlyDictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterConcurrentDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<System.Collections.Concurrent.ConcurrentDictionary<T1, T2>, ConcurrentDictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="Lazy{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the value.</typeparam>
    public static void RegisterLazyFormatter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T1>()
        => Register<Lazy<T1>, LazyFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ImmutableArray{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterImmutableArrayFormatter<T1>()
        => Register<ImmutableArray<T1>, ImmutableArrayFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ImmutableList{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterImmutableListFormatter<T1>()
        => Register<ImmutableList<T1>, ImmutableListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ImmutableDictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterImmutableDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<ImmutableDictionary<T1, T2>, ImmutableDictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="ImmutableHashSet{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterImmutableHashSetFormatter<T1>()
        => Register<ImmutableHashSet<T1>, ImmutableHashSetFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ImmutableSortedDictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterImmutableSortedDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<ImmutableSortedDictionary<T1, T2>, ImmutableSortedDictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="ImmutableSortedSet{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterImmutableSortedSetFormatter<T1>()
        => Register<ImmutableSortedSet<T1>, ImmutableSortedSetFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ImmutableQueue{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterImmutableQueueFormatter<T1>()
        => Register<ImmutableQueue<T1>, ImmutableQueueFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ImmutableStack{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterImmutableStackFormatter<T1>()
        => Register<ImmutableStack<T1>, ImmutableStackFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="IImmutableList{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceImmutableListFormatter<T1>()
        => Register<IImmutableList<T1>, InterfaceImmutableListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="IImmutableDictionary{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterInterfaceImmutableDictionaryFormatter<T1, T2>()
        where T1 : notnull
        => Register<IImmutableDictionary<T1, T2>, InterfaceImmutableDictionaryFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="IImmutableQueue{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceImmutableQueueFormatter<T1>()
        => Register<IImmutableQueue<T1>, InterfaceImmutableQueueFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="IImmutableSet{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceImmutableSetFormatter<T1>()
        => Register<IImmutableSet<T1>, InterfaceImmutableSetFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="IImmutableStack{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterInterfaceImmutableStackFormatter<T1>()
        => Register<IImmutableStack<T1>, InterfaceImmutableStackFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="OrderedMap{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterOrderedMapFormatter<T1, T2>()
        => Register<OrderedMap<T1, T2>, OrderedMapFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="Arc.Collections.OrderedSet{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterOrderedSetFormatter<T1>()
        => Register<OrderedSet<T1>, OrderedSetFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="OrderedMultiMap{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterOrderedMultiMapFormatter<T1, T2>()
        => Register<OrderedMultiMap<T1, T2>, OrderedMultiMapFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="OrderedMultiSet{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterOrderedMultiSetFormatter<T1>()
        => Register<OrderedMultiSet<T1>, OrderedMultiSetFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="UnorderedMap{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterUnorderedMapFormatter<T1, T2>()
        => Register<UnorderedMap<T1, T2>, UnorderedMapFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="UnorderedSet{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterUnorderedSetFormatter<T1>()
        => Register<UnorderedSet<T1>, UnorderedSetFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="OrderedKeyValueList{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterOrderedKeyValueListFormatter<T1, T2>()
        where T1 : notnull
        => Register<OrderedKeyValueList<T1, T2>, OrderedKeyValueListFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="OrderedList{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterOrderedListFormatter<T1>()
        => Register<OrderedList<T1>, OrderedListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="UnorderedList{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterUnorderedListFormatter<T1>()
        => Register<UnorderedList<T1>, UnorderedListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="UnorderedLinkedList{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterUnorderedLinkedListFormatter<T1>()
        => Register<UnorderedLinkedList<T1>, UnorderedLinkedListFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="Utf16Hashtable{TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the values.</typeparam>
    public static void RegisterUtf16HashtableFormatter<T1>()
        => Register<Utf16Hashtable<T1>, Utf16HashtableFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="KeyValuePair{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterKeyValuePairFormatter<T1, T2>()
        => Register<KeyValuePair<T1, T2>, KeyValuePairFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="KeyValueList{TKey, TValue}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the keys.</typeparam>
    /// <typeparam name="T2">The type of the values.</typeparam>
    public static void RegisterKeyValueListFormatter<T1, T2>()
        => Register<KeyValueList<T1, T2>, KeyValueListFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="ArraySegment{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterArraySegmentFormatter<T1>()
        => Register<ArraySegment<T1>, ArraySegmentFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="Memory{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterMemoryFormatter<T1>()
        => Register<Memory<T1>, MemoryFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ReadOnlyMemory{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterReadOnlyMemoryFormatter<T1>()
        => Register<ReadOnlyMemory<T1>, ReadOnlyMemoryFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ReadOnlySequence{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the elements.</typeparam>
    public static void RegisterReadOnlySequenceFormatter<T1>()
        => Register<ReadOnlySequence<T1>, ReadOnlySequenceFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="Nullable{T}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of the value.</typeparam>
    public static void RegisterNullableFormatter<T1>()
        where T1 : struct
        => Register<T1?, NullableFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="Tuple{T1}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    public static void RegisterTupleFormatter<T1>()
        => Register<Tuple<T1>, TupleFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="Tuple{T1, T2}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    public static void RegisterTupleFormatter<T1, T2>()
        => Register<Tuple<T1, T2>, TupleFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="Tuple{T1, T2, T3}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    public static void RegisterTupleFormatter<T1, T2, T3>()
        => Register<Tuple<T1, T2, T3>, TupleFormatter<T1, T2, T3>>();

    /// <summary>
    /// Registers the formatter for <see cref="Tuple{T1, T2, T3, T4}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    public static void RegisterTupleFormatter<T1, T2, T3, T4>()
        => Register<Tuple<T1, T2, T3, T4>, TupleFormatter<T1, T2, T3, T4>>();

    /// <summary>
    /// Registers the formatter for <see cref="Tuple{T1, T2, T3, T4, T5}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    /// <typeparam name="T5">The type of item 5.</typeparam>
    public static void RegisterTupleFormatter<T1, T2, T3, T4, T5>()
        => Register<Tuple<T1, T2, T3, T4, T5>, TupleFormatter<T1, T2, T3, T4, T5>>();

    /// <summary>
    /// Registers the formatter for <see cref="Tuple{T1, T2, T3, T4, T5, T6}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    /// <typeparam name="T5">The type of item 5.</typeparam>
    /// <typeparam name="T6">The type of item 6.</typeparam>
    public static void RegisterTupleFormatter<T1, T2, T3, T4, T5, T6>()
        => Register<Tuple<T1, T2, T3, T4, T5, T6>, TupleFormatter<T1, T2, T3, T4, T5, T6>>();

    /// <summary>
    /// Registers the formatter for <see cref="Tuple{T1, T2, T3, T4, T5, T6, T7}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    /// <typeparam name="T5">The type of item 5.</typeparam>
    /// <typeparam name="T6">The type of item 6.</typeparam>
    /// <typeparam name="T7">The type of item 7.</typeparam>
    public static void RegisterTupleFormatter<T1, T2, T3, T4, T5, T6, T7>()
        => Register<Tuple<T1, T2, T3, T4, T5, T6, T7>, TupleFormatter<T1, T2, T3, T4, T5, T6, T7>>();

    /// <summary>
    /// Registers the formatter for <see cref="Tuple{T1, T2, T3, T4, T5, T6, T7, TRest}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    /// <typeparam name="T5">The type of item 5.</typeparam>
    /// <typeparam name="T6">The type of item 6.</typeparam>
    /// <typeparam name="T7">The type of item 7.</typeparam>
    /// <typeparam name="T8">The type of the other items, which are a tuple.</typeparam>
    public static void RegisterTupleFormatter<T1, T2, T3, T4, T5, T6, T7, T8>()
        where T8 : notnull
        => Register<Tuple<T1, T2, T3, T4, T5, T6, T7, T8>, TupleFormatter<T1, T2, T3, T4, T5, T6, T7, T8>>();

    /// <summary>
    /// Registers the formatter for <see cref="ValueTuple{T1}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    public static void RegisterValueTupleFormatter<T1>()
        => Register<ValueTuple<T1>, ValueTupleFormatter<T1>>();

    /// <summary>
    /// Registers the formatter for <see cref="ValueTuple{T1, T2}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    public static void RegisterValueTupleFormatter<T1, T2>()
        => Register<ValueTuple<T1, T2>, ValueTupleFormatter<T1, T2>>();

    /// <summary>
    /// Registers the formatter for <see cref="ValueTuple{T1, T2, T3}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    public static void RegisterValueTupleFormatter<T1, T2, T3>()
        => Register<ValueTuple<T1, T2, T3>, ValueTupleFormatter<T1, T2, T3>>();

    /// <summary>
    /// Registers the formatter for <see cref="ValueTuple{T1, T2, T3, T4}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    public static void RegisterValueTupleFormatter<T1, T2, T3, T4>()
        => Register<ValueTuple<T1, T2, T3, T4>, ValueTupleFormatter<T1, T2, T3, T4>>();

    /// <summary>
    /// Registers the formatter for <see cref="ValueTuple{T1, T2, T3, T4, T5}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    /// <typeparam name="T5">The type of item 5.</typeparam>
    public static void RegisterValueTupleFormatter<T1, T2, T3, T4, T5>()
        => Register<ValueTuple<T1, T2, T3, T4, T5>, ValueTupleFormatter<T1, T2, T3, T4, T5>>();

    /// <summary>
    /// Registers the formatter for <see cref="ValueTuple{T1, T2, T3, T4, T5, T6}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    /// <typeparam name="T5">The type of item 5.</typeparam>
    /// <typeparam name="T6">The type of item 6.</typeparam>
    public static void RegisterValueTupleFormatter<T1, T2, T3, T4, T5, T6>()
        => Register<ValueTuple<T1, T2, T3, T4, T5, T6>, ValueTupleFormatter<T1, T2, T3, T4, T5, T6>>();

    /// <summary>
    /// Registers the formatter for <see cref="ValueTuple{T1, T2, T3, T4, T5, T6, T7}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    /// <typeparam name="T5">The type of item 5.</typeparam>
    /// <typeparam name="T6">The type of item 6.</typeparam>
    /// <typeparam name="T7">The type of item 7.</typeparam>
    public static void RegisterValueTupleFormatter<T1, T2, T3, T4, T5, T6, T7>()
        => Register<ValueTuple<T1, T2, T3, T4, T5, T6, T7>, ValueTupleFormatter<T1, T2, T3, T4, T5, T6, T7>>();

    /// <summary>
    /// Registers the formatter for <see cref="ValueTuple{T1, T2, T3, T4, T5, T6, T7, TRest}"/>. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T1">The type of item 1.</typeparam>
    /// <typeparam name="T2">The type of item 2.</typeparam>
    /// <typeparam name="T3">The type of item 3.</typeparam>
    /// <typeparam name="T4">The type of item 4.</typeparam>
    /// <typeparam name="T5">The type of item 5.</typeparam>
    /// <typeparam name="T6">The type of item 6.</typeparam>
    /// <typeparam name="T7">The type of item 7.</typeparam>
    /// <typeparam name="T8">The type of the other items, which are a tuple.</typeparam>
    public static void RegisterValueTupleFormatter<T1, T2, T3, T4, T5, T6, T7, T8>()
        where T8 : struct
        => Register<ValueTuple<T1, T2, T3, T4, T5, T6, T7, T8>, ValueTupleFormatter<T1, T2, T3, T4, T5, T6, T7, T8>>();

    /// <summary>
    /// Registers the formatter for one-dimensional arrays. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    public static void RegisterArray<T>() => Register<T[], ArrayFormatter<T>>();

    /// <summary>
    /// Registers the formatter for two-dimensional arrays. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    public static void RegisterTwoDimensionalArray<T>() => Register<T[,], TwoDimensionalArrayFormatter<T>>();

    /// <summary>
    /// Registers the formatter for three-dimensional arrays. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    public static void RegisterThreeDimensionalArray<T>() => Register<T[,,], ThreeDimensionalArrayFormatter<T>>();

    /// <summary>
    /// Registers the formatter for four-dimensional arrays. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    public static void RegisterFourDimensionalArray<T>() => Register<T[,,,], FourDimensionalArrayFormatter<T>>();

    /// <summary>
    /// Registers the formatter for an enum. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">The type of the enum.</typeparam>
    public static void RegisterEnum<T>()
        where T : struct, Enum
        => Register<T, GenericEnumFormatter<T>>();

    /// <summary>
    /// Registers the formatter for a type with generated serialization methods. This method is called by generated code.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    public static void RegisterObject<T>()
        where T : ITinyhandSerializable<T>, ITinyhandReconstructable<T>, ITinyhandCloneable<T>
        => Register<T, TinyhandObjectFormatter<T>>();

    /// <summary>
    /// Registers the formatter for your own collection type. This method is called by generated code.
    /// </summary>
    /// <typeparam name="TElement">The type of the elements.</typeparam>
    /// <typeparam name="TCollection">The type of the collection.</typeparam>
    public static void RegisterCollection<TElement, TCollection>()
        where TCollection : ICollection<TElement>, new()
        => Register<TCollection, GenericCollectionFormatter<TElement, TCollection>>();

    /// <summary>
    /// Registers the formatter for your own dictionary type. This method is called by generated code.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <typeparam name="TDictionary">The type of the dictionary.</typeparam>
    /// <param name="factory">The function that creates a dictionary for a number of entries and a comparer.</param>
    /// <exception cref="ArgumentNullException">The function is null.</exception>
    public static void RegisterDictionary<TKey, TValue, TDictionary>(Func<int, IEqualityComparer<TKey>, TDictionary> factory)
        where TDictionary : IDictionary<TKey, TValue>, new()
        => RegisterDictionary<TKey, TValue, TDictionary>(factory, supportsComparer: true);

    /// <summary>
    /// Registers the formatter for your own dictionary type. This method is called by generated code.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <typeparam name="TDictionary">The type of the dictionary.</typeparam>
    /// <param name="factory">The function that creates a dictionary for a number of entries and a comparer.</param>
    /// <param name="supportsComparer"><see langword="true"/> if the function uses the comparer; otherwise, <see langword="false"/>.</param>
    /// <exception cref="ArgumentNullException">The function is null.</exception>
    public static void RegisterDictionary<TKey, TValue, TDictionary>(Func<int, IEqualityComparer<TKey>, TDictionary> factory, bool supportsComparer)
        where TDictionary : IDictionary<TKey, TValue>, new()
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (FormatterCache<TDictionary>.Formatter is null)
        {
            System.Threading.Interlocked.CompareExchange(ref FormatterCache<TDictionary>.Formatter, new GenericDictionaryFormatter<TKey, TValue, TDictionary>(factory, supportsComparer), null);
            TinyhandTypeIdentifier.Register<TDictionary>();
        }
    }
}
