using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFireballTests
{
    public static void Run()
    {
        CheckSequence();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Fireball. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
        NativeSceneEffectTests.CheckInstalled(installation, 0x01, 355, 15, Age, [(500, 0x1E9), (448, 0x18B), (272, 0x363), (539, 0x370), (790, 0x28B)], sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 0x01, 355, 15, Age, [(807, 0x371)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x371, Damage: { Missed: false, Damage: 0 }, SuppressNumericPopup: true } && battle.Actors[0].Actor.Statuses == Ff7NativeBattleStatuses.Confusion);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryFireballController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, joint) =>
        {
            Check(slot == 0 ? joint == 8 : joint == 0, "Fireball requested the wrong joint.");
            return new(125 + slot * 250, -700, 900);
        });
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleFireball(new(), 0, 0x10);
        Ff7BattleSecondaryState secondary = new();
        int packets = 0;
        int billboards = 0;
        for (int tick = 0; tick < 30; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 29), $"Fireball release changed at {tick}.");
            Check(primary.ImpactTargets == (tick == 15 ? 0x10 : 0), $"Wrong Fireball contact at {tick}.");
            if (tick < 8)
            {
                Check(primary.Draws[0] is Ff7BattlePrimaryFireballMeshDraw shell && shell.Model == tick && shell.Position.X == 125 + tick * 125, $"Wrong Fireball position or mesh at {tick}.");
            }
            if (tick == 8)
            {
                Check(primary.PositionedSounds.Single() is { Sound: 250, Actor: 4 }, "Fireball lost the target sound.");
                Check(primary.Slots.OfType<Ff7BattlePrimaryFireballFragment>().First() is { Position: { X: 1097, Y: -287, Z: 1123 } }, "Fireball ejected an incorrect fragment.");
            }
            if (tick is 0 or 7 or 12 or 18)
            {
                Ff7BattleTimedBillboard sprite = (Ff7BattleTimedBillboard)primary.SecondaryCallbacks.Single();
                Check(tick switch
                {
                    0 => sprite is { Resource: 11, Position.X: 125 },
                    7 => sprite is { Resource: 9, Position: { X: 766, Y: -1033, Z: 1234 } },
                    12 => sprite is { Resource: 10, Position: { X: 569, Y: -1038, Z: 657 } },
                    18 => sprite is { Resource: 10, Position: { X: 1573, Y: -254, Z: 1305 } },
                    _ => false
                }, $"Fireball lost the secondary burst at {tick}.");
            }
            packets += primary.Draws.Count;
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => default, _ => default, random.NextCrt);
            billboards += secondary.Billboards.Count;
        }
        Check(random.Capture().CrtSeed == 0xDCFD7FA9 && packets == 176 && billboards == 72 && secondary.IsIdle, "Fireball changed the CRT stream or packet counts.");

        primary = Ff7BattlePrimaryEffects.ScheduleFireball(primary, 0, 0x30);
        for (int tick = 0; tick < 34; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.ImpactTargets == (tick == 15 ? 0x10 : tick == 19 ? 0x20 : 0), "Fireball lost the four-pass target spacing.");
        }
        Check(!primary.HasCallbacks, "Fireball left an active target.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
