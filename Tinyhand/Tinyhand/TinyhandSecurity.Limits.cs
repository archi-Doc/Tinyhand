// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;

namespace Tinyhand;

public partial class TinyhandSecurity
{
    /// <summary>
    /// Gets the size limits for deserialization.
    /// </summary>
    public TinyhandDeserializationLimits Limits { get; private set; } = TinyhandDeserializationLimits.Unrestricted;

    /// <summary>
    /// Gets a policy with new values of <see cref="Limits"/>.
    /// </summary>
    /// <param name="limits">The new limits. Create them from a preset, such as <c>TinyhandDeserializationLimits.UntrustedData with { MaximumCollectionLength = 200_000 }</c>.</param>
    /// <returns>The new policy, or this instance if the limits are unchanged.</returns>
    public TinyhandSecurity WithLimits(TinyhandDeserializationLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (this.Limits == limits)
        {
            return this;
        }

        var clone = this.Clone();
        clone.Limits = limits;
        return clone;
    }
}
