using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    internal readonly record struct AutoPlayBattleAdmission(BattleEncounterOccurrence Occurrence, ushort Flags, bool PublishBattleState);

    internal AutoPlayBattleAdmission CaptureAutoPlayBattleAdmission()
    {
        // Keep the same native request/field owner establishment as StartEncounter.
        ObservePendingBattle();
        BattleEncounterOccurrence occurrence = session.State.PendingBattleEncounter ?? throw new InvalidOperationException("Autoplay battle entry requires an observed native occurrence.");
        ushort flags = CaptureBattleEntryFlags();
        return new(occurrence, flags, Events.PendingMenuBattle is not null || session.State.RandomEncounters?.Pending is not null);
    }

    internal void PublishAutoPlayBattleAdmission(AutoPlayBattleAdmission admission, PreparedBattleEntry entry)
    {
        if (battle is not null || session.State.PendingBattleEncounter != admission.Occurrence ||
            entry.Battle.EncounterId != admission.Occurrence.Formation || entry.Music?.Native.Receipt.Flags != admission.Flags)
        {
            throw new InvalidOperationException("The prepared autoplay battle has lost its suspended encounter owner.");
        }
        battle = CommitPreparedBattleEntry(entry);
        if (admission.PublishBattleState)
        {
            PublishBattleSnapshot(battle);
            CompleteNativeBattleIfReady();
        }
    }

    internal ushort CaptureBattleEntryFlags()
    {
        if (battle is not null)
        {
            throw new InvalidOperationException("Battle entry requires a pending encounter without an active battle.");
        }
        if (Events.PendingMenuBattle is { } menu)
        {
            return menu.Flags;
        }
        if (session.State.RandomEncounters?.Pending is { } random)
        {
            return random.Scene == SceneKind.Field ? Events.BeginNativeRandomFieldBattle(random) : (ushort)0;
        }
        return Events.PendingInteractiveBattle?.Flags ?? throw new InvalidOperationException("Battle entry has no suspended request.");
    }

    internal void PublishPreparedBattleEntry(PreparedBattleEntry entry)
    {
        battle = CommitPreparedBattleEntry(entry);
        PublishBattleSnapshot(battle);
        // The dormant field stays attached while the world encounter runs. Capture its live event owners when a checkpoint is requested.
        if (session.State is not { Scene: SceneKind.WorldMap, EventState: not null } || !HasSuspendedWorldField)
        {
            PublishEventProcess();
        }
    }

    internal NativeBattleEntryTransition CreateBattleEntryTransition()
    {
        BattleEncounterOccurrence occurrence = session.State.PendingBattleEncounter ?? throw new InvalidOperationException("A battle transition requires its observed encounter.");
        NativeCrtRandomState? random = session.State.CrtRandom;
        int draws = 0;
        NativeBattleEntryTransition transition = new(assets.ReadNativeBattleEntryTransitionResources(), checked((ushort)occurrence.Formation), 640, 448, () =>
        {
            random = (random ?? throw new NotSupportedException("Battle entry transition requires its retained CRT random owner.")).Draw(out ushort value);
            draws++;
            return value;
        });
        if (draws > 0)
        {
            session.AdvanceNativeBattleEntryRandom(session.State.CrtRandom!, draws);
        }
        return transition;
    }
}
