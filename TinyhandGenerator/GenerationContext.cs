// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Generic;
using Arc.Visceral;

namespace Tinyhand.Generator;

/// <summary>
/// The state that is shared while the code for a compilation is generated.
/// </summary>
public class GenerationContext
{
    public GenerationContext(string? assemblyName)
    {
        var assemblyId = string.IsNullOrEmpty(assemblyName) ? string.Empty : VisceralHelper.AssemblyNameToIdentifier("_" + assemblyName);
        this.GeneratedClassName = "Generated" + assemblyId;
        this.GeneratedClassFullName = "global::Tinyhand.Formatters." + this.GeneratedClassName;
    }

    public string GeneratedClassFullName { get; }

    public string GeneratedClassName { get; }

    public List<string> ModuleInitializerClasses { get; } = new();

    public bool GeneratingStaticMethod { get; set; }

    public bool EnumAsString { get; set; }

    public bool TryGetBlock(string blockKey, out GeneratorBlock block) => this.keyToBlock.TryGetValue(blockKey, out block);

    public bool GetOrCreateBlock(string blockKey, out GeneratorBlock block)
    {
        if (this.TryGetBlock(blockKey, out block))
        {// Already exists.
            return false;
        }

        // Create new block.
        block = new GeneratorBlock(this.blockSerialNumber++);
        this.keyToBlock[blockKey] = block;
        return true;
    }

    public void AppendBlocks(ScopingStringBuilder ssb)
    {
        foreach (var x in this.keyToBlock.Values)
        {
            ssb.Append(x.Ssb);
        }
    }

    private int blockSerialNumber;
    private Dictionary<string, GeneratorBlock> keyToBlock = new();
}

/// <summary>
/// A block of generated code, such as the methods for an array type, that is created only once.
/// </summary>
public class GeneratorBlock
{
    public int SerialNumber { get; }

    public ScopingStringBuilder Ssb { get; }

    public GeneratorBlock(int serialNumber)
    {
        this.SerialNumber = serialNumber;
        this.Ssb = new();
    }
}
