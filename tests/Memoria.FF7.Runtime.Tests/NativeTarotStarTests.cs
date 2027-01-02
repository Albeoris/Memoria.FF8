using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeTarotStarTests
{
    public static void Run()
    {
        CheckSequence(0x35, true);
        CheckSequence(0x34, false);
        CheckSequence(0x34, true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Hidden One and Star. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x35, null, 145, Age, [(882, 0x1F8), (904, 0x1F8), (905, 0x1F8), (906, 0x1F8)], checkResult: battle => battle.Actors[0].Actor.HitPoints == 9087, restoreWhen: InFlight);
        NativeSceneEffectTests.CheckInstalled(installation, 0x35, null, 145, Age, [(877, 0x1F8), (883, 0x1F8)], checkResult: battle => battle.LastHit is { Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999, restoreWhen: InFlight);
        NativeSceneEffectTests.CheckInstalled(installation, 0x34, null, -1, Age, [(877, 0x1F7), (882, 0x1F7), (883, 0x1F7), (904, 0x1F7), (905, 0x1F7), (906, 0x1F7)], checkResult: battle => !battle.ActorModelOutput(0).Visible && battle.Actors[0].Actor is { HitPoints: 0, Statuses: 1 } && battle.Capture().WithdrawnMask.GetValueOrDefault() == 0, restoreWhen: InFlight);
    }

    private static bool InFlight(Ff7BattleSession battle)
    {
        return battle.PrimaryEffects is { } primary && Age(primary) == 119;
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        if (state.Slots.OfType<Ff7BattlePrimaryCardOutcome>().SingleOrDefault() is { } outcome)
        {
            return outcome.Age - 1;
        }
        return state.Slots.OfType<Ff7BattlePrimaryRemoveFloor>().SingleOrDefault()?.Age + 89;
    }

    private static void CheckSequence(byte selector, bool hit)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        SceneCameraPlacement camera = new(new(150, -2900, -1800), Vector3.Zero);
        static Vector3 Joint(int slot, int selector) => slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        Ff7BattlePrimaryContext context = new((slot, bone, _) => Joint(slot, bone), _ => new(0, 512, 0), _ => 510, random.NextCrt, _ => 4, Joint, ActorModel: _ => new(ScaleOverride: true))
        {
            TargetMaskCenter = _ => new(500, 0, 7400),
            ActorRoot = _ => new(1900, -350, -2000),
            ActorScale = _ => 4096,
            ScriptCamera = () => camera,
            PointPan = _ => 64
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleCard(new(), 0, 0x10, selector, hitMask: hit ? (ushort)0x10 : (ushort)0);
        bool star = selector == 0x35;
        int contact = star ? 145 : hit ? -1 : 110;
        int final = star ? 152 : 161;
        int[] counts = new int[23];
        int writes = 0;
        for (int tick = 0; tick <= final; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < final) && state.ImpactTargets == (tick == contact ? 0x10 : 0), $"Card {selector:X} changed contact or release at {tick}. Live={state.HasCallbacks}, impact={state.ImpactTargets}.");
            if (tick == 90)
            {
                Check(state.PositionedSounds.Single().Sound == (star ? 473 : 79), "Card lost the final sound.");
            }
            if (tick == 119)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattleActorModelWrite write in state.ActorWrites)
            {
                writes++;
                Check(!star && hit && write.Target == 4 && tick is >= 110 and <= 140, "Hidden One moved a missed target.");
                if (tick == 140)
                {
                    Check(write is { ActorScale: 4096, WorldX: 1900, WorldY: -350, WorldZ: -2000, Modifiers.Visible: false }, "Hidden One failed to restore the recipient before hiding it.");
                }
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryRemoveDraw remove:
                        Check(remove.HiddenOne && !star, "Hidden One used the other spell's resources.");
                        counts[(int)remove.Layer]++;
                        if (tick == 110 && remove.Layer == Ff7BattleRemoveLayer.Floor)
                        {
                            Check(remove.Scale == 734 * 4096 / 560, "Hidden One ignored the target radius.");
                        }
                        break;
                    case Ff7BattlePrimaryTarotStarSpriteDraw ray:
                        if (++counts[ray.Resource] == 1 && ray.Resource == 1)
                        {
                            Check(tick == 96 && ray.Basis is { Right: { X: 3862, Y: -6862, Z: -2244 }, Up: { X: 3919, Y: 1505, Z: 2144 } }, $"Star changed its native aiming matrix. {ray.Basis}");
                        }
                        break;
                    case Ff7BattlePrimaryTarotStarModelDraw model:
                        if (++counts[model.Model] == 1 && model.Model == 3)
                        {
                            Check(tick == 118 && model.Position == new Ff7BattleBraverPoint(347, 0, 7461), $"Star changed the first blast. {tick} {model.Position}");
                        }
                        break;
                }
            }
        }
        Check(writes == (!star && hit ? 31 : 0), "Hidden One changed its shrink duration.");
        if (star)
        {
            Check(counts.SequenceEqual([0, 245, 245, 143, 55, 25, 12, 63, 26, 13, 25, 55, 6, 6, 6, 6, 6, 5, 5, 5, 5, 5, 160]), $"Star changed its callback counts. {string.Join(',', counts)}");
        }
        else
        {
            Check(counts[0] == 70 && counts[1] == 70 && counts[2] == 2880 && counts[3] == 60, "Hidden One changed the number of floor, particle or vortex draws.");
        }
        Check(random.Capture().CrtSeed == (star ? 0x282D7023 : 0x8871F849) && state.StageTransparency == 0, "Card changed the random stream or lighting.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
