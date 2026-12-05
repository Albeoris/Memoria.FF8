using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using PreparedBattleRawTexture = Memoria.FF8.Rendering.BattleRenderer.PreparedBattleRawTexture;

namespace Memoria.FF8;

internal sealed partial class BattleScenePresentation
{
    private IReadOnlyList<PreparedBattleRawTexture> preparedEntryStatusTextures = [];

    internal IReadOnlyList<PixelImage> PrepareEntryStatusTextures(BattleSession battle, BattleDefinition definition)
    {
        if (definition.NativeEntryWaveFile is not { } wave || definition.NativeCommonEffectTexture is not { } common ||
            CurrentEffectTextureSource() is not NativeBattleEffectTextureSource effectTextures)
        {
            return [];
        }
        try
        {
            if (battle.Presentation?.ReadInitialStatusIconTextures() is not { Count: > 0 } addresses)
            {
                return [];
            }
            const int maximumPages = 4;
            const int pageSize = 256;
            List<PreparedBattleRawTexture> prepared = [];
            HashSet<(int Page, int Clut)> seen = [];
            foreach ((ushort page, ushort clut, byte u, byte v) in addresses)
            {
                if ((page & 0x1C0) != 0 || !seen.Add((page & 31, clut & 0x7FFF)) || !NativeBattleEntryWaveLoader.TryReadInitialTexturePage(wave, common, page, clut, out var textures, out var pixels))
                {
                    continue;
                }
                if (!effectTextures.TryProveNoReplacement(textures, page, clut, 0, 0, pageSize, pageSize, pixels, sample: new TexturePrimitiveSample(u / (float)pageSize, v / (float)pageSize)))
                {
                    continue;
                }
                prepared.Add(PreparedBattleRawTexture.FromIndexedPage(textures, page, clut, pixels));
                if (prepared.Count == maximumPages)
                {
                    break;
                }
            }
            preparedEntryStatusTextures = prepared;
            return prepared.Select(texture => texture.Image).ToArray();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
        {
            return [];
        }
    }
}
