using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private const int MaximumSamplerRegions = 4096;
    private readonly Dictionary<NativeTextureKey, NativeBattleSamplerTexture?> nativeSamplerEffects = [];
    private readonly Dictionary<NativeTextureKey, bool> nativeSamplerModelAvailability = [];
    private readonly Dictionary<(NativeTextureKey Texture, NativeBattlePrimitiveTextureWindow? Coverage), NativeSamplerMaterial> nativeSamplerMaterials = [];
    private readonly NativeBattleModelTextureProofs nativeSamplerModelProofs = new();
    private readonly Dictionary<NativeTextureKey, NativeBattleTextureReplacement?> nativePointModelReplacements = [];
    private readonly Dictionary<NativeTextureKey, PositionedModelCrop?> nativeLinearModelCrops = [];
    private readonly Dictionary<(int Page, int Clut, string? Owner, string? Actor), NativeBattleTextureReplacement[]> nativeSamplerModelCandidates = [];
    private readonly Dictionary<(int Page, int Clut, string Owner), NativeBattleTextureReplacement?> nativeStagePageCandidates = [];
    private IReadOnlyList<NativeBattleTextureReplacement>? samplerModelSource;
    private IReadOnlyList<NativeBattleTextureReplacement>? stagePageSource;
    private NativeBattleEffectTextureState? samplerTextureState;
    private NativeBattlePrimitiveCapabilities? samplerCapabilities;
    private bool samplerFiltering;

    private readonly record struct NativeSamplerMaterial(NativeBattleSamplerTexture? Texture, NativeBattleSamplerBinding Binding);
    private readonly record struct PositionedModelCrop(NativeBattleTextureReplacement Crop, PixelImage Texture);

    private void BeginNativeSamplerSubmission(IReadOnlyList<NativeBattleTextureReplacement>? replacements, NativeBattleEffectTextureState? stableTextures = null, NativeBattlePrimitiveCapabilities? capabilities = null, bool sameModels = true, bool sameEffectSource = false)
    {
        if (stableTextures is null || !sameModels || !sameEffectSource || samplerCapabilities != capabilities || samplerFiltering != TextureFiltering || !SameSamplerTextureBanks(samplerTextureState, stableTextures))
        {
            nativeSamplerEffects.Clear();
            nativeSamplerModelAvailability.Clear();
            nativeSamplerMaterials.Clear();
            nativePointModelReplacements.Clear();
            nativeLinearModelCrops.Clear();
        }
        samplerTextureState = stableTextures;
        samplerCapabilities = capabilities;
        samplerFiltering = TextureFiltering;
        if (!sameModels || !ReferenceEquals(stagePageSource, replacements))
        {
            stagePageSource = replacements;
            nativeStagePageCandidates.Clear();
        }
        if (!sameModels || !ReferenceEquals(samplerModelSource, replacements))
        {
            samplerModelSource = replacements;
            nativeSamplerModelCandidates.Clear();
        }
    }

    private static bool SameSamplerTextureBanks(NativeBattleEffectTextureState? prior, NativeBattleEffectTextureState current)
    {
        if (prior is null || !SameSamplerTexturePublication(prior, current))
        {
            return false;
        }
        var previousBanks = prior.PresentationTextures;
        var currentBanks = current.PresentationTextures;
        if (ReferenceEquals(previousBanks, currentBanks))
        {
            return true;
        }
        if (previousBanks is null || currentBanks is null || previousBanks.Count != currentBanks.Count)
        {
            return false;
        }
        foreach (var (actor, bank) in currentBanks)
        {
            if (!previousBanks.TryGetValue(actor, out NativeBattlePresentationTextureBank? previous) || !SameSamplerTexturePublication(previous.Textures, bank.Textures))
            {
                return false;
            }
        }
        return true;
    }

    private static bool SameSamplerTexturePublication(NativeBattleEffectTextureState a, NativeBattleEffectTextureState b)
    {
        return ReferenceEquals(a, b) || ReferenceEquals(a.VramPublicationIdentity, b.VramPublicationIdentity) && a.VramReadTail == b.VramReadTail
            && a.LiveTextureSources == b.LiveTextureSources && a.TextureRegistrations == b.TextureRegistrations && a.SceneCopies == b.SceneCopies;
    }

    private PixelImage? SelectCoveredPointModel(NativeTextureKey key, in NativeBattleLogicalCommandView command, NativeBattlePcTextureWindowSelection window, NativeBattleEffectTextureState textures, NativeBattlePrimitiveCapabilities? capabilities, TexturePrimitiveSample sample, int corners, out NativeTextureSampling sampling)
    {
        sampling = NativeTextureSampling.PointWrap;
        if (key.AlternateShift is not null || (key.Page & 0x180) >= 0x100 || samplerModelSource is not { Count: > 0 } || ModelTextureCoverage(command, window, corners) is not { } covered ||
            covered.X < window.X || covered.Y < window.Y || covered.X + covered.Width > window.X + window.Width || covered.Y + covered.Height > window.Y + window.Height)
        {
            return null;
        }
        NativeTextureKey lookup = key with { SampleKey = 0 };
        if (!nativePointModelReplacements.TryGetValue(lookup, out NativeBattleTextureReplacement? model))
        {
            NativeBattleTextureReplacement[] candidates = GetNativeModelSamplerCandidates(key);
            model = NativeBattleEffectTextureReader.TrySelectPointModelReplacement(textures, key.Page, key.Clut, new(window.X, window.Y, window.Width, window.Height), key.Pixels, candidates, key.TextureSourceOwner);
            if (nativePointModelReplacements.Count < MaximumSamplerRegions)
            {
                nativePointModelReplacements.Add(lookup, model);
            }
        }
        if (model is null || covered.X < model.U || covered.Y < model.V || covered.X + covered.Width > model.U + model.Width || covered.Y + covered.Height > model.V + model.Height ||
            !CanSelectModelSampler(key, textures, capabilities, sample))
        {
            return null;
        }

        Vector2 canvas = new(model.LogicalImageWidth, model.LogicalImageHeight);
        sampling = new(TriangleSampler.PointWrap, new Vector2(window.Width, window.Height) / canvas, new Vector2(window.X - model.U + model.ImageSourceX, window.Y - model.V + model.ImageSourceY) / canvas);
        return model.Image;
    }

    private PixelImage? SelectCoveredStagePage(NativeTextureKey key, in NativeBattleLogicalCommandView command, NativeBattlePcTextureWindowSelection window, NativeBattleEffectTextureState textures, NativeBattlePrimitiveCapabilities? capabilities, TexturePrimitiveSample sample, int corners, TriangleSampler sampler)
    {
        int depth = (key.Page >> 7) & 3;
        if (corners == 0 || key.TextureSourceOwner is not { } owner || stagePageSource is not { Count: > 0 } ||
            depth == 3 || depth == 2 && capabilities?.DirectTextureFormat is not (NativeBattlePcDirectTextureFormat.Rgb555 or NativeBattlePcDirectTextureFormat.Rgb565) ||
            depth < 2 && ((key.Clut & 0x7FFF) >> 6) * 1024 + (key.Clut & 63) * 16 > 1024 * 512 - (depth == 0 ? 16 : 256) ||
            window is not { X: 0, Y: 0, Width: 256, Height: 256, ScaleU: 1f / 256, ScaleV: 1f / 256 })
        {
            return null;
        }
        if (key.Pixels is null)
        {
            // A sampled stage face can use the current publication without a retained window.
            // Preserve the live read contract for ordered copies and pages that extend beyond VRAM.
            int pageWordX = (key.Page & 15) * 64;
            int lastRow = (key.Page & 16) * 16 + 255;
            int pageEnd = 2 * (lastRow * 1024 + pageWordX + (64 << depth));
            int tailBytes = textures.VramReadTail.HasValue ? NativeBattleEffectTextureState.PcPageReadTailLength : 0;
            if (textures.SceneCopies is not null || pageEnd > NativeBattleEffectArena.Length + tailBytes ||
                textures.VramReadTail is { } tail && (tail.IsDefault || tail.Length != tailBytes))
            {
                return null;
            }
        }
        var index = (Page: key.Page & 0x19F, Clut: key.Clut & 0x7FFF, Owner: owner);
        if (!nativeStagePageCandidates.TryGetValue(index, out NativeBattleTextureReplacement? selected))
        {
            foreach (NativeBattleTextureReplacement replacement in stagePageSource)
            {
                if ((replacement.Page & 0x19F) != index.Page || (replacement.SourceOwner is { } source ? source != owner : (replacement.Clut & 0x7FFF) != index.Clut) ||
                    replacement.U >= 256 || replacement.V >= 256 || replacement.U + replacement.Width <= 0 || replacement.V + replacement.Height <= 0)
                {
                    continue;
                }
                if (selected is not null || replacement.SourceOwner is null || replacement.LogicalImageWidth != 256 || replacement.LogicalImageHeight != 256 ||
                    replacement.ImageSourceX != replacement.U || replacement.ImageSourceY != replacement.V || replacement.Image.Width < 256 || replacement.Image.Height < 256)
                {
                    selected = null;
                    break;
                }
                selected = replacement;
            }
            if (nativeStagePageCandidates.Count < MaximumSamplerRegions)
            {
                nativeStagePageCandidates.Add(index, selected);
            }
        }
        if (selected is null || ModelTextureCoverage(command, window, corners) is not { } covered)
        {
            return null;
        }
        bool widthCovered = CoversStageAxis(covered.X, covered.Width, selected.U, selected.Width, selected.Image.Width, sampler);
        bool heightCovered = CoversStageAxis(covered.Y, covered.Height, selected.V, selected.Height, selected.Image.Height, sampler);
        return widthCovered && heightCovered && CanSelectModelSampler(key, textures, capabilities, sample) ? selected.Image : null;
    }

    private PixelImage? SelectCoveredLinearModelCrop(NativeTextureKey key, in NativeBattleLogicalCommandView command, NativeBattlePcTextureWindowSelection window, NativeBattleEffectTextureState textures, NativeBattlePrimitiveCapabilities? capabilities, TexturePrimitiveSample sample, int corners, out NativeTextureSampling sampling)
    {
        sampling = default;
        int depth = (key.Page >> 7) & 3;
        if (depth >= 2 || key.ModelTextureActorId is null || key.TextureSourceOwner is not null || key.AlternateShift is not null ||
            window is not { X: 0, Y: 0, Width: 256, Height: 256, ScaleU: 1f / 256, ScaleV: 1f / 256 } ||
            window.Row != (key.Page & 31) + depth * 32 || samplerModelSource is not { Count: > 0 } ||
            textures.SceneCopies is { Length: > 0 } || key.Pixels?.SceneCopies is { Length: > 0 })
        {
            return null;
        }
        NativeTextureKey lookup = key with { SampleKey = 0 };
        if (!nativeLinearModelCrops.TryGetValue(lookup, out PositionedModelCrop? positioned))
        {
            // Composition tests every matching replacement in order, even when another actor owns its authored source.
            NativeBattleTextureReplacement[] candidates = GetNativeModelSamplerCandidates(key with { ModelTextureActorId = null });
            if (NativeBattleEffectTextureReader.TrySelectLinearModelCrop(textures, key.Page, key.Clut, key.Pixels, candidates, nativeSamplerModelProofs) is { } replacement &&
                BattlePositionedTexture.TryGetOrCreate(replacement) is { } texture)
            {
                positioned = new(replacement, texture);
            }
            if (nativeLinearModelCrops.Count < MaximumSamplerRegions)
            {
                nativeLinearModelCrops.Add(lookup, positioned);
            }
        }
        // Integer-density bilinear sampling reaches half a physical texel to either side. UVs are on the
        // native integer grid. Exclude its near boundary and every draw whose outer taps leave the patch.
        if (positioned is not { Crop: var crop, Texture: var positionedTexture } || TextureRegionUpdates.Find(crop.Image) is not null || ModelTextureCoverage(command, window, corners) is not { } covered ||
            covered.X <= crop.U || covered.Y <= crop.V || covered.X + covered.Width > crop.U + crop.Width || covered.Y + covered.Height > crop.V + crop.Height ||
            !CanSelectModelSampler(key, textures, capabilities, sample))
        {
            return null;
        }
        // Keep the full composition's dimensions and UV arithmetic so the device uses the same filtering precision.
        sampling = new(TriangleSampler.LinearWrap, Vector2.One, Vector2.Zero) { CoveredModelCrop = true };
        return positionedTexture;
    }

    private static bool CoversStageAxis(int minimum, int span, int start, int length, int physicalSize, TriangleSampler sampler)
    {
        const int pageSize = 256;
        if (start == 0 && length == pageSize)
        {
            return true;
        }
        bool point = sampler is TriangleSampler.PointWrap or TriangleSampler.PointClamp;
        int nearMargin = point ? 0 : 1;
        // The full page maps raw byte UVs to integer logical texel boundaries. At integer density,
        // the last interior UV is at least one physical texel from the far boundary. Linear
        // sampling centers taps half a texel inward, but the near boundary can still sample outside.
        int farMargin = sampler == TriangleSampler.LinearWrap && physicalSize % pageSize == 0 ? 0 : nearMargin;
        return minimum - nearMargin >= start && minimum + span + farMargin <= start + length;
    }

    private NativeSamplerMaterial SelectNativeSamplerMaterial(NativeTextureKey key, in NativeBattleLogicalCommandView command, NativeBattlePcTextureWindowSelection window, NativeBattleEffectTextureState textures, NativeBattlePrimitiveCapabilities? capabilities, TexturePrimitiveSample sample, int corners)
    {
        if (nativeEffectTextureSource is not null)
        {
            if (!nativeSamplerEffects.TryGetValue(key, out NativeBattleSamplerTexture? effect))
            {
                effect = nativeEffectTextureSource.TrySelectNativeBinding(textures, key.Page, key.Clut, key.X, key.Y, key.Width, key.Height, key.Pixels, key.AlternateShift, capabilities?.DirectTextureFormat, sample);
                if (nativeSamplerEffects.Count < MaximumSamplerRegions)
                {
                    nativeSamplerEffects.Add(key, effect);
                }
            }
            if (effect is { } selected)
            {
                return new(selected, selected.Binding);
            }
        }

        NativeBattlePrimitiveTextureWindow? coverage = ModelTextureCoverage(command, window, corners);
        var lookup = (key, coverage);
        if (nativeSamplerMaterials.TryGetValue(lookup, out NativeSamplerMaterial cached))
        {
            return cached;
        }

        NativeBattleSamplerTexture? model = null;
        if (key.AlternateShift is null && samplerModelSource is { Count: > 0 })
        {
            NativeBattleTextureReplacement[] candidates = GetNativeModelSamplerCandidates(key with { ModelTextureActorId = null });
            if (candidates.Length != 0)
            {
                model = NativeBattleEffectTextureReader.TrySelectModelBinding(textures, key.Page, key.Clut, key.X, key.Y, key.Width, key.Height, key.Pixels, candidates, key.TextureSourceOwner, coverage, nativeSamplerModelProofs);
                if (model is null && key.ModelTextureActorId is not null && coverage is { } covered)
                {
                    // Across a material seam, the authored atlas neighbour can differ from the live native page.
                    NativeBattlePrimitiveTextureWindow neighbours = new(covered.X - 1, covered.Y - 1, covered.Width + 2, covered.Height + 2);
                    NativeBattleTextureReplacement[] owned = GetNativeModelSamplerCandidates(key);
                    model = NativeBattleEffectTextureReader.TrySelectModelBinding(textures, key.Page, key.Clut, key.X, key.Y, key.Width, key.Height, key.Pixels, owned, key.TextureSourceOwner, neighbours, nativeSamplerModelProofs);
                }
                if (model is not null && !CanSelectModelSampler(key, textures, capabilities, sample))
                {
                    model = null;
                }
            }
        }

        NativeBattleSamplerBinding binding = model?.Binding ?? NativeBattleEffectTextureReader.DescribeOriginalBinding(textures, key.Page, key.X, key.Y, key.Width, key.Height, key.Pixels, command.ModelTextureOwner, coverage);
        NativeSamplerMaterial result = new(model, binding);
        if (nativeSamplerMaterials.Count < MaximumSamplerRegions)
        {
            nativeSamplerMaterials.Add(lookup, result);
        }
        return result;
    }

    private NativeBattleTextureReplacement[] GetNativeModelSamplerCandidates(NativeTextureKey key)
    {
        var index = (Page: key.Page & 0x19F, Clut: key.Clut & 0x7FFF, Owner: key.TextureSourceOwner, Actor: key.ModelTextureActorId);
        if (!nativeSamplerModelCandidates.TryGetValue(index, out NativeBattleTextureReplacement[]? candidates))
        {
            // Separate actor banks can allocate the same page and palette coordinates independently.
            candidates = samplerModelSource!.Where(replacement => (replacement.Page & 0x19F) == index.Page &&
                (replacement.SourceOwner is { } owner ? owner == index.Owner : (replacement.Clut & 0x7FFF) == index.Clut) &&
                (index.Actor is null || replacement.ActorId is null || replacement.ActorId == index.Actor)).ToArray();
            nativeSamplerModelCandidates.Add(index, candidates);
        }
        return candidates;
    }

    private bool CanSelectModelSampler(NativeTextureKey key, NativeBattleEffectTextureState textures, NativeBattlePrimitiveCapabilities? capabilities, TexturePrimitiveSample sample)
    {
        if (nativeEffectTextureSource is null)
        {
            return true;
        }
        if (!nativeSamplerModelAvailability.TryGetValue(key, out bool available))
        {
            available = nativeEffectTextureSource is NativeBattleEffectTextureSource source && source.TryProveNoReplacement(textures, key.Page, key.Clut, key.X, key.Y, key.Width, key.Height, key.Pixels, key.AlternateShift, capabilities?.DirectTextureFormat, sample);
            if (nativeSamplerModelAvailability.Count < MaximumSamplerRegions)
            {
                nativeSamplerModelAvailability.Add(key, available);
            }
        }
        return available;
    }

    private static NativeBattlePrimitiveTextureWindow? ModelTextureCoverage(in NativeBattleLogicalCommandView command, NativeBattlePcTextureWindowSelection window, int corners)
    {
        if (corners == 0)
        {
            return null;
        }
        Vector2 minimum = new(float.PositiveInfinity);
        Vector2 maximum = new(float.NegativeInfinity);
        Vector2 scale = new(window.ScaleU * window.Width, window.ScaleV * window.Height);
        int stride = (command.Opcode & 16) != 0 ? 3 : 2;
        for (int corner = 0; corner < corners; corner++)
        {
            uint uv = command.WordSpan[2 + corner * stride];
            Vector2 point = new Vector2((byte)uv, (byte)(uv >> 8)) * scale;
            minimum = Vector2.Min(minimum, point);
            maximum = Vector2.Max(maximum, point);
        }
        int left = (int)MathF.Floor(minimum.X);
        int top = (int)MathF.Floor(minimum.Y);
        return new(window.X + left, window.Y + top, (int)MathF.Floor(maximum.X) - left + 1, (int)MathF.Floor(maximum.Y) - top + 1);
    }
}
