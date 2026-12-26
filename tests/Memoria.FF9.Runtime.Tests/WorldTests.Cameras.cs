using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestWorldContact(Ff9Resources resources, byte[] ready)
    {
        JsonNode snapshot = JsonNode.Parse(ready)!;
        JsonObject scene = snapshot["Progress"]!["World"]!.AsObject();
        foreach (string key in new[] { "CameraEyeHeight", "CameraAimHeight", "AmbientRandom", "WeatherSource", "WeatherTarget", "WeatherProgress", "WeatherRate", "CloudOffset" })
        {
            scene.Remove(key);
        }
        Ff9Session older = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(snapshot));
        Require(older.TryWorldCamera(out WorldCamera oldPose) && oldPose.Eye.Y > oldPose.Aim.Y, "saved actor and terrain seed absent camera state");
        Advance(older, game => game.Progress.World!.CameraEyeHeight != null, 2);
        Require(older.TryWorldCamera(out WorldCamera seeded) && seeded == oldPose, "first world tick with absent presentation fields");
        Require(older.Progress.World!.CloudOffset == new Vector2(0, -0.003f), "absent cloud offset starts at the installed material origin and advances once");
        Require(Step(0, 0).Moved, "movement clears a circular actor");
        Require(!Step(100, 0).Moved && Step(100, 64).Moved, "oval actor contact changes with its heading");
        Require(Step(0, 0, true) is { Moved: true, Heading: 171 }, "diagonal world input retains its bearing");

        (bool Moved, int Heading) Step(byte ratio, int heading, bool diagonal = false)
        {
            Ff9Session game = Ff9Session.Restore(resources, ready);
            FieldActor player = game.State.Actors[game.Machine.ControlId];
            player.Direction = 0;
            player.WalkRemainder = 0;
            player.CollisionRadius = 16;
            FieldActor other = game.State.Actors[6];
            other.Position = player.Position - new Vector3(0, 0, 290);
            other.Direction = heading;
            other.Pitch = 0;
            other.Roll = 0;
            other.WalkRemainder = 0;
            other.CollisionRadius = 16;
            other.Flags = 0;
            other.OvalRatio = ratio;
            Vector3 start = player.Position;
            int frame = game.State.Frame;
            for (int i = 0; i < 2 && game.State.Frame == frame; i++)
            {
                game.Tick(new FieldInput(0, diagonal ? 1 : 0, 1));
            }
            return (start != player.Position, player.Direction * 16 + player.WalkRemainder);
        }
    }

    private static void TestWorldWeather(Ff9Resources resources, byte[] ready)
    {
        Ff9Session game = Ff9Session.Restore(resources, ready);
        WorldResources world = game.World!;
        WorldState state = game.Progress.World!;
        Require(game.TryWorldCamera(out WorldCamera before) && before.Weather == world.Weather[0], "initial regional lighting");
        game.State.Actors[game.Machine.ControlId].Position = new Vector3(1291, -8, -928) * WorldGrid.FixedPointScale;
        Advance(game, item => item.Progress.World!.WeatherTarget == 2, 3);
        Require(state.WeatherProgress == 128 && game.TryWorldCamera(out WorldCamera during) && during.Weather != before.Weather && during.Weather != world.Weather[2], "weather changes over world frames");
        Ff9Session resumed = Ff9Session.Restore(resources, game.Capture());
        Advance(resumed, item => item.Progress.World!.WeatherProgress == 4096, 50);
        Require(resumed.TryWorldCamera(out WorldCamera after) && after.Weather == world.Weather[2], "regional lighting transition after restore");
    }

    private static void TestScriptedCameras(Ff9Resources resources)
    {
        foreach ((int map, int eye, int aim, int oval) in new (int, int, int, int)[] { (9001, 1, 2, 3), (9004, 1, 3, 0), (9006, 3, 4, 6) })
        {
            Ff9Session game = Initialize(map);
            Require(game.Machine.ControlId == 0 && !game.State.UserControl, "scripted world scene before control");
            FieldActor camera = game.State.Actors[eye];
            FieldActor target = game.State.Actors[aim];
            Require(camera.WorldCameraEye && target.WorldCameraAim, $"world eye and aim bindings on {map}");
            Require(game.TryWorldCamera(out WorldCamera pose) && pose.Eye == Position(camera) && pose.Aim == Position(target), $"scripted world pose on {map}");
            if (oval != 0)
            {
                Require(game.State.Actors[oval].OvalRatio == 100, $"world actor radius on {map}");
            }
            Ff9Session restored = Ff9Session.Restore(resources, game.Capture());
            game.Tick();
            restored.Tick();
            Require(game.Capture().AsSpan().SequenceEqual(restored.Capture()) && restored.TryWorldCamera(out WorldCamera next) && next.Aim == Position(restored.State.Actors[aim]), $"world camera restoration on {map}");
        }

        Ff9Session masked = Initialize(9012);
        Require(masked.State.UserControl && masked.State.InputMasks[0] == 0xf0 && masked.State.MovementMasked, "world movement mask");
        Ff9Session idle = Ff9Session.Restore(resources, masked.Capture());
        for (int i = 0; i < 3; i++)
        {
            masked.Tick(new FieldInput(0xf0, 1, -1));
            idle.Tick();
        }
        Require(masked.Capture().AsSpan().SequenceEqual(idle.Capture()), "masked world input after restore");

        Ff9Session Initialize(int map)
        {
            byte[] globals = new byte[2048];
            globals[190] = 8;
            Ff9Session game = StartField(resources, map, 9990, globals);
            for (int i = 0; i < 16; i++)
            {
                game.Tick();
            }
            return game;
        }

        static Vector3 Position(FieldActor actor) => new Vector3(actor.Position.X, -actor.Position.Y, actor.Position.Z) / WorldGrid.FixedPointScale;
    }
}
