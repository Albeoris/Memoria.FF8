namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static void WriteLimitPlacement(PrimaryPass pass, int source, Ff7BattleParticlePoint point, short yaw)
    {
        pass.WriteActorModel(new(source, WorldX: point.X, WorldY: point.Y, WorldZ: point.Z) { WorldYaw = yaw });
    }
}
