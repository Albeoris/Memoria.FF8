using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBigBrawlController(int Source, Ff7BattleParticlePoint Center, ImmutableArray<byte> Rows) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBigBrawlSmoke(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBigBrawlDraw(Ff7BattleParticlePoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBigBrawl(Ff7BattlePrimaryState state, int source, Vector3 center, ImmutableArray<byte> rows, int owner = 0)
    {
        if (rows.IsDefaultOrEmpty || rows.Length > 8 || state.BigBrawlRow > 8)
        {
            throw new InvalidDataException("FFVII Big Brawl requires a valid strike sequence.");
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryBigBrawlController(source, new((short)center.X, 0, (short)center.Z), rows) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteBigBrawl(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryBigBrawlSmoke smoke)
        {
            pass.Emit(new Ff7BattlePrimaryBigBrawlDraw(smoke.Position, age));
            return age == 11 ? null : smoke with { Position = AddCidParticleStep(smoke.Position, smoke.Velocity), Age = age + 1 };
        }

        var controller = (Ff7BattlePrimaryBigBrawlController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleParticlePoint? placement = null;
        if (age is >= 31 and < 71)
        {
            ReadOnlySpan<byte> strikes = [31, 35, 41, 46, 52, 57, 63, 68];
            var root = context.ActorRoot ?? throw new InvalidOperationException("FFVII Big Brawl requires actor roots.");
            Func<int> random = context.NextCrt;
            byte row = pass.BigBrawlRow;
            if (row < controller.Rows.Length && age == strikes[row])
            {
                int target = controller.Rows[row];
                Vector3 position = root(target);
                short yaw = (short)(random() & 4095);
                placement = AddCidParticleStep(new((short)position.X, 0, (short)position.Z), CidParticleStep(yaw, 1500 + context.UnscaledRadius(target)));
                WriteCidPlacement(pass, controller.Source, placement.Value, yaw);
                pass.TargetReactions.Add(new(target, false) { Row = row });
                pass.PositionedSounds.Add(new(346, target, 0));
                pass.BigBrawlRow++;
            }
            if (placement is not { } center)
            {
                Vector3 position = root(controller.Source);
                center = new((short)position.X, (short)position.Y, (short)position.Z);
            }
            for (int i = 0; i < 4; i++)
            {
                Ff7BattleParticlePoint origin = i < 2 ? center : AddCidParticleStep(controller.Center, CidParticleStep(random() & 4095, random() % 4000));
                Ff7BattleParticlePoint velocity = CidParticleStep(random() & 4095, i < 2 ? 200 : 100, -random() % 100);
                pass.Allocate(new Ff7BattlePrimaryBigBrawlSmoke(origin, velocity) { Owner = controller.Owner });
            }
        }
        return age == 79 ? null : controller with { Age = age + 1 };
    }

    private static void WriteCidPlacement(PrimaryPass pass, int source, Ff7BattleParticlePoint point, short yaw)
    {
        pass.WriteActorModel(new(source, WorldX: point.X, WorldY: point.Y, WorldZ: point.Z) { WorldYaw = yaw });
    }
}
