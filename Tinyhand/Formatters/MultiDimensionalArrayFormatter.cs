// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using Tinyhand.IO;

#pragma warning disable SA1009 // Closing parenthesis should be spaced correctly

namespace Tinyhand.Formatters;

/* multi dimensional array serialize to [i, j, [seq]] */

internal sealed class TwoDimensionalArrayFormatter<T> : ITinyhandFormatter<T[,]>
{
    private const int ArrayLength = 3;

    public void Serialize(ref TinyhandWriter writer, T[,]? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            var i = value.GetLength(0);
            var j = value.GetLength(1);

            var formatter = options.Resolver.GetFormatter<T>();

            writer.WriteArrayHeader(ArrayLength);
            writer.Write(i);
            writer.Write(j);

            writer.WriteArrayHeader(value.Length);
            if (value.Length == 0)
            {// Untrusted data can have lengths such as [int.MaxValue / 2, 0]: foreach would run through the first one for seconds.
                return;
            }

            foreach (T item in value)
            {
                formatter.Serialize(ref writer, item, options);
            }
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref T[,]? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            var formatter = options.Resolver.GetFormatter<T>();

            var len = reader.ReadArrayHeader();
            if (len != ArrayLength)
            {
                throw new TinyhandException("Invalid T[,] format");
            }

            var iLength = reader.ReadInt32();
            var jLength = reader.ReadInt32();
            var maxLen = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<T>(maxLen);
            if (!CollectionHelper.IsValidShape([iLength, jLength], maxLen))
            {// Also rejects lengths that the runtime cannot allocate although their product is 0.
                throw new TinyhandException("Invalid T[,] format");
            }

            var i = 0;
            var j = -1;
            options.Security.IncrementDepth(ref reader);
            try
            {
                value = new T[iLength, jLength];
                for (int loop = 0; loop < maxLen; loop++)
                {
                    if (j < jLength - 1)
                    {
                        j++;
                    }
                    else
                    {
                        j = 0;
                        i++;
                    }

                    value[i, j] = formatter.Deserialize(ref reader, options)!; // ?? formatter.Reconstruct(options);
                }
            }
            finally
            {
                reader.Depth--;
            }
        }
    }

    public T[,] Reconstruct(TinyhandSerializerOptions options) => new T[0, 0];

    public T[,]? Clone(T[,]? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return null;
        }

        var formatter = options.Resolver.GetFormatter<T>();
        if (CollectionCloneHelper.CanCopy(formatter))
        {
            return (T[,])value.Clone();
        }

        var iLength = value.GetLength(0);
        var jLength = value.GetLength(1);

        var array = new T[iLength, jLength];
        if (array.LongLength == 0)
        {// As in Serialize(). Length would throw for an array with more than int.MaxValue elements.
            return array;
        }

        var i = 0;
        var j = -1;
        foreach (var x in value)
        {// The indexes of the source do not have to start at 0.
            if (j < jLength - 1)
            {
                j++;
            }
            else
            {
                j = 0;
                i++;
            }

            array[i, j] = formatter.Clone(x, options)!;
        }

        return array;
    }
}

internal sealed class ThreeDimensionalArrayFormatter<T> : ITinyhandFormatter<T[,,]>
{
    private const int ArrayLength = 4;

    public void Serialize(ref TinyhandWriter writer, T[,,]? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            var i = value.GetLength(0);
            var j = value.GetLength(1);
            var k = value.GetLength(2);

            var formatter = options.Resolver.GetFormatter<T>();

            writer.WriteArrayHeader(ArrayLength);
            writer.Write(i);
            writer.Write(j);
            writer.Write(k);

            writer.WriteArrayHeader(value.Length);
            if (value.Length == 0)
            {// As in TwoDimensionalArrayFormatter<T>: foreach would run through the other lengths.
                return;
            }

            foreach (T item in value)
            {
                formatter.Serialize(ref writer, item, options);
            }
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref T[,,]? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            var formatter = options.Resolver.GetFormatter<T>();

            var len = reader.ReadArrayHeader();
            if (len != ArrayLength)
            {
                throw new TinyhandException("Invalid T[,,] format");
            }

            var iLength = reader.ReadInt32();
            var jLength = reader.ReadInt32();
            var kLength = reader.ReadInt32();
            var maxLen = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<T>(maxLen);
            if (!CollectionHelper.IsValidShape([iLength, jLength, kLength], maxLen))
            {// Also rejects lengths that the runtime cannot allocate although their product is 0.
                throw new TinyhandException("Invalid T[,,] format");
            }

            var i = 0;
            var j = 0;
            var k = -1;
            options.Security.IncrementDepth(ref reader);
            try
            {
                value = new T[iLength, jLength, kLength];
                for (int loop = 0; loop < maxLen; loop++)
                {
                    if (k < kLength - 1)
                    {
                        k++;
                    }
                    else if (j < jLength - 1)
                    {
                        k = 0;
                        j++;
                    }
                    else
                    {
                        k = 0;
                        j = 0;
                        i++;
                    }

                    value[i, j, k] = formatter.Deserialize(ref reader, options)!; // ?? formatter.Reconstruct(options);
                }
            }
            finally
            {
                reader.Depth--;
            }
        }
    }

    public T[,,] Reconstruct(TinyhandSerializerOptions options) => new T[0, 0, 0];

    public T[,,]? Clone(T[,,]? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return null;
        }

        var formatter = options.Resolver.GetFormatter<T>();
        if (CollectionCloneHelper.CanCopy(formatter))
        {
            return (T[,,])value.Clone();
        }

        var iLength = value.GetLength(0);
        var jLength = value.GetLength(1);
        var kLength = value.GetLength(2);

        var array = new T[iLength, jLength, kLength];
        if (array.LongLength == 0)
        {// As in Serialize(). Length would throw for an array with more than int.MaxValue elements.
            return array;
        }

        var i = 0;
        var j = 0;
        var k = -1;
        foreach (var x in value)
        {// The indexes of the source do not have to start at 0.
            if (k < kLength - 1)
            {
                k++;
            }
            else if (j < jLength - 1)
            {
                k = 0;
                j++;
            }
            else
            {
                k = 0;
                j = 0;
                i++;
            }

            array[i, j, k] = formatter.Clone(x, options)!;
        }

        return array;
    }
}

