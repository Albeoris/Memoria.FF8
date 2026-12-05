namespace Memoria.FF8.Runtime;

public sealed partial record NativeVibrationProcessState
{
    internal NativeVibrationProcessState PublishBattle(VibrationProfileCatalog profiles, IReadOnlyList<byte> pendingTriggerPatterns, bool paused, bool resumed)
    {
        NativeVibrationProcessState next = this;
        // The battle publication drains the pending bytes newest first, before the pause check.
        for (int index = pendingTriggerPatterns.Count - 1; index >= 0; index--)
        {
            next = next.Enqueue(profiles.BattleTrigger, pendingTriggerPatterns[index], 255).State;
        }
        if (resumed)
        {
            next = next.Enqueue(profiles.System, 1, 1).State;
        }
        return paused ? next with { Ports = next.Ports.SetItem(0, new NativeVibrationPort(0, 0, true)) } : next.StepQueue();
    }
}
