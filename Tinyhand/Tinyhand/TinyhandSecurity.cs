// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Tinyhand.IO;

#pragma warning disable SA1202 // Elements should be ordered by access
#pragma warning disable SA1615 // Element return value should be documented

namespace Tinyhand;

/// <summary>
/// Specifies the limits and checks that are applied when data is deserialized. Instances are immutable: start with <see cref="TrustedData"/> or <see cref="UntrustedData"/>, and use the <c>With...</c> methods.
/// </summary>
/// <remarks>
/// Set it with <see cref="TinyhandSerializerOptions.Security"/>. It has no effect on serialization, so data can be written that is too large to be read.<br/>
/// The checks do not replace the validation of an application:
/// constructors, setters, and callbacks run while the data is read, and value ranges are not checked.<br/>
/// To support more key types with <see cref="HashCollisionResistant"/>, derive a class and override
/// <see cref="GetHashCollisionResistantEqualityComparer{T}"/> and <see cref="Clone"/>.
/// </remarks>
/// <example>
/// <code>
/// var limits = TinyhandDeserializationLimits.UntrustedData with { MaximumCollectionLength = 200_000 };
/// var options = TinyhandSerializerOptions.Standard with
/// {
///     Security = TinyhandSecurity.UntrustedData.WithLimits(limits),
/// };
/// </code>
/// </example>
public partial class TinyhandSecurity
{
    /// <summary>
    /// Gets the default policy, for data from trusted sources such as local files. It limits sizes and nesting, but it does not protect against attacks.
    /// </summary>
    public static readonly TinyhandSecurity TrustedData = new TinyhandSecurity
    {
        ValidateNativeValues = true,
        MaximumObjectGraphDepth = 256,
        Limits = TinyhandDeserializationLimits.TrustedData,
    };

    /// <summary>
    /// Gets the policy for data from a network or a user. All checks are enabled, and the size limits are lower than those of <see cref="TrustedData"/>.
    /// </summary>
    /// <remarks>
    /// The nesting limit is higher (500), because the free stack space is checked too.
    /// For text, use <c>TinyhandSerializerOptions.ConvertToString with { Security = TinyhandSecurity.UntrustedData }</c>.<br/>
    /// Dictionaries and sets with <see cref="object"/> keys, or with other key types that have no collision-resistant hash, cause an exception. See <see cref="GetHashCollisionResistantEqualityComparer{T}"/>.
    /// Maps that are read as <see cref="object"/>, for example in a <c>Dictionary&lt;string, object&gt;</c>, also cause this exception.
    /// </remarks>
    public static readonly TinyhandSecurity UntrustedData = new TinyhandSecurity
    {
        HashCollisionResistant = true,
        ValidateNativeValues = true,
        ValidateStringValues = true,
        RejectDuplicateKeys = true,
        RejectUnknownUnionTypes = true,
        RequireCompleteInput = true,
        CheckAvailableStack = true,
        SortBeforeInsertion = true,
        MaximumObjectGraphDepth = 500,
        Limits = TinyhandDeserializationLimits.UntrustedData,
    };

    private TinyhandSecurity()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandSecurity"/> class with the settings of another instance.
    /// </summary>
    /// <param name="copyFrom">The instance to copy.</param>
    protected TinyhandSecurity(TinyhandSecurity copyFrom)
    {
        if (copyFrom is null)
        {
            throw new ArgumentNullException(nameof(copyFrom));
        }

        this.HashCollisionResistant = copyFrom.HashCollisionResistant;
        this.ValidateNativeValues = copyFrom.ValidateNativeValues;
        this.ValidateStringValues = copyFrom.ValidateStringValues;
        this.RejectDuplicateKeys = copyFrom.RejectDuplicateKeys;
        this.RejectUnknownUnionTypes = copyFrom.RejectUnknownUnionTypes;
        this.RequireCompleteInput = copyFrom.RequireCompleteInput;
        this.CheckAvailableStack = copyFrom.CheckAvailableStack;
        this.SortBeforeInsertion = copyFrom.SortBeforeInsertion;
        this.MaximumObjectGraphDepth = copyFrom.MaximumObjectGraphDepth;
        this.Limits = copyFrom.Limits;
    }

    /// <summary>
    /// Gets a value indicating whether dictionaries and sets use hash codes that an attacker cannot predict. Unsupported key types are rejected. The value is true for <see cref="UntrustedData"/>.
    /// </summary>
    /// <remarks>
    /// The comparer that was set by an initializer is replaced, so a dictionary that ignores the case of its keys becomes case-sensitive.
    /// Collections that cannot use another comparer, such as <see cref="Arc.Collections.Utf16Hashtable{TValue}"/>, are rejected too.
    /// </remarks>
    public bool HashCollisionResistant { get; private set; }

