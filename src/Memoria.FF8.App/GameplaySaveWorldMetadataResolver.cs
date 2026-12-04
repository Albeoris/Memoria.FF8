using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Resolves normal-load presentation preferences and the current position's installed map location without allocating a world scene.</summary>
internal static class GameplaySaveWorldMetadataResolver
{
    internal static GameplaySaveWorldResumeMetadata Resolve(GameplaySaveComponentDocument document, ResourceService resources)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Validate();
        if (document.Progression?.World is not { } saved)
        {
            throw new NotSupportedException("World resume metadata requires complete current gameplay components.");
        }
        return ResolvePolicy(document.Resume, saved, (x, rawZ) => WorldMapLocations.Read(resources).GetPlaceId(x, rawZ));
    }

    internal static GameplaySaveWorldResumeMetadata ResolvePolicy(GameplaySaveResumeDescriptor resume, GameplaySaveWorldData saved, Func<int, int, short> resolveMapLocation)
    {
        ArgumentNullException.ThrowIfNull(resume);
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(resolveMapLocation);
        resume.Validate();
        saved.Validate();
        if (resume is not { Kind: GameplaySaveResumeKind.World, World: { } current })
        {
            throw new InvalidOperationException("World resume metadata requires a current world position.");
        }
        if (saved.UnresolvedEntry is not null)
        {
            throw new NotSupportedException("World resume metadata requires a supported normal-load transport and resolved saved values.");
        }
        _ = GameplaySaveWorldResume.GetReturnKind(current.EntityType);
        var (animation, mapDisplay) = saved.ResolvePresentation(current.EntityType, current.AnimationVariant, current.MapDisplayMode);
        short location = resolveMapLocation(current.X, current.Z);
        if (location is < sbyte.MinValue or > sbyte.MaxValue)
        {
            throw new InvalidDataException("World resume map location must preserve its native signed byte.");
        }
        // Normal load restarts the presentation camera at body heading; no old camera callback is claimed.
        return new(current.BodyYaw, animation, mapDisplay, location);
    }
}
