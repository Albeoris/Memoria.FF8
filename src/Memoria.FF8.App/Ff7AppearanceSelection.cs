using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class Ff7AppearanceSelection
{
    internal static IFf7ActorAppearance? Create(CharacterAppearanceMapping[] mappings, Ff7Installation installation, GameAssets? assets)
    {
        mappings = Array.FindAll(mappings, mapping => mapping.StoryGame == SessionGame.Ff7 && mapping.AppearanceGame == SessionGame.Ff8);
        if (mappings.Length == 0)
        {
            return null;
        }
        return new Selection(CharacterMappingAssociations.Normalize(mappings), installation, assets ?? throw new InvalidOperationException("A mapped character requires the primary game resources."));
    }

    internal sealed class Selection(CharacterAppearanceMapping[] mappings, Ff7Installation installation, GameAssets assets) : IFf7ActorAppearance, IFf7SnowboardAppearance
    {
        private readonly Dictionary<(int Story, int Appearance, string Hrc, string NeutralClip, Ff7ActorPoseDomain Domain), Ff7ModelAppearance> profiles = [];

        private static readonly HashSet<int> SpringCharacters = Ff8FieldAnatomy.Profiles.Where(profile => profile.RequiredSpringPackage is not null).Select(profile => (int)profile.Character).ToHashSet();
        private GameplaySaveFieldActors? fieldActors;

        internal void SetFieldCostumes(GameplaySaveFieldActors? actors)
        {
            if (!ReferenceEquals(actors, fieldActors))
            {
                profiles.Clear();
                fieldActors = actors;
            }
        }

        internal void AdvanceFieldSprings(Ff7Session session, Ff7FieldProcess state)
        {
            if (!mappings.Any(mapping => SpringCharacters.Contains(mapping.AppearanceCharacter)))
            {
                return;
            }
            foreach (Ff7Actor actor in state.Actors)
            {
                if (!actor.Visible)
                {
                    continue;
                }
                PcFieldModelDescriptor descriptor = session.Field.Models.Models[actor.Model];
                CharacterAppearanceMapping? mapping = FindMapping(actor.PartyCharacter, descriptor);
                if (mapping is null || !SpringCharacters.Contains(mapping.AppearanceCharacter))
                {
                    continue;
                }
                Ff7Actor presented = session.PrepareActorPresentation(actor);
                if (!presented.Visible)
                {
                    continue;
                }
                Ff7FieldModelResources original = session.Models[actor.Model];
                Ff7Actor normalized = Ff7Scene.NormalizeFieldActor(presented, state, descriptor, original, out _);
                Ff7ActorVisual visual = Ff7Scene.CreateFieldActorVisual(normalized, state, 1);
                Select(visual, descriptor, original)?.AdvanceFieldSprings(visual, descriptor, original, 1f / Ff7FieldTiming.CallbacksPerSecond);
            }
        }

        internal void ResetFieldSprings()
        {
            foreach (Ff7ModelAppearance profile in profiles.Values)
            {
                profile.ResetFieldSprings();
            }
        }

        public bool SupportsPartVisibility => true;
        public bool SupportsVertexColorBindings => true;

        public Ff7SnowboardRig? BindSnowboardRider(int story)
        {
            if (mappings.SingleOrDefault(mapping => mapping.StoryCharacter == story) is not { } mapping)
            {
                return null;
            }
            var (anatomy, entry, model) = Ff7ModelAppearance.LoadFieldCharacter(assets, mapping.AppearanceCharacter, fieldActors);
            return Ff7SnowboardRig.Eighth(anatomy, model with { Animations = assets.ResolveNativeFieldClips(entry, model) });
        }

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

        private CharacterAppearanceMapping? FindMapping(int partyCharacter, PcFieldModelDescriptor descriptor)
        {
            int character = partyCharacter is >= 0 and <= 8 ? partyCharacter : CrossoverCharacterCatalog.IdentifyStoryCharacter(descriptor);
            return mappings.SingleOrDefault(mapping => mapping.StoryCharacter == character);
        }

        private Ff7ModelAppearance? Select(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original)
        {
            CharacterAppearanceMapping? mapping = FindMapping(actor.PartyCharacter, descriptor);
            if (mapping is null)
            {
                return null;
            }
            bool legacy = actor.PoseDomain == Ff7ActorPoseDomain.Field && mapping.RigProfile is Ff7ModelAppearance.StandardFieldSquallProfileVersion or Ff7ModelAppearance.LegacyStandardFieldSquallProfileVersion;
            string hrc = Path.GetFileName(descriptor.Hrc).ToLowerInvariant();
            string neutralClip = legacy ? string.Empty : Path.GetFileNameWithoutExtension(descriptor.Animations[0]).ToLowerInvariant();
            var key = (mapping.StoryCharacter, mapping.AppearanceCharacter, hrc, neutralClip, actor.PoseDomain);
            if (!profiles.TryGetValue(key, out Ff7ModelAppearance? profile))
            {
                profile = legacy ? Ff7ModelAppearance.CreateStandardFieldSquall(installation, assets) : Ff7ModelAppearance.CreateFieldCharacter(assets, mapping.AppearanceCharacter, descriptor, original, actor.PoseDomain == Ff7ActorPoseDomain.World, fieldActors);
                profiles.Add(key, profile);
            }
            return profile;
        }
    }
}
