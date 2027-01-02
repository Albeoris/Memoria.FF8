using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class FieldGazeTests
{
    public static void Run(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.ChangeField(100);
        for (int frame = 0; frame < 42; frame++)
        {
            AdvanceField(session);
        }
        FieldActor actor = session.State.Actors[6];
        Require(actor.FocusFlags == 3 && actor.FocusId == 64 && actor.FocusTarget == 1, "NECKID enables both sides of the visibility mask");
        Vector3 target = actor.LookAt ?? throw new InvalidDataException("Expected a visible gaze target.");
        Require(target == new Vector3(0, -258, 100), "eye height blends three parts observer to one part subject");

        FieldActorPose looking = Pose(session);
        actor.LookAt = null;
        FieldActorPose rest = Pose(session);
        actor.LookAt = target;
        int joint = looking.Model.FindNode("bone003");
        int parent = looking.Model.Nodes[joint].ParentIndex;
        Matrix4x4 neck = looking.Transforms[joint] * looking.World;
        Vector3 facing = Vector3.Normalize(Vector3.TransformNormal(-Vector3.UnitY, neck));
        Require(Vector3.Dot(facing, Vector3.Normalize(target - neck.Translation)) > 0.999f, "the animated head turns toward the target");
        Require(looking.Transforms[parent] == rest.Transforms[parent] && Vector3.Distance(rest.Transforms[joint].Translation, looking.Transforms[joint].Translation) < 0.001f, "the neck pivot and torso stay put");

        // A speaker behind the actor starts an automatic turn. Its window has
        // just closed, so the gaze is released before the body finishes turning.
        actor.FocusFlags = 4;
        actor.AutoTurn = true;
        session.State.Actors[session.Machine.ControlId].Position = new Vector3(400, 0, -1000);
        session.State.Speaker = new FieldSpeaker(session.Machine.ControlId, 1);
        int pc = session.Machine.Find(6)!.ProgramCounter;
        AdvanceField(session);
        Require(session.Machine.Find(6) is { Level: 0, HostAction: HostActionPhase.Waiting } && actor.TurnRemaining == 20 && actor.ReturningGaze, "host interrupt has priority over the actor's script");
        Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
        for (int step = 0; step < 20; step++)
        {
            AdvanceField(resumed);
            AdvanceField(session);
        }
        Require(resumed.Machine.Find(6) is { Level: 0, HostAction: HostActionPhase.Returning } returning && returning.ProgramCounter == pc, "the wait leaves the script untouched");
        Require(resumed.State.Actors[6] is { Direction: 0, LookAt: null, TurnRemaining: 0 }, "the actor turned and relaxed its neck");
        resumed = Ff9Session.Restore(resources, resumed.Capture());
        AdvanceField(resumed);
        AdvanceField(session);
        Require(resumed.Machine.Find(6) is { Level: 7, HostAction: HostActionPhase.None } released && released.ProgramCounter == pc, "return consumes exactly one tick");
        AdvanceField(resumed);
        AdvanceField(session);
        Require(resumed.Capture().AsSpan().SequenceEqual(session.Capture()), "first resumed script step is identical");

        FieldActorPose Pose(Ff9Session game) => new FieldActorPoses().Resolve(resources, game.Field, game.State, 6, game.State.Frame);
    }

    private static void AdvanceField(Ff9Session session)
    {
        int before = session.State.Frame;
        session.Tick();
        if (session.State.Frame == before)
        {
            Require(session.State.Movie is { Playing: true }, "only the movie can defer this field step");
            session.Tick();
        }
        Require(session.State.Frame == before + 1, "one field callback");
    }

    private static void Require(bool actual, string detail)
    {
        if (!actual)
        {
            throw new InvalidDataException("Field gaze check failed for " + detail);
        }
    }
}
