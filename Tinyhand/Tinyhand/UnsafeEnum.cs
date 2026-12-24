// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.ComponentModel;

namespace Tinyhand;

/// <summary>
/// The type of a parameter that only generated constructors have. Do not use it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum UnsafeEnumPlaceholder
{
    /// <summary>
    /// The only value.
    /// </summary>
    Parameter,
}
