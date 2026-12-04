using System.Numerics;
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
    private readonly Dictionary<(int Page, int Clut, string? Owner), NativeBattleTextureReplacement[]> nativeSamplerModelCandidates = [];
    private IReadOnlyList<NativeBattleTextureReplacement>? samplerModelSource;

    private readonly record struct NativeSamplerMaterial(NativeBattleSamplerTexture? Texture, NativeBattleSamplerBinding Binding);

    private void BeginNativeSamplerSubmission(IReadOnlyList<NativeBattleTextureReplacement>? replacements)
    {
        nativeSamplerEffects.Clear();
        nativeSamplerModelAvailability.Clear();
        nativeSamplerMaterials.Clear();
        IReadOnlyList<NativeBattleTextureReplacement>? source = TextureFiltering ? replacements : null;
        if (!ReferenceEquals(samplerModelSource, source))
        {
            samplerModelSource = source;
            nativeSamplerModelCandidates.Clear();
        }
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
            var candidateKey = (Page: key.Page & 0x19F, Clut: key.Clut & 0x7FFF, Owner: key.TextureSourceOwner);
            if (!nativeSamplerModelCandidates.TryGetValue(candidateKey, out NativeBattleTextureReplacement[]? candidates))
            {
                candidates = samplerModelSource.Where(replacement => (replacement.Page & 0x19F) == candidateKey.Page && (replacement.SourceOwner is { } owner ? owner == candidateKey.Owner : (replacement.Clut & 0x7FFF) == candidateKey.Clut)).ToArray();
                nativeSamplerModelCandidates.Add(candidateKey, candidates);
            }
            if (candidates.Length != 0)
            {
                model = NativeBattleEffectTextureReader.TrySelectModelBinding(textures, key.Page, key.Clut, key.X, key.Y, key.Width, key.Height, key.Pixels, candidates, key.TextureSourceOwner, coverage);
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
