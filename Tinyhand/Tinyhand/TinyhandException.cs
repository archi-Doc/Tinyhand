// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;

namespace Tinyhand;

/// <summary>
/// The exception that is thrown when Tinyhand data or text is not valid, or when serialization or deserialization fails.
/// </summary>
/// <remarks>
/// Most methods of <see cref="TinyhandSerializer"/> wrap other exceptions in this type. <see cref="Exception.InnerException"/> is the cause.
/// </remarks>
public class TinyhandException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandException"/> class.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public TinyhandException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandException"/> class with the cause of the error.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The cause of the error.</param>
    public TinyhandException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The exception that is thrown when the next value in the data has a different type than expected.
/// </summary>
/// <remarks>
/// The usual cause is that the type of a member has changed, or that the data was written by a type with a different kind of keys.
/// </remarks>
public class TinyhandUnexpectedCodeException : TinyhandException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandUnexpectedCodeException"/> class.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="actual">The type of the value in the data.</param>
    /// <param name="expected">The type that was expected.</param>
    public TinyhandUnexpectedCodeException(string message, MessagePackType actual, MessagePackType expected)
        : base(message)
    {
        this.ActualType = actual;
        this.ExpectedType = expected;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandUnexpectedCodeException"/> class with the cause of the error.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="actual">The type of the value in the data.</param>
    /// <param name="expected">The type that was expected.</param>
    /// <param name="innerException">The cause of the error.</param>
    public TinyhandUnexpectedCodeException(string message, MessagePackType actual, MessagePackType expected, Exception innerException)
        : base(message, innerException)
    {
        this.ActualType = actual;
        this.ExpectedType = expected;
    }

    /// <summary>
    /// Gets the type of the value in the data.
    /// </summary>
    public MessagePackType ActualType { get; }

    /// <summary>
    /// Gets the type that was expected.
    /// </summary>
    public MessagePackType ExpectedType { get; }
}
