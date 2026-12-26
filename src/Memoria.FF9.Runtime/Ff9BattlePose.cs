using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

internal static class Ff9BattlePose
{
    // Actor coordinates in the battle command and effect streams use positive Y down.
    public static Vector3 Origin(BattleUnit unit, int players, BattlePattern pattern, int frame)
    {
        if (unit.IsPlayer)
        {
            const int spacing = 632;
            BattleUnit line = unit.CoveredAlly ?? unit;
            int x = (players - 1) * spacing / 2 - line.Slot * spacing;
            int z = (line.Row == 0 ? -1960 : -1560) - (unit.Covered ? 400 : 0);
            return new Vector3(x, unit.Has(BattleCondition.Float) ? FloatY(frame) : 0, z - unit.EscapeDistance);
        }
        BattleSpawn spawn = pattern.Spawns[unit.Slot - 4];
        return new Vector3(spawn.X, unit.Has(BattleCondition.Float) ? FloatY(frame) : spawn.Y, spawn.Z);
    }

    public static int FloatY(int frame) => -200 - (int)(30 * MathF.Sin((frame & 15) * (MathF.Tau / 16)));

    public static int AnimationTick(BattleUnit unit, int opening, int victory = 0)
    {
        if (unit.Stance is { } stance && unit.Alive && !unit.RunningAway && unit.CoveredAlly == null)
        {
            return stance.Frame;
        }
        return unit.AnimationFrame + (unit.StartsPaused ? 0 : opening) + (unit.MotionPaused ? 0 : victory);
    }

    public static int StandMotion(BattleUnit unit)
    {
        if (!unit.IsPlayer)
        {
            return unit.StandAnimation;
        }
        if (!unit.Alive)
        {
            return 4;
        }
        if (unit.RunningAway || unit.CoveredAlly != null)
        {
            return DefaultIdle(unit);
        }
        return unit.Stance?.Motion ?? (unit.Has(BattleCondition.Defend) ? 13 : DefaultIdle(unit));
    }

    public static int DefaultIdle(BattleUnit unit)
    {
        if (unit.RunningAway)
        {
            return 17;
        }
        if (unit.CoveredAlly != null)
        {
            return 15;
        }
        if (unit.IsPlayer && unit.Has(BattleCondition.Venom | BattleCondition.LowHp | BattleCondition.Poison | BattleCondition.Sleep))
        {
            return 1;
        }
        return unit.StandAnimation;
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
