using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeMagicBreathTests
{
    public static void Run()
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => (tick, slot, joint) == (0, 1, 8) ? new(100, -800, 300) : throw new InvalidOperationException())
        {
            TargetMaskCenter = mask => (tick, mask) == (0, 0x30) ? new(1900, -350, -2000) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleMagicBreath(new(), 1, 0x30, owner: 8);
        int draws = 0;
        for (; tick <= 56; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 56) && state.ImpactTargets == (tick == 45 ? 0x30 : 0), $"Magic Breath changed owner or contact timing at {tick}.");
            int fade = tick < 8 ? tick * 256 : tick <= 47 ? 2048 : Math.Max(0, (55 - tick) * 256);
            Check(state.StageTransparency == fade && state.StageRed + state.StageGreen + state.StageBlue == 0, $"Incorrect stage tint at {tick}.");
            Ff7BattlePrimaryMagicBreathDraw[] sprites = state.Draws.Cast<Ff7BattlePrimaryMagicBreathDraw>().ToArray();
            draws += sprites.Length;
            if (tick == 3)
            {
                Check(sprites[0] is { Position: { X: 88, Y: -800, Z: 176 }, Scale: 231, Brightness: 128 }, "Magic Breath changed random order or initial velocity.");
            }
            if (tick == 13)
            {
                Check(sprites[0] is { Position: { X: -32, Y: -1140, Z: -1064 }, Scale: 2541, Brightness: 112 }, "Magic Breath changed vertical travel, scaling or fade.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 50)
            {
                Check(sprites.Single() is { Position: { X: 3347, Y: -1924, Z: -3066 }, Scale: 2750, Brightness: 0 }, "Magic Breath lost its last particle.");
            }
        }
        Check(draws == 589 && random.Capture().CrtSeed == 0x48CC27AD && !state.HasCallbacks, "Magic Breath changed the number of particle frames or random reads.");
        NativeSharedEffectTests.CheckInstalled(0x0F, null, 156, 45, primary => primary.Slots.OfType<Ff7BattlePrimaryMagicBreathController>().SingleOrDefault()?.Age - 1, VerifyInstalled, finish: VerifyDamage);
    }

    private static void VerifyInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 20)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryMagicBreathDraw>().Count() == 19 && state.StageTransparency == 2048, "Missing overlapping Magic Breath particles.");
        }
    }

    private static void VerifyDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState previous in initial.Actors.Where(actor => (targets & (1 << actor.Actor.Slot)) != 0))
        {
            Ff7BattleActorState current = battle.Actors.Single(actor => actor.Actor.Slot == previous.Actor.Slot);
            Check(current.Actor.HitPoints < previous.Actor.HitPoints, "Magic Breath did not damage the selected group.");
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
