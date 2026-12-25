using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeNapalmTests
{
    public static void Run()
    {
        CheckSequence(napalm: true);
        CheckSequence(napalm: false);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Napalm effects. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        NativeSharedEffectTests.CheckItem(0x37, null, 40, Age, CheckItem, finish: (battle, initial, targets) =>
        {
            int target = BitOperations.TrailingZeroCount(targets);
            uint before = initial.Actors.Single(value => value.Actor.Slot == target).Actor.HitPoints;
            Check(battle.Actors.Single(value => value.Actor.Slot == target).Actor.HitPoints < before, "8inch Cannon did not damage its target.");
        });
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x6B, null, 40, Age, [(836, 0x319), (837, 0x319), (838, 0x319), (839, 0x319)], sourceSlot: 7, checkResult: battle => battle.LastHit is { Source: 7, Target: 0, AttackId: 0x319, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryNapalmController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckItem(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 0)
        {
            Check(state.PositionedSounds.Single() is { Sound: 130, Actor: 0 }, "8inch Cannon lost the source sound.");
        }
        if (age == 20)
        {
            Check(state.PositionedSounds.Single() is { Sound: 374, Actor: >= 4 }, "8inch Cannon lost the blast sound.");
        }
        if (age == 30)
        {
            Check(battle.SecondaryEffects!.WaveSparks.Count(draw => draw.Napalm) == 32, "8inch Cannon lost overlapping secondary smoke.");
        }
    }

    private static void CheckSequence(bool napalm)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 9 || slot == 4 && selector == 0, "The explosion changed its actor joints.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 490, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState primary = napalm ? Ff7BattlePrimaryEffects.ScheduleNapalm(new(), 0, 0x10, 5) : Ff7BattlePrimaryEffects.ScheduleWave(new(), 0, 0x10, 5);
        Ff7BattleSecondaryState secondary = new();
        int sparks = 0;
        int fragments = 0;
        int rings = 0;
        int packets = 0;
        int blast = napalm ? 20 : 10;
        for (int tick = 0; tick <= 54; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.Draws.All(draw => draw.Owner == 5), "An explosion lost draw ownership.");
            Check(primary.ImpactTargets == (tick == (napalm ? 40 : 35) ? 0x10 : 0), "An explosion changed impact timing.");
            Check(primary.CameraFocusYDelta == (tick >= blast && tick < blast + 30 ? ((tick & 1) << 4) - 8 : 0), "An explosion changed camera shake.");
            if (tick == blast)
            {
                Check(primary.PositionedSounds.Single() is { Sound: 374, Actor: 4, FallbackPan: 64 }, "An explosion used the wrong sound owner.");
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (napalm)
            {
                Check(primary.HasCallbacks == (tick < 54), "Napalm changed its release timing.");
                Check(primary.WaveSparks.Count == 0, "Napalm used the Wave resource bank.");
                CheckNapalm(primary, tick);
                secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
                fragments += primary.Draws.OfType<Ff7BattlePrimaryNapalmSpriteDraw>().Count(draw => draw.Resource == 12);
                rings += primary.Draws.OfType<Ff7BattlePrimaryNapalmMeshDraw>().Count(draw => draw.Model == 6);
            }
            else
            {
                Check(primary.SecondaryCallbacks.Count == 0, "Wave used the Napalm resource bank.");
                foreach (Ff7BattleBraverPoint point in primary.WaveSparks)
                {
                    secondary = Ff7BattleSecondaryEffects.ScheduleWaveSpark(secondary, point);
                }
                fragments += primary.Draws.OfType<Ff7BattlePrimaryWaveSpriteDraw>().Count(draw => draw.Resource is 11 or 12);
                rings += primary.Draws.OfType<Ff7BattlePrimaryWaveMeshDraw>().Count(draw => draw.Model == 6);
            }
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            Check(secondary.WaveSparks.All(draw => draw.Napalm == napalm && draw.Frame is >= 0 and <= 7), "The shared secondary effect lost its frame or texture bank.");
            sparks += secondary.WaveSparks.Count;
            packets += primary.Draws.Count;
        }
        Check(fragments == 600 && rings == 15 && sparks == (napalm ? 704 : 1056), $"Explosion packets changed. Fragments {fragments}, rings {rings}, secondary sprites {sparks}.");
        if (napalm)
        {
            Check(packets == 1805 && random.Capture().CrtSeed == 0xACF7D0DB, $"Napalm changed its packet count ({packets}) or random stream.");
        }
    }

    private static void CheckNapalm(Ff7BattlePrimaryState state, int age)
    {
        IEnumerable<Ff7BattlePrimaryNapalmSpriteDraw> sprites = state.Draws.OfType<Ff7BattlePrimaryNapalmSpriteDraw>();
        if (age == 1)
        {
            Check(sprites.First() is { Position: { X: -421, Y: -267, Z: 6205 }, Frame: 1, Scale: 6144, Resource: 8 }, "Napalm changed its first cloud.");
        }
        if (age == 5)
        {
            Check(sprites.First(draw => draw.Resource == 9).Position == new Ff7BattleBraverPoint(-466, -253, 6345), "Napalm changed the initial trail offset.");
        }
        if (age == 10)
        {
            Ff7BattleSearchScopeBasis basis = state.Draws.OfType<Ff7BattlePrimaryNapalmMeshDraw>().Single().Basis;
            Check(basis == new Ff7BattleSearchScopeBasis(new(0, 4096, 0), new(-2617, 0, -3150), new(-3150, 0, 2617)), $"Napalm changed its flight basis. {basis}");
            Check(sprites.Last(draw => draw.Resource == 11) is { Frame: 5, Position: { X: -1072, Y: -200, Z: 5518 } }, "Napalm changed its exhaust spacing.");
        }
        if (age == 30)
        {
            Check(state.SecondaryCallbacks.OfType<Ff7BattleWaveSpark>().First().Position == new Ff7BattleBraverPoint(-74, -150, 6842), "Napalm changed the secondary emission order.");
        }
        if (age == 49)
        {
            Check(sprites.First() is { Resource: 12, Position: { X: 152, Y: -420, Z: 4703 }, Brightness: 32, Frame: 3 }, "Napalm changed its fragment bounce, fade or frame.");
            Check(state.Draws.OfType<Ff7BattlePrimaryNapalmMeshDraw>().First() is { Model: 2, Alpha: 64 }, "Napalm changed the closing dome.");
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
