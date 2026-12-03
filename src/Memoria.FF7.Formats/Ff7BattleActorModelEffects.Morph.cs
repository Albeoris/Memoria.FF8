namespace Memoria.FF7.Formats;

public static partial class Ff7BattleActorDeath
{
    private static Ff7BattleActorDeathUpdate AdvanceMorph(Ff7BattleActorDeathState state, Ff7BattleActorModelModifiers current)
    {
        bool first = state.Remaining == -1;
        int remaining = first ? 16 : state.Remaining;
        if (remaining == 0)
        {
            return new(null, new(state.Target, current with { Visible = false, ScaleOverride = false }, Ready: true));
        }

        byte tint = (byte)((remaining - 1) * 8);
        ushort transparency = (ushort)((17 - remaining) * 128);
        Ff7BattleActorModelModifiers next = current with { Deferred = true, Red = tint, Green = tint, Blue = tint, Transparency = transparency };
        Ff7BattleActorModelSound? sound = first && state.PlaySound ? new(state.Target, 0x16) : null;
        return new(state with { Remaining = (short)(remaining - 1) }, new(state.Target, next, YawDelta: 0x100), sound);
    }
}
