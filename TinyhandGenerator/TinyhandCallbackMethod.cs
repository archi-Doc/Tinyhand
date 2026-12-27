// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using Arc.Visceral;

#pragma warning disable RS1024 // Compare symbols correctly

namespace Tinyhand.Generator;

/// <summary>
/// Specifies when a callback method is called.
/// </summary>
[Flags]
public enum CallbackKind
{
    None,
    OnSerializing,
    OnSerialized,
    OnDeserializing,
    OnDeserialized,
    OnReconstructed,
}

/// <summary>
/// A method with a callback attribute, such as <c>TinyhandOnSerializedAttribute</c>.
/// </summary>
public class TinyhandCallbackMethod
{
    public static TinyhandCallbackMethod? TryCreate(TinyhandObject method)
    {
        var kind = CallbackKind.None;
        var error = false;
        foreach (var y in method.AllAttributes)
        {
            var currentKind = CallbackKind.None;
            if (y.FullName == TinyhandOnSerializingAttributeData.FullName)
            {// OnSerializing
                if (method.IsCallbackMethod)
                {
                    currentKind = CallbackKind.OnSerializing;
                }
                else
                {
                    method.Body.ReportDiagnostic(TinyhandBody.Error_CallbackMethod, method.Location);
                    error = true;
                }
            }
            else if (y.FullName == TinyhandOnSerializedAttributeData.FullName)
            {// OnSerialized
                if (method.IsCallbackMethod)
                {
                    currentKind = CallbackKind.OnSerialized;
                }
                else
                {
                    method.Body.ReportDiagnostic(TinyhandBody.Error_CallbackMethod, method.Location);
                    error = true;
                }
            }
            else if (y.FullName == TinyhandOnDeserializingAttributeData.FullName)
            {// OnDeserializing
                if (method.IsCallbackMethod)
                {
                    currentKind = CallbackKind.OnDeserializing;
                }
                else
                {
                    method.Body.ReportDiagnostic(TinyhandBody.Error_CallbackMethod, method.Location);
                    error = true;
                }
            }
            else if (y.FullName == TinyhandOnDeserializedAttributeData.FullName)
            {// OnDeserialized
                if (method.IsCallbackMethod)
                {
                    currentKind = CallbackKind.OnDeserialized;
                }
                else
                {
                    method.Body.ReportDiagnostic(TinyhandBody.Error_CallbackMethod, method.Location);
                    error = true;
                }
            }
            else if (y.FullName == TinyhandOnReconstructedAttributeData.FullName)
            {// OnReconstructed
                if (method.IsCallbackMethod)
                {
                    currentKind = CallbackKind.OnReconstructed;
                }
                else
                {
                    method.Body.ReportDiagnostic(TinyhandBody.Error_CallbackMethod, method.Location);
                    error = true;
                }
            }

            if (currentKind != CallbackKind.None)
            {
                if (kind == CallbackKind.None)
                {
                    kind = currentKind;
                }
                else
                {
                    method.Body.ReportDiagnostic(TinyhandBody.Error_CallbackAttributeConflict, y.Location);
                    error = true;
                }
            }
        }

        if (error || kind == CallbackKind.None)
        {
            return default;
        }

        return new(kind, method);
    }

    private TinyhandCallbackMethod(CallbackKind kind, TinyhandObject method)
    {
        this.Kind = kind;
        this.Method = method;
    }

    public CallbackKind Kind { get; }

    public TinyhandObject Method { get; }

    public void Generate(ScopingStringBuilder ssb)
    {
        if (this.Kind != CallbackKind.None)
        {
            ssb.AppendLine($"{ssb.FullObject}.{this.Method.MemberIdentifier}();");
        }

        /*if (this.Kind == CallbackKind.OnSerializing)
        {
            this.Generate_OnSerializing(ssb);
        }*/
        }

        /*public void Generate_OnSerializing(ScopingStringBuilder ssb)
        {
        }

        public void Generate_OnSerialized(ScopingStringBuilder ssb)
        {
        }*/
    }
