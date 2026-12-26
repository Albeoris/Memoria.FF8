using System.Globalization;
using System.Numerics;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime;

public sealed record FieldActorPose(UnityModel Model, Matrix4x4[] Transforms, Matrix4x4 World)
{
    public static Matrix4x4 Rotation(FieldActor actor)
    {
        float heading = (actor.Direction * 16 + actor.WalkRemainder) * MathF.Tau / 4096;
        return Matrix4x4.CreateRotationX(actor.Pitch * MathF.Tau / 256) * Matrix4x4.CreateRotationY(heading) * Matrix4x4.CreateRotationZ(actor.Roll * MathF.Tau / 256);
    }

    public Matrix4x4 Attachment(int boneIndex, Vector3 offset)
    {
        int bone = Model.FindNode("bone" + boneIndex.ToString("D3", CultureInfo.InvariantCulture));
        if (bone < 0)
        {
            throw new InvalidDataException($"Missing attachment bone {boneIndex} on model {Model.Name}.");
        }
        return Matrix4x4.CreateTranslation(offset) * Transforms[bone] * World;
    }
}

/// <summary>Resolves each carrier once per pass even when its own meshes are hidden.</summary>
public sealed class FieldActorPoses
{
    private readonly Dictionary<int, FieldActorPose?> current = [];

    public void Clear() => current.Clear();

    public FieldActorPose Resolve(Ff9Resources resources, FieldResources field, FieldState state, int id, int frame, IReadOnlySet<int>? moving = null)
    {
        if (current.TryGetValue(id, out FieldActorPose? existing))
        {
            return existing ?? throw new InvalidDataException($"Cyclic field actor attachment at object {id}.");
        }
        current.Add(id, null);

        FieldActor actor = state.Actors[id];
        UnityModel model = field.Motions?.ReadModel(actor.Model) ?? resources.ReadModel(resources.Catalog.Geometry.Resolve(actor.Model));
        int anchor = -1;
        Matrix4x4 world;
        if (actor.ParentId is int parentId && state.Actors.TryGetValue(parentId, out FieldActor? parent) && parent.Model >= 0)
        {
            FieldActorPose carrier = Resolve(resources, field, state, parentId, frame, moving);
            anchor = model.FindNode("bone000");
            if (anchor < 0)
            {
                throw new InvalidDataException($"Missing attachment root on field actor {id}.");
            }
            world = carrier.Attachment(actor.ParentBone, actor.ParentOffset);
        }
        else
        {
            // Models reflect local X. Their Y is already positive down, like the walkmesh.
            Vector3 scale = new(-(sbyte)actor.Scale.X, (sbyte)actor.Scale.Y, (sbyte)actor.Scale.Z);
            world = Matrix4x4.CreateScale(scale / 64f) * FieldActorPose.Rotation(actor) * Matrix4x4.CreateTranslation(actor.Position);
        }

        bool walking = moving?.Contains(id) ?? (actor.PreviousPosition.HasValue && actor.PreviousPosition.Value != actor.Position);
        Matrix4x4[] transforms = Sample(resources, field, model, actor, frame, anchor, walking);
        FieldActorPose pose = new(model, transforms, world);
        current[id] = pose;
        return pose;
    }

    private static Matrix4x4[] Sample(Ff9Resources resources, FieldResources field, UnityModel model, FieldActor actor, int frame, int anchor, bool moving)
    {
        FieldAnimationState animation = actor.Animation;
        int clipId = animation.Clip;
        if (clipId < 0)
        {
            clipId = actor.Idle;
            if (moving && actor.Walk > 0)
            {
                clipId = actor.Speed >= 60 && actor.Run > 0 ? actor.Run : actor.Walk;
            }

            if (clipId <= 0)
            {
                return model.Transforms(anchor: anchor);
            }
        }

        UnityAnimationClip clip = field.Motions?.Read(clipId) ?? resources.ReadAnimation(clipId);
        return model.Transforms(clip, animation.SampleTime(clip, frame), anchor);
    }
}
