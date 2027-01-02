using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestFieldTurns(Ff9Resources resources)
    {
        FieldActorDisplay profile = resources.FieldActors;
        Require(profile.ShiftOnTurn(50, 5464, []) && profile.ShiftOnTurn(52, 5464, []) && profile.ShiftOnTurn(60, 5464, []) && !profile.ShiftOnTurn(51, 5464, []), "cargo hold turn models");
        Require(profile.ShiftOnTurn(66, 5501, []) && !profile.ShiftOnTurn(66, 5464, []), "turn correction requires the selected actor");
        Require(profile.ShiftOnTurn(1051, 98, []) && profile.ShiftOnTurn(1059, 447, []) && !profile.ShiftOnTurn(1060, 269, []), "the first field range includes every model");
        Require(profile.ShiftOnTurn(1103, 269, []) && profile.ShiftOnTurn(1109, 269, []) && !profile.ShiftOnTurn(1109, 447, []), "the second field range checks the model");

        // The installed scripts turn in opposite directions and cross the heading wrap.
        CheckTurn(52, 1200, 3, 65, 775, 68, 0, new Vector3(-25, 0, -25));
        CheckTurn(1058, 4340, 7, 61, 7530, -113, 156, new Vector3(-0.55447f, 0, 5.62962f));

        byte[] globals = new byte[2048];
        globals[2] = 99;
        Ff9Session game = StartField(resources, 562, 3140, globals);
        Advance(game, item => item.State.Frame >= 5, 5);
        byte[] snapshot = game.Capture();
        byte[] command = [0xbb, 0, 5, 215, 16, 4];
        MovementTests.Commands(game, command).Tick();
        FieldActor actor = game.State.Actors[5];
        Require(actor is { Model: 5476, TurnDuration: 7, TurnStep: 0 } && actor.TurnOffset is { } offset && Math.Abs(offset.LengthSquared() - 2450) < 0.01f, "map index 99 selects the turn correction at command time");
        Advance(game, item => item.State.Frame >= 12, 7);
        Require(actor.TurnRemaining == 1 && actor.TurnStep == 7 && actor.Animation is { Frame: 19, Fraction: 11 }, "the fractional last turn frame keeps the complete pose");
        Matrix4x4 last = Pose(game, 5);
        Ff9Session older = Older(game, 5);
        Require(older.State.Actors[5].TurnStep == 7 && Pose(older, 5) == last, "absent fractional progress follows the animation clock");
        game.Machine.Globals[2] = 98;
        Ff9Session saved = Ff9Session.Restore(resources, game.Capture());
        Require(Pose(saved, 5) == last, "the original shift survives a later map-index change");
        saved.Tick();
        Require(saved.State.Actors[5] is { TurnStep: null, TurnRemaining: 0, Direction: 215 }, "the last partial turn frame completes once");
        Ff9Session ordinary = Ff9Session.Restore(resources, snapshot);
        ordinary.Machine.Globals[2] = 98;
        MovementTests.Commands(ordinary, command).Tick();
        Require(ordinary.State.Actors[5].TurnOffset == null, "other map indices keep the unadjusted root");

        void CheckTurn(int map, ushort scenario, int id, int first, int clip, int delta, int target, Vector3 shift)
        {
            Ff9Session scene = StartField(resources, map, scenario);
            Advance(scene, item => item.State.Frame >= first, first);
            FieldActor turning = scene.State.Actors[id];
            Require(turning.TurnDelta == delta && turning.TurnTarget == target && turning.TurnStep == 0 && turning.Animation.Clip == clip && turning.TurnOffset is { } correction && Vector3.Distance(shift, correction) < 0.001f, "the turn aligns the sampled motion endpoint to the idle origin");
            Advance(scene, item => item.State.Frame >= first + 10, 10);
            Matrix4x4 middle = Pose(scene, id);
            Ff9Session resumed = Older(scene, id);
            Require(Pose(resumed, id) == middle, "missing turn presentation state restores from the active clip");
            for (int step = 0; step < 9; step++)
            {
                scene.Tick();
                resumed.Tick();
                Require(Pose(resumed, id) == Pose(scene, id), "turn yaw and displacement continue identically");
            }
            Matrix4x4 end = Pose(resumed, id);
            resumed.Tick();
            Matrix4x4 idle = Pose(resumed, id);
            Require(resumed.State.Actors[id].Direction == target && Vector3.Distance(end.Translation, idle.Translation) < 3, "the animated root meets the next idle pose");
            Vector3 from = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, end));
            Vector3 to = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, idle));
            Require(Vector3.Dot(from, to) > 0.995f, "the final clip frame and idle face the same way");
        }

        Matrix4x4 Pose(Ff9Session scene, int id)
        {
            FieldActorPose pose = new FieldActorPoses().Resolve(resources, scene.Field, scene.State, id, scene.State.Frame);
            return pose.Attachment(0, Vector3.Zero);
        }

        Ff9Session Older(Ff9Session scene, int id)
        {
            JsonNode data = JsonNode.Parse(scene.Capture())!;
            JsonObject savedActor = data["Field"]!["Actors"]![id.ToString(System.Globalization.CultureInfo.InvariantCulture)]!.AsObject();
            savedActor.Remove("TurnStep");
            savedActor.Remove("TurnOffset");
            return Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(data));
        }
    }
}
