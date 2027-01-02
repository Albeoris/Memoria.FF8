using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBigSoundTests
{
    public static void Run()
    {
        CheckSequence(0x10, 1019, 0x5A9FCDF3, new(223, -732, 8055));
        CheckSequence(0x30, 1188, 0xA9D8A8E5, new(769, 1142, 7706));
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Big Sound. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x84, 280, 60, Age, [(186, 0x367), (187, 0x367), (233, 0x367)], sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 0x84, 280, 60, Age, [(884, 0x356), (907, 0x356)], sourcePan: true, sourceSlot: 5, checkResult: battle => battle.Actors[0].Actor is { HitPoints: < 9999, Statuses: 0x80 });
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryJammerController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence(ushort targets, int packets, uint seed, Ff7BattleBraverPoint finalPoint)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: (_, selector) => selector == 0 ? new(500, -300, 7400) : throw new InvalidOperationException("Big Sound changed target joint."));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleJammer(new(), targets, new(-500, -200, 6200), new(500, 0, 7400), bigSound: true);
        int draws = 0;
        for (int tick = 0; tick <= 78; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 78) && state.ImpactTargets == (tick == 60 ? targets : 0), $"Big Sound changed timing at {tick}.");
            int sound = tick switch { 30 => 246, 54 => 393, _ => -1 };
            Check(sound < 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds.Single() is { Actor: -1, FallbackPan: 64 } cue && cue.Sound == sound, "Big Sound changed its fixed sound cues.");
            if (tick == 1)
            {
                Check(state.Draws.First() is Ff7BattlePrimaryJammerSpriteDraw { Resource: 3, Roll: 256, Position: { X: -358, Y: -181, Z: 6217 } }, "Big Sound changed its initial wave.");
            }
            if (tick == 31)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryJammerModelDraw>().Single() is { Rainbow: true, Weight: 15 } && state is { StageGreen: 0, StageBlue: 32 }, "Big Sound lost its rainbow intensity or stage color.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            Check(state.Draws.All(draw => draw is Ff7BattlePrimaryJammerSpriteDraw { BigSound: true, Resource: >= 2 and <= 14 } or Ff7BattlePrimaryJammerModelDraw { BigSound: true }), "Big Sound used the Materia-jammer resource bank.");
            draws += state.Draws.Count;
        }
        Check(state.Draws.Last() is Ff7BattlePrimaryJammerSpriteDraw { Frame: 15 } final && final.Position == finalPoint, "Big Sound changed the last explosion.");
        Check(draws == packets && state.StageTransparency == 0 && state.JammerIntensity == 0 && state.BigSoundIntensity == 1 && random.Capture().CrtSeed == seed, $"Big Sound finished with {draws} packets and seed {random.Capture().CrtSeed:X8}.");
        Ff7BattlePrimaryState jammer = Ff7BattlePrimaryEffects.ScheduleJammer(new(), targets, new(-500, -200, 6200), new(500, 0, 7400));
        string json = JsonSerializer.Serialize(Ff7BattlePrimaryEffects.Advance(jammer, context));
        Check(!json.Contains("BigSound", StringComparison.Ordinal) && JsonSerializer.Deserialize<Ff7BattlePrimaryState>(json)!.Draws.First() is Ff7BattlePrimaryJammerSpriteDraw { BigSound: false }, "Existing Materia-jammer snapshots changed banks.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
