using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeQuakeTests
{
    public static void Run()
    {
        VerifyTargets();
        NativeSharedEffectTests.CheckMagic(0x24, (ushort?)null, 71, 14, Age, CheckFrame, step: 1, finish: CheckDamage);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x85, 71, 14, Age, [(108, 0x1FD), (264, 0x1FD)]);
            IReadOnlyList<Ff7BattleGunDust>? previous = null;
            int dustPackets = 0;
            NativeSceneEffectTests.CheckInstalled(installation, 0x85, 71, 14, Age, [(48, 0x1B1)], sourceSlot: 5, observe: battle =>
            {
                if (battle.SecondaryEffects is { Dust: { Count: > 0 } dust } && !ReferenceEquals(dust, previous))
                {
                    Check(dust.All(value => value.MinimumScale == value.MaximumScale && value.MinimumScale is 8192 or 12288 or 16384), "Sinking lost its authored dust scales.");
                    previous = dust;
                    dustPackets += dust.Count;
                }
            });
            Check(dustPackets == 18 * 8, $"Sinking produced {dustPackets} dust frames instead of 144.");
        }
    }

    private static void VerifyTargets()
    {
        int joints = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException())
        {
            JointPoint = (target, selector) =>
            {
                Check(selector == 0 && target == (joints++ == 0 ? 4 : 7), "Quake did not sample joint zero in target order.");
                return target == 4 ? new(425, -825, -721) : new(-50, -812, 721);
            },
            BaseCollisionRadius = target => target == 4 ? 313 : 3000
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleQuake(new(), 0x90, owner: 9);
        Check(joints == 0 && primary.Slots[0] is Ff7BattlePrimaryResourceRelease, "Quake sampled a joint before the first primary pass.");
        ReadOnlySpan<int> scale = [0, 457, 914, 1372, 1829, 2286, 2744, 3201, 3659, 3659, 3659, 3659, 3659, 3659, 3659, 3201, 2744, 2286, 1829, 1372, 914, 457, 0];
        int packets = 0;
        for (int tick = 0; tick <= 24; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 24), $"Quake release changed at {tick}.");
            Check(primary.ImpactTargets == (tick == 14 ? 0x10 : tick == 15 ? 0x80 : 0), $"Quake contacted the wrong target at {tick}.");
            foreach (Ff7BattlePrimaryQuakeDraw draw in primary.Draws)
            {
                Check(draw.Owner == 9 && draw.Position.Y == 0, "Quake draw lost its owner or ground level.");
                if (draw.Slot == 2)
                {
                    Check(draw.Position is { X: 425, Z: -721 } && draw.Scale == scale[tick], $"Quake scale changed at {tick}.");
                }
                else
                {
                    int age = tick - 1;
                    int distance = Math.Min(8, Math.Min(age, 22 - age)) * 237;
                    Check(draw.Slot == 3 && draw.Position is { X: -50, Z: 721 } && draw.Scale == (distance << 12) / 600, $"Quake did not clamp and truncate the large target's radius at {tick}.");
                }
                packets++;
            }
        }
        Check(joints == 2 && packets == 46, "Quake failed to drain all mesh submissions.");
    }

    private static int? Age(Ff7BattlePrimaryState primary) => primary.Slots.OfType<Ff7BattlePrimaryQuakeController>().FirstOrDefault()?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 8)
        {
            Check(primary.Draws[0] is Ff7BattlePrimaryQuakeDraw { Scale: > 0, Position.Y: 0 }, "Quake did not open its mesh at ground level.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState actor in battle.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0))
        {
            uint before = initial.Actors.Single(value => value.Actor.Slot == actor.Actor.Slot).Actor.HitPoints;
            Check(actor.Actor.HitPoints < before, $"Quake did not damage target {actor.Actor.Slot}.");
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
