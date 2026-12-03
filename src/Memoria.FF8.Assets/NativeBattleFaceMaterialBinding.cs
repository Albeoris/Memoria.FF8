using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>One synchronous read of a face's source UVs and its selected native texture allocation.</summary>
public readonly struct NativeBattleFaceMaterialView
{
    private readonly Vector2[] sourceUv;
    private readonly int? relocatedV;

    public NativeBattleFaceMaterialView(NativeBattleFaceMaterial material)
        : this(material.TexturePage, material.Clut, material.Uv, null)
    {
    }

    internal NativeBattleFaceMaterialView(ushort texturePage, ushort clut, Vector2[] sourceUv, int? relocatedV)
    {
        TexturePage = texturePage;
        Clut = clut;
        this.sourceUv = sourceUv;
        this.relocatedV = relocatedV;
    }

    public ushort TexturePage { get; }
    public ushort Clut { get; }
    internal bool IsRelocated => relocatedV.HasValue;

    public Vector2 ReadUv(int index)
    {
        Vector2 value = sourceUv[index];
        return relocatedV is int y ? new Vector2(value.X, ((int)value.Y & 127) | y) : value;
    }
}

public static class NativeBattleFaceMaterialBinding
{
    /// <summary>507550 rewrites the actual polygon CLUT/page and high bit of every V coordinate after507400.</summary>
    public static NativeBattleFaceMaterial Apply507550(NativeBattleFaceMaterial material, NativeBattleModelTextureBinding binding)
    {
        NativeBattleFaceMaterialView view = Read507550(material, binding);
        if (!view.IsRelocated)
        {
            return material;
        }
        Vector2[] uv = new Vector2[material.Uv.Length];
        for (int index = 0; index < uv.Length; index++)
        {
            uv[index] = view.ReadUv(index);
        }
        return new(view.TexturePage, view.Clut, uv);
    }

    public static NativeBattleFaceMaterialView Read507550(NativeBattleFaceMaterial material, NativeBattleModelTextureBinding binding)
    {
        if (binding.PaletteRows.IsDefault || binding.PaletteRows.Length != 16)
        {
            throw new InvalidDataException("Native507550 requires its complete original-to-allocated palette row map.");
        }
        int row = material.Clut >> 6;
        if ((material.Clut & 63) >= 16 || row is < 224 or >= 240)
        {
            return new NativeBattleFaceMaterialView(material);
        }
        byte slot = binding.PaletteRows[row - 224] ?? throw new NotSupportedException("Native polygon CLUT row has no executed507400 texture allocation.");
        if (slot >= 15)
        {
            throw new InvalidDataException("Native507550 palette row exceeds its original successful allocation range.");
        }
        int page = slot < 12 ? slot / 2 + 10 : slot - 2;
        int y = slot < 12 ? (slot & 1) << 7 : 128;
        ushort clut = (ushort)((material.Clut & 0x803F) | ((slot + 224) << 6));
        ushort texturePage = (ushort)((material.TexturePage & 0xFFE0) | page);
        return new(texturePage, clut, material.Uv, y);
    }
}
