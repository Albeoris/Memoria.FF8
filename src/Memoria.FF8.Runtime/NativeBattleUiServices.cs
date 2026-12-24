using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>4A94D0/4A8E30's publication clock and actual942/957 menu owners.</summary>
public sealed record NativeBattleUiServices([property: JsonRequired] uint Counter, [property: JsonRequired] uint LastPublication, [property: JsonRequired] uint Duration, [property: JsonRequired] bool PendingPublication, [property: JsonRequired] bool? Frame33, [property: JsonRequired] ushort Flags942, [property: JsonRequired] sbyte Menu957, [property: JsonRequired] uint ReadyMask, [property: JsonRequired] bool PauseDE9)
{
    [JsonRequired]
    public NativeBattleUiCommands Commands { get; init; } = NativeBattleUiCommands.Clear();

    public sbyte? Menu955 { get; init; }
    public ushort? HeldButtons16 { get; init; }
    public NativeBattleUiWindows? Windows { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? WindowFrame { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public uint WindowPublicationCount { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HoldNextTriggerPose { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public BattleWaitInteraction WaitInteraction { get; init; }
    public static NativeBattleUiServices Initialize()
    {
        //506CF0 phase1→47D890→4A94D0;4AD670 sets942bit40 and clears1D75410.
        return new(0, 0, 1, false, null, 0x40, -1, 0, false) { HeldButtons16 = 0, Windows = NativeBattleUiWindows.Initialize4A94D0() };
    }

    public NativeBattleUiServices AdvancePublication() => AdvancePublication(NativeBattleFrameCadence.Original);

    // At 30 Hz the trigger's four-tick pose clock consumes alternate publications. Other widgets see every BYTE33.
    internal NativeBattleUiServices SampleTriggerPose30(bool reset, out bool advance)
    {
        bool hold = !reset && HoldNextTriggerPose;
        advance = Frame33 == true && !hold;
        bool next = Frame33 == true ? !hold : hold;
        return next == HoldNextTriggerPose ? this : this with { HoldNextTriggerPose = next };
    }

    internal NativeBattleUiServices AdvancePublication(NativeBattleFrameCadence cadence)
    {
        uint next = unchecked(Counter + 1);
        bool published = PendingPublication && Duration <= unchecked(next - LastPublication);
        if (!published)
        {
            return this with { Counter = next, Frame33 = false };
        }
        // A fresh Frame33 publication still takes effect when the visible window phase holds.
        byte windowFrame = WindowFrame.GetValueOrDefault();
        if (WindowPublicationCount % cadence.UiWindowPublicationDivisor == 0)
        {
            windowFrame = unchecked((byte)(windowFrame + 1));
        }
        return this with { Counter = next, LastPublication = next, PendingPublication = false, Frame33 = true, WindowFrame = windowFrame, WindowPublicationCount = unchecked(WindowPublicationCount + 1) };
    }

    public NativeBattleUiServices QueuePublication(uint duration)
    {
        //4A9220 normalizes a zero duration to1; publication remains pending until4A8E30 observes it.
        return this with { Duration = duration == 0 ? 1u : duration, PendingPublication = true };
    }

    public NativeBattleUiServices ApplySelect4A8C50()
    {
        if (Frame33 != true || PauseDE9)
        {
            return this;
        }
        //4A84E0 calls4A8C50 before replacing its retained mapped input WORD16.
        ushort held = HeldButtons16 ?? throw new NotSupportedException("Native4A8C50 Select publication requires its retained mapped input WORD16; migrate the named snapshot explicitly.");
        return (held & 0x100) != 0 ? SetFlags(1) : SetFlags(0, 1);
    }

    public NativeBattleUiServices SetFlags(ushort set, ushort clear = 0)
    {
        return this with { Flags942 = (ushort)((Flags942 & ~clear) | set) };
    }

    public NativeBattleUiServices ApplyWindowCommand4AD400(ushort command)
    {
        if (command == 64)
        {
            NativeBattleUiServices state = this;
            if ((Flags942 & 0x40) == 0)
            {
                NativeBattleUiWindows windows = Windows ?? throw new NotSupportedException("Native UI64 requires its retained physical window bank; migrate the named snapshot explicitly.");
                state = state with { Windows = windows.Refresh4B9C40(7) };
            }
            return state.SetFlags(0x40);
        }
        if (command == 80)
        {
            NativeBattleUiWindows windows = Windows ?? throw new NotSupportedException("Native UI80 requires its retained vitals window process; migrate the named snapshot explicitly.");
            return this with { Windows = windows.OpenVitals4B0430() };
        }
        throw new ArgumentOutOfRangeException(nameof(command));
    }

    internal NativeBattleUiServices QueuePresentationWindowCommands4A84E0()
    {
        return QueuePresentationWindowCommand(0x100, 64).QueuePresentationWindowCommand(0x200, 65);
    }

    private NativeBattleUiServices QueuePresentationWindowCommand(ushort flag, ushort command)
    {
        if ((Flags942 & flag) == 0)
        {
            return this;
        }
        NativeBattleUiWindows windows = Windows ?? throw new NotSupportedException("Native presentation window commands require the retained physical window bank.");
        return this with { Windows = windows.Refresh4B9C40(7), Commands = Commands.Enqueue(0, command), Flags942 = (ushort)(Flags942 & ~flag) };
    }

    internal NativeBattleUiServices DispatchCommands4AD400()
    {
        NativeBattleUiServices state = this;
        var dispatched = Commands.Dispatch(ReadyMask, flags => state = state.SetFlags(0, flags), command => state = state.ApplyWindowCommand4AD400(command));
        return state with { Commands = dispatched.Commands, ReadyMask = dispatched.ReadyMask, Menu957 = dispatched.SelectMenu ? (sbyte)4 : state.Menu957 };
    }

    internal NativeBattleUiServices QueueVitalsOpening4A84E0()
    {
        if ((Flags942 & 8) == 0)
        {
            return this;
        }
        return SetFlags(0, 8) with { Commands = Commands.Enqueue(0, 80) };
    }

    public bool AllowsAtb(ushort? savedOptions)
    {
        return AllowsAtb(savedOptions, ReadyMask != 0);
    }

    internal bool AllowsAtb(ushort? savedOptions, bool hasReadyActor, BattleWaitTimingRule? timing = null, bool escapeHeld = false)
    {
        //4A9450 can be resolved without an unknown settings WORD only when another original OR operand proves admission.
        if (!hasReadyActor || (timing is null
            ? Menu957 < 0 || Menu957 == 4 || (Flags942 & 0x10) == 0
            : !timing.Pauses(WaitInteraction, escapeHeld)))
        {
            return true;
        }
        if (timing?.ForceWait == true)
        {
            return false;
        }
        ushort options = savedOptions ?? throw new NotSupportedException("Native4A9450 Wait admission requires its actual saved options WORD1CFE73C.");
        return (options & 1) == 0;
    }

    public void Validate()
    {
        Commands.Validate(ReadyMask);
        Windows?.Validate();
        if (!Enum.IsDefined(WaitInteraction))
        {
            throw new InvalidDataException("A battle UI clock requires a valid Wait interaction.");
        }
        if (Duration == 0)
        {
            throw new InvalidDataException("Native4A9220 duration must include its zero-to-one producer normalization.");
        }
    }
}