    /// <summary>
    /// Gets a value indicating whether values that are copied from binary data without conversion, such as <see cref="decimal"/>, are validated. The value is true for both policies, and there is no method to change it.
    /// </summary>
    public bool ValidateNativeValues { get; private set; }

    /// <summary>
    /// Gets a value indicating whether invalid UTF-8, unknown enum names, and strings that cannot be converted completely are rejected. The value is true for <see cref="UntrustedData"/>.
    /// </summary>
    /// <remarks>
    /// The strings that are converted are those of types that implement <see cref="Arc.IStringConvertible{T}"/>.<br/>
    /// If the value is false, invalid UTF-8 in a <see cref="string"/> is replaced by U+FFFD, unknown enum names are read as 0,
    /// an invalid string of such a type gives the result of the failed <c>T.TryParse</c> (usually the default value), and extra characters at its end are ignored.
    /// Unknown names of members are never reported.
    /// </remarks>
    public bool ValidateStringValues { get; private set; }

    /// <summary>
    /// Gets a value indicating whether duplicate keys of dictionaries and objects are rejected. The value is true for <see cref="UntrustedData"/>.
    /// </summary>
    /// <remarks>
    /// Collections that support several values per key are not affected.
    /// If the value is false, duplicate keys are accepted: an object keeps the last value of a member, and <see cref="Dictionary{TKey, TValue}"/> keeps the first value of a key.
    /// </remarks>
    public bool RejectDuplicateKeys { get; private set; }

    /// <summary>
    /// Gets a value indicating whether unknown keys of a union are rejected, instead of being read like null. The value is true for <see cref="UntrustedData"/>.
    /// </summary>
    /// <remarks>
    /// This includes the data that is written for a value of a type that is not listed in the union (see <see cref="TinyhandUnionAttribute"/>).
    /// </remarks>
    public bool RejectUnknownUnionTypes { get; private set; }

