using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeFinishingTouchTests
{
    public static void Run()
    {
        CheckFlight(0, 113, 0x991BC0ED);
        CheckFlight(16, 136, 0x8A5A94FD);
        CheckFlight(48, 139, 0xCC5FAD0D);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void CheckFlight(ushort survivors, int last, uint seed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 1024, 0), _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900), ActorModel: _ => new())
        {
            ActorRoot = slot => new(125 + slot * 250, 0, 900)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFinishingTouch(new(), 0, 48, survivors, new(1125, -700, 900), context);
        int smoke = 0;
        int rocks = 0;
        int wind = 0;
        int restored = 0;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(0) == (tick < last), $"Finishing Touch lifetime changed at {tick} for {survivors}.");
            int mask = tick == 96 ? 48 : tick == 116 ? survivors : 0;
            Check(state.ImpactTargets == mask, $"Finishing Touch contact at {tick} changed to {state.ImpactTargets}.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryFinishingTouchWindDraw tornado:
                        wind++;
                        if (tick == 87)
                        {
                            Check(tornado.Center == new Ff7BattleParticlePoint(1320, -700, 900) && tornado.Rings[8].Radius == 1314 && tornado.Rings[0].Rotation == new BattleRotationWords(-7696, -2701, 2992), $"Finishing Touch vortex drifted at peak height. {tornado.Center} {tornado.Rings[8]} {tornado.Rings[0].Rotation}");
                        }
                        break;
                    case Ff7BattlePrimaryFinishingTouchRocksDraw rubble:
                        rocks += rubble.Rocks.Length;
                        if (tick == 70)
                        {
                            Check(rubble.Rocks[0] is { Position: { X: 3323, Y: -700, Z: -683 }, Speed: -117, Pitch: 215, Roll: 66, Scale: 1306 }, $"Finishing Touch first rock changed. {rubble.Rocks[0]}");
                        }
                        break;
                    case Ff7BattlePrimaryFinishingTouchDustDraw dust:
                        smoke += dust.Particles.Length;
                        if (tick == 39)
                        {
                            Check(dust.Particles[0] == new Ff7BattleVortexDust(699, 1331, 85, 65, 3196, 0), $"Finishing Touch first dust changed. {dust.Particles[0]}");
                        }
                        break;
                }
            }
            foreach (Ff7BattleActorModelWrite write in state.ActorWrites)
            {
                if (write is { WorldY: 0, Modifiers: { ShadowSuppressed: false, WorldRotation: null } })
                {
                    restored |= 1 << write.Target;
                }
                if (write.Target == 4 && tick == 69)
                {
                    Check(write.WorldY == -419, $"Finishing Touch launch changed to {write.WorldY}.");
                }
            }
            if (tick == 98)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(rocks == 1071 && wind == 66 && smoke == 4680 + 320 * System.Numerics.BitOperations.PopCount(survivors) && seed == random.Capture().CrtSeed && restored == survivors, $"Finishing Touch totals {rocks} {wind} {smoke}, restored {restored}, seed {random.Capture().CrtSeed:X8}.");
    }

    private static void CheckInstalled()
    {
        int start = -1;
        int contacts = 0;
        int previous = -1;
        ushort survivors = 0;
        InstalledBattleCatalogTests.CheckLimit(0x85, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previous || battle.Action is not { Applied: true } action)
            {
                return;
            }
            previous = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryFinishingTouchController>().FirstOrDefault() is { Age: 1 } controller)
            {
                start = state.Tick;
                survivors = controller.Survivors;
            }
            if (start < 0 || state.ImpactTargets == 0)
            {
                return;
            }
            if (contacts++ == 0)
            {
                Check(state.Tick - start == 96 && state.ImpactTargets == action.Command.TargetMask, "Finishing Touch lost the original group.");
                Check(!battle.DamagePopups().Any(p => p.Hit.AttackId == 0x78), "Finishing Touch published the follow-up before the fall.");
            }
            else
            {
                Check(state.Tick - start == 116 && state.ImpactTargets == survivors && battle.DamagePopups().Any(p => p.Hit.AttackId == 0x78), "Finishing Touch lost the survivors' follow-up.");
            }
        });
        Check(start >= 0 && contacts == (survivors == 0 ? 1 : 2), $"Finishing Touch reached {contacts} contacts for {survivors} survivors.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
