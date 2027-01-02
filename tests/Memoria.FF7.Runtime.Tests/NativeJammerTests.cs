using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeJammerTests
{
    public static void Run()
    {
        CheckSequence(0x10, 1019, 0x5A9FCDF3, new(1556, -1136, 175));
        CheckSequence(0x30, 1228, 0xA9D8A8E5, new(2614, -1384, 851));
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Materia-jammer. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
        NativeSceneEffectTests.CheckInstalled(installation, 0x89, 286, 60, Age, [(844, 0x323), (845, 0x323), (846, 0x323), (847, 0x323), (973, 0x323)], sourcePan: true, checkResult: battle => battle.Actors[0].Actor.Statuses == 0x40000);
        NativeSceneEffectTests.CheckInstalled(installation, 0x89, 286, 60, Age, [(912, 0x3B1), (916, 0x3B1), (920, 0x3B1), (928, 0x3B1), (932, 0x3B1), (936, 0x3B1)], sourcePan: true, maxTicks: 2400, checkResult: battle => battle.LastHit is { AttackId: 0x3B1, Damage: { Missed: false, Damage: < 0 } } && battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0 });
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryJammerController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence(ushort targets, int packets, uint seed, Ff7BattleBraverPoint finalPoint)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, joint) => joint == 0 ? new(125 + 250 * slot, -700, 900) : throw new InvalidOperationException("Wrong impact joint."));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleJammer(new(), targets, new(125, -700, 900), default);
        int draws = 0;
        for (int tick = 0; tick <= 78; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 78) && state.ImpactTargets == (tick == 60 ? targets : 0), $"Wrong Materia-jammer timing at {tick}.");
            if (tick == 0)
            {
                Ff7BattlePrimaryJammerParticle wave = state.Slots.OfType<Ff7BattlePrimaryJammerParticle>().First();
                Check(wave is { Resource: 3, Velocity: { X: -106, Y: 52, Z: -47 } }, $"Wrong initial Materia-jammer wave {wave}.");
            }
            if (tick == 31)
            {
                Ff7BattlePrimaryJammerModelDraw rainbow = state.Draws.OfType<Ff7BattlePrimaryJammerModelDraw>().Single();
                Check(rainbow is { Rainbow: true, Weight: 31, Basis.Right: { X: 6136, Y: 300, Z: 13 }, Basis.Up: { X: 0, Y: -414, Z: 8481 }, Basis.Forward: { X: 300, Y: -6129, Z: -300 } }, $"Wrong Materia-jammer camera basis {rainbow}.");
            }
            if (tick == 54)
            {
                Check(state.PositionedSounds.Single() is { Sound: 393, Actor: -1, FallbackPan: 64 }, "Materia-jammer lost its center cue.");
            }
            draws += state.Draws.Count;
        }
        Ff7BattlePrimaryJammerSpriteDraw last = state.Draws.Cast<Ff7BattlePrimaryJammerSpriteDraw>().Last();
        Check(last.Position == finalPoint && last.Frame == 15, $"Wrong last Materia-jammer burst {last}.");
        Check(draws == packets && state.StageTransparency == 0 && state.JammerIntensity == 1 && random.Capture().CrtSeed == seed, $"Materia-jammer finished with {draws} packets and seed {random.Capture().CrtSeed:X8}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
