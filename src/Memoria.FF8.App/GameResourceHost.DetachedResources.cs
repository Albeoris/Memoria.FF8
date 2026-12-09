using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

internal sealed partial class GameResourceHost
{
    internal DetachedGameResourceSnapshot CaptureDetachedResources()
    {
        Func<IResourceSource, ResourceService> capture = Resources.CaptureDetachedOwner();
        Func<IResourceSource> openInstalled = GameDataSourceFactory.CaptureIndependentReader(source);
        ModCatalogSnapshot catalog = Mods.Catalog;
        ModelPublication models = modelPublication with { Catalog = catalog, SceneLightingProfile = SceneLightingProfile };
        IDisposable backings = catalog.RetainResourceBackings();
        try
        {
            return new(openInstalled, capture, models, backings, voiceStore.Retain());
        }
        catch
        {
            backings.Dispose();
            throw;
        }
    }
}

/// <summary>Selected resource inputs and their backing leases. Retain while any detached owner uses the publication.</summary>
internal sealed class DetachedGameResourceSnapshot(Func<IResourceSource> openInstalled, Func<IResourceSource, ResourceService> capture, IModelOverrideSource modelOverrides, IDisposable backings, IDisposable voiceSnapshots) : IDisposable
{
    internal DetachedGameResources Open()
    {
        IResourceSource installed = openInstalled();
        try
        {
            return new(installed, capture(installed), modelOverrides);
        }
        catch
        {
            installed.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        try
        {
            voiceSnapshots.Dispose();
        }
        finally
        {
            backings.Dispose();
        }
    }
}

internal sealed class DetachedGameResources(IResourceSource installed, ResourceService resources, IModelOverrideSource modelOverrides) : IDisposable
{
    internal ResourceService Resources { get; } = resources;
    internal IModelOverrideSource ModelOverrides { get; } = modelOverrides;

    public void Dispose() => installed.Dispose();
}
