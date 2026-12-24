// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Tinyhand;

/// <summary>
/// Specifies whether data stays in memory after it is stored. See <see cref="IStructuralObject.StoreData(StoreMode)"/>. Tinyhand itself does not store data.
/// </summary>
public enum StoreMode
{
    /// <summary>
    /// Store the data and keep it in memory.
    /// </summary>
    StoreOnly,

    /// <summary>
    /// Store the data and release it from memory. If the data is in use, do nothing.
    /// </summary>
    TryRelease,

    /// <summary>
    /// Store the data and release it from memory. If the data is in use, wait until it is no longer used.
    /// </summary>
    ForceRelease,
}
