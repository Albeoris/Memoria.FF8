using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeShieldThrowTests
{
    public static void Run()
    {
        CheckCast(new(), 0x7F, 1);
        Ff7BattlePrimaryState repeated = CheckCast(new(), 0x80, 2);
        repeated = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(repeated))!;
        repeated = CheckCast(repeated, 0x7F, 2);
        repeated = CheckCast(repeated, 0x82, 2);
        CheckCast(repeated, 0x81, 1);

        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(path))
        {
            Console.WriteLine("SKIP installed Shield Throw and Rocket Punch. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(path);
        for (byte selector = 0x7F; selector <= 0x82; selector++)
        {
            int formation = selector < 0x81 ? 696 : 776;
            ushort attack = (ushort)((selector < 0x81 ? 0x2AD : 0x2E2) + (selector - 0x7F) % 2);
            ushort sound = selector < 0x81 ? (ushort)322 : (ushort)355;
            NativeSceneEffectTests.CheckInstalled(installation, selector, sound, 6, Age, [(formation, attack), (formation + 1, attack), (formation + 2, attack), (formation + 3, attack)], sourcePan: true, observe: selector >= 0x81 ? CheckAuxiliaryProjection : null);
        }
    }

    private static void CheckAuxiliaryProjection(Ff7BattleSession battle)
    {
        Vector3 point = BattleCameraBasis.Create(battle.RenderCameraOutput).Transform(Vector3.Zero);
        short expected = point.Z <= 0 ? (short)-1 : (short)(int)(160 + point.X * 512 / point.Z);
        Check(battle.ActorProjectedScreenX(5) == expected && battle.ActorProjectedScreenX(6) == expected, "Guardian arm selectors must read the unwritten third joint as zero.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryShieldThrowController>().SingleOrDefault()?.Age - 1;

    private static Ff7BattlePrimaryState CheckCast(Ff7BattlePrimaryState initial, byte selector, int sides)
    {
        bool rocket = selector >= 0x81;
        int reads = 0;
        Vector3 Joint(int slot, int bone)
        {
            reads++;
            return (slot, bone) switch
            {
                (0, 0) => new(1900, -350, -2000),
                (4, 6) => new(100, -800, 300),
                (4, 7) => new(-100, -800, 300),
                _ => throw new InvalidOperationException("Shield Throw used an unexpected joint.")
            };
        }
        Ff7BattleHitmarkDefinition[] marks = new Ff7BattleHitmarkDefinition[40];
        marks[39] = new(39, [new(0, 8, 0, 0, 4096, 0, 4)]);
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, () => throw new InvalidOperationException(), JointPoint: Joint) { Hitmarks = marks };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleShieldThrow(initial, 4, 1, selector, 7);
        int models = 0;
        for (int tick = 0; tick < 30; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasOwner(7) == (tick < 29) && primary.ImpactTargets == (tick == 6 ? 1 : 0), $"Shield Throw {selector:X} changed contact or retirement at {tick}.");
            Check(primary.SecondaryCallbacks.Count == (tick == 0 ? sides : 0), "Shield Throw changed the number of hand hitmarks.");
            if (tick == 0)
            {
                for (int side = 0; side < sides; side++)
                {
                    Check(primary.SecondaryCallbacks[side] is Ff7BattleHitmarkOwnerCallback { Definition.Id: 39, Anchor: { Y: -800, Z: 300 } anchor } && anchor.X == (side == 0 ? 100 : -100), "Shield Throw changed its launch hitmark anchor.");
                }
            }
            if (tick == 6)
            {
                Check(primary.Hitmarks is [{ Scale: 4096, Target: 0 } mark] && mark.Style == (rocket ? 0x3A : 0x46), "Shield Throw changed the target hitmark.");
                Check(primary.PositionedSounds is [{ Actor: 0, Sound: 20 }], "Shield Throw lost the contact sound.");
            }
            else
            {
                Check(primary.Hitmarks.Count == 0 && primary.PositionedSounds.Count == 0, "Shield Throw repeated its contact.");
            }
            Ff7BattlePrimaryShieldThrowDraw[] draws = primary.Draws.OfType<Ff7BattlePrimaryShieldThrowDraw>().ToArray();
            models += draws.Length;
            Check(draws.Length == sides * Math.Max(0, Math.Min(6, tick + 1) - Math.Max(0, tick - 3)) && draws.All(draw => draw.Rocket == rocket), "Shield Throw changed the afterimage count or bank.");
            if (tick == 0)
            {
                Ff7BattleBraverPoint expected = rocket ? new(3224, 0, 2526) : new(-3224, 0, -2526);
                Check(draws[0] is { Model: 2, Weight: 255, Position: { X: 400, Y: -725, Z: -83 } } && draws[0].Basis.Right == expected, $"Shield Throw changed the first model. {draws[0]}");
            }
            if (tick == 3)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (tick == 5)
            {
                Check(draws.Any(draw => draw is { Model: 2, Position: { X: 1900, Y: -350, Z: -1998 } }) && draws.Any(draw => draw is { Model: 0, Weight: 207, Position: { X: 1600, Y: -425, Z: -1615 } }), "Shield Throw changed its last step or trail decay.");
            }
            int shake = tick is >= 6 and <= 9 ? (10 - tick) * ((tick & 1) == 0 ? 20 : -20) : 0;
            Check(primary.CameraFocusYDelta == shake, "Shield Throw changed camera shake.");
            if (tick is >= 6 and <= 9)
            {
                byte shade = unchecked((byte)(128 - (tick - 6) * 32 - (rocket ? 0 : initial.ShieldThrow.ShieldSpent * 16)));
                Ff7BattlePrimaryGeyserFlashDraw flash = primary.Draws.OfType<Ff7BattlePrimaryGeyserFlashDraw>().Single();
                Check(rocket ? flash.Red == shade && flash.Green == 0 && flash.Blue == 0 : flash.Red == 0 && flash.Green == shade && flash.Blue == shade, "Shield Throw changed the accumulated flash.");
            }
        }
        Check(models == 24 * sides && reads == 1 + sides && !primary.HasCallbacks, "Shield Throw changed the model count, joint reads or cleanup.");
        return primary;
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
