using System.Numerics;
using System.Text.Json.Serialization;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class FieldActor
{
    // The animation clock advances by a variable number of sixteenths per tick.
    // The model's yaw advances once per tick, including the last fractional frame.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TurnStep { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Vector3? TurnOffset { get; set; }

    internal bool PlayingTurn => Animation.Clip >= 0 && (Animation.Clip == TurnLeft || Animation.Clip == TurnRight);

    internal float PoseHeading()
    {
        if (TurnStep is not int step || TurnDuration <= 5 || TurnRemaining == 0 || !PlayingTurn)
        {
            return (Direction * 16 + WalkRemainder) * MathF.Tau / 4096;
        }

        // A turn clip supplies its own quarter turn. Rotate the model by the
        // difference between that motion and the heading requested by the event.
        float start = (TurnTarget - TurnDelta) * 16 + WalkRemainder;
        float residual = TurnDelta * 16 - WalkRemainder - Math.Sign(TurnDelta) * 1024;
        return (start + residual * step / TurnDuration) * MathF.Tau / 4096;
    }
}

public sealed partial class Ff9Session
{
    private void PrepareTurnPose(FieldActor actor, int step)
    {
        actor.TurnStep = step;
        if (!resources.FieldActors.ShiftOnTurn(State.Map, actor.Model, Machine.Globals))
        {
            return;
        }

        UnityModel model = Field.Motions?.ReadModel(actor.Model) ?? resources.ReadModel(resources.Catalog.Geometry.Resolve(actor.Model));
        int root = model.FindNode("bone000");
        if (root < 0)
        {
            throw new InvalidDataException($"Missing turn root on field model {actor.Model}.");
        }
        UnityAnimationClip turn = Field.Motions?.Read(actor.Animation.Clip) ?? resources.ReadAnimation(actor.Animation.Clip);
        UnityAnimationClip idle = Field.Motions?.Read(actor.Idle) ?? resources.ReadAnimation(actor.Idle);
        Vector3 scale = FieldActorPose.ModelScale(actor);
        Vector3 rest = model.TransformNode(root, idle).Translation * scale;
        Vector3 end = model.TransformNode(root, turn, turn.DurationSeconds).Translation * scale;

        // Measure the discrepancy in the final heading's local frame and
        // rotate it into field coordinates only once, when the turn begins.
        float inverseQuarter = -Math.Sign(actor.TurnDelta) * MathF.PI / 2;
        Vector3 delta = Vector3.TransformNormal(rest, FieldActorPose.Rotation(actor, 0f)) -
            Vector3.TransformNormal(end, FieldActorPose.Rotation(actor, inverseQuarter));
        actor.TurnOffset = Vector3.TransformNormal(delta, Matrix4x4.CreateRotationY(actor.TurnTarget * MathF.Tau / 256));
    }

    private void RestoreTurnPose(FieldActor actor)
    {
        if (actor.TurnStep == null && actor.TurnRemaining > 0 && actor.TurnDuration > 5 && actor.PlayingTurn)
        {
            int elapsed = actor.TurnDuration - actor.TurnRemaining;
            if (actor.TurnRemaining == 1 && actor.Animation.Speed > 0)
            {
                elapsed = Math.Max(elapsed, (actor.Animation.Frame * 16 + actor.Animation.Fraction) / actor.Animation.Speed);
            }
            PrepareTurnPose(actor, elapsed);
        }
    }
}
