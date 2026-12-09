using System.Diagnostics;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private FieldRenderer.BackgroundAtlasCache.PreparedAtlas? fieldBackgroundPreloadAtlas;
    private GameWorld? fieldBackgroundPreloadWorld;
    private long fieldBackgroundPreloadUploadBytes;

    private void AdvanceFieldBackgroundPreload()
    {
        if (fieldGpu is not { } gpu)
        {
            return;
        }
        GameWorld? current = world;
        FieldRenderer.BackgroundAtlasCache.PreparedAtlas? atlas = session.State.Scene == SceneKind.Field && !startup.Active && !fieldFaulted && !fieldRenderFaulted && ActiveBattle is null
            ? current?.PreparedGatewayAtlas : null;
        if (!ReferenceEquals(atlas, fieldBackgroundPreloadAtlas) || !ReferenceEquals(current, fieldBackgroundPreloadWorld))
        {
            fieldBackgroundPreloadAtlas = atlas;
            fieldBackgroundPreloadWorld = current;
            if (atlas is not null)
            {
                gpu.BeginFieldBackgroundPreload(atlas.Images);
            }
            else
            {
                gpu.CancelFieldBackgroundPreload();
            }
        }
        try
        {
            fieldBackgroundPreloadUploadBytes += gpu.AdvanceFieldBackgroundPreload();
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            Debug.WriteLine(exception);
        }
    }
}
