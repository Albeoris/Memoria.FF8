using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class MovementTests
{
    public static void Run(string? gameRoot)
    {
        WallClearance();
        ActorContacts();
        ExitProjection();
        CameraMovement();
        if (gameRoot == null)
        {
            return;
        }

        using Ff9Resources resources = new(gameRoot);
        ScriptedWalk(resources);
        ScriptedSlide(resources);
        FinalStep(resources);
        WaitTurn(resources);
        AnimatedTurn(resources);
        ExitAndRestore(resources);
        CameraCommands(resources);
    }

    private static void WallClearance()
    {
        Vector3[] vertices = [Vector3.Zero, new(512, 0, 0), new(0, 0, 512), new(512, 0, 512)];
        FieldTriangle[] triangles =
        [
            new(1, 0, 0, -1, new(0, 1, 2), default, new(-1, -1, 1), default, 0),
            new(1, 0, 0, -1, new(2, 1, 3), default, new(-1, 0, -1), default, 0)
        ];
        FieldWalkmesh mesh = new(default, default, vertices, triangles, [new FieldFloor(1, default, [0, 1])], [], [], []);
        FieldLocation from = new(0, 0, new(50, 0, 180));
        Require(MovementGeometry.TryMove(mesh, from, new(-30, 20), 40, out FieldLocation slide) && slide.Position == new Vector3(40, 0, 200), "disc slides parallel to the outer wall");
        Require(!MovementGeometry.TryMove(mesh, from, new(-60, 10), 40, out FieldLocation blocked) && blocked == from, "no crossing a missing neighbor");

        from = new FieldLocation(0, 0, new(250, 0, 250));
        Require(MovementGeometry.TryMove(mesh, from, new(50, 20), 40, out FieldLocation open) && open.TriangleIndex == 1, "connected triangles have no internal wall");
        triangles[1] = triangles[1] with { Flags = 0x8001 };
        Require(!MovementGeometry.TryMove(mesh, from, new(50, 20), 40, out _), "player-only attribute blocks crossing");
        Require(MovementGeometry.TryMove(mesh, from, new(50, 20), 40, out _, player: false), "non-player can cross");
        Require(MovementGeometry.TryMove(mesh, from, new(50, 20), 40, out _, mask: 0), "attribute mask restores crossing");
        Require(MovementGeometry.TryMove(mesh, from, new(1, 1), 40, out FieldLocation near) && Math.Abs((512 - near.Position.X - near.Position.Z) / MathF.Sqrt(2) - 40) < 0.001f, "clearance from a disabled neighbor");
    }

    private static void ActorContacts()
    {
        FieldActor player = new() { Flags = 4 };
        FieldActor other = new() { Flags = 2 };
        Require(!MovementGeometry.CanCollide(player, true, other, false), "both sides suppress collision");
        other.Flags = 4;
        Require(MovementGeometry.CanCollide(player, true, other, false), "actor blocks the player");
        Require(!MovementGeometry.CanCollide(player, false, other, false), "non-player collision is separate");
        Require(MovementGeometry.ContactDistanceSquared(default, new(3, 399, 4), 6) < 0, "collision uses horizontal separation");
        Require(MovementGeometry.ContactDistanceSquared(default, new(3, 400, 4), 6) > 0, "actors on distant floors do not collide");
    }

    private static void ExitProjection()
    {
        Vector2 a = new(64, 32);
        Vector2 b = new(-64, 32);
        Require(MovementGeometry.ExitPoint(a, b, new(17, 100, -90)) == new Vector2(17, 32), "exit projects onto the region edge");
        Require(MovementGeometry.ExitPoint(a, b, new(90, 0, 32)) == a, "exit clamps to the first endpoint");
        Require(MovementGeometry.ExitPoint(a, b, new(-80, 0, 32)) == b, "exit clamps to the second endpoint");
        Require(MovementGeometry.ExitPoint(a, a, default) == a, "exit with a repeated vertex");
    }

    private static void ScriptedWalk(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        FieldActor actor = session.State.Actors[0];
        EventMachine single = Commands(session, [0xa8, 0, 0, 0x23, 0, 0, 0, 0x9c, 0xff, 0x26, 0, 10, 4]);
        single.Tick();
        Require(actor.Position == new Vector3(0, 0, -30) && actor.Speed == 30, "walk without initialization yields after one step");
        single.Tick();
        Require(actor.Position.Z == -30 && actor.Speed == 10, "single step advances the event PC");

        byte[] code = [0x55, 0, 3, 0x25, 0x23, 0, 100, 0, 0x9c, 0xff, 4];
        EventMachine walk = Commands(session, code);
        walk.Tick();
        Require(actor.Direction == 254 && actor.WalkRemainder == 8 && actor.Animation.Repeats == 255, "walk turn limit preserves fractional angles");
        walk.Tick();
        Require(actor.WalkApproaching, "scripted trajectory approaches its target");
        Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
        EventMachine continued = Commands(resumed, code);
        continued.Restore(walk.Capture());
        walk.Tick();
        continued.Tick();
        Require(resumed.Capture().AsSpan().SequenceEqual(session.Capture()), "saved movement resumes with the same step and facing");
    }

    private static void FinalStep(Ff9Resources resources)
    {
        foreach ((int field, int? required) in resources.Catalog.FullSteps)
        {
            Check(field, required ?? 0, -4);
            if (required.HasValue)
            {
                Check(field, required.Value ^ 1, -3);
            }
        }

        void Check(int field, int scenario, int expected)
        {
            Ff9Session session = Ff9Session.NewGame(resources);
            Commands(session, [0x2b, 0, (byte)field, (byte)(field >> 8), 4]).Tick();
            session.Tick();
            Require(session.Field.Id == field, "selected field movement profile");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, (ushort)scenario);
            FieldActor actor = session.State.Actors[0];
            EventMachine walk = Commands(session, [0xa8, 0, 0, 0x26, 0, 4, 0x25, 0x23, 0, 0, 0, 0xfd, 0xff, 0x26, 0, 10, 4]);
            walk.Tick();
            Require(actor.Position.Z == expected && actor.Speed == 4, "arrival applies the selected full-step or destination rule");
            walk.Tick();
            Require(actor.Position.Z == expected && actor.Speed == 10, "arrival completes after the final step");
        }
    }

    private static void AnimatedTurn(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        FieldActor actor = session.State.Actors[0];
        actor.TurnRight = 2084;
        byte[] code = [0x56, 0, 24, 16, 0x50, 0x26, 0, 10, 4];
        EventMachine machine = Commands(session, code);
        machine.Tick();
        Require(actor.Animation.FrameCount == 20 && actor.Animation.Speed == 45, "turn speed rounds down to sixteenths of a frame");
        for (int frame = 0; frame < 7; frame++)
        {
            AdvanceFieldFrame(session, machine);
        }
        Require(actor.Animation.Frame == 19 && actor.Animation.Fraction == 11 && actor.TurnRemaining > 0, "the last partial frame still belongs to the turn");
        Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
        EventMachine continued = Commands(resumed, code);
        continued.Restore(machine.Capture());
        FieldActor restored = resumed.State.Actors[0];
        Require(restored.Animation is { Frame: 19, Fraction: 11 } && restored.TurnRemaining == 1, "the final fraction survives restoration");
        AdvanceFieldFrame(resumed, continued);
        Require(restored.Direction == 24 && restored.TurnRemaining == 0 && (restored.Flags & 128) == 0 && restored.Speed != 10, "the turn completes on the animation boundary after restoration");
        AdvanceFieldFrame(resumed, continued);
        Require(restored.Speed == 10, "walking resumes after the completed turn wait");

        static void AdvanceFieldFrame(Ff9Session game, EventMachine commands)
        {
            // After the first movie image, two simulation ticks advance one field frame.
            // Keep the separate turn command stream on the same clock as the field actors.
            int frame = game.State.Frame;
            FieldActor turning = game.State.Actors[0];
            var pose = (turning.Animation.Frame, turning.Animation.Fraction, turning.TurnRemaining);
            game.Tick();
            if (game.State.Frame == frame)
            {
                Require(game.State.Movie is { Playing: true } && pose == (turning.Animation.Frame, turning.Animation.Fraction, turning.TurnRemaining), "a movie-only tick preserves the turn");
                game.Tick();
            }
            Require(game.State.Frame == frame + 1, "one field frame before the turn commands resume");
            commands.Tick();
        }
    }

    private static void WaitTurn(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        FieldActor actor = session.State.Actors[0];
        actor.Speed = 0;
        EventMachine machine = Commands(session, [0x50, 0x26, 0, 10, 0xbc, 0, 0, 0x26, 0, 20, 4]);
        machine.Tick();
        Require(actor.Speed == 0, "an already-completed turn still yields before the next instruction");
        actor.TurnRemaining = 1;
        machine.Tick();
        Require(actor.Speed == 10, "the explicit actor wait stays on the instruction during a turn");
        actor.TurnRemaining = 0;
        machine.Tick();
        Require(actor.Speed == 10, "finishing an explicit actor turn consumes the tick");
        machine.Tick();
        Require(actor.Speed == 20, "script execution resumes after the completed wait");
    }

    private static void ScriptedSlide(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        FieldActor actor = session.State.Actors[0];
        EventMachine machine = Commands(session, [0xa8, 0, 0, 0x98, 0, 2, 0xa5, 0, 100, 0, 0, 0, 0x55, 0, 0, 0x25, 0xe8, 0, 60, 0, 40, 0, 0, 0, 4]);
        machine.Tick();
        machine.Tick();
        Require(actor.Position == new Vector3(60, 0, 0) && actor.Direction == 0 && actor.Animation.Repeats == 0, "counted slide preserves facing and advances only twice");
        machine.Tick();
        machine.Tick();
        Require(actor.Position == new Vector3(60, 40, 0) && actor.Direction == 0, "sidewalk reads X Y Z and finishes in the event coordinate system");
    }

    private static void ExitAndRestore(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        FieldActor actor = session.State.Actors[0];
        actor.Position = new Vector3(10, 0, 0);
        actor.Region = [new(-128, -80), new(128, -80), new(0, 128)];
        Commands(session, [0xa8, 0, 0, 0xa4, 0x9e, 4]).Tick();
        Require(session.State.WalkingToExit && !session.State.UserControl && (actor.Flags & 6) == 6, "exit walk owns control and suppresses actor collisions");
        Require(session.Progress.ExitX == 10 && session.Progress.ExitZ == -80, "exit coordinates use the first edge");
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture());
        restored.Tick();
        Require(restored.State.Actors[0].Position == new Vector3(10, 0, -30) && restored.State.WalkingToExit, "pending exit advances on the first tick after restore");
    }

    private static void CameraMovement()
    {
        FieldCamera camera = new(400, 300, 100, 0, 0, 160, 240, 112, 188, 0, Matrix4x4.Identity);
        FieldState state = new() { AimHeight = 20 };
        FieldActor player = new() { Model = 1, Position = new Vector3(80, 10, 100) };
        FieldCameraView view = FieldCameraView.Resolve(camera, state, player);
        Require(view.Focus == new Vector2(280, 140) && view.Center == new Vector2(240, 140), "framing uses the aim height and preserves the unclamped focus");
        state.Viewports[0] = new CameraBounds(170, 190, 160, 170);
        Require(FieldCameraView.Resolve(camera, state, player).Center == new Vector2(190, 160), "script viewport replaces camera limits");
        state.CameraUnlocked = true;
        Require(FieldCameraView.Resolve(camera, state, player).Center == view.Focus, "camera unlock removes field bounds");

        CameraScroll pan = new(10, 300, 250, 20, 0, false) { Origin = new Vector2(100, 50) };
        state.Scroll = pan;
        state.Frame = 15;
        Require(FieldCameraView.Resolve(camera, state, player).Center == new Vector2(150, 100), "linear camera movement");
        state.Frame = 34;
        Require(FieldCameraView.Resolve(camera, state, player).Center == new Vector2(300, 250), "completed pan holds its destination");
        CameraScroll eased = pan with { Interpolation = 8 };
        Require(eased.Sample(15, default).X == 129 && eased.Sample(20, default).X == 200, "sinusoidal interpolation truncates the integer cosine displacement");
        CameraScroll fractional = pan with { Origin = new Vector2(100.75f, 290.5f) };
        Require(fractional.Sample(20, default) == new Vector2(200.25f, 270.5f), "linear motion preserves the fractional origin and uses signed short distances");
        CameraScroll relative = fractional with { Interpolation = 8 };
        Require(relative.Sample(15, default, new Vector2(160, 112)) == new Vector2(130, 285), "eased motion truncates in camera-relative coordinates");
        CameraScroll release = pan with { Follow = true, ReleasePoint = new Vector2(200, 150) };
        Require(release.Sample(20, view.Focus) == new Vector2(150, 100) && release.Sample(31, view.Focus) == view.Focus, "release uses the captured endpoint before following the player");
        state.PausedCamera = new CameraPause(20, new(180, 130));
        state.CameraActive = false;
        Require(FieldCameraView.Resolve(camera, state, player).Center == new Vector2(180, 130), "disabled camera retains its viewport");
    }

    private static void CameraCommands(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        Commands(session, [0x74, 0x72, 0, 160, 0, 0x6f, 0, 0xf0, 0, 90, 0, 20, 8, 4]).Tick();
        Require(session.State.Scroll is { X: 240, Y: 90, Duration: 20, Interpolation: 8, Follow: false } && session.State.CameraUnlocked && session.State.AimHeight == 160, "camera operands");
        Commands(session, [0x71, 0, 0, 0, 0, 0x6f, 0, 7, 0, 8, 0, 9, 0, 4]).Tick();
        Require(!session.State.CameraActive && session.State.Scroll?.X == 240, "disabled camera ignores new pans");
        Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
        Commands(resumed, [0x71, 0, 1, 10, 8, 0x73, 4]).Tick();
        Require(resumed.State.CameraActive && !resumed.State.CameraUnlocked && resumed.State.Scroll is { Follow: true, Duration: 10, Interpolation: 8, Origin: not null }, "restored pause releases with the supplied duration");
        Commands(resumed, [0x70, 0, 12, 0, 4]).Tick();
        Require(resumed.State.Scroll is { Follow: true, Duration: 12, Interpolation: 0 }, "camera release consumes both operands");
    }

    internal static EventMachine Commands(IEventHost session, byte[] code)
    {
        byte[] entry = [0, 1, 0, 0, 4, 0, .. code];
        byte[] source = [(byte)'E', (byte)'V', 2, 1, .. new byte[124], 8, 0, checked((byte)entry.Length), 0, 0, 0, 0, 0, .. entry];
        return new EventMachine(EventProgram.Parse(source), session, new byte[2048]);
    }

    private static void Require(bool value, string contract)
    {
        if (!value)
        {
            throw new InvalidOperationException(contract);
        }
    }
}
