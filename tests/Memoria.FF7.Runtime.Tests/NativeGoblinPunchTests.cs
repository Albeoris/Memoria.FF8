using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeGoblinPunchTests
{
    public static void Run()
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => (tick, slot, joint) == (0, 4, 0) ? new(100, -800, 300) : throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 510
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGoblinPunch(new(), 0x30, owner: 8);
        int draws = 0;
        int lineCount = 0;
        List<byte> flashes = [];
        for (; tick <= 25; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 25) && state.ImpactTargets == (tick == 9 ? 0x10 : 0), $"Goblin Punch changed owner or contact timing at {tick}.");
            Ff7BattlePrimaryGoblinPunchSpriteDraw[] sprites = state.Draws.OfType<Ff7BattlePrimaryGoblinPunchSpriteDraw>().ToArray();
            Ff7BattlePrimaryGoblinPunchLinesDraw[] lines = state.Draws.OfType<Ff7BattlePrimaryGoblinPunchLinesDraw>().ToArray();
            flashes.AddRange(state.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>().Select(draw => draw.Brightness));
            draws += sprites.Length;
            lineCount += lines.Sum(group => group.Lines.Length);
            if (tick == 1)
            {
                Check(sprites.Single() is { Position: { X: -593, Y: -867, Z: 28 }, Scale: 7288, Blast: false }, "Goblin Punch changed its first hit.");
            }
            if (tick == 2)
            {
                Check(sprites[0].Scale == 3644 && sprites[1] is { Position: { X: -549, Y: -524, Z: 768 }, Scale: 5016 }, "Goblin Punch changed scale or random order.");
            }
            if (tick == 8)
            {
                Ff7BattleGoblinPunchLine line = lines.Single().Lines[0];
                Check(line is { Origin: { X: -19, Y: -669, Z: 371 }, Length: { X: 71, Y: -119, Z: 175 }, Step: { X: 53, Y: -89, Z: 131 } }, "Goblin Punch changed signed projection or interleaved start offsets.");
            }
            if (tick == 9)
            {
                Check(sprites.Single() is { Position: { X: 100, Y: -800, Z: 300 }, Scale: 8589, Blast: true, Frame: 0 }, "Goblin Punch changed the central impact.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 10)
            {
                Check(lines.Length == 3 && lines[0].Lines[0].Start(lines[0].Frame) == new Ff7BattleParticlePoint(87, -847, 633), "Goblin Punch lost its moving lines after restoration.");
            }
            if (tick == 18)
            {
                Check(lines.Single().Lines[0].Start(8) == new Ff7BattleParticlePoint(-162, -885, -1568), "Goblin Punch lost the final line group.");
            }
        }
        Check(flashes.SequenceEqual(new byte[] { 255, 255, 255, 192, 128, 64, 0 }), "Goblin Punch changed the short white overlays.");
        Check(draws == 26 && lineCount == 486 && random.Capture().CrtSeed == 0xD91DC2DE && !state.HasCallbacks, "Goblin Punch changed sprite, line or random count.");
        NativeSharedEffectTests.CheckInstalled(0x11, null, 158, 9, primary => primary.Slots.OfType<Ff7BattlePrimaryGoblinPunchController>().SingleOrDefault()?.Age - 1, VerifyInstalled, finish: VerifyDamage);
    }

    private static void VerifyInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 9)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryGoblinPunchLinesDraw>().Count() == 2 && state.Draws.OfType<Ff7BattlePrimaryGoblinPunchSpriteDraw>().Single().Blast, "Goblin Punch did not superimpose the central hit and line groups.");
        }
    }

    private static void VerifyDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleActorState previous = initial.Actors.Single(actor => (targets & (1 << actor.Actor.Slot)) != 0);
        Ff7BattleActorState current = battle.Actors.Single(actor => actor.Actor.Slot == previous.Actor.Slot);
        Check(current.Actor.HitPoints < previous.Actor.HitPoints, "Goblin Punch did not damage the selected enemy.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
