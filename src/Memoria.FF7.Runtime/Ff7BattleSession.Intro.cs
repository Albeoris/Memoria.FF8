namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleIntroState(byte Callbacks = 0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FormationSuccessor { get; init; }
    public bool Complete => Callbacks >= (FormationSuccessor ? 30 : 63);
}

public sealed partial class Ff7BattleSession
{
    private const byte PartyModelFirstCallback = 7;

    public bool IntroActive => state.Intro is { Complete: false };

    public bool IsActorPresentationReady(int slot)
    {
        int index = ActorIndex(slot);
        if (index < 0 || state.Actors[index].RemovedFromParty && (state.ActorModels.Length == 0 || !ActorModelOutput(slot).Visible))
        {
            return false;
        }
        return state.Intro is not { } intro || intro.FormationSuccessor || intro.Callbacks >= (slot >= 4 ? 6 : PartyModelFirstCallback);
    }

    private void AdvanceIntroPresentation()
    {
        Ff7BattleIntroState intro = state.Intro!;
        BeginCameraPresentation();
        AdvanceCameraPresentation();
        AdvanceActorSizePresentation();
        FinishCameraPresentation();
        state = state with { Intro = intro with { Callbacks = checked((byte)(intro.Callbacks + 1)) } };
        foreach (IFf7BattleGuestAttack? guest in guestAttacks)
        {
            if (guest is IFf7BattleGuestLifecycleMotion motion && IsActorPresentationReady(guest.ActorSlot))
            {
                bool firstVisibleFrame = !intro.FormationSuccessor && intro.Callbacks == PartyModelFirstCallback - 1;
                motion.AdvanceEntry(Tick, Actor(guest.ActorSlot).Actor.Statuses, firstVisibleFrame);
            }
        }
    }

    private long IdlePresentationFrame(int slot)
    {
        return state.Intro is null or { FormationSuccessor: true } ? PresentationTick : Math.Max(0, PresentationTick - (slot >= 4 ? 6 : PartyModelFirstCallback));
    }
}
