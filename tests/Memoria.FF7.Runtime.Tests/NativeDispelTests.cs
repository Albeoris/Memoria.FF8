using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeDispelTests
{
    private const uint Defenses = Ff7NativeBattleStatuses.Barrier | Ff7NativeBattleStatuses.MagicBarrier;

    public static void Run()
    {
        VerifyPasses(Ff7BattlePrimaryFamily.DeBarrier, 3, 22, 30);
        VerifyPasses(Ff7BattlePrimaryFamily.DeSpell, 6, 44, 53);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7BattleDispelResources resources = Ff7PcExecutableData.LoadBattleDispel(Ff7Installation.Discover(root));
            Check(resources.Barrier.Length == 64 && resources.Fade.Length == 19 && resources.Fade[10] == 512 && resources.Fade[18] == 4096, "DeBarrier lost its face or fade table.");
            Check(resources.Crystal.Count(value => value.Quad) == 8 && resources.Crystal.Count(value => !value.Quad) == 16, "DeSpell lost a crystal face group.");
            Check(resources.Crystal[0].Velocity == new Vector3(-324, -206, 0) && resources.Crystal[16].Velocity == new Vector3(383, 0, 0), "DeSpell changed its signed fixed-point ejection velocities.");
        }
        NativeSharedEffectTests.CheckMagic(0x16, (ushort?)null, 127, 22, Age, CheckFrame, step: 3, setup: Protect, finish: (battle, _, targets) => VerifyStatuses(battle, targets, true), perTargetSound: true);
        NativeSharedEffectTests.CheckMagic(0x17, 0x2F, 134, 44, Age, CheckFrame, step: 6, setup: Protect, finish: (battle, _, targets) => VerifyStatuses(battle, targets, false), perTargetSound: true);
    }

    private static void VerifyPasses(Ff7BattlePrimaryFamily family, int step, int impact, int last)
    {
        bool barrier = family == Ff7BattlePrimaryFamily.DeBarrier;
        int samples = 0;
        int joints = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => new(0, 500, 0), _ => throw new InvalidOperationException(), () => samples++)
        {
            BaseCollisionRadius = slot => slot == 4 ? 313 : 2400,
            ScriptCamera = () => new(new(3900, -1500, -3100), Vector3.Zero),
            JointPoint = (slot, selector) =>
            {
                Check(selector == 0 && slot == (joints++ == 0 ? 4 : 7), "Dispelling read a wrong joint or repeated a joint query.");
                return new(200, -400, 700);
            }
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleDispel(new(), 0x90, family, owner: 8);
        for (int tick = 0; tick <= last + step + 1; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.ImpactTargets == (tick == impact ? 0x10 : tick == impact + step ? 0x80 : 0), $"{family} contact at the wrong pass {tick}.");
            Check(primary.HasCallbacks == (tick <= last + step), $"{family} callback lifetime changed at {tick}.");
            if (tick == last + step)
            {
                Check(primary.Slots.Single(value => value is not null) is Ff7BattlePrimaryResourceRelease, $"{family} did not retain only the resource owner.");
            }
            Check(samples == (barrier ? (tick < step ? 64 : 128) : 0), $"{family} changed the random stream at {tick}.");
            if (tick == 0 || tick == step)
            {
                Ff7BattlePrimaryPositionedSound sound = primary.PositionedSounds.Single();
                Check(sound.Sound == (barrier ? 127 : 134) && sound.Point == new Ff7BattleBraverPoint(200, -400, 700), $"{family} lost its joint sound.");
                Ff7BattlePrimaryDispelController added = primary.Slots.OfType<Ff7BattlePrimaryDispelController>().Single(value => value.Age == 1);
                Check(added.Anchor.Radius == (tick == 0 ? 537 : barrier ? 1900 : 1266), $"{family} radius clamp changed.");
            }
            else
            {
                Check(primary.PositionedSounds.Count == 0, $"{family} repeated its entry sound.");
            }
            Check(primary.Draws.All(value => value.Owner == 8), $"{family} dropped a draw owner.");
            Ff7BattlePrimaryDispelDraw[] draws = primary.Draws.Cast<Ff7BattlePrimaryDispelDraw>().ToArray();
            if (barrier)
            {
                if (tick == 0)
                {
                    Check(draws[0] is { Slot: 2, Part: Ff7BattleDispelPart.BarrierLight, Scale: 2932, Position: { X: -346, Y: -400, Z: 134 } }, "DeBarrier did not separate the initial light from the wall.");
                    Check(draws[1] is { Slot: 3, Part: Ff7BattleDispelPart.BarrierShards, Scale: 4399, Position: { X: -172, Y: -400, Z: 314 } } && draws[1].Spins[63] == 63, "DeBarrier shard setup changed.");
                }
                Check(draws.Count(value => value.Part == Ff7BattleDispelPart.Flash) == (tick is 1 or 4 ? 1 : 0), "DeBarrier flash lifetime changed.");
            }
            else
            {
                if (tick == 8)
                {
                    Check(draws[0] is { Part: Ff7BattleDispelPart.Crystal, Position: { X: 574, Y: -400, Z: 316 }, Scale: 1024, Weight: 255 }, "DeSpell did not face the camera at full brightness.");
                }
                if (tick == 35)
                {
                    Check(draws.Any(value => value is { Part: Ff7BattleDispelPart.Satellite, Frame: 23, Position: { X: 710, Y: -860, Z: 448 } }), "DeSpell satellite started its spiral on the wrong pass.");
                }
                if (tick == 37)
                {
                    Check(draws[0] is { Part: Ff7BattleDispelPart.CrystalShards, Frame: 4, Weight: 255 }, "DeSpell lost the crystal breakup.");
                    Check(draws.Count(value => value.Part == Ff7BattleDispelPart.Satellite) == 8, "DeSpell did not allocate four satellite slots per target.");
                }
                if (tick is >= 31 and <= 35)
                {
                    Check(draws.Single(value => value.Part == Ff7BattleDispelPart.Flash).Weight == Math.Min(255, (35 - tick) * 64), "DeSpell white flash ramp changed.");
                }
            }
        }
        Check(joints == 2, $"{family} did not visit both targets.");
    }

    private static int? Age(Ff7BattlePrimaryState primary) => primary.Slots.OfType<Ff7BattlePrimaryDispelController>().FirstOrDefault()?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 0)
        {
            Ff7BattlePrimaryDispelController controller = primary.Slots.OfType<Ff7BattlePrimaryDispelController>().Single();
            Check(primary.PositionedSounds.Single().Point == controller.Anchor.Position, "Dispelling did not project the sampled target joint.");
        }
    }

    private static void Protect(Ff7BattleSnapshot initial, Ff7BattleCommand command, ushort argument, ushort targets)
    {
        for (int index = 0; index < initial.Actors.Length; index++)
        {
            Ff7BattleActorState previous = initial.Actors[index];
            if ((targets & 1 << previous.Actor.Slot) != 0)
            {
                initial.Actors[index] = previous with { Actor = previous.Actor with { Statuses = previous.Actor.Statuses | Defenses | Ff7NativeBattleStatuses.Haste } };
            }
        }
    }

    private static void VerifyStatuses(Ff7BattleSession battle, ushort targets, bool barrier)
    {
        foreach (Ff7BattleActorState actor in battle.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0))
        {
            Check((actor.Actor.Statuses & Defenses) == 0 && ((actor.Actor.Statuses & Ff7NativeBattleStatuses.Haste) != 0) == barrier, $"Dispelling removed the wrong statuses on slot {actor.Actor.Slot}.");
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
