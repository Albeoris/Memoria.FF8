using Albeoris.Games.FF8.KernelBin;
using Albeoris.Games.FF8.MngrpBin;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>Kernel and menu tables read together from the same selected resource source.</summary>
public sealed class NativeMenuTables
{
    private NativeMenuTables(ResourceService resources, byte[] kernelBytes, KernelData kernel, MngrpArchive menu)
    {
        Resources = resources;
        KernelBytes = kernelBytes;
        Kernel = kernel;
        Menu = menu;
    }

    internal ResourceService Resources { get; }
    public byte[] KernelBytes { get; }
    public KernelData Kernel { get; }
    public MngrpArchive Menu { get; }

    public static NativeMenuTables Read(ResourceService resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        byte[] kernelBytes = resources.Read(new("main/kernel.bin"));
        _ = NativeKernelDirectory.Read(kernelBytes);
        KernelData kernel = KernelData.ReadFromArray(kernelBytes, NativeTextEncoding.Create(resources.TextLanguage(new("main/kernel.bin"))));
        MngrpArchive menu = MngrpArchive.Read(resources.Read(new("menu/mngrp.bin")), resources.Read(new("menu/mngrphd.bin")), NativeTextEncoding.Create(resources.TextLanguage(new("menu/mngrp.bin"))));
        return new(resources, kernelBytes, kernel, menu);
    }
}
