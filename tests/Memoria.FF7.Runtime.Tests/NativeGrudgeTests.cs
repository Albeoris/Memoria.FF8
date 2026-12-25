using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGrudgeTests
{
    public static void Run()
    {
        CheckSequence();
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(path);
        NativeSceneEffectTests.CheckInstalled(installation, 0x78, null, 35, Age, [(872, 0x33E), (891, 0x33E), (896, 0x33E)],
            configureParty: progress => BinaryPrimitives.WriteUInt16LittleEndian(progress.Characters[0].NativeRecord.AsSpan(0x24), 48),
            checkResult: battle => battle.Actors[0].Actor.HitPoints == 9519 && battle.LastHit is { AttackId: 0x33E, Damage.Damage: 480 });
        NativeSceneEffectTests.CheckInstalled(installation, 0x78, null, 35, Age, [(884, 0x352), (907, 0x352)], checkResult: battle => battle.LastHit is { AttackId: 0x352, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999);
        NativeSceneEffectTests.CheckInstalled(installation, 0x78, null, 35, Age, [(884, 0x352)],
            prepare: snapshot =>
            {
                Array.Fill(snapshot.Random.Indices, (byte)10);
                snapshot.Actors[0] = snapshot.Actors[0] with { Actor = snapshot.Actors[0].Actor with { Statuses = Ff7NativeBattleStatuses.Stop } };
            },
            checkResult: battle => battle.LastHit is { AttackId: 0x352, Damage.Missed: false } && battle.Actors[0].Actor.HitPoints == 0);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryGrudgeController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (actor, _) => new(125 + actor * 250, -700, 900))
        {
            ScriptCamera = () => new(new(150, -1100, -6500), default)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGrudge(new(), 0x30);
        int draws = 0;
        for (int tick = 0; tick <= 41; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 41) && state.ImpactTargets == (tick == 35 ? 0x10 : 0), "Grudge changed the initial target or timeline.");
            if (tick is 2 or 12 or 35)
            {
                Ff7BattlePrimaryPositionedSound sound = state.PositionedSounds.Single();
                Check(sound.Sound == (tick == 2 ? 421 : tick == 12 ? 420 : 424) && sound.Point == new Ff7BattleBraverPoint(1125, -700, 900), "Grudge moved its sound anchor.");
            }
            foreach (Ff7BattlePrimaryGrudgeDraw sprite in state.Draws.Cast<Ff7BattlePrimaryGrudgeDraw>())
            {
                draws++;
                if (sprite.Skull)
                {
                    Check(sprite.Frame == 0 && sprite.Scale == 1792 && sprite.Brightness == (tick < 18 ? (tick - 12) * 32 : tick < 29 ? 192 : (37 - tick) * 24), $"Wrong skull at {tick}.");
                }
                else if (sprite.Frame == 0)
                {
                    Check(tick switch
                    {
                        2 => sprite is { Scale: 2595, Position: { X: 1132, Y: -916, Z: 899 } },
                        6 => sprite is { Scale: 4484, Position: { X: 979, Y: -553, Z: 919 } },
                        9 => sprite is { Scale: 3948, Position: { X: 1380, Y: -627, Z: 867 } },
                        _ => false
                    }, $"Unexpected Grudge emission {sprite} at {tick}.");
                }
            }
        }
        Check(draws == 62 && random.Capture().CrtSeed == 0x3D6C1037, "Grudge changed draw count or CRT order.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
