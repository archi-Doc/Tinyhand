// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1602 // Enumeration items should be documented

namespace Tinyhand;

/// <summary>
/// Specifies the type of a journal entry. It is a part of the header. See <see cref="IO.JournalHelper"/>.
/// </summary>
public enum JournalType : byte
{
    /// <summary>
    /// A change of an object.
    /// </summary>
    Record,

    /// <summary>
    /// A mark of the application that manages the journal. <see cref="IO.JournalHelper.ReplayJournal(IStructuralObject, System.ReadOnlyMemory{byte})"/> skips it.
    /// </summary>
    Waypoint,

    /*/// <summary>
    /// Indicates the starting point of a journal.
    /// </summary>
    Startingpoint, */
}

/// <summary>
/// Specifies what follows in a journal record. A record can contain several types, such as a key and a value. Types other than <see cref="Key"/> and <see cref="Value"/> are defined by the object that reads the record.
/// </summary>
public enum JournalRecordType : byte
{
    /// <summary>
    /// The data that identifies a child object without an integer key, such as an item of a collection.
    /// </summary>
    Locator,

    /// <summary>
    /// The key of the member that is changed, or that contains the changed object.
    /// </summary>
    Key,

    /// <summary>
    /// The new value.
    /// </summary>
    Value,

    /// <summary>
    /// The object was deleted.
    /// </summary>
    Delete,

    /// <summary>
    /// An item was added to a collection.
    /// </summary>
    AddItem,

    /// <summary>
    /// An item was deleted from a collection.
    /// </summary>
    DeleteItem,

    /// <summary>
    /// An addition that is defined by the object.
    /// </summary>
    AddCustom,

    /// <summary>
    /// A deletion that is defined by the object.
    /// </summary>
    DeleteCustom,

    /// <summary>
    /// There is no valid type.
    /// </summary>
    Invalid = 255,
}