    /// <summary>
    /// Gets a value indicating whether bytes after the value are rejected. The value is true for <see cref="UntrustedData"/>.
    /// </summary>
    /// <remarks>
    /// This applies to methods that read one value from a buffer. Methods that return the number of bytes, and methods that use a reader or a stream, can still read several values.
    /// Text after a value is always rejected.
    /// </remarks>
    public bool RequireCompleteInput { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the free stack space is checked before a nested value is read. The value is true for <see cref="UntrustedData"/>.
    /// </summary>
    public bool CheckAvailableStack { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the input of sorted collections is sorted before it is inserted, to avoid slow insertions. The value is true for <see cref="UntrustedData"/>.
    /// </summary>
    public bool SortBeforeInsertion { get; private set; }

    /// <summary>
    /// Gets a policy with a new value of <see cref="SortBeforeInsertion"/>.
    /// </summary>
    /// <param name="sortBeforeInsertion">The new value.</param>
    /// <returns>The new policy, or this instance if the value is unchanged.</returns>
    public TinyhandSecurity WithSortBeforeInsertion(bool sortBeforeInsertion)
    {
        if (this.SortBeforeInsertion == sortBeforeInsertion)
        {
            return this;
        }

        var clone = this.Clone();
        clone.SortBeforeInsertion = sortBeforeInsertion;
        return clone;
    }

    /// <summary>
    /// Gets a policy with a new value of <see cref="CheckAvailableStack"/>.
    /// </summary>
    /// <param name="checkAvailableStack">The new value.</param>
    /// <returns>The new policy, or this instance if the value is unchanged.</returns>
    public TinyhandSecurity WithCheckAvailableStack(bool checkAvailableStack)
    {
        if (this.CheckAvailableStack == checkAvailableStack)
        {
            return this;
        }

        var clone = this.Clone();
        clone.CheckAvailableStack = checkAvailableStack;
        return clone;
    }

    /// <summary>
    /// Gets a policy with a new value of <see cref="RequireCompleteInput"/>.
    /// </summary>
    /// <param name="requireCompleteInput">The new value.</param>
    /// <returns>The new policy, or this instance if the value is unchanged.</returns>
    public TinyhandSecurity WithRequireCompleteInput(bool requireCompleteInput)
    {
        if (this.RequireCompleteInput == requireCompleteInput)
        {
            return this;
        }

        var clone = this.Clone();
        clone.RequireCompleteInput = requireCompleteInput;
        return clone;
    }

    /// <summary>
    /// Gets a policy with a new value of <see cref="ValidateStringValues"/>.
    /// </summary>
    /// <param name="validateStringValues">The new value.</param>
    /// <returns>The new policy, or this instance if the value is unchanged.</returns>
    public TinyhandSecurity WithValidateStringValues(bool validateStringValues)
    {
        if (this.ValidateStringValues == validateStringValues)
        {
            return this;
        }

        var clone = this.Clone();
        clone.ValidateStringValues = validateStringValues;
        return clone;
    }

    /// <summary>
    /// Gets a policy with a new value of <see cref="RejectDuplicateKeys"/>.
    /// </summary>
    /// <param name="rejectDuplicateKeys">The new value.</param>
    /// <returns>The new policy, or this instance if the value is unchanged.</returns>
    public TinyhandSecurity WithRejectDuplicateKeys(bool rejectDuplicateKeys)
    {
        if (this.RejectDuplicateKeys == rejectDuplicateKeys)
        {
            return this;
        }

        var clone = this.Clone();
        clone.RejectDuplicateKeys = rejectDuplicateKeys;
        return clone;
    }

    /// <summary>
    /// Gets a policy with a new value of <see cref="RejectUnknownUnionTypes"/>.
    /// </summary>
    /// <param name="rejectUnknownUnionTypes">The new value.</param>
    /// <returns>The new policy, or this instance if the value is unchanged.</returns>
    public TinyhandSecurity WithRejectUnknownUnionTypes(bool rejectUnknownUnionTypes)
    {
        if (this.RejectUnknownUnionTypes == rejectUnknownUnionTypes)
        {
            return this;
        }

        var clone = this.Clone();
        clone.RejectUnknownUnionTypes = rejectUnknownUnionTypes;
        return clone;
    }

    /// <summary>
    /// Gets the maximum nesting depth of the data: 256 for <see cref="TrustedData"/>, and 500 for <see cref="UntrustedData"/>.
    /// </summary>
    /// <remarks>
    /// The limit protects against a stack overflow, which would terminate the process.
    /// </remarks>
    public int MaximumObjectGraphDepth { get; private set; } = int.MaxValue;

    /// <summary>
    /// Gets a policy with a new value of <see cref="MaximumObjectGraphDepth"/>.
    /// </summary>
    /// <param name="maximumObjectGraphDepth">The new value.</param>
    /// <returns>The new policy, or this instance if the value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public TinyhandSecurity WithMaximumObjectGraphDepth(int maximumObjectGraphDepth)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumObjectGraphDepth);
        if (this.MaximumObjectGraphDepth == maximumObjectGraphDepth)
        {
            return this;
        }

        var clone = this.Clone();
        clone.MaximumObjectGraphDepth = maximumObjectGraphDepth;
        return clone;
    }

    /// <summary>
    /// Gets a policy with a new value of <see cref="HashCollisionResistant"/>.
    /// </summary>
    /// <param name="hashCollisionResistant">The new value.</param>
    /// <returns>The new policy, or this instance if the value is unchanged.</returns>
    public TinyhandSecurity WithHashCollisionResistant(bool hashCollisionResistant)
    {
        if (this.HashCollisionResistant == hashCollisionResistant)
        {
            return this;
        }

        var clone = this.Clone();
        clone.HashCollisionResistant = hashCollisionResistant;
        return clone;
    }

    /// <summary>
    /// Gets the equality comparer for a dictionary or a set that is filled from the data. Custom formatters use it to create such collections.
    /// </summary>
    /// <typeparam name="T">The type of the keys.</typeparam>
    /// <returns>A collision-resistant comparer if <see cref="HashCollisionResistant"/> is true; otherwise, <see cref="EqualityComparer{T}.Default"/>.</returns>
    /// <exception cref="TypeAccessException"><see cref="HashCollisionResistant"/> is true, and the key type is not supported.</exception>
    public IEqualityComparer<T> GetEqualityComparer<T>()
    {
        return this.HashCollisionResistant ? this.GetHashCollisionResistantEqualityComparer<T>() : EqualityComparer<T>.Default;
    }

    /// <summary>
    /// Gets a comparer whose hash codes cannot be predicted by an attacker. Override this method to support more key types.
    /// </summary>
    /// <typeparam name="T">The type of the keys.</typeparam>
    /// <returns>The comparer.</returns>
    /// <exception cref="TypeAccessException">The key type is not supported.</exception>
    /// <remarks>
    /// Supported types are integers up to 64 bits, <see cref="bool"/>, <see cref="char"/>, <see cref="float"/>, <see cref="double"/>, <see cref="string"/>, <see cref="Guid"/>,
    /// <see cref="DateTime"/>, <see cref="DateTimeOffset"/>, and enums with an underlying type of up to 32 bits.
    /// </remarks>
    protected virtual IEqualityComparer<T> GetHashCollisionResistantEqualityComparer<T>()
    {
        IEqualityComparer<T>? result = null;
        if (typeof(T).IsEnum)
        {
            Type underlyingType = typeof(T).GetEnumUnderlyingType();
            result =
                underlyingType == typeof(sbyte) ? CollisionResistantHasher<T>.Instance :
                underlyingType == typeof(byte) ? CollisionResistantHasher<T>.Instance :
                underlyingType == typeof(short) ? CollisionResistantHasher<T>.Instance :
                underlyingType == typeof(ushort) ? CollisionResistantHasher<T>.Instance :
                underlyingType == typeof(int) ? CollisionResistantHasher<T>.Instance :
                underlyingType == typeof(uint) ? CollisionResistantHasher<T>.Instance :
                null;
        }
        else
        {
            // For anything 32-bits and under, our fallback base secure hasher is usually adequate since it makes the hash unpredictable.
            // We should have special implementations for any value that is larger than 32-bits in order to make sure
            // that all the data gets hashed securely rather than trivially and predictably compressed into 32-bits before being hashed.
            // We also have to specially handle some 32-bit types (e.g. float) where multiple in-memory representations should hash to the same value.
            // Any type supported by the PrimitiveObjectFormatter should be added here if supporting it as a key in a collection makes sense.
            result =
                // 32-bits or smaller:
                typeof(T) == typeof(bool) ? CollisionResistantHasher<T>.Instance :
                typeof(T) == typeof(char) ? CollisionResistantHasher<T>.Instance :
                typeof(T) == typeof(sbyte) ? CollisionResistantHasher<T>.Instance :
                typeof(T) == typeof(byte) ? CollisionResistantHasher<T>.Instance :
                typeof(T) == typeof(short) ? CollisionResistantHasher<T>.Instance :
                typeof(T) == typeof(ushort) ? CollisionResistantHasher<T>.Instance :
                typeof(T) == typeof(int) ? CollisionResistantHasher<T>.Instance :
                typeof(T) == typeof(uint) ? CollisionResistantHasher<T>.Instance :

                // Larger than 32-bits (or otherwise require special handling):
                typeof(T) == typeof(long) ? (IEqualityComparer<T>)Int64EqualityComparer.Instance :
                typeof(T) == typeof(ulong) ? (IEqualityComparer<T>)UInt64EqualityComparer.Instance :
                typeof(T) == typeof(float) ? (IEqualityComparer<T>)SingleEqualityComparer.Instance :
                typeof(T) == typeof(double) ? (IEqualityComparer<T>)DoubleEqualityComparer.Instance :
                typeof(T) == typeof(string) ? (IEqualityComparer<T>)StringEqualityComparer.Instance :
                typeof(T) == typeof(Guid) ? (IEqualityComparer<T>)GuidEqualityComparer.Instance :
                typeof(T) == typeof(DateTime) ? (IEqualityComparer<T>)DateTimeEqualityComparer.Instance :
                typeof(T) == typeof(DateTimeOffset) ? (IEqualityComparer<T>)DateTimeOffsetEqualityComparer.Instance :
                null;
        }

        // Any type we don't explicitly whitelist here shouldn't be allowed to use as the key in a hash-based collection since it isn't known to be hash resistant.
        // This method can of course be overridden to add more hash collision resistant type support, or the deserializing party can indicate that the data is Trusted
        // so that this method doesn't even get called.
        return result ?? throw new TypeAccessException($"No hash-resistant equality comparer available for type: {typeof(T)}");
    }

    /// <summary>
    /// Checks the nesting depth, and increments <see cref="TinyhandReader.Depth"/>. Custom formatters call this method before they read nested values.
    /// </summary>
    /// <param name="reader">The reader that provides the data.</param>
    /// <exception cref="InsufficientExecutionStackException">The depth exceeds <see cref="MaximumObjectGraphDepth"/>, or there is not enough stack space.</exception>
    /// <remarks>
    /// Decrement <see cref="TinyhandReader.Depth"/> after the nested values are read. A formatter that only calls another formatter for the same value does not need this method.
    /// </remarks>
    /// <example>
    /// <code>
    /// options.Security.IncrementDepth(ref reader);
    /// try
    /// {
    ///     // Read the nested values.
    /// }
    /// finally
    /// {
    ///     reader.Depth--;
    /// }
    /// </code>
    /// </example>
    public void IncrementDepth(ref TinyhandReader reader)
    {
        if (reader.Depth >= this.MaximumObjectGraphDepth)
        {
            throw new InsufficientExecutionStackException($"This msgpack sequence has an object graph that exceeds the maximum depth allowed of {this.MaximumObjectGraphDepth}.");
        }

        if (this.CheckAvailableStack)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
        }

        reader.Depth++;
    }

