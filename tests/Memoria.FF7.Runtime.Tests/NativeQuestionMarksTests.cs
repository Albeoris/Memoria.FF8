using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeQuestionMarksTests
{
    public static void Run()
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => (tick, slot, joint) == (0, 4, 0) ? new(100, -800, 300) : throw new InvalidOperationException());
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleQuestionMarks(new(), 0x30, owner: 8);
        int draws = 0;
        for (; tick <= 25; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 25) && state.ImpactTargets == (tick == 18 ? 0x10 : 0), $"???? changed owner or contact timing at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 6 ? 1 : 0), $"???? changed the impact sound at {tick}.");
            if (tick <= 24)
            {
                Ff7BattlePrimaryQuestionMarksModelDraw model = state.Draws.OfType<Ff7BattlePrimaryQuestionMarksModelDraw>().Single();
                Check(model.Position == new Ff7BattleBraverPoint(100, (short)Math.Min(-2, tick * 583 - 3500), 300), "???? changed the falling model or its final height.");
                Check(model.Basis.Right is { X: -1663, Y: 0, Z: 3090 } && model.Basis.Up.Y == 3510 && model.Basis.Forward is { X: -3090, Y: 0, Z: -1663 }, "???? changed the model basis.");
            }
            Ff7BattlePrimaryQuestionMarksSparkDraw[] sparks = state.Draws.OfType<Ff7BattlePrimaryQuestionMarksSparkDraw>().ToArray();
            draws += sparks.Length;
            if (tick == 6)
            {
                Check(state.PositionedSounds.Single() is { Sound: 166, Point: { X: 100, Y: 0, Z: 300 } }, "???? moved the sound away from the ground.");
                Check(sparks.Length == 20 && sparks[0] is { X: -734, Z: -121, Frame: 0 }, "???? changed particle order or normalization.");
            }
            if (tick == 9)
            {
                Check(sparks.Length == 80 && sparks[0] is { X: -1013, Z: -262, Frame: 3 }, "???? changed particle count or velocity.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 20)
            {
                Check(sparks.Length == 20 && sparks[0] is { X: -1872, Z: -615, Frame: 11 }, "???? lost the last particle frames.");
            }
        }
        Check(draws == 960 && random.Capture().CrtSeed == 0x30F1BC41 && !state.HasCallbacks, "???? did not drain its particles or used the wrong number of random calls.");

        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7BattleExplosionMesh mesh = Ff7PcExecutableData.LoadBattleQuestionMarks(Ff7Installation.Discover(root));
            Check(mesh.Vertices.Length == 74 && mesh.Faces.Length == 120 && mesh.Faces.Count(face => face.Textured && face.Quad) == 36 && mesh.Clut == 0x7848, "Unexpected ???? geometry.");
        }
        NativeSharedEffectTests.CheckInstalled(0x10, null, 133, 18, primary => primary.Slots.OfType<Ff7BattlePrimaryQuestionMarksController>().SingleOrDefault()?.Age - 1, VerifyInstalled, finish: VerifyDamage, prepare: WoundCaster, verifyPointSounds: true);
    }

    private static void WoundCaster(Ff7BattleSnapshot initial)
    {
        Ff7BattleActorState caster = initial.Actors[0];
        initial.Actors[0] = caster with { Actor = caster.Actor with { HitPoints = caster.Actor.MaxHitPoints - 100 } };
    }

    private static void VerifyInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 6)
        {
            Check(state.PositionedSounds.Single().Sound == 166 && state.Draws.OfType<Ff7BattlePrimaryQuestionMarksSparkDraw>().Count() == 20, "???? did not play the landing sound alongside the first sparks.");
        }
    }

    private static void VerifyDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleActorState previous = initial.Actors.Single(actor => (targets & (1 << actor.Actor.Slot)) != 0);
        Ff7BattleActorState current = battle.Actors.Single(actor => actor.Actor.Slot == previous.Actor.Slot);
        Check(current.Actor.HitPoints == previous.Actor.HitPoints - 100, "???? did not apply the missing HP damage exactly once.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
