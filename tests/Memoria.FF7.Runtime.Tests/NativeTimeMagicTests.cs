using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeTimeMagicTests
{
    private static readonly SceneCameraPlacement Camera = new(new(0, 0, -5000), Vector3.Zero);
    private static readonly Ff7BattlePrimaryContext Context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, () => throw new InvalidOperationException(), JointPoint: (slot, joint) => joint == 0 ? new(slot * 100, -500, 300) : throw new InvalidOperationException())
    {
        TargetMaskCenter = _ => new(350, 0, -650),
        BaseCollisionRadius = _ => 744,
        CurrentCamera = () => Camera,
        ScriptCamera = () => Camera
    };

    public static void Run()
    {
        Haste();
        Slow();
        Stop();
        NativeSharedEffectTests.CheckMagic(0x13, 0x11, 83, 20, state => state.Draws.OfType<Ff7BattlePrimaryTimeMagicDraw>().FirstOrDefault()?.Frame, CheckHaste, finish: CheckHasteApplied);
        NativeSharedEffectTests.CheckMagic(0x14, 0x19, 65, 45, state => state.Slots.OfType<Ff7BattlePrimarySlowController>().SingleOrDefault()?.Age - 1, CheckSlow);
        NativeSharedEffectTests.CheckMagic(0x15, 0x17, 87, 25, state => state.Slots.OfType<Ff7BattlePrimaryStopPart>().FirstOrDefault()?.Age - 1, CheckStop, step: 1);
    }

    private static void Haste()
    {
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleHaste(new(), 1, owner: 9);
        for (int tick = 0; tick <= 42; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, Context);
            Check(state.HasOwner(9) == (tick < 42) && state.ImpactTargets == (tick == 20 ? 1 : 0), $"Incorrect Haste owner or contact at {tick}.");
            Check(state.Draws.Count == (tick < 42 ? 8 : 0), $"Incorrect Haste clock count at {tick}.");
            if (tick == 0)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryTimeMagicDraw { Model: Ff7BattleTimeMagicModel.HasteClock, Position: { X: 968, Y: -500, Z: 300 }, Basis.Up.Y: 1024 }, "Haste must start at the selected joint plus the unscaled radius and offset.");
            }
            if (tick == 20)
            {
                Check(state.Slots.OfType<Ff7BattlePrimaryHasteClock>().Select(clock => clock.Direction).SequenceEqual([2, 1, 4, 3]), "Incorrect Haste departure sectors.");
            }
            if (tick == 21)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryTimeMagicDraw { Position: { X: 38, Y: -439, Z: 881 }, Basis.Right: { X: -6025, Y: -117, Z: 1192 } }, "Haste lost the signed orbit and camera-relative departure.");
            }
        }
        Ff7BattlePrimaryContext diagonal = Context with { ScriptCamera = () => new(new(-5000, 0, -5000), Vector3.Zero) };
        state = Ff7BattlePrimaryEffects.ScheduleHaste(new(), 0x30);
        for (int tick = 0; tick <= 22; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, diagonal);
            Ff7BattlePrimaryHasteClock first = state.Slots.OfType<Ff7BattlePrimaryHasteClock>().First();
            Check(first.Origin == new Ff7BattleBraverPoint(350, -896, -650) && first.Radius == 1344, "Group Haste must orbit one center.");
            Check(state.ImpactTargets == (tick == 20 ? 0x30 : 0), "Holding Haste clocks must not repeat contact.");
            if (tick >= 20)
            {
                Check(first.Age == (tick == 22 ? 21 : 20), "Haste must keep turning until a camera exit sector is reached.");
            }
        }
    }

    private static void Slow()
    {
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSlow(new(), 0x30, Vector3.Zero, Camera, owner: 8);
        for (int tick = 0; tick <= 60; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, Context);
            Check(state.ImpactTargets == (tick == 45 ? 0x30 : 0) && state.HasOwner(8) == (tick < 60), $"Incorrect Slow contact or retirement at {tick}.");
            if (tick == 60)
            {
                Check(state.Draws.Count == 0, "Slow must retire before emitting another model.");
                break;
            }
            Check(state.Draws.Count == 2 && state.Draws[1] is Ff7BattlePrimaryTimeMagicDraw { Model: Ff7BattleTimeMagicModel.SlowHand }, "The Slow hand must follow the deformed clock.");
            Ff7BattlePrimaryTimeMagicDraw clock = (Ff7BattlePrimaryTimeMagicDraw)state.Draws[0];
            int travelled = Math.Min(30, tick + 1);
            Check(clock.Position == new Ff7BattleBraverPoint((short)(-2000 + 66 * travelled), -1000, (short)(-5000 + 166 * travelled)), "Slow lost the native integer motion remainder.");
            Check(clock.Additive == (tick >= 45) && clock.Weight == 255 - Math.Max(0, tick - 45) * 256 / 15, "Incorrect Slow material or fade.");
            if (tick == 39)
            {
                Check(clock.Basis.Right == new Ff7BattleBraverPoint(4049, 0, -615), "Slow did not turn the clock toward the camera.");
            }
            if (tick == 45)
            {
                Check(clock.Basis == new Ff7BattleSearchScopeBasis(new(4008, 0, -842), new(327, 3774, 1556), new(776, -1590, 3693)), "Slow must rotate in the native YXZ order before the additive draw.");
            }
        }
    }

    private static void Stop()
    {
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleStop(new(), 0x50, owner: 7);
        int draws = 0;
        for (int tick = 0; tick <= 37; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, Context);
            Check(state.HasOwner(7) == (tick < 37) && state.ImpactTargets == (tick == 25 ? 0x10 : tick == 26 ? 0x40 : 0), $"Incorrect Stop stagger or retirement at {tick}.");
            draws += state.Draws.Count;
            if (tick == 4)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryTimeMagicDraw { Model: Ff7BattleTimeMagicModel.StopFace, Position: { X: 400, Y: -500, Z: -700 }, Basis.Right.X: 4096 }, "Stop lost its actor orientation or growth.");
            }
            if (tick == 19)
            {
                Ff7BattlePrimaryTimeMagicDraw[] hands = state.Draws.Cast<Ff7BattlePrimaryTimeMagicDraw>().Where(draw => draw.Model == Ff7BattleTimeMagicModel.StopHand).ToArray();
                Check(hands.Take(5).Select(hand => (int)hand.Weight).SequenceEqual([255, 127, 63, 47, 31]), "Stop hand and trail weights must use the native order.");
                Check(hands[1].Basis.Right == new Ff7BattleBraverPoint(-2546, -6149, 0), "Stop must grow and rotate each trail copy before drawing it.");
            }
            if (tick == 35)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryTimeMagicDraw>().First(draw => draw.Model == Ff7BattleTimeMagicModel.StopHand) is { Position.Z: -704, Basis.Forward.Z: 6 }, "Stop must preserve the hand's final integer remainders.");
            }
        }
        Check(draws == 416, "Stop must submit the face, two rings and both hands with their bounded trails.");
    }

    private static void CheckHaste(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 10)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryTimeMagicDraw>().Count(draw => draw.Model == Ff7BattleTimeMagicModel.HasteClock) == 4, "Missing Haste clocks.");
        }
    }

    private static void CheckHasteApplied(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Check(battle.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0).All(actor => (actor.Actor.Statuses & Ff7NativeBattleStatuses.Haste) != 0), "Haste did not apply to the selected targets.");
    }

    private static void CheckSlow(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 45)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryTimeMagicDraw>().Count(draw => draw.Additive) == 2, "Slow must switch to the additive clock and hand on contact.");
        }
    }

    private static void CheckStop(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 20)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryTimeMagicDraw>().Any(draw => draw.Model == Ff7BattleTimeMagicModel.StopHand && draw.Weight < 255), "Stop did not emit its rotating hand trail.");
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
