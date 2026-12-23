// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Arc.Visceral;
using Tinyhand.Generator;

namespace Tinyhand.Generator.Internal;

internal ref struct ValueAssignment
{
    private ScopingStringBuilder? ssb;
    private string destObject = string.Empty;
    private GenerationContext info;
    private TinyhandObject? parent;
    private TinyhandObject? @object;

    private ScopingStringBuilder.IScope? temporaryValue;
    private ScopingStringBuilder.IScope? braceScope;

    public ValueAssignment(ScopingStringBuilder ssb, GenerationContext info, TinyhandObject parent, TinyhandObject @object)
    {
        this.ssb = ssb;
        this.destObject = this.ssb.FullObject;
        this.info = info;
        this.parent = parent;
        this.@object = @object;
    }

    /// <summary>
    /// Gets or sets the expression which receives the value instead of the member or its generated property.
    /// </summary>
    public string? TargetName { get; set; }

    /// <summary>
    /// Gets or sets the expression of the lock which is released while the property is set.
    /// </summary>
    public string? ReleasedLock { get; set; }

    public void Start(bool requiresValueReference, bool brace = false)
    {
        var withNullable = this.@object?.TypeObjectWithNullable;
        if (this.ssb is null || this.info is null || this.parent is null || this.@object is null || withNullable is null)
        {
            return;
        }

        if (this.@object.RefFieldDelegate is not null || this.@object.IsReadOnly || this.ReleasedLock is not null)
        {// TypeName vd;
            if (brace)
            {
                this.braceScope = this.ssb.ScopeBrace(string.Empty);
            }

            this.temporaryValue = this.ssb.ScopeFullObject("vd");

            if (requiresValueReference &&
                withNullable.Object.Kind.IsReferenceType())
            {// Special handling for specific types is undesirable, but...
                if (this.@object.RefFieldDelegate is not null)
                {// Access the backing field through its generated accessor.
                    var prefix = this.info.GeneratingStaticMethod ? (this.parent + ".") : string.Empty;
                    this.ssb.AppendLine($"var vd = {prefix}{this.@object.RefFieldDelegate}({this.parent.InModifierIfStruct}{this.destObject});");
                }
                else
                {
                    this.ssb.AppendLine($"var vd = {this.parent.GetSourceName(this.destObject, this.@object)};"); // vd = v.Object;
                }
            }
            else
            {
                this.ssb.AppendLine(withNullable.FullNameWithNullable + " vd;");
            }
        }
    }

    public void RefValue(bool reuse, bool brace = false)
    {
        var withNullable = this.@object?.TypeObjectWithNullable;
        if (this.ssb is null || this.info is null || this.parent is null || this.@object is null || withNullable is null)
        {
            return;
        }

        var prefix = string.Empty;
        if (this.temporaryValue is null)
        {
            if (brace)
            {
                this.braceScope = this.ssb.ScopeBrace(string.Empty);
            }

            this.temporaryValue = this.ssb.ScopeFullObject("vd");
            prefix = $"{withNullable.FullNameWithNullable} ";
        }

        var sourceName = this.@object.RefFieldDelegate is { } accessor
            ? $"{(this.info.GeneratingStaticMethod ? (this.parent.RegionalName + ".") : string.Empty)}{accessor}({this.parent.InModifierIfStruct}{this.destObject})" // The getter may be inaccessible.
            : this.parent.GetSourceName(this.destObject, this.@object);
        if (withNullable.Object.Kind == VisceralObjectKind.TypeParameter)
        {
            if (reuse)
            {// Reuse Instance
                this.ssb.AppendLine($"{prefix}vd = {sourceName}!;");
            }
            else
            {// New Instance
                this.ssb.AppendLine($"{prefix}vd = default!;");
            }
        }
        else
        {
            if (reuse)
            {// Reuse Instance
                if (this.@object.Kind.IsReferenceType())
                {// Reference type
                    this.ssb.AppendLine($"{prefix}vd = {sourceName} ?? {withNullable.Object.NewInstanceCode()};");
                }
                else
                {// Value type
                    this.ssb.AppendLine($"{prefix}vd = {sourceName}!;");
                }
            }
            else
            {// New Instance
                this.ssb.AppendLine($"{prefix}vd = {withNullable.Object.NewInstanceCode()}!;");
            }
        }
    }

    /// <summary>
    /// Starts with the default value, so that the deserializer creates a new instance instead of updating the current one.
    /// </summary>
    public void NewValue()
    {
        if (this.ssb is null || this.@object?.TypeObjectWithNullable is not { } withNullable)
        {
            return;
        }

        var prefix = string.Empty;
        if (this.temporaryValue is null)
        {
            this.temporaryValue = this.ssb.ScopeFullObject("vd");
            prefix = $"{withNullable.FullNameWithNullable} ";
        }

        this.ssb.AppendLine($"{prefix}vd = default!;");
    }

    public void End(bool isFixedObject = false)
    {
        var withNullable = this.@object?.TypeObjectWithNullable;
        if (this.ssb is null || this.info is null || this.parent is null || this.@object is null || withNullable is null)
        {
            return;
        }

        if (this.temporaryValue != null)
        {
            this.temporaryValue.Dispose();
            this.temporaryValue = null;

            if (this.@object.RefFieldDelegate is not null)
            {// RefFieldDelegate(obj) = vd;
                var prefix = this.info.GeneratingStaticMethod ? (this.parent.RegionalName + ".") : string.Empty;
                this.ssb.AppendLine($"{prefix}{this.@object.RefFieldDelegate}({this.parent.InModifierIfStruct}{this.destObject}) = vd;");
            }
            else if (this.@object.IsReadOnly)
            {
                if (withNullable.Object.IsUnmanagedType)
                {
                    if (this.parent.Kind == VisceralObjectKind.Struct && isFixedObject)
                    {// Already fixed -> *(ulong*)&value.Id0 = vd;
                        this.ssb.AppendLine($"*({withNullable.FullNameWithNullable}*)&{this.parent.GetSourceName(this.destObject, this.@object)} = vd;"); // {destObject}.{x.SimpleName}
                    }
                    else
                    {// fixed (ulong* ptr = &this.Id0) *ptr = 11;
                        this.ssb.AppendLine($"fixed ({withNullable.FullNameWithNullable}* ptr = &{this.parent.GetSourceName(this.destObject, this.@object)}) *ptr = vd;");
                    }
                }
                else
                {// Unsafe.AsRef(in {this.array) = vd;
                    this.ssb.AppendLine($"Unsafe.AsRef(in {this.parent.GetSourceName(this.destObject, this.@object)}) = vd;"); // {destObject}.{x.SimpleName}
                }
            }
            else
            {
                var assignment = $"{this.TargetName ?? this.parent.GetSourceName(this.destObject, this.@object)} = vd;";
                if (this.ReleasedLock is null)
                {
                    this.ssb.AppendLine(assignment);
                }
                else if (this.ReleasedLock == TinyhandBody.LockObjectVariable)
                {// Deserialize: The setter enters the lock by itself.
                    this.ssb.AppendLine($"if ({TinyhandBody.LockTakenVariable}) {{ {TinyhandBody.LockObjectVariable}!.Exit(); {TinyhandBody.LockTakenVariable} = false; }}");
                    this.ssb.AppendLine(assignment);
                    this.ssb.AppendLine($"if ({TinyhandBody.LockObjectVariable} != null) {{ {TinyhandBody.LockObjectVariable}.Enter(); {TinyhandBody.LockTakenVariable} = true; }}");
                }
                else
                {// EnterScope(): The scope exits the lock.
                    this.ssb.AppendLine($"{this.ReleasedLock}.Exit();");
                    this.ssb.AppendLine($"try {{ {assignment} }}");
                    this.ssb.AppendLine($"finally {{ {this.ReleasedLock}.Enter(); }}");
                }
            }

            if (this.braceScope != null)
            {
                this.braceScope.Dispose();
                this.braceScope = null;
            }
        }
    }
}
