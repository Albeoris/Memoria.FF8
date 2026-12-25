using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeEyeFlashTests
{
    public static void Run()
    {
        CheckSequence(Ff7BattlePrimaryFamily.EyeFlash);
        CheckSequence(Ff7BattlePrimaryFamily.RedEyeFlash);
        CheckSequence(Ff7BattlePrimaryFamily.BlueEyeFlash);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII eye flash. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        CheckActors(0x10, 4, [(84, 0x1DB), (588, 0x248), (597, 0x248), (625, 0x248)]);
        CheckActors(0x10, 5, [(592, 0x248)]);
        CheckActors(0x10, 7, [(84, 0x1DA)]);
        CheckActors(0x10, 8, [(84, 0x1D9)]);
        CheckActors(0x63, 4, [(64, 0x1C6), (68, 0x1C6), (80, 0x1C6), (649, 0x278), (743, 0x39A)]);
        CheckActors(0x63, 5, [(884, 0x355), (907, 0x355)]);
        CheckActors(0x64, 4, [(649, 0x276), (671, 0x398), (808, 0x2FB)]);

        void CheckActors(byte selector, int slot, (int FormationId, ushort AttackId)[] attacks)
        {
            NativeSceneEffectTests.CheckInstalled(installation, selector, 107, 30, Age, attacks, sourcePan: true, sourceSlot: slot, checkResult: CheckAttack, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 2);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryEyeFlashController>().SingleOrDefault()?.Age - 1;
    }

    private static bool CheckAttack(Ff7BattleSession battle)
    {
        if (battle.LastHit is not { Target: 0, Damage.Missed: false } hit)
        {
            return false;
        }
        (int damage, int status) = hit.AttackId switch
        {
            0x1D9 => (0, 0x04000000),
            0x1DA => (0, 0x2010),
            0x1DB => (0, 0x400),
            0x248 => (0, 0x02000000),
            0x1C6 => (battle.Formation.FormationId == 80 ? 114 : 120, 0),
            0x278 => (0, 0x04000200),
            0x39A => (809, 0),
            0x355 => (543, 0x4000),
            0x276 => (7499, 0),
            0x398 => (453, 0),
            0x2FB => (612, 0x04000098),
            _ => throw new InvalidDataException("Unexpected eye flash attack.")
        };
        return hit.Damage.Damage == damage && battle.Actors[0].Actor.HitPoints == 9999 - damage && battle.Actors[0].Actor.Statuses == status;
    }

    private static void CheckSequence(Ff7BattlePrimaryFamily family)
    {
        bool white = family == Ff7BattlePrimaryFamily.EyeFlash;
        bool blue = family == Ff7BattlePrimaryFamily.BlueEyeFlash;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        int samples = 0;
        Vector3 Joint(int slot, int selector)
        {
            if (samples++ == 0)
            {
                Check(slot == 0 && selector == 9, "Eye flash changed the source selector.");
                return new(-500, -200, 6200);
            }
            Check(slot == 4 && selector == 0, "Eye flash changed the impact selector.");
            return new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleEyeFlash(new(), 0, 0x10, family, 5);
        int[] counts = new int[3];
        for (int tick = 0; tick <= 41; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 41), "Eye flash changed its final retirement.");
            Check(primary.ImpactTargets == (tick == 30 ? 0x10 : 0), "Eye flash changed its contact.");
            Check(primary.HideScene == (tick is 2 or 3), "Eye flash changed the actor blackout.");
            int fade = tick is 2 or 3 ? 4096 : blue ? Math.Clamp(Math.Min(tick - 3, 34 - tick), 0, 15) * 273 : 0;
            Check(primary.StageTransparency == fade, $"Eye flash changed the arena ramp at {tick}. {primary.StageTransparency}");
            Check(tick == 30 ? primary.PositionedSounds is [{ Sound: 149, Actor: 4, FallbackPan: 64 }] : primary.PositionedSounds.Count == 0, "Eye flash changed the contact sound.");
            foreach (Ff7BattlePrimaryEyeFlashDraw draw in primary.Draws.Cast<Ff7BattlePrimaryEyeFlashDraw>())
            {
                counts[(int)draw.Part]++;
                Check(draw.Family == family && draw.Owner == 5, "Eye flash lost its resource bank or owner.");
                if (draw.Part == Ff7BattleEyeFlashPart.Source)
                {
                    Check(draw is { Position: { X: -492, Y: -200, Z: 6101 }, Scale: 6144, Weight: 255 } && draw.Frame == tick, $"Eye flash changed the initial placement. {draw}");
                }
                else if (draw.Part == Ff7BattleEyeFlashPart.Pulse)
                {
                    int brightness = Math.Min(15, white ? Math.Min(tick - 3, 34 - tick) : Math.Min(tick - 4, 35 - tick)) * 17;
                    Check(draw.Weight == brightness, "Eye flash changed pulse intensity.");
                }
                else
                {
                    Check(draw.Weight == (white ? 255 : 128) && draw.Scale == (white ? 8192 : 6144), "Eye flash changed the impact scale or color.");
                    if (counts[2] == 1 || counts[2] == 64)
                    {
                        Ff7BattleBraverPoint expected = counts[2] == 1 ? new(41, -333, 7234) : new(604, 102, 7053);
                        Check(draw.Position == expected, "Eye flash changed the impact random stream.");
                    }
                }
            }
            if (tick is 2 or 32)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
        }
        Check(counts.SequenceEqual([6, white ? 30 : 31, 64]) && samples == 9 && random.Capture().CrtSeed == 0x994439, "Eye flash changed sprite lifetimes or joint sampling.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
