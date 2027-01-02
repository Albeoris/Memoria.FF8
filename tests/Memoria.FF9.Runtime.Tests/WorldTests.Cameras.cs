using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestCameraTilt()
    {
        WorldState state = new() { Scenario = 4989, CameraRaise = 512, CameraRaiseRate = 256 };
        state.AdvanceCameraTilt(11);
        Require(state is { CameraRaise: 768, CameraRaiseRate: 256 }, "adjacent areas permit normal camera movement");
        state.AdvanceCameraTilt(12);
        Require(state is { CameraRaise: 1024, CameraRaiseRate: 256, CameraDescentPending: true }, "entering the restricted area finishes the current tilt step");
        state.AdvanceCameraTilt(11);
        Require(state is { CameraRaise: 896, CameraRaiseRate: -128 }, "leaving the area does not interrupt the forced descent");
        state.Scenario = 4990;
        state.CameraRaiseRate = 256;
        state.AdvanceCameraTilt(12);
        Require(state is { CameraRaise: 1152, CameraRaiseRate: 256 }, "later visits permit normal camera movement");
    }

    private static void TestLowCamera(Ff9Resources resources)
    {
        Ff9Session session = Vehicle(resources, 0);
        WorldState state = session.Progress.World!;
        state.CameraRaise = 4096;
        session.State.Actors[session.Machine.ControlId].Position = new Vector3(792, -28, -784) * WorldGrid.FixedPointScale;
        Require(session.WorldPosition?.Terrain.AreaId == 12, "early restricted camera area");
        int frame = session.State.Frame;
        Advance(session, game => game.State.Frame > frame, 2);
        Require(state is { CameraRaise: 4096, CameraRaiseRate: 0, CameraDescentPending: true }, "entering the area schedules a forced descent on the next camera tick");
        session = Ff9Session.Restore(resources, session.Capture());
        Advance(session, game => game.State.Frame > frame + 1, 2);
        Require(session.Progress.World is { CameraRaise: 3968, CameraRaiseRate: -128 }, "the first camera tick after restore lowers the view once");
        Advance(session, game => game.State.Frame > frame + 32, 48);
        Require(session.Progress.World is { CameraRaise: 0, CameraRaiseRate: 0 }, "the restricted camera stops at the lower limit");
    }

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

    private static void TestOverlaySeparation(Ff9Resources resources)
    {
        Ff9Session initial = StartField(resources, 2714, 10700);
        for (int i = 0; i < 5; i++)
        {
            initial.Tick();
        }
        byte[] snapshot = initial.Capture();
        foreach (byte opcode in new byte[] { 0x5c, 0x5d, 0xe4 })
        {
            bool split = opcode != 0x5d;
            Ff9Session game = Ff9Session.Restore(resources, snapshot);
            FieldOverlay layer = game.Field.Background!.Overlays[13];
            Command(1);
            Require(Depth() == (split ? 400 : 0), $"active overlay command {opcode:X2} selects the expected tile topology");
            JsonNode active = JsonNode.Parse(game.Capture())!;
            active["Field"]!["OverlayMotions"]!["13"]!.AsObject().Remove("Separated");
            game = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(active));
            Require(Depth() == (split ? 400 : 0), "an earlier save recovers the active topology from its motion flags");
            Command(0);
            game = Ff9Session.Restore(resources, game.Capture());
            Require(Depth() == (split ? 400 : 0) && layer.Sprites[64].Depth == 0, "disabling scroll after restore keeps separate tiles without changing the source layer");

            void Command(byte enabled)
            {
                byte[] command = opcode == 0xe4 ? [opcode, 0, 13, enabled, 0, 0, 0, 0, 1, 4] : [opcode, 0, 13, enabled, 0, 0, 0, 0, 4];
                MovementTests.Commands(game, command).Tick();
            }

            int Depth() => game.State.OverlayMotions[13].Sprites(game.Field.Background!.Overlays[13])[64].Depth;
        }
    }

    private static void TestOffsetScroll(Ff9Resources resources)
    {
        Ff9Session deck = StartField(resources, 1150, 4800);
        Advance(deck, scene => scene.State.Frame >= 10, 10);
        OverlayMotion sky = deck.State.OverlayMotions[15];
        Require(sky is { StartFrame: 2, DeltaX: -96, DeltaY: 704, Phase: { X: -768, Y: 0 } }, "the sky starts scrolling after the deck's camera pan");
        deck.Tick();
        Ff9Session restored = Ff9Session.Restore(resources, deck.Capture());
        Require(restored.State.OverlayMotions[15].Phase == new OverlayPhase(-864, 0), "negative fractional motion survives restoration");
        deck.Tick();
        restored.Tick();
        Require(restored.State.OverlayMotions[15] == deck.State.OverlayMotions[15], "the restored strip keeps its next fractional step");

        JsonNode snapshot = JsonNode.Parse(deck.Capture())!;
        snapshot["Field"]!["OverlayMotions"]!["15"]!.AsObject().Remove("Phase");
        Ff9Session older = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(snapshot));
        Require(older.State.OverlayMotions[15].Phase is { } && older.Machine.Find(0)!.ProgramCounter == deck.Machine.Find(0)!.ProgramCounter, "an older save reconstructs the strip without replaying its setup");
        older.Tick();

        Ff9Session tree = StartField(resources, 1655, 6970);
        Advance(tree, scene => scene.State.Frame >= 10, 10);
        Require(tree.State.OverlayMotions[6] is { DeltaX: 0, Phase: { X: -5888, Y: 4096 } }, "a speed change clears fractional carry and retains the camera displacement");
        MovementTests.Commands(tree, [0x5e, 0, 6, 32, 0, 8, 0, 4]).Tick();
        Require(tree.State.OverlayMotions[6].Phase == new OverlayPhase(8192, 2048), "the installed strip can be repositioned while stopped");

        FieldOverlay sample = new(0, 2, 64, 128, 0, 0, 0, 0, 0, 0, []);
        OverlayWindow window = new(0, 0, 64, 128, 256, 256);
        OverlayMotion motion = OverlayMotion.Initial(sample).WithOffsetScroll(true, 64, 3, false, 0);
        Require(motion.WrapTile(sample, new Vector2(-16, 0), Vector2.Zero, Vector2.Zero, window) == new Vector2(48, 3), "the exact negative tile boundary wraps and horizontal drift truncates toward zero");
        motion = motion.WithOffsetScroll(true, -64, 3, true, 0);
        Require(motion.WrapTile(sample, new Vector2(0, -16), Vector2.Zero, Vector2.Zero, window) == new Vector2(3, 112), "the vertical seam includes the same negative boundary");
    }

    private static void TestFieldCameraTargets(Ff9Resources resources)
    {
        Ff9Session tower = StartField(resources, 2512, 10400);
        for (int i = 0; i < 10; i++)
        {
            tower.Tick();
        }
        Require(tower.Machine.ControlId == 0 && tower.State.Actors[2].Model == 98, "Ipsen's Castle tracks an actor without granting control");
        FieldCameraView view = tower.CurrentView();
        Require(view.Center == new Vector2(160, 240) && view.Focus.Y is > 372 and < 374, "Ipsen's Castle follows the running actor");
        Ff9Session restored = Ff9Session.Restore(resources, tower.Capture());
        restored.Tick();
        tower.Tick();
        Require(tower.CurrentView() == restored.CurrentView() && restored.CurrentView().Focus.Y < view.Focus.Y, "recovered camera follows the next pose");

        Ff9Session tree = StartField(resources, 1656, 6969);
        tree.Tick();
        Require(tree.CurrentView().Center == new Vector2(176, 168), "detached Iifa camera uses the map word and authored offset");
        tree.Tick();
        tree.Tick();
        Require(tree.CurrentView().Center == new Vector2(224, 112), "Iifa control restored");
        Ff9Session alternate = StartField(resources, 1656, 6970);
        alternate.Tick();
        Require(alternate.CurrentView().Center == new Vector2(192, 160), "alternate Iifa scene keeps its default center");
        Advance(alternate, game => game.State.Frame >= 16, 15);
        Require(alternate.State.Scroll is { StartFrame: 6, Duration: 60, Interpolation: 8 } && alternate.CurrentView().Center == new Vector2(167, 114), "Iifa's installed pan advances in logical pixels");
        Ff9Session scrolling = Ff9Session.Restore(resources, alternate.Capture());
        Advance(scrolling, game => game.State.Frame >= 36, 20);
        Require(scrolling.CurrentView().Center == new Vector2(167, 133), "restored pan reaches its exact midpoint");
        Advance(scrolling, game => game.State.Frame >= 66, 30);
        Require(scrolling.CurrentView().Center == new Vector2(167, 154), "restored pan keeps its destination");

        Ff9Session descent = StartField(resources, 2954, 11600);
        Advance(descent, game => game.State.Frame >= 15, 15);
        Require(descent.State.Scroll is { Origin.Y: > 353 and < 354, Duration: 224 } && descent.CurrentView().Center == new Vector2(160, 352), "a negative pan uses signed division from a fractional origin");

        MovementTests.Commands(descent, [0x70, 3, 0x7d, 0xff, 0xff, 0x7f, 0x7d, 0xff, 0xff, 0x7f, 4]).Tick();
        Require(descent.State.Scroll is { Duration: 30, Interpolation: 8, ReleasePoint.Y: 353 }, "release defaults retain the current interpolation and quantize the projected endpoint");

        Ff9Session station = StartField(resources, 813, 3900);
        for (int i = 0; i < 5; i++)
        {
            station.Tick();
        }
        Vector2 start = station.CurrentView().Center;
        MovementTests.Commands(station, [0x70, 0, 5, 0, 4]).Tick();
        Vector2 destination = new(224, 112);
        Require(station.Machine.ControlId == 8 && start.X < 183 && station.State.Scroll is { } scroll && scroll.Origin == start && scroll.ReleasePoint == destination, "station releases toward the selected actor without moving control");
        JsonNode moving = JsonNode.Parse(station.Capture())!;
        moving["Field"]!["Scroll"]!.AsObject().Remove("ReleasedTarget");
        Ff9Session released = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(moving));
        for (int i = 0; i < 5; i++)
        {
            released.Tick();
        }
        Require(released.CurrentView().Center == destination && released.Machine.ControlId == 8, "released station camera retains its actor across restore");
        Vector2 tracked = released.CurrentView().Focus;
        MovementTests.Commands(released, [0x6f, 0, 170, 0, 160, 0, 0, 0, 4]).Tick();
        Require(released.CurrentView() is { Center.X: 170, Center.Y: 160 } pan && pan.Focus == tracked, "an independent pan retains the released actor for attached overlays");
        Ff9Session panned = Ff9Session.Restore(resources, released.Capture());
        panned.Tick();
        Require(panned.CurrentView().FollowTarget == destination, "the release survives a pan and restoration");
        MovementTests.Commands(panned, [0x2c, 4]).Tick();
        Require(panned.Machine.ControlId == 0, "change of control");
        panned.Machine.ControlId = 8;
        Require(panned.CurrentView().FollowTarget == start, "new player binding discards the station redirect");
    }

    private static void TestScriptedCameras(Ff9Resources resources)
    {
        TestFieldCameraTargets(resources);
        TestOverlaySeparation(resources);
        TestOffsetScroll(resources);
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
