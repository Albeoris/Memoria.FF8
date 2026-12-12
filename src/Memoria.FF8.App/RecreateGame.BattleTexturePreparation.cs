using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private DeferredBattleTexturePreparation? directBattleTexturePreparation;
    private BattleEntryTextures? directBattleTextureSource;

    private void BeginDirectBattleTexturePreparation(BattleSession battle, BattleScenePresentation scene, BattleAssets assets)
    {
        CancelDirectBattleTexturePreparation();
        if (battleGpu is null || battle.EntryStageId is not int stage)
        {
            return;
        }
        bool filtering = uiPreferences.Graphics.TextureFiltering;
        List<PixelImage> deferred = [];
        IReadOnlyList<PixelImage> images = scene.PrepareEntryTextures(stage, filtering, true, out int stageImages, deferred.Add);
        directBattleTextureSource = new(battle, assets, assets.TextureGeneration, filtering, images, stageImages, [], null, null);
        if (deferred.Count != 0)
        {
            directBattleTexturePreparation = new(deferred);
        }
    }

    private bool PollDirectBattleTexturePreparation(BattleSession active)
    {
        if (directBattleTextureSource is not { } source)
        {
            return true;
        }
        if (!ReferenceEquals(source.Battle, active))
        {
            CancelDirectBattleTexturePreparation();
            return true;
        }
        if (source.Generation != source.Assets.TextureGeneration || source.Filtering != uiPreferences.Graphics.TextureFiltering)
        {
            BeginDirectBattleTexturePreparation(active, battleScene!, source.Assets);
            if (directBattleTextureSource is not { } current)
            {
                return true;
            }
            source = current;
        }
        if (directBattleTexturePreparation?.Poll() == false)
        {
            return false;
        }
        directBattleTexturePreparation?.Dispose();
        directBattleTexturePreparation = null;
        // The current generation owns these pixels. GPU publication remains on the host thread.
        BeginBattleEntryTexturePreload(source);
        directBattleTextureSource = null;
        return true;
    }

    private void CancelDirectBattleTexturePreparation()
    {
        directBattleTexturePreparation?.Dispose();
        directBattleTexturePreparation = null;
        directBattleTextureSource = null;
    }
}
