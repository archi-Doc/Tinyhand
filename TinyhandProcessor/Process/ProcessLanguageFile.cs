// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arc.Collections;
using Tinyhand.Tree;

#pragma warning disable CS1998

namespace Tinyhand;

/// <summary>
/// Writes a language file with the layout and the keys of a reference file, and the strings of the target file.
/// </summary>
public class TinyhandProcessCore_LanguageFile : IProcessCore
{
    public static string StaticName => "language file";

    public string ProcessName => StaticName;

    public IProcessEnvironment Environment { get; private set; } = default!;

    public void Initialize(IProcessEnvironment environment)
    {
        this.Environment = environment;
    }

    public void Uninitialize()
    {
    }

    public async Task<bool> Process(Element element)
    {
        if (element.TryGetRightValue("reference", out var value))
        {
            if (value is StringValue s)
            {
                return this.ProcessReference(s);
            }
            else
            {
                this.Environment.Fatal(value, "reference value is invalid.");
                return false;
            }
        }
        else if (element is StringValue s)
        {
            return this.ProcessTarget(s);
        }

        return true;
    }

    private static byte[] colonByte = new byte[] { TinyhandConstants.Colon, };

    private Group? referenceGroup;

    private bool ProcessReference(StringValue valueString)
    {
        this.referenceGroup = null;
        var referencePath = Path.Combine(this.Environment.GetPath(PathType.SourceFolder), valueString.Utf16);
        if (!File.Exists(referencePath))
        {
            this.Environment.Fatal(valueString, $"Reference file ({referencePath}) does not exist.");
            return false;
        }

        try
        {
            this.referenceGroup = (Group)TinyhandParser.ParseFile(referencePath, TinyhandParserOptions.ContextualInformation);
        }
        catch (Exception e)
        {
            this.Environment.Fatal(valueString, $"Could not parse the reference file ({referencePath}).");
            this.Environment.Fatal(null, e.Message);
            return false;
        }

        return true;
    }

    private bool ProcessTarget(StringValue targetElement)
    {
        if (this.referenceGroup == null)
        {
            this.Environment.Log.Error(targetElement, $"Reference file required.");
            return false;
        }

        // Load the target file.
        var targetPath = Path.Combine(this.Environment.GetPath(PathType.SourceFolder), targetElement.Utf16);
        var destinationPath = Path.Combine(this.Environment.GetPath(PathType.DestinationFolder), targetElement.Utf16);
        Group targetGroup;
        if (!File.Exists(targetPath))
        {
            this.Environment.Log.Warning(targetElement, $"New target file ({targetPath}) is created.");
            targetGroup = Group.Empty;
            goto AddToTable;
        }

        // Parse.
        try
        {
            targetGroup = (Group)TinyhandParser.ParseFile(targetPath, TinyhandParserOptions.ContextualInformation);
        }
        catch (Exception e)
        {
            this.Environment.Log.Error(targetElement, $"Could not parse the target file ({targetPath}).");
            this.Environment.Log.Error(null, e.Message);
            return false;
        }

AddToTable:
        var table = new Utf8Hashtable<byte[]?>();
        this.ProcessTarget(table, Array.Empty<byte>(), targetGroup); // Add strings to Utf8Hashtable.

        var group = (Group)this.referenceGroup.DeepCopy();
        this.ProcessCloned(table, Array.Empty<byte>(), group);

        try
        {
            if (Path.GetDirectoryName(destinationPath) is { } destinationFolder)
            {
                Directory.CreateDirectory(destinationFolder);
                using var fs = new FileStream(destinationPath, FileMode.Create);
                fs.Write(TinyhandComposer.Compose(group, TinyhandComposeOption.UseContextualInformation));
            }
        }
        catch
        {
            this.Environment.Log.Error(targetElement, $"Could not write the destination file ({destinationPath}).");
            return false;
        }

        return true;
    }

    private void ProcessTarget(Utf8Hashtable<byte[]?> table, byte[] groupIdentifier, Group group)
    {
        if (groupIdentifier.Length != 0)
        {
            groupIdentifier = groupIdentifier.Concat(colonByte).ToArray();
        }

        foreach (var x in group)
        {
            if (x.TryGetLeftIdentifierUtf8(out var identifier))
            {
                if (x.TryGetRightValue(out var value))
                {// Value
                    if (value is StringValue valueString)
                    { // String
                        table.TryAdd(groupIdentifier.Concat(identifier).ToArray(), valueString.Utf8);
                    }
                    else if (value is NullValue)
                    {
                        table.TryAdd(groupIdentifier.Concat(identifier).ToArray(), null);
                    }
                }
                else if (x.TryGetRightGroup(out var g))
                {// Group
                    this.ProcessTarget(table, groupIdentifier.Concat(identifier).ToArray(), g);
                }
            }
        }
    }

    private void ProcessCloned(Utf8Hashtable<byte[]?> table, byte[] groupIdentifier, Group group)
    {
        if (groupIdentifier.Length != 0)
        {
            groupIdentifier = groupIdentifier.Concat(colonByte).ToArray();
        }

        foreach (var x in group)
        {
            if (x.TryGetLeftIdentifierUtf8(out var identifier))
            {
                var assignment = (Assignment)x;
                if (assignment.RightElement is StringValue valueString)
                {// Right is string
                    if (table.TryGetValue(groupIdentifier.Concat(identifier).ToArray(), out var targetUtf8))
                    { // Found.
                        if (targetUtf8 is null)
                        { // null
                            assignment.RightElement = new NullValue(assignment.RightElement);
                        }
                        else
                        { // "string"
                            valueString.Utf8 = targetUtf8;
                        }
                    }
                    else
                    { // Not found.
                        // valueString.ValueStringUtf8 = Array.Empty<byte>();

                        // assignment.RightElement?.MoveContextualChainTo(assignment);
                        // assignment.RightElement = null; // new NullValue(assignment.RightElement);
                    }
                }
                else if (assignment.RightElement is NullValue)
                {// Right is null
                    if (table.TryGetValue(groupIdentifier.Concat(identifier).ToArray(), out var targetUtf8))
                    { // Found.
                        if (targetUtf8 is null)
                        { // null
                        }
                        else
                        { // "string"
                            assignment.RightElement = new StringValue(assignment.RightElement, targetUtf8);
                        }
                    }
                    else
                    { // Not found.
                    }
                }
                else if (x.TryGetRightGroup(out var g))
                {// Group
                    this.ProcessCloned(table, groupIdentifier.Concat(identifier).ToArray(), g);
                }
            }
        }
    }
}
