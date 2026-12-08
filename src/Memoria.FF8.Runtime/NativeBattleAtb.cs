using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Participant DWORD16/20, initialized by484490 and advanced by4842B0; HUD units are a separate view.</summary>
public sealed record NativeBattleAtbState([property: JsonRequired] int Maximum, [property: JsonRequired] int Current)
{
    public static bool CanAdvance(uint actorFlags, ushort savedStatuses, uint battleStatuses) => (actorFlags & 0x81) == 1 && (savedStatuses & 5) == 0 && (battleStatuses & 9) == 0;
    public int Display => checked((int)((long)Current * BattleSession.AtbMaximum / Maximum));

    public void Validate()
    {
        if (Maximum is < 4000 or > 1_084_000 || Maximum % 4000 != 0 || Current < 0 || Current > Maximum)
        {
            throw new InvalidDataException("Native ATB requires its original bounded DWORD maximum/current owners.");
        }
    }

    public NativeBattleAtbState Advance(byte speed, byte multiplier, uint actorFlags, ushort savedStatuses, uint battleStatuses, int speedBias = 30)
    {
        Validate();
        if (!CanAdvance(actorFlags, savedStatuses, battleStatuses))
        {
            return this;
        }
        int gain = FrameGain(speed, multiplier, battleStatuses, speedBias);
        return this with { Current = Math.Min(Maximum, Current + gain) };
    }

    internal static int FrameGain(byte speed, byte multiplier, uint battleStatuses, int speedBias)
    {
        int rate = (battleStatuses & 4) != 0 ? 5 : (battleStatuses & 2) != 0 ? 15 : 10;
        return rate * multiplier * (speed + speedBias) / 100;
    }
}

public sealed partial class BattleCombatant
{
    private int displayAtb;
    private byte? nativePlayerAtbSpeed;
    private NativeBattleAtbState? nativeAtb;
    internal byte? LimitTurnCrisis { get; set; }
    public NativeBattleAtbState? NativeAtb
    {
        get => nativeAtb;
        internal set
        {
            if (nativeAtb is { } previous && value is { } next && next.Current < previous.Current)
            {
                LimitTurnCrisis = null;
            }
            nativeAtb = value;
        }
    }

    internal byte NativeAtbSpeed
    {
        get
        {
            if (NativePlayerStatRules is { } rules)
            {
                // The live stock owner is bound after combatant construction.
                BattleNativeCharacterGrowth growth = NativeGrowth ?? throw new NotSupportedException("Native ATB requires the current player's projected speedBYTE193.");
                return nativePlayerAtbSpeed ??= checked((byte)rules.Project(NativePlayerStatStocks, growth).Speed);
            }
            int speed = Speed;
            return speed is >= 0 and <= 255 ? (byte)speed : throw new NotSupportedException("Native ATB requires its actual speedBYTE193 rather than a scaffold frame gain.");
        }
    }
}

public sealed partial class BattleSession
{
    private NativeBattleUiServices? expandedTurnClockObservation;
    private NativeBattleUiServices? BattleClockUi => Presentation?.Graphics.UiServices ?? expandedTurnClockObservation;

    internal void AdvanceExpandedUiAtbService(NativeBattleUiServices ui)
    {
        AdvanceNativeUiAtbService(ui);
    }

    private bool AllowsBattleUiClock(NativeBattleUiServices ui)
    {
        bool hasReadyActor = allies.Any(actor => CanChoosePlayerCommand(actor.Id));
        return ui.AllowsAtb(definition.NativeSavedOptions is uint options ? unchecked((ushort)options) : null, hasReadyActor, definition.StatusTimingPolicy?.Wait, nativeEscape.Held);
    }

    private void AdvanceNativeUiAtbService(NativeBattleUiServices ui)
    {
        if (ui.PauseDE9)
        {
            return;
        }
        bool uiAllows = AllowsBattleUiClock(ui);
        bool stepAllows = UsesRealTimeBattleClock;
        if (!stepAllows && NativeBattleClockRules.Admit(nativeBattleClock!, uiAllows, false, NativeScriptAllocationPaused).AtbAdmitted != 0)
        {
            //The host decision hold freezes gauge/GF growth, not registration of an already-full native gauge.
            foreach (BattleCombatant actor in combatants)
            {
                PublishNativeFullGaugeRegistration(actor);
            }
        }
        if (!AdmitNativeBattleClock(uiAllows && stepAllows, false))
        {
            return;
        }
        ObserveMegaSpark279AtbClockStack();
        foreach (BattleCombatant actor in combatants.ToArray())
        {
            AdvanceNativeAtbParticipant(actor, null);
        }
        DispatchGuardianForceCasts();
    }

    private void AdvanceNativeAtbParticipant(BattleCombatant actor, HashSet<string>? becameReady)
    {
        if (actor.NativeAtb is not { } nativeGauge || !NativeBattleAtbState.CanAdvance(actor.NativeCombatantFlags, NativeSavedStatusBits(actor), NativeBattleStatusBits(actor)))
        {
            return;
        }
        nativeGauge.Validate();
        bool wasReady = actor.IsReady;
        int gain = NativeBattleAtbState.FrameGain(actor.NativeAtbSpeed, definition.NativeClockRules!.AtbSpeedMultiplier, NativeBattleStatusBits(actor), definition.StatusTimingPolicy?.Atb?.ParticipantSpeedBias ?? 30);
        gain = ConsumeNativeRearFacingFreeze(actor, gain);
        actor.NativeAtb = nativeGauge with { Current = Math.Min(nativeGauge.Maximum, nativeGauge.Current + gain) };
        PublishNativeFullGaugeRegistration(actor);
        if (!wasReady && actor.IsReady)
        {
            becameReady?.Add(actor.Id);
            Log("Ready", actor.Id, null, 0, $"{actor.Name} is ready.");
        }
    }

    private void InitializeNativeAtb(BattleCombatant actor)
    {
        if (definition.NativeClockRules is null)
        {
            return;
        }
        byte speed = definition.NativeBattleSpeed ?? throw new NotSupportedException("Native484490 requires the actual saved battle-speed BYTE.");
        int maximum = 4000 * (speed + (definition.StatusTimingPolicy?.Atb?.GaugeSpeedBias ?? 1));
        actor.NativeAtb = new(maximum, checked((int)((long)maximum * actor.Atb / AtbMaximum)));
    }

    private void RestoreNativeAtb(BattleCombatant actor, NativeBattleAtbState? saved, int display)
    {
        if ((saved is null) != (definition.NativeClockRules is null))
        {
            throw new InvalidDataException("Native raw ATB owner is missing; migrate the standalone snapshot explicitly.");
        }
        saved?.Validate();
        if (saved is not null && (saved.Maximum != actor.NativeAtb!.Maximum || saved.Display != display))
        {
            throw new InvalidDataException("Native raw ATB contradicts its allocated maximum or HUD projection.");
        }
        actor.NativeAtb = saved;
        if (saved is null)
        {
            actor.Atb = display;
        }
    }
}
