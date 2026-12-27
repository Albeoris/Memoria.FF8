using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    private ImmutableArray<GuardianDefinition> selectedGuardianRoster;
    private ImmutableArray<GuardianDefinition> appliedGuardianRoster;

    public void SynchronizeGuardianRoster(ImmutableArray<GuardianDefinition> definitions)
    {
        if (State.CharacterVitals is not { } vitals || HasActiveBattle || State.PendingBattleEncounter is not null)
        {
            return;
        }
        if (selectedGuardianRoster == definitions && appliedGuardianRoster == vitals.GuardianDefinitions)
        {
            return;
        }
        if (!definitions.IsEmpty || !vitals.GuardianDefinitions.IsEmpty)
        {
            NativeCharacterVitals next = vitals.WithGuardianRoster(definitions);
            next.Validate();
            State = ReplaceGuardianRoster(State, next);
        }
        selectedGuardianRoster = definitions;
        appliedGuardianRoster = State.CharacterVitals!.GuardianDefinitions;
    }

    private static GameState ReplaceGuardianRoster(GameState source, NativeCharacterVitals characters)
    {
        var checkpoints = UpdateCharacterVitalsCheckpoints(source, characters);
        return source with
        {
            CharacterVitals = characters,
            EventState = checkpoints.EventState,
            DepartingFieldState = checkpoints.DepartingFieldState
        };
    }

    private static GameState UpdateGuardianUnlocks(GameState source, GameState? previous)
    {
        if (source.CharacterVitals is not { } vitals || source.Battle is not null || source.PendingBattleEncounter is not null)
        {
            return source;
        }
        if (vitals.GuardianDefinitions.IsEmpty && source.PendingEntityNames is null)
        {
            return source;
        }
        if (previous is { Battle: null, PendingBattleEncounter: null } && ReferenceEquals(previous.CharacterVitals, vitals) &&
            previous.Scene == source.Scene && previous.SavedBattleFlags == source.SavedBattleFlags && previous.PocketStation == source.PocketStation && ReferenceEquals(previous.ChocoboRewards, source.ChocoboRewards))
        {
            return source;
        }
        NativeCharacterVitals next = vitals.ReconcileGuardianUnlocks(source);
        GameState updated = ReferenceEquals(next, vitals) ? source : ReplaceGuardianRoster(source, next);
        if (updated.Scene is not (SceneKind.Field or SceneKind.WorldMap))
        {
            return updated;
        }

        // Slots can change when a mod is added or removed. Keep pending drafts attached to their keys.
        List<PendingEntityName>? queue = null;
        if (updated.PendingEntityNames is { } pending && pending.Any(request => request.GuardianKey is not null))
        {
            queue = [];
            foreach (PendingEntityName request in pending)
            {
                if (request.GuardianKey is not { } key)
                {
                    queue.Add(request);
                    continue;
                }
                int id = next.GuardianIdByKey(key);
                if (id >= 16 && next.IsGuardianAvailable(id) && next.GuardianForces[id].AwaitingName)
                {
                    queue.Add(request with { Subject = GameNames.GuardianForceSubject(id) });
                }
            }
        }
        for (int id = 16; id < next.GuardianForces.Length; id++)
        {
            if (!next.GuardianForces[id].AwaitingName || !next.IsGuardianAvailable(id))
            {
                continue;
            }
            GuardianDefinition definition = next.GetGuardianDefinition(id)!;
            queue ??= [.. updated.PendingEntityNames ?? []];
            if (!queue.Any(request => request.GuardianKey == definition.Id))
            {
                queue.Add(new(GameNames.GuardianForceSubject(id), definition.Name!, "guardian:" + definition.Id));
            }
        }
        return queue is null ? updated : updated with { PendingEntityNames = queue.Count == 0 ? null : queue.ToArray() };
    }
}

public sealed partial record NativeCharacterVitals
{
    public NativeCharacterVitals WithCompanionName(int subject, string name)
    {
        GuardianUnlock companion = subject switch
        {
            2 => GuardianUnlock.Angelo,
            GameNames.BokoSubject => GuardianUnlock.Boko,
            _ => GuardianUnlock.Always
        };
        if (companion == GuardianUnlock.Always)
        {
            return this;
        }
        NativeCharacterVitals updated = this;
        for (int id = 16; id < GuardianForces.Length; id++)
        {
            if (GetGuardianDefinition(id) is not { PromptForName: true } definition || definition.Unlock != companion)
            {
                continue;
            }
            if (ReferenceEquals(updated, this))
            {
                updated = DeepCopy();
            }
            updated.GuardianForces[id] = GuardianForces[id] with { CustomName = GameNames.Normalize(name), AwaitingName = false };
        }
        return updated;
    }

    internal int GuardianIdByKey(string key)
    {
        for (int id = 16; id < GuardianForces.Length; id++)
        {
            if (GetGuardianDefinition(id)?.Id == key)
            {
                return id;
            }
        }
        return -1;
    }

