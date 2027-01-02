using Memoria.Battle.Profiles;
using Memoria.FF7.Runtime;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private sealed record FieldVisitor(CrossoverVisitor Profile, long Experience)
    {
        internal FieldRecoveryVitals Vitals
        {
            get
            {
                ushort status = (ushort)(Ff8BattleProfile.Conditions.Write(Profile.Equipment.Initial) & byte.MaxValue);
                if (Profile.Hp == 0)
                {
                    status |= 1;
                }
                return new(checked((ushort)Profile.Hp), checked((ushort)Profile.MaxHp), status);
            }
        }
    }

    private readonly Dictionary<CharacterAppearanceMapping, FieldVisitor> projectedVisitors = [];
    private Ff7Progress? projectedSeven;
    private byte[]? projectedNine;

    private FieldVisitor ReadFieldVisitor(CombinedSessionSave state, CharacterAppearanceMapping mapping)
    {
        if (!ReferenceEquals(projectedSeven, state.Ff7?.Progress) || !ReferenceEquals(projectedNine, state.Ff9Payload))
        {
            projectedVisitors.Clear();
            projectedSeven = state.Ff7?.Progress;
            projectedNine = state.Ff9Payload;
        }
        if (projectedVisitors.TryGetValue(mapping, out FieldVisitor? cached))
        {
            return cached;
        }
        VisitingWorlds worlds = visitingWorlds ?? throw new InvalidOperationException("The visiting party requires its source worlds.");
        FieldVisitor visitor;
        if (mapping.AppearanceGame == SessionGame.Ff7)
        {
            CrossoverFf7Guest seven = new(worlds.OpenFf7(), state.Ff7!, mapping.AppearanceCharacter);
            visitor = new(CrossoverVisitor.FromSeven(seven), seven.Character.Experience);
        }
        else
        {
            using CrossoverFf9Guest nine = new(worlds.Ff9GameDirectory, state.Ff9Payload!);
            visitor = new(nine.Read(mapping.AppearanceCharacter), nine.Member(mapping.AppearanceCharacter).Experience);
        }
        projectedVisitors.Add(mapping, visitor);
        return visitor;
    }

    internal void ProjectFieldVisitors(MenuData data, LiveMenuCatalog? catalog = null)
    {
        if (visitingWorlds?.Read() is not { ActiveGame: SessionGame.Ff8 } state)
        {
            return;
        }
        foreach (CharacterAppearanceMapping mapping in state.MappingsFor(SessionGame.Ff8))
        {
            foreach (MenuCharacter character in data.Characters.Where(character => character.NativeId == mapping.StoryCharacter))
            {
                FieldVisitor visitor = ReadFieldVisitor(state, mapping);
                string name = state.CharacterNameOverride(SessionGame.Ff8, mapping.StoryCharacter) ?? visitor.Profile.Name;
                character.DisplayVisitor(name, visitor.Profile.Level, visitor.Vitals, visitor.Experience, visitor.Profile.Mp, visitor.Profile.MaxMp, catalog);
                bool shared = session.State.CharacterVitals?.MagicSystem.SharedMagicStock == true;
                foreach (MenuMagic magic in data.Magic)
                {
                    if ((shared ? magic.OwnerCharacterId : magic.CharacterId) == character.Id)
                    {
                        data.SupportedActions.Remove($"magic-use:{magic.Id}");
                    }
                }
            }
        }
    }

    private VisitorRecovery? BeginVisitorRecovery(PlayerAction action)
    {
        if (action.Kind is not (PlayerActionKind.UseFieldMagic or PlayerActionKind.UseFieldItem) ||
            visitingWorlds?.Read() is not { ActiveGame: SessionGame.Ff8 } state || session.State.CharacterVitals is not { } vitals)
        {
            return null;
        }
        CharacterAppearanceMapping[] mappings = state.MappingsFor(SessionGame.Ff8);
        if (mappings.Length == 0)
        {
            return null;
        }
        VisitorRecovery recovery = new(this, visitingWorlds, state, vitals, mappings, Events, worldScene);
        Events.OtherRecoveryTargets = recovery;
        if (worldScene is not null)
        {
            worldScene.OtherRecoveryTargets = recovery;
        }
        return recovery;
    }

    private sealed class VisitorRecovery(GameWorld owner, VisitingWorlds worlds, CombinedSessionSave source, NativeCharacterVitals vitals, CharacterAppearanceMapping[] mappings, EventEngine events, WorldMapScene? world) : IFieldRecoveryTargets, IDisposable
    {
        private CombinedSessionSave? staged;

        private CharacterAppearanceMapping? Mapping(int row)
        {
            return (uint)row >= vitals.Records.Length ? null : mappings.SingleOrDefault(mapping => mapping.StoryCharacter == vitals.Records[row].CharacterId);
        }

        public FieldRecoveryVitals? Read(int row)
        {
            return Mapping(row) is { } mapping ? owner.ReadFieldVisitor(staged ?? source, mapping).Vitals : null;
        }

        public bool Stage(int row, ushort hp, ushort status, bool rest = false)
        {
            CombinedSessionSave current = staged ?? source;
            CharacterAppearanceMapping mapping = Mapping(row) ?? throw new InvalidOperationException("A visiting character is no longer present.");
            FieldVisitor visitor = owner.ReadFieldVisitor(current, mapping);
            int mp = rest ? visitor.Profile.MaxMp : visitor.Profile.Mp;
            if (visitor.Profile.Hp == hp && visitor.Profile.Mp == mp && ((visitor.Vitals.Status ^ status) & 0x7F) == 0)
            {
                return false;
            }
            if (mapping.AppearanceGame == SessionGame.Ff7)
            {
                CrossoverFf7Guest seven = new(worlds.OpenFf7(), current.Ff7!, mapping.AppearanceCharacter);
                staged = current with { Ff7 = seven.Apply(current.Ff7!, hp, mp, 0, 0) };
            }
            else
            {
                using CrossoverFf9Guest nine = new(worlds.Ff9GameDirectory, current.Ff9Payload!);
                nine.Apply(mapping.AppearanceCharacter, hp, mp, 0, 0, CrossoverFf9Affinity.FromEight(status, 0), CrossoverFf9Affinity.FromEight(0x7F, 0));
                staged = current with { Ff9Payload = nine.Capture() };
            }
            staged.Validate();
            return true;
        }

        public void Commit(PlayerActionResult result)
        {
            if (result.Accepted && staged is not null)
            {
                worlds.Commit(staged);
            }
        }

        public void Dispose()
        {
            events.OtherRecoveryTargets = null;
            if (world is not null)
            {
                world.OtherRecoveryTargets = null;
            }
        }
    }
}