    /// <summary>
    /// Creates a copy of this instance. A derived class must override this method and return an instance of its own type.
    /// </summary>
    /// <returns>The copy.</returns>
    protected virtual TinyhandSecurity Clone() => new TinyhandSecurity(this);

    /// <summary>
    /// A hash collision resistant implementation of <see cref="IEqualityComparer{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type of key that will be hashed.</typeparam>
    private class CollisionResistantHasher<T> : IEqualityComparer<T>
    {
        internal static readonly CollisionResistantHasher<T> Instance = new CollisionResistantHasher<T>();

        public bool Equals(T? x, T? y) => EqualityComparer<T>.Default.Equals(x!, y!);

        public virtual int GetHashCode(T value) => HashCode.Combine(value);
    }

    private class UInt64EqualityComparer : CollisionResistantHasher<ulong>
    {
        internal static new readonly UInt64EqualityComparer Instance = new UInt64EqualityComparer();

        public override int GetHashCode(ulong value) => SipHash.Hash(value);
    }

    private class Int64EqualityComparer : CollisionResistantHasher<long>
    {
        internal static new readonly Int64EqualityComparer Instance = new Int64EqualityComparer();

        public override int GetHashCode(long value) => SipHash.Hash(unchecked((ulong)value));
    }

    private class SingleEqualityComparer : CollisionResistantHasher<float>
    {
        internal static new readonly SingleEqualityComparer Instance = new SingleEqualityComparer();

