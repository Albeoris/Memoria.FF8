using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static Ff9Session Vehicle(Ff9Resources resources, byte profile, ushort scenario = 2540)
    {
        byte[] globals = new byte[2048];
        globals[190] = profile;
        globals[92] = 4;
        globals[100] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(globals.AsSpan(64), 311341);
        BinaryPrimitives.WriteInt16LittleEndian(globals.AsSpan(67), -864);
        BinaryPrimitives.WriteInt32LittleEndian(globals.AsSpan(69), -191812);
        globals[72] = 28;
        Ff9Session session = StartField(resources, 9002, scenario, globals);
        Advance(session, game => game.State.Frame >= 10, 20);
        Require(session.State.UserControl && session.Progress.World?.Control == profile, "world controller selection");
        FieldActor actor = session.State.Actors[session.Machine.ControlId];
        actor.Index = profile <= 5 ? profile + 2 : profile + 1;
        actor.Direction = 0;
        actor.WalkRemainder = 0;
        return session;
    }

    private static void TestVehicleSteering(Ff9Resources resources)
    {
        for (byte profile = 7; profile <= 9; profile++)
        {
            Ff9Session session = Vehicle(resources, profile);
            WorldState state = session.Progress.World!;
            FieldActor actor = session.State.Actors[session.Machine.ControlId];
            WorldMotionProfile controller = session.World!.Controllers[profile];
            actor.Position = new Vector3(1056 * 256, profile == 7 ? 180 : -8500, -32 * 256);
            Vector3 target = actor.Position + new Vector3(6 * 256, 0, -30 * 256);
            Require(state.SteerVehicle(controller, actor, 6 * 256, -30 * 256) == state.SteerVehicle(controller, actor, (6 - WorldGrid.Width) * 256, (WorldGrid.Depth - 30) * 256), "vehicle takes the shorter route over a world boundary");
            for (int i = 0; i < 240; i++)
            {
                Vector3 delta = target - actor.Position;
                session.Tick(state.SteerVehicle(controller, actor, delta.X, delta.Z));
            }
            Require(state.ForwardSpeed == 0 && Vector3.Distance(target, actor.Position) <= controller.Speed, "vehicle coasts to its waypoint and keeps its altitude");
        }
    }

    private static void TestVehicleEffects(Ff9Resources resources)
    {
        for (byte profile = 7; profile <= 9; profile++)
        {
            Ff9Session session = Vehicle(resources, profile);
            WorldState state = session.Progress.World!;
            FieldActor actor = session.State.Actors[session.Machine.ControlId];
            actor.Position = new Vector3(1056 * 256, profile == 7 ? 180 : -800, -32 * 256);
            for (int i = 0; i < 10; i++)
            {
                session.Tick(new FieldInput(Ff9Session.ConfirmButton));
            }
            int wake = profile == 7 ? 15 : 18;
            Require(state.Sprites.Any(s => s.Id == wake && s.Position.Y == (profile == 7 ? 100f : 200f) / 256) && state.SpriteFade(wake) > 24, "water trail and motion intensity");
            Require(profile != 7 || state.Sprites.Count(s => s.Id == 10) >= 2, "paired ship spray");
            Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
            resumed.Tick();
            session.Tick();
            Require(resumed.Capture().AsSpan().SequenceEqual(session.Capture()), "restored wake simulation");
            state.TrailSpeed = 4097;
            RejectInvalid(() => Ff9Session.Restore(resources, session.Capture()));
        }
    }

    private static void TestBank(Ff9Resources resources)
    {
        Ff9Session session = Vehicle(resources, 8);
        WorldState state = session.Progress.World!;
        FieldActor actor = session.State.Actors[session.Machine.ControlId];
        actor.Position = new Vector3(1056 * 256, -8500, -32 * 256);
        state.CameraLocked = true;
        state.CameraYaw = 1024;
        for (int i = 0; i < 16; i++)
        {
            session.Tick(new FieldInput(Ff9Session.ConfirmButton, 1));
        }
        Require(state.CameraYaw == 1024 && state.Bank == 244 && state.CameraBank == 116, "separate aircraft and camera roll limits");
        Require(session.TryWorldCamera(out WorldCamera view) && view.Roll == 116 * MathF.Tau / 4096, "camera roll during flight");
        Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
        for (int i = 0; i < 3; i++)
        {
            FieldInput input = new(0x100);
            resumed.Tick(input);
            session.Tick(input);
        }
        Require(state.CameraRecentering && !state.CameraLocked && state.CameraTurn is >= -17 and <= -16, "soft heading return after unlocking the camera");
        for (int i = 0; i < 90; i++)
        {
            resumed.Tick();
            session.Tick();
        }
        Require(!state.CameraRecentering && state.CameraBank == 0 && state.Bank == 14 && resumed.Capture().AsSpan().SequenceEqual(session.Capture()), "resume through aircraft leveling");
        state.CameraBank = 128;
        RejectInvalid(() => Ff9Session.Restore(resources, session.Capture()));
    }

    private static void TestPilot(Ff9Resources resources)
    {
        foreach (byte profile in new byte[] { 8, 9 })
        {
            Ff9Session session = Vehicle(resources, profile);
            Vector2 target = session.World!.Destinations[2].Target;
            session.State.Actors[session.Machine.ControlId].Position = new Vector3(target.X, -8192, target.Y + 8192);
            Press(Ff9Session.SelectButton);
            Press(0x400);
            Press(Ff9Session.ConfirmButton);
            Require(session.Progress.World is { Destination: 2, ConfirmDestination: true, AcceptDestination: true }, "pilot destination dialog");
            session = Ff9Session.Restore(resources, session.Capture());
            Press(0x40);
            Press(Ff9Session.ConfirmButton);
            Require(session.Progress.World is { MapMode: WorldMapMode.Full, ConfirmDestination: false, PilotDestination: -1 }, "decline navigation");
            Press(Ff9Session.ConfirmButton);
            Press(Ff9Session.ConfirmButton);
            Require(session.Progress.World is { MapMode: WorldMapMode.Mini, PilotDestination: 2 } && session.State.UserControl, "begin navigation");
            Advance(session, game => game.Progress.World!.PilotAligned && game.Progress.World.PilotPreviousSpeed <= 400, 10);
            byte[] flight = session.Capture();
            Press(0, 1);
            Require(session.Progress.World!.PilotDestination == -1, "manual steering cancels navigation");
            session = Ff9Session.Restore(resources, flight);
            Advance(session, game => game.Progress.World!.PilotDestination < 0, 120);
            Vector3 position = session.State.Actors[session.Machine.ControlId].Position;
            Require(Vector2.Distance(target, new Vector2(position.X, position.Z)) is > 1400 and < 1600, "arrival from restored flight");
            session.Progress.World!.PilotDestination = 64;
            RejectInvalid(() => Ff9Session.Restore(resources, session.Capture()));

            void Press(int button, int x = 0)
            {
                session.Tick(new FieldInput(button, x));
                session.Tick(new FieldInput(button, x));
                session.Tick();
                session.Tick();
            }
        }
    }
}
