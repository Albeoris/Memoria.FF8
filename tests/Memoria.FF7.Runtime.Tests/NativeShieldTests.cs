using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeShieldTests
{
    public static void Run()
    {
        VerifyTimeline();
        VerifyGeometry();
        NativeSharedEffectTests.CheckMagic(0x35, (ushort?)null, 365, 32, Age, CheckFrame, finish: CheckStatus);
    }

    private static void VerifyTimeline()
    {
        int random = 0;
        int joints = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            BaseCollisionRadius = _ => 313,
            JointPoint = (target, joint) =>
            {
                Check(target == 4 && joint == 0, "Shield must sample the first marked actor's effect joint.");
                joints++;
                return new(425, -825, -721);
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleShield(new(), 0x50, owner: 9);
        state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        int[] counts = new int[3];
        for (int tick = 0; tick <= 45; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(9) == (tick < 45) && state.ImpactTargets == (tick == 32 ? 0x10 : 0), $"Shield changed impact or release on pass {tick}.");
            Check(joints == 1 && random == (tick < 15 ? 256 : 259), $"Shield changed point or CRT sampling at {tick}.");
            Ff7BattlePrimaryDispelDraw? flash = state.Draws.OfType<Ff7BattlePrimaryDispelDraw>().SingleOrDefault();
            int flashLevel = tick switch
            {
                14 or 15 => 255,
                16 => 170,
                17 => 85,
                _ => 0
            };
            Check((flash?.Weight ?? 0) == flashLevel, $"Shield changed its flash at {tick}.");
            foreach (Ff7BattlePrimaryShieldDraw draw in state.Draws.OfType<Ff7BattlePrimaryShieldDraw>())
            {
                counts[(int)draw.Part]++;
                Check(draw.Position == new Ff7BattleBraverPoint(425, -825, -721), "Shield moved away from its initial joint.");
                if (draw.Part == Ff7BattleShieldPart.Fragments)
                {
                    Check(draw.Distances.Length == 256 && draw.Distances[0] == 1097 && draw.Distances[^1] == 1832, "Shield lost its per-face CRT distances.");
                    Check(draw.Frame == tick - 1 && draw.Weight == (tick < 9 ? (tick - 1) * 30 : 255), "Shield changed the incoming face fade.");
                }
                if (draw.Part == Ff7BattleShieldPart.Shell)
                {
                    Check(draw.Basis.Right.X == 2461 && draw.Basis.Up.Y == 2461 && draw.Basis.Forward.Z == 2461, "Shield shell ignored its base radius.");
                }
                if (draw.Part == Ff7BattleShieldPart.Spin && tick == 19)
                {
                    Check(draw.Basis.Right == new Ff7BattleBraverPoint(10728, 3674, 33) && draw.Basis.Up == new Ff7BattleBraverPoint(-3544, 10315, 3101) && draw.Basis.Forward == new Ff7BattleBraverPoint(972, -2946, 10908), $"Shield changed its rotating basis {draw.Basis}.");
                }
            }
            if (tick == 6)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(counts.SequenceEqual([12, 3, 25]), "Shield lost a mesh pass.");
    }

    private static void VerifyGeometry()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }
        Ff7BattleShieldResources resources = Ff7PcExecutableData.LoadBattleShield(Ff7Installation.Discover(root));
        Check(resources.Mesh.Faces.Length == 256 && resources.Mesh.Clut == 0x3FF0, "Shield changed its geometry or palette.");
        Check(resources.Normals[0].Offset(1097, 0) == new Vector3(753, -257, -754), "Shield reversed the first face.");
        Check(resources.Normals[0].Offset(1097, 11) == new Vector3(71, -15, -61), "Shield changed the signed approach step.");
        Check(resources.Normals[^1].Offset(1832, 0) == new Vector3(1259, -429, -1260), "Shield reversed the final face.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryShieldController>().SingleOrDefault()?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 32)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryShieldDraw>().Single() is { Part: Ff7BattleShieldPart.Spin, Frame: 17, Weight: 149 }, "Shield moved its contact inside the rotating fade.");
        }
    }

    private static void CheckStatus(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState actor in battle.Actors)
        {
            bool selected = (targets & 1 << actor.Actor.Slot) != 0;
            Check(((actor.Actor.Statuses & Ff7NativeBattleStatuses.Shield) != 0) == selected, "Shield applied to the wrong actors.");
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
