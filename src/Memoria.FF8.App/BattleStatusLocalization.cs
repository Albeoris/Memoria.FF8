using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class BattleStatusLocalization
{
    public static string SemanticId(NativeStatusId status)
    {
        return status switch
        {
            NativeStatusId.Ko => "battle.status.ko",
            NativeStatusId.Poison => "battle.status.poison",
            NativeStatusId.Petrify => "battle.status.petrify",
            NativeStatusId.Blind => "battle.status.blind",
            NativeStatusId.Silence => "battle.status.silence",
            NativeStatusId.Berserk => "battle.status.berserk",
            NativeStatusId.Zombie => "battle.status.zombie",
            NativeStatusId.Sleep => "battle.status.sleep",
            NativeStatusId.Haste => "battle.status.haste",
            NativeStatusId.Slow => "battle.status.slow",
            NativeStatusId.Stop => "battle.status.stop",
            NativeStatusId.Regen => "battle.status.regen",
            NativeStatusId.Protect => "battle.status.protect",
            NativeStatusId.Shell => "battle.status.shell",
            NativeStatusId.Reflect => "battle.status.reflect",
            NativeStatusId.Aura => "battle.status.aura",
            NativeStatusId.Curse => "battle.status.curse",
            NativeStatusId.Doom => "battle.status.doom",
            NativeStatusId.Invincible => "battle.status.invincible",
            NativeStatusId.Petrifying => "battle.status.petrifying",
            NativeStatusId.Float => "battle.status.float",
            NativeStatusId.Confuse => "battle.status.confuse",
            NativeStatusId.Drain => "battle.status.drain",
            NativeStatusId.Eject => "battle.status.eject",
            NativeStatusId.Double => "battle.status.double",
            NativeStatusId.Triple => "battle.status.triple",
            NativeStatusId.Vit0 => "battle.status.vit-0",
            NativeStatusId.AngelWing => "battle.status.angel-wing",
            _ => throw new KeyNotFoundException($"No native battle status text exists for {status}.")
        };
    }
}
