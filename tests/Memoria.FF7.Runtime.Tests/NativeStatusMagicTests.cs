using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeStatusMagicTests
{
    public static void Run()
    {
        Sleepel();
        Silence();
        Berserk();
        Group(Ff7BattlePrimaryEffects.ScheduleSleepel, 0x70, 38, 1, 58, 1134, 0x0A41932F);
        Group(Ff7BattlePrimaryEffects.ScheduleSilence, 0x70, 20, 1, 31, 87, 1);
        Group(Ff7BattlePrimaryEffects.ScheduleBerserk, 0x70, 0, 0, 21, 1125, 0xDCFD7FA9);
        Group(Ff7BattlePrimaryEffects.ScheduleBerserk, 0xF0, 0, 8, 45, 1500, 0x542236E1);
        NativeSharedEffectTests.CheckMagic(0x0B, 0x1A, 73, 38, Age<Ff7BattlePrimarySleepelMesh>, CheckInstalled, step: 1, finish: (battle, initial, targets) => CheckStatus(battle, initial, targets, Ff7NativeBattleActionResolver.Sleep));
        NativeSharedEffectTests.CheckMagic(0x0D, 0x1B, 84, 20, Age<Ff7BattlePrimarySilenceMesh>, CheckInstalled, step: 1, finish: (battle, initial, targets) => CheckStatus(battle, initial, targets, Ff7NativeBattleStatuses.Silence));
        NativeSharedEffectTests.CheckMagic(0x0E, 0x1C, 66, 0, Age<Ff7BattlePrimaryBerserkMesh>, CheckInstalled, finish: (battle, initial, targets) => CheckStatus(battle, initial, targets, Ff7NativeBattleStatuses.Berserk), perTargetSound: true);
    }

    private static Ff7BattlePrimaryContext Context(Ff7BattleRng random)
    {
        Vector3 Joint(int slot, int selector)
        {
            Check(slot >= 4 && selector == 0, "The target must use its first joint selector.");
            return new(500, -300, 7400);
        }
        return new((_, _, _) => throw new InvalidOperationException(), _ => new(0, 512, 0), _ => 497, random.NextCrt, JointPoint: Joint)
        {
            BaseCollisionRadius = _ => 510,
            ShadowScale = _ => (4000, 4000),
            ActorRoot = slot => new(slot * 100, -5, 7200)
        };
    }

    private static void Sleepel()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = Context(random);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSleepel(new(), 0x10);
        int draws = 0;
        for (int tick = 0; tick <= 56; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            draws += state.Draws.Count;
            Check(state.ImpactTargets == (tick == 38 ? 0x10 : 0), "Sleepel contacted outside age 38.");
            if (tick == 9)
            {
                Check(state.Draws.Count == 3 && state.Draws[0] is Ff7BattlePrimaryStatusMeshDraw { Position: { X: -226, Y: -348, Z: 7100 }, Basis.Right.X: -1039 }, "Sleepel changed its orbit before emission.");
                Check(state.Draws[1] is Ff7BattlePrimarySleepelParticleDraw { Frame: 0, Scale: 8000, Position: { X: 31, Y: -553, Z: 7104 } }, "Sleepel changed its particle radius, scale or CRT ordering.");
            }
            if (tick == 38)
            {
                Check(state.Draws.Single() is Ff7BattlePrimaryStatusMeshDraw { Position: { X: 478, Y: -986, Z: 7422 }, Basis.Right.X: 7037, Weight: 255 }, "Sleepel lost its decelerating spin at contact.");
            }
            if (tick == 55)
            {
                Check(state.Draws.Single() is Ff7BattlePrimaryStatusMeshDraw { Position.Y: -1734, Basis.Up.Y: -12962, Weight: 18 }, "Sleepel lost its last mesh after the accelerated ascent.");
            }
        }
        Check(!state.HasCallbacks && draws == 378 && random.Capture().CrtSeed == 0x75EF34AB, "Sleepel changed its seven-frame particles, draw count or CRT stream.");
    }

    private static void Silence()
    {
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSilence(new(), 0x10);
        Ff7BattlePrimaryContext context = Context(new(new byte[3988], new(new byte[8])));
        for (int tick = 0; tick <= 28; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Ff7BattlePrimaryStatusMeshDraw mesh = (Ff7BattlePrimaryStatusMeshDraw)state.Draws.Single();
            Check(mesh.Model == (tick < 12 ? 0 : 1), "Silence must switch descriptors at age 12.");
            Check(state.ImpactTargets == (tick == 20 ? 0x10 : 0), "Silence contacted outside age 20.");
            if (tick == 1)
            {
                Check(mesh.Position == new Ff7BattleBraverPoint(-18, -300, 6882) && mesh.Basis.Right == new Ff7BattleBraverPoint(751, 1062, -751), "Silence changed the order of its roll and target yaw.");
            }
            if (tick == 20)
            {
                Check(mesh.Position == new Ff7BattleBraverPoint(236, -300, 7136) && mesh.Basis.Up.Y == 12024 && mesh.Weight == 128, "Silence changed its travel or fade at contact.");
            }
        }
        Check(state.Slots.OfType<Ff7BattlePrimaryResourceRelease>().Count() == 1, "Silence must retain the resource release through the last mesh pass.");
    }

    private static void Berserk()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = Context(random);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBerserk(new(), 0x10);
        int draws = 0;
        for (int tick = 0; tick <= 21; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            draws += state.Draws.Count;
            Check(state.Draws[0] is Ff7BattlePrimaryStatusMeshDraw mesh && mesh.Position.Y == 0 && mesh.UvOffset == (tick & 1) * 128, "Berserk lost the ground layer or animated texture offset.");
            if (tick == 0)
            {
                Check(state.Draws[1] is Ff7BattlePrimaryBerserkSpriteDraw { Smoke: false, Y: -300, Radius: 510 }, "Berserk must position the lightning at the joint with a radial depth shift.");
                Check(state.Draws[2] is Ff7BattlePrimaryBerserkSpriteDraw { Smoke: true, X: 515, Y: 0, Z: 7649 }, "Berserk changed the smoke ring's first point.");
            }
            if (tick == 20)
            {
                Check(state.Draws[^1] is Ff7BattlePrimaryBerserkSpriteDraw { Frame: 13, X: 766, Y: -624, Z: 8527 }, "Berserk changed the smoke velocity or lifetime.");
            }
            if (tick == 21)
            {
                Check(state.Draws.Single() is Ff7BattlePrimaryStatusMeshDraw { Basis.Right.X: -3460, Weight: 26 }, "Berserk changed the last mesh fade.");
            }
        }
        Check(!state.HasCallbacks && draws == 375 && random.Capture().CrtSeed == 0x00994439, "Berserk changed its draw count, callback lifetime or CRT stream.");
    }

    private static void Group(Func<Ff7BattlePrimaryState, ushort, int, Ff7BattlePrimaryState> schedule, ushort targets, int impact, int step, int last, int drawCount, uint seed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = Context(random);
        Ff7BattlePrimaryState state = schedule(new(), targets, 7);
        int draws = 0;
        ushort remaining = targets;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            ushort expected = tick != impact ? (ushort)0 : step == 0 ? remaining : (ushort)(remaining & -remaining);
            Check(state.ImpactTargets == expected && state.HasCallbacks == (tick < last), "Status magic changed the target order or completion pass.");
            if (expected != 0)
            {
                remaining &= (ushort)~expected;
                impact += step;
            }
            if (schedule == Ff7BattlePrimaryEffects.ScheduleBerserk)
            {
                Check(state.PositionedSounds.Count == BitOperations.PopCount(expected), "Berserk must play one cue per target at contact.");
                foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
                {
                    int slot = BitOperations.TrailingZeroCount(expected);
                    Check(sound.Sound == 66 && sound.Point == new Ff7BattleBraverPoint((short)(slot * 100), -5, 7200), "Berserk must project each actor's root in target order.");
                    expected &= (ushort)~(1 << slot);
                }
            }
            Check(state.Draws.All(draw => draw.Owner == 7), "A status effect child lost its owner.");
            draws += state.Draws.Count;
            if (tick == 13)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(remaining == 0 && draws == drawCount && random.Capture().CrtSeed == seed, "A multi-target effect changed draw count, CRT order or target coverage.");
    }

    private static int? Age<T>(Ff7BattlePrimaryState state) where T : Ff7BattlePrimaryCallback
    {
        return state.Slots.OfType<T>().Max(callback => (int?)callback.Age) - 1;
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 0)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryStatusMeshDraw>().Any(), "Status magic lost its first mesh.");
        }
    }

    private static void CheckStatus(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets, uint status)
    {
        bool applied = false;
        for (int i = 0; i < initial.Actors.Length; i++)
        {
            Ff7BattleAiActor actor = initial.Actors[i].Actor;
            if ((targets & 1 << actor.Slot) != 0)
            {
                applied |= (battle.Actors[i].Actor.Statuses & status) != 0;
                Check(actor.HitPoints == battle.Actors[i].Actor.HitPoints, "Status magic unexpectedly changed hit points.");
            }
        }
        Check(applied, $"Status magic did not apply {status:X} to any selected actor.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
