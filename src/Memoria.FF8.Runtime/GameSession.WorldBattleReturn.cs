namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    private static bool ValidateWorldBattleFootReload(GameState state, WorldState world, NativeFootWorldRuntimeState foot)
    {
        NativeSavedWorldFootReturn receipt = state.SavedWorld?.FootReturn ?? throw new InvalidDataException("World battle foot reload lost its saved physical owner.");
        receipt.RequireCompleteFootReload();
        if (receipt.EntityType105 == foot.EntityType && receipt.AnimationVariant108 == foot.AnimationVariant)
        {
            if (receipt.WorldMode == 3)
            {
                // A later combat departure replaces the saved slot while the current world allocation stays resident.
                if ((foot.BattleReload is { } resident ? receipt == resident : receipt.SourceWorldFrame == foot.ReloadSourceWorldFrame) ||
                    receipt.SourceWorldFrame == world.Frame && receipt == NativeSavedWorldFootReturn.RecordBattleDeparture(world, receipt.LastFieldId, receipt.StoryWord, receipt.MapLocationId))
                {
                    return true;
                }
            }
            // The camera callback writes a normal save in the local frame clock of the resident world.
            else if (foot.BattleReload is not null && receipt.Rule == NativeSavedWorldFootReturn.SaveRule && receipt.LastFieldId == state.FieldId && receipt.SourceWorldFrame <= world.Frame && NativeWorldEntryControl.DelayAfterCallback(receipt.SourceWorldFrame, 0) == 0)
            {
                return true;
            }
        }
        throw new InvalidDataException("World battle foot reload disagrees with its saved physical owner.");
    }

    private static GameState RetainLegacyWorldBattleFootReload(GameState departure, GameState candidate)
    {
        if (departure.World?.NativeFootRuntime is not { Rule: NativeFootWorldRuntimeState.BattleReloadRule, BattleReload: null } previous ||
            candidate.World?.NativeFootRuntime is not { Rule: NativeFootWorldRuntimeState.BattleReloadRule, BattleReload: null } foot ||
            candidate.SavedWorld?.FootReturn is not { Rule: NativeSavedWorldFootReturn.SaveRule } ||
            departure.SavedWorld?.FootReturn is not { WorldMode: 3 } resident ||
            resident.SourceWorldFrame != previous.ReloadSourceWorldFrame || resident.EntityType105 != previous.EntityType || resident.AnimationVariant108 != previous.AnimationVariant)
        {
            return candidate;
        }
        return candidate with { World = candidate.World with { NativeFootRuntime = foot with { BattleReload = resident } } };
    }

    public void RecordNativeMenuWorldBattleDeparture(BattleEncounterOccurrence occurrence, NativeSavedWorldFootReturn receipt)
    {
        occurrence.Validate();
        receipt.RequireCompleteFootReload();
        if (State.Scene != SceneKind.WorldMap || State.World is not { } world || State.SavedWorld is not { } saved || occurrence.SourceScene != SceneKind.WorldMap || occurrence.SourceFieldId != State.FieldId || occurrence.SourceFrame != world.Frame || receipt.SourceWorldFrame != world.Frame || receipt.WorldMode != 3 || State.PendingBattleEncounter is not null || HasActiveBattle || State.RandomEncounters?.Pending is not null)
        {
            throw new InvalidOperationException("Menu combat departure requires its current encounter and actual saved foot pose.");
        }
        State = State with { SavedWorld = PrepareGardenParkingForFootReturn(saved, world).WithFootReturn(receipt), WorldConfiguration = NativeWorldConfiguration.FromWorldReturn(world, State.FieldId) };
    }

    public void RecordNativeWorldBattleDeparture(RandomEncounterRequest request, NativeSavedWorldFootReturn receipt)
    {
        receipt.RequireCompleteFootReload();
        if (State.Scene != SceneKind.WorldMap || State.World is not { } world || State.SavedWorld is not { } saved || State.RandomEncounters?.Pending != request || request.Scene != SceneKind.WorldMap || request.Frame != world.Frame || receipt.SourceWorldFrame != world.Frame || receipt.WorldMode != 3 || State.PendingBattleEncounter is not null || HasActiveBattle)
        {
            throw new InvalidOperationException("World combat departure requires its current unconsumed random request and actual saved foot pose.");
        }
        State = State with { SavedWorld = PrepareGardenParkingForFootReturn(saved, world).WithFootReturn(receipt), WorldConfiguration = NativeWorldConfiguration.FromWorldReturn(world, State.FieldId) };
    }

    public void CommitPreparedWorldBattleReturn(BattleEncounterOccurrence occurrence, WorldState departureWorld, NativeSavedWorldState departureSaved, GameState prepared, Action<GameState> validatePrepared)
    {
        if (State.Scene != SceneKind.WorldMap || State.World != departureWorld || State.SavedWorld != departureSaved || State.PendingBattleEncounter is not null || !State.AppliedBattleResultIds.Contains(occurrence.OccurrenceId, StringComparer.Ordinal) || occurrence.SourceScene != SceneKind.WorldMap || prepared.Scene != SceneKind.WorldMap || prepared.World?.NativeFootRuntime?.Rule != NativeFootWorldRuntimeState.BattleReloadRule || prepared.SavedWorld != departureSaved || prepared.WorldArrival != State.WorldArrival)
        {
            throw new InvalidOperationException("Prepared world combat reload no longer matches its applied encounter and physical saved owner.");
        }
        RandomEncounterSessionState? encounters = State.RandomEncounters;
        GameState candidate = State with { Battle = null, World = prepared.World, SavedWorld = prepared.SavedWorld, EventMemory = prepared.EventMemory, WorldEntryMemory = prepared.WorldEntryMemory, RandomEncounters = encounters is null ? null : encounters with { Native = encounters.Native with { WorldInitialized = false } } };
        candidate = AdvanceNativePlaytime(candidate);
        ValidateLiveEventMemoryOwners(candidate, candidate.EventMemory);
        ValidateBattleFactsCheckpoint(candidate);
        validatePrepared(candidate);
        State = candidate;
    }

    public void PublishNativeWorldBattleMusic(NativeMusicProcessState buffers)
    {
        buffers.Validate();
        if (State.Scene != SceneKind.WorldMap || HasActiveBattle || State.NativeBattleMemory?.MusicProcess is not { } music)
        {
            throw new InvalidOperationException("World music publication requires the completed world combat reload.");
        }
        NativeBattleRetainedMemory memory = State.NativeBattleMemory with { MusicProcess = music with { Buffers = buffers } };
        memory.Validate();
        State = State with { NativeBattleMemory = memory };
        if (liveFieldMemory is { } fieldMemory)
        {
            liveFieldMemory = fieldMemory with { MusicProcess = memory.MusicProcess };
        }
    }
}
