using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

internal static class Ff9BattlePose
{
    // Actor coordinates in the battle command and effect streams use positive Y down.
    public static Vector3 Origin(BattleUnit unit, int players, BattlePattern pattern)
    {
        if (unit.IsPlayer)
        {
            const int spacing = 632;
            int x = (players - 1) * spacing / 2 - unit.Slot * spacing;
            int z = unit.Row == 0 ? -1960 : -1560;
            return new Vector3(x, (unit.Status & (1 << 21)) == 0 ? 0 : 200, z);
        }
        BattleSpawn spawn = pattern.Spawns[unit.Slot - 4];
        return new Vector3(spawn.X, spawn.Y, spawn.Z);
    }

    public static int Motion(Ff9Resources resources, BattleUnit unit, int motion)
    {
        if (unit.Member is PartyMember member)
        {
            return resources.Catalog.BattleModels.PlayerMotion(member.SerialId, motion);
        }
        return unit.Monster!.MotionIds[motion];
    }
}
