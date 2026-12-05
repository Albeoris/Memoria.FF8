namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private bool battleVibrationResumePending;

    internal void ScheduleBattleVibrationResume()
    {
        RequireIdle();
        battleVibrationResumePending = true;
    }

    private void PublishBattleVibration(bool nativeResume)
    {
        NativeVibrationProcessState vibration = NativeVibrationProcess ?? NativeVibrationProcessState.FromColdProcess();
        if (hostedTerminalFinished)
        {
            NativeVibrationProcess = vibration.StopAll();
            battleVibrationResumePending = false;
            return;
        }

        bool paused = NativeGraphics!.UiServices?.PauseDE9 == true;
        bool resumed = !paused && (nativeResume || battleVibrationResumePending);
        NativeVibrationProcess = vibration.PublishBattle(resources.VibrationProfiles, pendingTriggerVibrationPatterns, paused, resumed);
        if (resumed)
        {
            battleVibrationResumePending = false;
        }
    }

    private NativeVibrationEnqueue StartNativeBattleEffectVibration(ushort effect, NativeVibrationBank? nativeBank, int pattern, int priority, int? variant = null)
    {
        NativeVibrationBank bank = ReadNativeBattleEffectVibrationBank(effect, nativeBank, variant: variant);
        NativeVibrationEnqueue result = (NativeVibrationProcess ?? NativeVibrationProcessState.FromColdProcess()).Enqueue(bank, pattern, priority);
        NativeVibrationProcess = result.State;
        return result;
    }

    private NativeVibrationBank ReadNativeBattleEffectVibrationBank(ushort effect, NativeVibrationBank? nativeBank, bool usesArchiveReplacement = false, int? variant = null)
    {
        VibrationProfileCatalog profiles = resources.VibrationProfiles;
        NativeVibrationBank? authored = profiles.GetBattleEffect(effect, variant) ?? profiles.GetBattleEffect(effect);
        if (usesArchiveReplacement && (authored is null || ReferenceEquals(profiles, VibrationProfileCatalog.BuiltIn)))
        {
            authored = nativeBank;
        }
        return authored ?? nativeBank ?? throw new NotSupportedException($"Battle effect {effect} requires its selected vibration bank.");
    }
}
