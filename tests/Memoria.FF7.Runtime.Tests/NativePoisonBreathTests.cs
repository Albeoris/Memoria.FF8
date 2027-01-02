using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativePoisonBreathTests
{
    public static void Run()
    {
        CheckSequence(9);
        CheckSequence(0x7A);
        CheckSequence(0x3C);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Poison Breath. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        int? previous = null;
        NativeSceneEffectTests.CheckInstalled(installation, 9, 107, 50, Age, [(448, 0x18A)], [107, 178], sourcePan: true, observe: VerifySounds);
        NativeSceneEffectTests.CheckInstalled(installation, 9, 107, 50, Age, [(102, 0x394)], [107, 178], sourcePan: true, observe: VerifySounds, checkResult: Poisoned);
        NativeSceneEffectTests.CheckInstalled(installation, 0x7A, 107, 50, Age, [(497, 0x1E6), (288, 0x1E6), (860, 0x38E)], [107, 178], sourcePan: true, observe: VerifySounds);
        NativeSceneEffectTests.CheckInstalled(installation, 0x7A, 107, 50, Age, [(149, 0x226)], [107, 178], sourcePan: true, observe: VerifySounds, checkResult: Poisoned);
        NativeSceneEffectTests.CheckInstalled(installation, 0x3C, 178, 50, Age, [(190, 0x17F), (702, 0x2B6)], fixedPan: 64, observe: VerifySounds, checkResult: Poisoned);
        NativeSceneEffectTests.CheckInstalled(installation, 0x3C, 178, 50, Age, [(488, 0x36D), (789, 0x28E)], fixedPan: 64, observe: VerifySounds);

        void VerifySounds(Ff7BattleSession battle)
        {
            int? age = battle.PrimaryEffects is { } primary ? Age(primary) : null;
            if (previous == age)
            {
                return;
            }
            previous = age;
            if (age == 0)
            {
                Check(battle.Capture().SoundRequests.Count(cue => cue is { Sound: 178, Pan: 64, Channel: 1, ReleaseQueueBank: null }) == 1, "Poison Breath lost the centered opening sound.");
            }
            if (age == 50)
            {
                Check(battle.Capture().SoundRequests.Count(cue => cue is { Sound: 149, Pan: 64, Channel: 2, ReleaseQueueBank: null }) == 1, "Poison Breath lost the centered contact sound.");
            }
        }
    }

    private static bool Poisoned(Ff7BattleSession battle) => (battle.Actors[0].Actor.Statuses & Ff7NativeBattleActionResolver.Poison) != 0;

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryPoisonBreathController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence(byte selector)
    {
        int calls = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int joint)
        {
            calls++;
            Check(slot == 4 ? joint == (selector == 9 ? 6 : 8) : slot == 0 && joint == 0, "Poison Breath sampled a wrong joint.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.SchedulePoisonBreath(new(), 4, 1, selector, owner: 8);
        int draws = 0;
        for (int tick = 0; tick <= 62; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 62) && state.ImpactTargets == (tick == 50 ? 1 : 0), $"Poison Breath changed owner or contact timing at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 50 ? 1 : 0), $"Poison Breath changed sound timing at {tick}.");
            Ff7BattlePrimaryPoisonBreathDraw[] sprites = state.Draws.OfType<Ff7BattlePrimaryPoisonBreathDraw>().ToArray();
            draws += sprites.Length;
            Check(sprites.All(sprite => sprite.Liquid == (selector == 0x3C)), "Poison Breath changed resource sets.");
            if (tick == 14)
            {
                Check(sprites[0] is { Sprite: 0, Frame: 0, Position: { X: 1136, Y: -800, Z: -1030 } } && sprites[1] is { Sprite: 0, Frame: 0, Position: { X: 1127, Y: -878, Z: -870 } }, "Poison Breath changed projected velocities.");
            }
            if (tick == 16)
            {
                Check(sprites.Length == 16 && sprites[0] is { Sprite: 0, Frame: 8, Position: { X: 100, Y: -800, Z: 300 } }, "Poison Breath changed emitter frames or slot reuse.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 41)
            {
                Check(sprites[0] is { Sprite: 2, Frame: 0, Position: { X: 2465, Y: -916, Z: -2000 } } && sprites[1] is { Sprite: 1, Frame: 0, Position: { X: 1641, Y: -183, Z: -1966 } }, "Poison Breath moved its first two impacts.");
            }
            if (tick == 62)
            {
                Check(sprites.Single() is { Sprite: 1, Frame: 15, Position: { X: 1627, Y: -614, Z: -1709 } }, "Poison Breath lost its last sprite.");
            }
        }
        Check(!state.HasCallbacks && calls == 16 && draws == 680 && random.Capture().CrtSeed == 0xFE87DF14, "Poison Breath changed joint reads, packets or random count.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