    internal NativeCharacterVitals ReconcileGuardianUnlocks(GameState state)
    {
        NativeCharacterVitals current = this;
        int odin = -1;
        int gilgamesh = -1;
        bool Flag(byte bit)
        {
            return state.SavedBattleFlags is { } flags && (flags.EffectiveKnownMask & flags.Value & bit) != 0;
        }

        for (int id = 16; id < GuardianForces.Length; id++)
        {
            GuardianDefinition definition = GetGuardianDefinition(id)!;
            if (definition.Unlock == GuardianUnlock.Odin)
            {
                odin = id;
            }
            if (definition.Unlock == GuardianUnlock.Gilgamesh)
            {
                gilgamesh = id;
            }
            if (current.IsGuardianAvailable(id))
            {
                continue;
            }

            bool unlocked = definition.Unlock switch
            {
                GuardianUnlock.Always => true,
                GuardianUnlock.Odin => Flag(2) && !Flag(8),
                GuardianUnlock.Gilgamesh => Flag(8),
                GuardianUnlock.Phoenix => Flag(4),
                GuardianUnlock.Boko => (state.PocketStation?.Flags & 1) == 1,
                GuardianUnlock.MiniMog => state.ChocoboRewards.AcquiredUniqueRewardIds.Contains(ChocoboRewardCatalog.MogsAmulet) ||
                    state.PocketStation is { } pocket && (pocket.Flags & 12) == 12 || GuardianForces.Take(16).Any(gf => gf.HasLearnedAbility(38)),
                GuardianUnlock.Moomba => state.ChocoboRewards.AcquiredUniqueRewardIds.Contains("friendship"),
                GuardianUnlock.Angelo => Records.Any(record => record.CharacterId == 4 && (record.MemberFlags & 1) != 0),
                _ => throw new InvalidDataException("Unknown Guardian Force unlock condition.")
            };
            if (unlocked)
            {
                current = current.AcquireGuardianForce(id);
                NativeGuardianForceVital guardian = current.GuardianForces[id];
                ushort maximum = current.Definitions.GuardianForceMaximum(id, guardian);
                current.GuardianForces[id] = guardian with { HitPoints = maximum, MaximumHitPoints = maximum, AwaitingName = definition.PromptForName && guardian.CustomName is null };
            }
        }

        if (odin >= 0 && current.IsGuardianAvailable(odin) && Flag(8))
        {
            current = current.DeepCopy();
            NativeGuardianForceVital original = current.GuardianForces[odin];
            current.GuardianForces[odin] = original with { Flags = (byte)(original.Flags & ~1) };
            bool inherited = gilgamesh >= 0 && current.IsGuardianAvailable(gilgamesh) && !IsGuardianAvailable(gilgamesh);
            if (inherited)
            {
                NativeGuardianForceVital successor = current.GuardianForces[gilgamesh] with { Experience = original.Experience };
                if (current.GetGuardianDefinition(gilgamesh)!.InheritSharedAbilities && original.Progression is { } source && successor.Progression is { } destination)
                {
                    Dictionary<int, GuardianForceAbilityProgress> shared = source.Abilities.Where(progress => progress.Active && !progress.Forgotten).ToDictionary(progress => progress.Ability);
                    GuardianForceAbilityProgress Inherit(GuardianForceAbilityProgress progress)
                    {
                        if (!progress.Active || progress.Forgotten || !shared.TryGetValue(progress.Ability, out GuardianForceAbilityProgress? prior))
                        {
                            return progress;
                        }
                        return progress with { Learned = progress.Learned || prior.Learned, EarnedPoints = Math.Max(progress.EarnedPoints, prior.EarnedPoints) };
                    }
                    successor = successor with
                    {
                        Progression = destination with { Abilities = destination.Abilities.Select(Inherit).ToImmutableArray() },
                        Learning = original.Learning,
                        ChronoGuardDisabled = original.ChronoGuardDisabled,
                        DeathGuardDisabled = original.DeathGuardDisabled
                    };
                    current.GuardianForces[gilgamesh] = successor;
                    successor = current.SynchronizeGuardianForce(gilgamesh);
                }
                ushort maximum = current.Definitions.GuardianForceMaximum(gilgamesh, successor);
                current.GuardianForces[gilgamesh] = successor with { HitPoints = Math.Min(original.HitPoints, maximum), MaximumHitPoints = maximum };
            }
            for (int row = 0; row < current.Records.Length; row++)
            {
                NativeCharacterVital character = current.Records[row];
                uint mask = character.Junction.GuardianForces;
                if (inherited && character.GuardianForceCompatibility is { } affinity)
                {
                    affinity[gilgamesh] = affinity[odin];
                }
                if ((mask & (1u << odin)) != 0)
                {
                    mask &= ~(1u << odin);
                    if (inherited && current.CanAssignGuardian(row, gilgamesh))
                    {
                        mask |= 1u << gilgamesh;
                    }
                    current.Records[row] = character with { Junction = character.Junction with { GuardianForces = mask } };
                }
            }
            current = current.ReconcileGuardianForceJunctions(this);
        }
        return current;
    }
}
