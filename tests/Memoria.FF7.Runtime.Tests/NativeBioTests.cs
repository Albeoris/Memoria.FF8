using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeBioTests
{
    public static void Run()
    {
        CheckSequence(Ff7BattlePrimaryFamily.Bio, 0x10, 15, 32, 128, 0x9E1F7971);
        CheckSequence(Ff7BattlePrimaryFamily.Bio, 0x12, 15, 32, 256, 0x542236E1);
        CheckSequence(Ff7BattlePrimaryFamily.Bio2, 0x10, 20, 36, 280, 0xDCFD7FA9);
        CheckSequence(Ff7BattlePrimaryFamily.Bio2, 0x12, 20, 40, 560, 0xA88F3851);
        CheckSequence(Ff7BattlePrimaryFamily.Bio3, 0x10, 30, 49, 780, 0x047EB795);
        CheckSequence(Ff7BattlePrimaryFamily.Bio3Area, 0x12, 25, 44, 386, 0x8D66C6E9);

        NativeSharedEffectTests.CheckMagic(0x27, (ushort?)null, 63, 15, Clock(), CheckOrigin);
        NativeSharedEffectTests.CheckMagic(0x28, (ushort?)null, 90, 20, Clock(), CheckOrigin, fixedPan: 64);
        NativeSharedEffectTests.CheckMagic(0x28, new ushort[] { 0x26 }, null, 20, Clock(), CheckBio2Sounds, step: 4);
        NativeSharedEffectTests.CheckMagic(0x29, (ushort?)null, 90, 30, Clock(), CheckOrigin);
        NativeSharedEffectTests.CheckAll(0x29, 82, 25, Clock(), CheckArea);
        NativeSharedEffectTests.CheckItem(0x27, 82, 25, Clock(), CheckArea);
    }

    private static Func<Ff7BattlePrimaryState, int?> Clock()
    {
        int? first = null;
        return primary =>
        {
            if (!primary.Slots.Any(slot => slot is Ff7BattlePrimaryBioController or Ff7BattlePrimaryBioArea) && !primary.Draws.Any(draw => draw is Ff7BattlePrimaryBioSpriteDraw))
            {
                first = null;
                return null;
            }
            first ??= primary.Tick;
            return primary.Tick - first;
        };
    }

    private static void CheckOrigin(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 0)
        {
            Check(battle.Action is { EffectRowCount: 1 } && primary.Draws.Any(draw => draw is Ff7BattlePrimaryBioSpriteDraw), "Bio did not use the single-target effect.");
        }
    }

    private static void CheckBio2Sounds(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        int rows = battle.Action?.EffectRowCount ?? 0;
        int expected = age % 4 == 0 && age / 4 < rows ? 1 : 0;
        Check(primary.PositionedSounds.Count(cue => cue is { Sound: 90, FallbackPan: 64 }) == expected, "Bio2 must play once per target at the start of its effect.");
    }

    private static void CheckArea(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 5)
        {
            Check(battle.Action is { EffectRowCount: > 1 } && primary.StageTransparency == 2047 && primary.StageGreen == 80, "Bio3 did not use the arena fade.");
            Check(primary.Draws.OfType<Ff7BattlePrimaryBioModelDraw>().Single() is { Area: true, Frame: 0 }, "Bio3 missed the first area pose.");
        }
    }

    private static void CheckSequence(Ff7BattlePrimaryFamily family, ushort mask, int contact, int final, int packets, uint seed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900)) { ActorScale = _ => 4096 };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBio(new(), mask, family, _ => default);
        int draws = 0;
        for (int tick = 0; tick <= final; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int expected = family == Ff7BattlePrimaryFamily.Bio2 && mask == 0x12
                ? tick == contact ? 2 : tick == contact + 4 ? 0x10 : 0
                : tick == contact ? mask : 0;
            Check(state.ImpactTargets == expected, $"Unexpected {family} contact at {tick}.");
            draws += state.Draws.Count;
            if (tick == 0 && mask == 0x10)
            {
                Ff7BattlePrimaryBioSpriteDraw sprite = state.Draws.OfType<Ff7BattlePrimaryBioSpriteDraw>().First();
                bool initial = family switch
                {
                    Ff7BattlePrimaryFamily.Bio => sprite is (_, 666, 0, 867, 5310, 0, false, 255),
                    Ff7BattlePrimaryFamily.Bio2 => sprite is (_, 625, -131, 424, 7382, 0, true, 255),
                    _ => sprite is (_, 878, 0, 983, 2195, 0, false, 255)
                };
                Check(initial, $"Incorrect initial {family} particle.");
            }
            if (tick == (family == Ff7BattlePrimaryFamily.Bio3 ? 40 : final - 1))
            {
                if (family is Ff7BattlePrimaryFamily.Bio2 or Ff7BattlePrimaryFamily.Bio3)
                {
                    Ff7BattlePrimaryBioGridDraw grid = state.Draws.OfType<Ff7BattlePrimaryBioGridDraw>().Single();
                    Check(grid.Third ? grid is { ScaleX: 207, ScaleY: 251, Frame: 34 } : grid is { ScaleX: 815, ScaleY: 803, Frame: 29 }, "Incorrect final poison grid scale.");
                }
            }
        }
        Check(!state.HasCallbacks && state.StageTransparency == 0 && draws == packets && random.Capture().CrtSeed == seed, $"Incorrect {family} lifetime, stage fade or random consumption, {draws} draws and seed {random.Capture().CrtSeed:X8}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
