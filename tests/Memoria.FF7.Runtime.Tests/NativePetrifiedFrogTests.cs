using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativePetrifiedFrogTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Petrified Frog. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x7E, null, 50, Age, [(180, 0x26E), (184, 0x26E), (231, 0x26E), (633, 0x26E), (268, 0x35F), (270, 0x35F)], checkResult: CheckResult);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryPetrifiedFrogController>().SingleOrDefault()?.Age - 1;

    private static bool CheckResult(Ff7BattleSession battle)
    {
        if (battle.LastHit is not { AttackId: 0x26E or 0x35F, Damage: { Missed: false, Damage: 0 }, SuppressNumericPopup: true } hit)
        {
            return false;
        }
        uint expected = Ff7NativeBattleStatuses.Frog;
        if (hit.AttackId == 0x26E)
        {
            expected |= Ff7NativeBattleStatuses.SlowNumb;
        }
        return battle.Actors[0].Actor.Statuses == expected;
    }

    private static void CheckSequence()
    {
        int calls = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int joint)
        {
            calls++;
            Check(slot == 4 ? joint == 9 : slot == 0 && joint == 0, "Petrified Frog sampled the wrong joint.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint) { BaseCollisionRadius = _ => 700 };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.SchedulePetrifiedFrog(new(), 4, 1, owner: 8);
        Check(state is { StageRed: 24, StageGreen: 16, StageBlue: 0 }, "Petrified Frog changed the stage tint.");
        int models = 0;
        int sprites = 0;
        for (int tick = 0; tick < 90; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 79) && state.ImpactTargets == (tick == 50 ? 1 : 0), $"Petrified Frog changed owner or contact at {tick}.");
            Ff7BattlePrimaryPetrifiedFrogModelDraw[] meshes = state.Draws.OfType<Ff7BattlePrimaryPetrifiedFrogModelDraw>().ToArray();
            Ff7BattlePrimaryPetrifiedFrogSpriteDraw[] frames = state.Draws.OfType<Ff7BattlePrimaryPetrifiedFrogSpriteDraw>().ToArray();
            models += meshes.Length;
            sprites += frames.Length;
            Check(state.PositionedSounds.Count == (tick is 0 or 45 ? 1 : 0), $"Petrified Frog changed sound timing at {tick}.");
            if (tick == 0)
            {
                Check(state.PositionedSounds.Single() is { Sound: 98, Actor: 4 } && state.PetrifiedFrogCounter == 4, "Petrified Frog changed the launch sound or beam counter.");
                Check(meshes.Select(model => (int)model.Alpha).SequenceEqual([0, 1, 11, 5]) && frames.Length == 2 && frames[0] is { Resource: 3, Position: { X: 1899, Y: -351, Z: -1999 } }, $"Petrified Frog changed the first beam endpoint. {frames[0]}");
            }
            if (tick == 8)
            {
                Check(meshes[0] is { Model: 1, Alpha: 191, Basis.Right: { X: -8031, Y: 363, Z: -9288 } }, $"Petrified Frog changed its beam matrix. {meshes[0]}");
                Check(frames[0] is { Resource: 4, Frame: 0 }, "Petrified Frog changed the impact sequence.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 31)
            {
                Check(state.PetrifiedFrogCounter == 4 && meshes.Length == 4 && frames.Length == 40, "Petrified Frog changed the final beam pass.");
            }
            if (tick == 45)
            {
                Check(state.PositionedSounds.Single() is { Sound: 308, Actor: 0 }, "Petrified Frog lost its target sound.");
                Check(meshes.Single() is { Model: 2, Alpha: 95, Basis.Right.X: 11024 } && frames[0] is { Resource: 5, Position: { X: 1911, Y: -311, Z: -1998 } }, $"Petrified Frog changed its glow or initial cloud. {frames[0]}");
            }
            if (tick == 75)
            {
                Check(frames.Length == 5 && frames.All(frame => frame is { Resource: 5, Frame: 11 }), "Petrified Frog lost its final cloud.");
            }
        }
        Check(calls == 103 && models == 143 && sprites == 2480 && random.Capture().CrtSeed == 0x4325149D && state.StageTransparency == 0 && !state.HasCallbacks, "Petrified Frog changed its final packet count, stage fade or random state.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
