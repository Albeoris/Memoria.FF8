using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>4701B0's saved playtimeDWORD1CFE928 and separate process fractionDWORD1CDC73C.</summary>
public sealed record NativePlaytimeState([property: JsonRequired] uint Seconds, [property: JsonRequired] uint Phase, [property: JsonRequired] long ClockCalls)
{
    public static NativePlaytimeState FromColdProcess()
    {
        //The preserved executable's zero-filled data owns both initial DWORDs; New Game clears only saved seconds.
        return new(0, 0, 0);
    }

    public void Validate()
    {
        if (Phase >= NativeExamTimerState.Threshold || ClockCalls < 0)
        {
            throw new InvalidDataException("Native playtime has an invalid process fraction or admitted callback count.");
        }
    }

    public NativePlaytimeState ClearSavedStateForNewGame()
    {
        Validate();
        //56D9F0 clears1CFDC58..1CFEFF8;56DA10's2812-byte init.out copy ends1CFE7A4 before1CFE928.
        return this with { Seconds = 0 };
    }

    public NativePlaytimeState AdvanceTo(long clockCalls)
    {
        Validate();
        if (clockCalls < ClockCalls)
        {
            throw new InvalidDataException("Native playtime cannot consume a reversed4701B0 call count.");
        }
        if (clockCalls == ClockCalls)
        {
            return this;
        }
        UInt128 elapsed = Phase + (UInt128)(clockCalls - ClockCalls) * NativeExamTimerState.Increment;
        uint seconds = unchecked(Seconds + (uint)(elapsed / NativeExamTimerState.Threshold));
        return new(seconds, (uint)(elapsed % NativeExamTimerState.Threshold), clockCalls);
    }

    public NativeBattleUiRandomState CreateBattleUiRandom()
    {
        Validate();
        return new(Seconds & 0x7FFF);
    }
}
