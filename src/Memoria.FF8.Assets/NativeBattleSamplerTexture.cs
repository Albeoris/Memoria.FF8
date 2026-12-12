using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>A selected physical allocation and its transform from the emulated texture-window coordinates.</summary>
public readonly record struct NativeBattleSamplerTexture(PixelImage Image, NativeBattleSamplerBinding Binding, float ScaleU, float ScaleV, float OffsetU, float OffsetV)
{
    public static NativeBattleSamplerTexture FromTexture(TextureValue texture)
    {
        return texture.NativeBattleSampling is { } sampling
            ? Select(sampling, texture.LogicalWidth, texture.LogicalHeight, 0, 0, texture.LogicalWidth, texture.LogicalHeight)
            : new(texture.Image, default, 1, 1, 0, 0);
    }

    internal static NativeBattleSamplerTexture Select(TextureNativeBattleSampling sampling, int logicalWidth, int logicalHeight, int x, int y, int width, int height)
    {
        NativeBattleSamplerBinding binding = sampling.Allocation switch
        {
            TextureNativeBattleAllocation.CharacterAtlas => NativeBattleSamplerBinding.ForVram(NativeBattleSamplerAllocation.BattleAtlas, 0x23, sampling.DescriptorPage),
            TextureNativeBattleAllocation.MonsterAtlas or TextureNativeBattleAllocation.EffectAtlas => NativeBattleSamplerBinding.ForVram(NativeBattleSamplerAllocation.BattleAtlas, 0x0B, sampling.DescriptorPage, true) with { PrimaryHandlePresent = true },
            TextureNativeBattleAllocation.PngRepeat => DirectFile(NativeBattleSamplerAllocation.PngRepeat, sampling.FileCategory),
            TextureNativeBattleAllocation.PngClampToEdge => DirectFile(NativeBattleSamplerAllocation.PngClampToEdge, sampling.FileCategory),
            _ => throw new ArgumentOutOfRangeException(nameof(sampling))
        };
        if (sampling.Resident is { } resident)
        {
            binding = binding with { ResidentResources = [new(resident.Slot, resident.Variant, resident.Identity)] };
        }
        PixelImage image = sampling.Image.Value;
        if (sampling.X < 0 || sampling.Y < 0 || sampling.Width <= 0 || sampling.Height <= 0 || sampling.Allocation != TextureNativeBattleAllocation.EffectAtlas && sampling.X + sampling.Width > image.Width || sampling.Y + sampling.Height > image.Height)
        {
            throw new InvalidDataException("A native battle sampling region leaves its bound allocation.");
        }
        float u = (float)sampling.Width / logicalWidth;
        float v = (float)sampling.Height / logicalHeight;
        return new(image, binding, width * u / image.Width, height * v / image.Height, (sampling.X + x * u) / image.Width, (sampling.Y + y * v) / image.Height);
    }

    private static NativeBattleSamplerBinding DirectFile(NativeBattleSamplerAllocation allocation, int? category)
    {
        return category is int id ? NativeBattleSamplerBinding.ForDirectFile(allocation, id) : new(allocation);
    }
}

public static partial class NativeBattleEffectTextureReader
{
    public static NativeBattleSamplerBinding DescribeOriginalBinding(NativeBattleEffectTextureState state, ushort page, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, NativeBattleModelTextureOwner? model = null, NativeBattlePrimitiveTextureWindow? coverage = null)
    {
        int depth = (page >> 7) & 3;
        if (depth >= 2)
        {
            return default;
        }
        int descriptorPage = page & 31;
        NativeBattleSamplerBinding primary = new(NativeBattleSamplerAllocation.PrimaryIndexed, Page: descriptorPage) { PrimaryHandlePresent = true };
        int pixelsPerWord = 4 >> depth;
        NativeBattlePrimitiveTextureWindow sampled = coverage ?? new(u, v, width, height);
        int x = (page & 15) * 64 * pixelsPerWord + sampled.X;
        int y = (page & 16) * 16 + sampled.Y;
        var sources = retainedPixels is null ? state.LiveTextureSources : retainedPixels.LiveTextureSources;
        foreach (NativeBattleTextureSourceRegion source in sources ?? [])
        {
            if (source.Origin is not { Role: NativeBattleTextureRole.Pixels } origin || origin.BitsPerPixel != 4 << depth || x < source.X * pixelsPerWord || y < source.Y || x + sampled.Width > (source.X + source.WidthWords) * pixelsPerWord || y + sampled.Height > source.Y + source.Height)
            {
                continue;
            }
            if (origin.Domain == NativeBattleTextureDomain.Battle && (origin.Owner is "a8def.tim" or "a8def0.tim" or "a8def1.tim" or "a8def2.tim" || origin.SourceOwner == "b0wave.dat"))
            {
                return NativeBattleSamplerBinding.ForVram(primary.Allocation, 0x0B, descriptorPage) with { PrimaryHandlePresent = true };
            }
            break;
        }

        // Both normal character and fixed upper-VRAM monster model producers carry a clear local filter.
        if (model is { Invalidated: false } && descriptorPage is 10 or 11 or 12)
        {
            return primary with { LocalLinear = false };
        }
        return primary;
    }
}