internal sealed class FourDimensionalArrayFormatter<T> : ITinyhandFormatter<T[,,,]>
{
    private const int ArrayLength = 5;

    public void Serialize(ref TinyhandWriter writer, T[,,,]? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            var i = value.GetLength(0);
            var j = value.GetLength(1);
            var k = value.GetLength(2);
            var l = value.GetLength(3);

            var formatter = options.Resolver.GetFormatter<T>();

            writer.WriteArrayHeader(ArrayLength);
            writer.Write(i);
            writer.Write(j);
            writer.Write(k);
            writer.Write(l);

            writer.WriteArrayHeader(value.Length);
            if (value.Length == 0)
            {// As in TwoDimensionalArrayFormatter<T>: foreach would run through the other lengths.
                return;
            }

            foreach (T item in value)
            {
                formatter.Serialize(ref writer, item, options);
            }
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref T[,,,]? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            var formatter = options.Resolver.GetFormatter<T>();

            var len = reader.ReadArrayHeader();
            if (len != ArrayLength)
            {
                throw new TinyhandException("Invalid T[,,,] format");
            }

            var iLength = reader.ReadInt32();
            var jLength = reader.ReadInt32();
            var kLength = reader.ReadInt32();
            var lLength = reader.ReadInt32();
            var maxLen = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<T>(maxLen);
            if (!CollectionHelper.IsValidShape([iLength, jLength, kLength, lLength], maxLen))
            {// Also rejects lengths that the runtime cannot allocate although their product is 0.
                throw new TinyhandException("Invalid T[,,,] format");
            }

            var i = 0;
            var j = 0;
            var k = 0;
            var l = -1;
            options.Security.IncrementDepth(ref reader);
            try
            {
                value = new T[iLength, jLength, kLength, lLength];
                for (int loop = 0; loop < maxLen; loop++)
                {
                    if (l < lLength - 1)
                    {
                        l++;
                    }
                    else if (k < kLength - 1)
                    {
                        l = 0;
                        k++;
                    }
                    else if (j < jLength - 1)
                    {
                        l = 0;
                        k = 0;
                        j++;
                    }
                    else
                    {
                        l = 0;
                        k = 0;
                        j = 0;
                        i++;
                    }

                    value[i, j, k, l] = formatter.Deserialize(ref reader, options)!; // ?? formatter.Reconstruct(options);
                }
            }
            finally
            {
                reader.Depth--;
            }
        }
    }

    public T[,,,] Reconstruct(TinyhandSerializerOptions options) => new T[0, 0, 0, 0];

    public T[,,,]? Clone(T[,,,]? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return null;
        }

        var formatter = options.Resolver.GetFormatter<T>();
        if (CollectionCloneHelper.CanCopy(formatter))
        {
            return (T[,,,])value.Clone();
        }

        var iLength = value.GetLength(0);
        var jLength = value.GetLength(1);
        var kLength = value.GetLength(2);
        var lLength = value.GetLength(3);

        var array = new T[iLength, jLength, kLength, lLength];
        if (array.LongLength == 0)
        {// As in Serialize(). Length would throw for an array with more than int.MaxValue elements.
            return array;
        }

        var i = 0;
        var j = 0;
        var k = 0;
        var l = -1;
        foreach (var x in value)
        {// The indexes of the source do not have to start at 0.
            if (l < lLength - 1)
            {
                l++;
            }
            else if (k < kLength - 1)
            {
                l = 0;
                k++;
            }
            else if (j < jLength - 1)
            {
                l = 0;
                k = 0;
                j++;
            }
            else
            {
                l = 0;
                k = 0;
                j = 0;
                i++;
            }

            array[i, j, k, l] = formatter.Clone(x, options)!;
        }

        return array;
    }
}
