using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeThunderTests
{
    public static void Run()
    {
        CheckSequence(true);
        CheckSequence(false);
        CheckGroup();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Thunder. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        (int FormationId, ushort AttackId)[] attacks = [(88, 0x1E2), (492, 0x1E2), (504, 0x1E2), (509, 0x1E2), (272, 0x365), (274, 0x365), (276, 0x365), (278, 0x365), (296, 0x365)];
        NativeSceneEffectTests.CheckInstalled(installation, 0x0D, 281, 30, Age, attacks, sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 0x0D, 281, 30, Age, [(474, 0x1C0), (477, 0x1C0)], sourcePan: true, checkResult: battle => battle.Formation.FormationId == 474
            ? battle.LastHit is { Source: 4, Target: 0, AttackId: 0x1C0, Damage.Missed: false } && battle.Actors[0].Actor.HitPoints == 9953
            : battle.LastHit is { Source: 4, Target: 0, AttackId: 0x1C0, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999);
        NativeSceneEffectTests.CheckInstalled(installation, 0x0D, 281, 30, Age, [(831, 0x393), (832, 0x393)], sourcePan: true, checkResult: battle => battle.Actors[0].Actor.HitPoints == 9999 && (battle.Actors[0].Actor.Statuses & 0x200) != 0);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryThunderController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence(bool thunder)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 9 || slot == 4 && selector == 0, "A laser changed its original joint selector.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState primary = thunder ? Ff7BattlePrimaryEffects.ScheduleThunder(new(), 0, 0x10, 5) : Ff7BattlePrimaryEffects.ScheduleTailLaser(new(), new(-500, -200, 6200), new(500, 0, 7400), 0x10, 5);
        Ff7BattleSecondaryState secondary = new();
        int last = thunder ? 69 : 53;
        int[] counts = new int[13];
        for (int tick = 0; tick <= last; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < last), "A laser changed its fade release.");
            Check(primary.ImpactTargets == (tick == (thunder ? 30 : 26) ? 0x10 : 0), "A laser changed its impact.");
            if (thunder)
            {
                if (tick is >= 11 and <= 13)
                {
                    Check(primary.PositionedSounds.Single() is { Sound: 124, Actor: 4 }, "Thunder changed the target sound.");
                }
                else
                {
                    Check(primary.PositionedSounds.Count == 0, "Thunder repeated its target sound.");
                }
                if (tick is 0 or 9 or 59 or 60 or 69)
                {
                    int opacity = tick switch { 0 => 307, 9 or 59 => 3071, 60 => 2763, _ => 0 };
                    Check(primary.StageTransparency == opacity, "Thunder changed the fixed-point stage ramp.");
                }
                if (tick == 16)
                {
                    Ff7BattlePrimaryThunderModelDraw beam = primary.Draws.OfType<Ff7BattlePrimaryThunderModelDraw>().Single(draw => draw.Resource == 2);
                    Check(beam is { Frame: 4, Weight: 64, Basis.Right: { X: 2660, Y: 408, Z: 3192 }, Basis.Up: { X: -512, Y: 8152, Z: -614 } }, $"Thunder changed the last beam direction. {beam}");
                }
            }
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "A laser lost its original owner.");
                if (draw is Ff7BattleTailLaserSpriteDraw sprite)
                {
                    CountSprite(sprite.Sprite);
                }
                else if (draw is Ff7BattlePrimaryThunderModelDraw beam && thunder)
                {
                    counts[beam.Resource]++;
                }
                else if (draw is Ff7BattleTailLaserMeshDraw mesh && !thunder)
                {
                    counts[mesh.Resource]++;
                }
                else
                {
                    throw new InvalidDataException("A laser changed its model bank.");
                }
            }
            foreach (Ff7BattleTailLaserSprite sprite in secondary.TailLaserDraws)
            {
                CountSprite(sprite);
            }
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            if (tick == 11)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
        }
        int[] expected = thunder ? [56, 90, 56, 0, 105, 32, 24, 24, 32, 0, 0, 96, 144] : [90, 15, 60, 15, 120, 40, 48, 56, 32, 0, 120, 96, 288];
        Check(counts.SequenceEqual(expected), $"A laser changed packet counts. {string.Join(',', counts)}");
        Check(random.Capture().CrtSeed == (thunder ? 0x3699C6A2 : 0x01D350CF), "A laser changed its random stream.");

        void CountSprite(Ff7BattleTailLaserSprite sprite)
        {
            Check(sprite.Thunder == thunder, "A laser used the wrong texture directory.");
            counts[sprite.Resource]++;
        }
    }

    private static void CheckGroup()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        int launch = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: (slot, _) => slot == 0 ? new(++launch * 100, -200, 6200) : new(500, -300, 7400));
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleThunder(new(), 0, 0x70);
        for (int age = 0; age < 78; age++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            int mask = age switch { 30 => 0x10, 34 => 0x20, 38 => 0x40, _ => 0 };
            Check(primary.ImpactTargets == mask && primary.HasCallbacks == (age < 77), "Thunder changed the group interval or final fade.");
            if (age == 8)
            {
                Check(launch == 3 && primary.Draws.OfType<Ff7BattlePrimaryThunderModelDraw>().Where(draw => draw.Resource == 2).All(draw => draw.Position.X == 300), "Thunder lost the shared active beam origin.");
            }
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
