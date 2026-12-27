// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Microsoft.CodeAnalysis;

namespace Arc.Visceral;

/// <summary>
/// A minimal example of a class that is derived from <see cref="VisceralObjectBase{T}"/>.
/// </summary>
public class VisceralSampleObject : VisceralObjectBase<VisceralSampleObject>
{
    public VisceralSampleObject()
    {
    }

    public new VisceralSampleBody Body => (VisceralSampleBody)((VisceralObjectBase<VisceralSampleObject>)this).Body;
}

/// <summary>
/// A minimal example of a class that is derived from <see cref="VisceralBody{T}"/>.
/// </summary>
public class VisceralSampleBody : VisceralBody<VisceralSampleObject>
{
    public VisceralSampleBody(GeneratorExecutionContext? context)
        : base(context)
    {
    }
}
