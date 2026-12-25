using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeNeedlesTests
{
    public static void Run()
    {
        CheckSequence(0x10, 39, 804, 0x1D117334);
        CheckSequence(0x70, 47, 2412, 0xCA5D6336);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII needle effects. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        NativeSharedEffectTests.CheckItem(0x3B, 99, 8, Age, CheckItemDraws, sourcePan: true, finish: (battle, _, mask) =>
        {
            Ff7BattleActorState target = battle.Actors.Single(value => (mask & 1 << value.Actor.Slot) != 0);
            Check((target.Actor.Statuses & Ff7NativeBattleStatuses.Paralysis) != 0, "The needle item did not cause Paralysis.");
        });
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x1F, 99, 8, Age, [(750, 0x2FC), (752, 0x2FC)], sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 0x1F, 99, 8, Age, [(228, 0x34E), (256, 0x34E)], sourcePan: true, checkResult: battle => battle.Actors[0].Actor.HitPoints == 8999);
        NativeSceneEffectTests.CheckInstalled(installation, 0x1F, 99, 8, Age, [(496, 0x1E4), (992, 0x1E4)], sourcePan: true, checkResult: battle => battle.Actors[0].Actor.HitPoints == 9799);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryNeedlesController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckItemDraws(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        Check(state.Draws.OfType<Ff7BattlePrimaryNeedlesMeshDraw>().Count() == (age < 26 ? 30 : 0), "The item changed its volley size or duration.");
        if (age == 11)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryNeedlesSparkDraw>().Select(draw => draw.Frame).SequenceEqual([2, 1, 0]), "The item lost its three overlapping impacts.");
        }
    }

    private static void CheckSequence(ushort mask, int lastTick, int drawCount, uint finalSeed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(selector == 0, "Needle flight changed joint selectors.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Vector3 Point(int slot, int bone, Vector3 offset)
        {
            Check(slot >= 4 && bone == 17 && offset == Vector3.Zero, "A needle impact changed its primary target selector or local offset.");
            return Joint(slot, 0);
        }
        Ff7BattlePrimaryContext context = new(Point, _ => default, _ => 497, random.NextCrt, JointPoint: Joint, JointSelector: (slot, selector) => slot == 4 && selector == 0 ? 17 : 18)
        {
            BaseCollisionRadius = slot => slot == 4 ? 510 : 511
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleNeedles(new(), 0, mask);
        int draws = 0;
        for (int tick = 0; tick <= lastTick; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            draws += state.Draws.Count;
            int contact = tick switch
            {
                8 => 0x10,
                12 => 0x20,
                16 => 0x40,
                _ => 0
            };
            Check(state.ImpactTargets == (mask & contact), $"Needle contact changed at tick {tick}.");
            Check(state.HasCallbacks == (tick < lastTick), $"Needles retired at the wrong tick {tick}.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw is Ff7BattlePrimaryNeedlesMeshDraw or Ff7BattlePrimaryNeedlesSparkDraw { Radius: 510 }, "Needles changed the raw impact radius.");
            }
            if (mask == 0x10)
            {
                CheckFrame(state, tick);
            }
        }
        Check(draws == drawCount && random.Capture().CrtSeed == finalSeed, "Needle callback counts or random stream changed.");
    }

    private static void CheckFrame(Ff7BattlePrimaryState state, int tick)
    {
        if (tick < 26)
        {
            Ff7BattlePrimaryNeedlesMeshDraw first = (Ff7BattlePrimaryNeedlesMeshDraw)state.Draws[0];
            Check(first.Model == (tick < 18 ? 0 : 1) && first.Weight == Math.Min(255, (26 - tick) * 32), "Needles changed the opaque to additive transition.");
            if (tick == 0)
            {
                Check(first.Position == new Ff7BattleBraverPoint(-533, -200, 6160) && first.Basis.Right == new Ff7BattleBraverPoint(1181, 0, -981), $"Needles changed launch direction or model scale. {first}");
                Check(state.Draws[29] is Ff7BattlePrimaryNeedlesMeshDraw { Position: { X: -449, Y: -494, Z: 6112 } }, "Needles changed the edge of the launch distribution.");
            }
            if (tick == 8)
            {
                Check(first.Position == new Ff7BattleBraverPoint(467, -296, 7360), "Needles changed signed travel truncation.");
            }
            if (tick == 9)
            {
                Check(first.Position == new Ff7BattleBraverPoint(592, -497, 7450) && first.Basis.Up == new Ff7BattleBraverPoint(-608, -79, 1407), $"Needles changed scatter velocity or tumble. {first}");
                Check(state.Draws[30] is Ff7BattlePrimaryNeedlesSparkDraw { Frame: 0, Position: { X: 976, Y: -471, Z: 7268 } }, "Needles changed the first impact.");
            }
            if (tick == 25)
            {
                Check(state.Draws[29] is Ff7BattlePrimaryNeedlesMeshDraw { Position: { X: 1503, Y: 22, Z: 8689 }, Basis.Right.X: 506, Weight: 32 }, $"Needles changed gravity, spin or final fade. {state.Draws[29]}");
            }
        }
        else
        {
            Check(state.Draws.Count == 0, "Needles must wait without drawing after the final fade.");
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