        public override int GetHashCode(float value)
        {
            // Special check for 0.0 so that the hash of 0.0 and -0.0 will equal.
            if (value == 0.0f)
            {
                return HashCode.Combine(0);
            }

            // Standardize on the binary representation of NaN prior to hashing.
            if (float.IsNaN(value))
            {
                value = float.NaN;
            }

            return HashCode.Combine(BitConverter.SingleToInt32Bits(value));
        }
    }

    private class DoubleEqualityComparer : CollisionResistantHasher<double>
    {
        internal static new readonly DoubleEqualityComparer Instance = new DoubleEqualityComparer();

        public override int GetHashCode(double value)
        {
            // Special check for 0.0 so that the hash of 0.0 and -0.0 will equal.
            if (value == 0.0)
            {
                return SipHash.Hash(0);
            }

            // Standardize on the binary representation of NaN prior to hashing.
            if (double.IsNaN(value))
            {
                value = double.NaN;
            }

            return SipHash.Hash(unchecked((ulong)BitConverter.DoubleToInt64Bits(value)));
        }
    }

    private class GuidEqualityComparer : CollisionResistantHasher<Guid>
    {
        internal static new readonly GuidEqualityComparer Instance = new GuidEqualityComparer();

        public override unsafe int GetHashCode(Guid value)
        {
            // Guid has no padding; read both words without requiring 8-byte alignment.
            return SipHash.Hash(Unsafe.ReadUnaligned<ulong>(&value), Unsafe.ReadUnaligned<ulong>((byte*)&value + sizeof(ulong)));
        }
    }

    private class StringEqualityComparer : CollisionResistantHasher<string>
    {
        internal static new readonly StringEqualityComparer Instance = new StringEqualityComparer();

        public override int GetHashCode(string value)
        {
            return value?.GetHashCode() ?? 0;
        }
    }

    private class DateTimeEqualityComparer : CollisionResistantHasher<DateTime>
    {
        internal static new readonly DateTimeEqualityComparer Instance = new DateTimeEqualityComparer();

        // DateTime.Equals ignores Kind, so the hash must ignore it as well.
        public override int GetHashCode(DateTime value) => SipHash.Hash((ulong)value.Ticks);
    }

    private class DateTimeOffsetEqualityComparer : CollisionResistantHasher<DateTimeOffset>
    {
        internal static new readonly DateTimeOffsetEqualityComparer Instance = new DateTimeOffsetEqualityComparer();

        public override int GetHashCode(DateTimeOffset value) => SipHash.Hash((ulong)value.UtcTicks);
    }
}
