namespace Memoria.FF8.GameUi;

internal static class BattleLimitMenu
{
    internal static bool RightHeld(ushort buttons) => (buttons & 0x2000) != 0;
    internal static bool DirectionAllowsReveal(ushort buttons) => (buttons & 0x5000) == 0;
    internal static bool SelectsLimit(bool selected, int commandIndex, bool available, bool suppressed) => selected && !suppressed && commandIndex == 0 && available;

    internal static float AdvanceReveal(float reveal, bool selected, TimeSpan elapsed)
    {
        float change = (float)(elapsed.TotalSeconds / 0.12);
        return Math.Clamp(reveal + (selected ? change : -change), 0, 1);
    }
}
