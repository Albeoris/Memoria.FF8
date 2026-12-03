using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal static class Ff7AppearanceSelection
{
    internal static IFf7ActorAppearance? Create(CharacterAppearanceMapping[] mappings, Ff7Installation installation, GameAssets? assets)
    {
        if (mappings.Length == 0)
        {
            return null;
        }
        CharacterMappingAssociations.Validate(mappings);
        return new Selection(mappings, installation, assets ?? throw new InvalidOperationException("A mapped character requires the primary game resources."));
    }

    private sealed class Selection(CharacterAppearanceMapping[] mappings, Ff7Installation installation, GameAssets assets) : IFf7ActorAppearance
    {
        private readonly Dictionary<(int Story, int Appearance, string Hrc, string NeutralClip, Ff7ActorPoseDomain Domain), Ff7ModelAppearance> profiles = [];

        public bool SupportsPartVisibility => true;
        public bool SupportsVertexColorBindings => true;

        public bool TryCreate(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out IReadOnlyList<Ff7AppearanceTriangle> triangles)
        {
            triangles = [];
            Ff7ModelAppearance? profile = Select(actor, descriptor, original);
            return profile is not null && profile.TryCreate(actor, descriptor, original, out triangles);
        }

        public bool TrySampleVertices(Ff7ActorVisual pose, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out IReadOnlyList<System.Numerics.Vector3> worldVertices)
        {
            worldVertices = [];
            Ff7ModelAppearance? profile = Select(pose, descriptor, original);
            return profile is not null && profile.TrySampleVertices(pose, descriptor, original, out worldVertices);
        }

        public bool TrySampleVertices(Ff7ActorVisual pose, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, System.Numerics.Vector3 modelLocalScale, out IReadOnlyList<System.Numerics.Vector3> worldVertices)
        {
            worldVertices = [];
            Ff7ModelAppearance? profile = Select(pose, descriptor, original);
            return profile is not null && profile.TrySampleVertices(pose, descriptor, original, modelLocalScale, out worldVertices);
        }

        private Ff7ModelAppearance? Select(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original)
        {
            int character = actor.PartyCharacter is >= 0 and <= 8 ? actor.PartyCharacter : CrossoverCharacterCatalog.IdentifyStoryCharacter(descriptor);
            CharacterAppearanceMapping? mapping = mappings.SingleOrDefault(mapping => mapping.StoryCharacter == character);
            if (mapping is null)
            {
                return null;
            }
            bool legacy = actor.PoseDomain == Ff7ActorPoseDomain.Field && mapping.RigProfile is Ff7ModelAppearance.StandardFieldSquallProfileVersion or Ff7ModelAppearance.LegacyStandardFieldSquallProfileVersion;
            string hrc = Path.GetFileName(descriptor.Hrc).ToLowerInvariant();
            string neutralClip = legacy ? string.Empty : Path.GetFileNameWithoutExtension(descriptor.Animations[0]).ToLowerInvariant();
            var key = (character, mapping.AppearanceCharacter, hrc, neutralClip, actor.PoseDomain);
            if (!profiles.TryGetValue(key, out Ff7ModelAppearance? profile))
            {
                profile = legacy ? Ff7ModelAppearance.CreateStandardFieldSquall(installation, assets) : Ff7ModelAppearance.CreateFieldCharacter(assets, mapping.AppearanceCharacter, descriptor, original, actor.PoseDomain == Ff7ActorPoseDomain.World);
                profiles.Add(key, profile);
            }
            return profile;
        }
    }
}
