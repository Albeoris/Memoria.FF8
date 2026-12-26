using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeCardTests
{
    public static void Run()
    {
        CheckSequence(0x2E, 227, 91, 97);
        CheckSequence(0x2F, 6, 119, 128);
        CheckSequence(0x32, 0, 126, 141);
        CheckSequence(0x33, 8, 119, 128);
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(path);
        foreach (int source in new[] { 4, 5 })
        {
            NativeSceneEffectTests.CheckInstalled(installation, 0x2E, null, 91, Age, [(100, 0x153)], sourceSlot: source);
            NativeSceneEffectTests.CheckInstalled(installation, 0x2F, null, 119, Age, [(100, 0x154)], sourceSlot: source, prepare: Wound, checkResult: Healed);
            NativeSceneEffectTests.CheckInstalled(installation, 0x32, null, 126, Age, [(100, 0x157)], sourceSlot: source, checkResult: battle => battle.LastHit is { AttackId: 0x157 });
        }
        NativeSceneEffectTests.CheckInstalled(installation, 0x33, null, 119, Age, [(877, 0x1F6), (882, 0x1F6), (883, 0x1F6), (904, 0x1F6), (905, 0x1F6)], prepare: Wound, checkResult: Healed);
    }

    private static void Wound(Ff7BattleSnapshot initial)
    {
        initial.Actors[0] = initial.Actors[0] with { Actor = initial.Actors[0].Actor with { HitPoints = 1 } };
    }

    private static bool Healed(Ff7BattleSession battle) => battle.Actors[0].Actor.HitPoints > 1;

    private static int? Age(Ff7BattlePrimaryState state)
    {
        if (state.Slots.OfType<Ff7BattlePrimaryCardOutcome>().SingleOrDefault() is { } outcome)
        {
            return outcome.Age - 1;
        }
        if (state.Slots.OfType<Ff7BattlePrimaryCureController>().SingleOrDefault() is { } cure)
        {
            return 89 + cure.Age;
        }
        if (state.Slots.OfType<Ff7BattlePrimaryDeathSentenceController>().SingleOrDefault() is { } death)
        {
            return 89 + death.Age;
        }
        return state.ImpactTargets != 0 && state.Draws.Any(draw => draw is Ff7BattlePrimaryCureDraw) ? 119 : null;
    }

    private static void CheckSequence(byte selector, int finalSound, int contact, int release)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        SceneCameraPlacement camera = new(new(150, -1100, -6500), new(0, -620, 0));
        static Vector3 Joint(int slot, int bone) => new(125 + slot * 250, -700, 900);
        Ff7BattlePrimaryContext context = new((slot, bone, _) => Joint(slot, bone), _ => new(0, 1024, 0), _ => 126, random.NextCrt, _ => 4, Joint)
        {
            TargetMaskCenter = _ => Joint(4, 0),
            ActorRoot = _ => Vector3.Zero,
            ScriptCamera = () => camera,
            PointPan = _ => 64
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleCard(new(), 0, 0x10, selector);
        int cards = 0;
        int particles = 0;
        int actors = 0;
        for (int tick = 0; tick <= release; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < release) && state.ImpactTargets == (tick == contact ? 0x10 : 0), $"Card {selector:X} changed contact or release at {tick}.");
            int sound = tick switch
            {
                2 => 469,
                24 => 470,
                72 => 471,
                82 => 472,
                90 => finalSound,
                107 when selector == 0x32 => 420,
                _ => 0
            };
            Check((state.PositionedSounds.SingleOrDefault()?.Sound ?? 0) == sound, $"Card sound at {tick}.");
            int mark = tick == 82 ? 0x18 : selector == 0x2E && tick == 90 ? 0x115 : 0;
            Check((state.Hitmarks.SingleOrDefault()?.Style ?? 0) == mark, $"Card hitmark at {tick}.");
            if (tick is 9 or 42 or 72 or 94)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryDeathSentenceDraw actor)
                {
                    Check(tick is >= 92 and <= 122 or >= 124 and <= 138 && actor.ScriptAge == tick - 92, $"Joker actor at {tick}.");
                    actors++;
                    continue;
                }
                if (draw is Ff7BattlePrimaryCureDraw cure)
                {
                    if (particles == 0)
                    {
                        Check(cure.Particle is { X: 1342, Y: -616, Z: 650, Scale: 6881 }, $"First card particle {cure}.");
                    }
                    if (particles++ == 1)
                    {
                        Check(cure.Particle is { X: 1353, Y: -592, Z: 1112, Scale: 8080 } && cure.Particle.Clut(cure.Kind) == (selector == 0x2F ? 0x7807 : 0x7947), $"Card healing origin {cure}.");
                    }
                    continue;
                }
                Ff7BattlePrimaryCardModelDraw card = (Ff7BattlePrimaryCardModelDraw)draw;
                cards++;
                Check(card.Selector == selector, "Card model changed during flight.");
                bool match = (tick, card.Phase) switch
                {
                    (2, _) => card.Position == new Ff7BattleBraverPoint(125, 0, 900),
                    (3, _) => card.Position == new Ff7BattleBraverPoint(-55, -18, 900) && card.Basis.Up.X == 1598,
                    (20, _) => card.Position == new Ff7BattleBraverPoint(-799, -7513, 900),
                    (24, _) => card.Position.Y == -306,
                    (48, _) => card.Position.Y == -36 && card.Basis.Right.X == 3551,
                    (72, Ff7BattleCardPhase.Reveal) => card.Position.Y == 543 && card.Basis.Right.X == -4095,
                    (72, Ff7BattleCardPhase.Flight) => card.Position == new Ff7BattleBraverPoint(150, -700, -6500) && card.Basis.Right.X == 9746,
                    (82, _) => card.Position == new Ff7BattleBraverPoint(1196, -700, 1676),
                    (92, _) => card.Position == new Ff7BattleBraverPoint(3048, -700, 16623) && card.Weight == 0,
                    _ => true
                };
                Check(match, $"Card at {tick} differed {card}.");
            }
        }
        bool healing = selector is 0x2F or 0x33;
        Check(cards == 89 && actors == (selector == 0x32 ? 46 : 0) && particles == (healing ? 540 : 0) && random.Capture().CrtSeed == (healing ? 0x4325149Du : 1u), "Card changed the packet or RNG count.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
