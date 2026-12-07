using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

internal sealed partial class GameResourceHost
{
    internal Func<BattleSceneRecordingResources> CaptureBattleRecordingResources(bool filtering, bool smoothMotion)
    {
        Func<IResourceSource, ResourceService> capture = Resources.CaptureDetachedOwner();
        string directory = gameDirectory;
        string? selectedModels = modelSourceDirectory;
        string? language = resourceLanguage;
        return Open;

        BattleSceneRecordingResources Open()
        {
            IResourceSource installed = GameDataSourceFactory.Open(directory, selectedModels, language);
            try
            {
                ResourceService resources = capture(installed);
                NativeBattleEffectTextureSource effects = new(resources);
                NativeBattlePcUiIconResources? icons = null;
                BattleScenePresentation scene = new(effects, () => icons ??= NativeBattlePcUiIconResources.ReadOrdinary(resources)) { TextureFiltering = filtering, SmoothCompatibleMotion = smoothMotion };
                return new(scene, effects, installed);
            }
            catch
            {
                installed.Dispose();
                throw;
            }
        }
    }
}

internal sealed class BattleSceneRecordingResources(BattleScenePresentation scene, NativeBattleEffectTextureSource effects, IResourceSource installed) : IDisposable
{
    internal BattleScenePresentation Scene { get; } = scene;

    public void Dispose()
    {
        try
        {
            effects.Dispose();
        }
        finally
        {
            installed.Dispose();
        }
    }
}
