using System.Globalization;
using System.Numerics;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class FieldActor
{
    internal int AutomaticMotion(bool moving)
    {
        if (!moving || Walk <= 0)
        {
            return Idle;
        }
        return Speed >= 60 && Run > 0 ? Run : Walk;
    }

    public int CurrentMotion(bool moving) => Animation.Clip >= 0 ? Animation.Clip : AutomaticMotion(moving);
}

public sealed record FieldActorPose(UnityModel Model, Matrix4x4[] Transforms, Matrix4x4 World)
{
    internal static Vector3 ModelScale(FieldActor actor) => new Vector3(-(sbyte)actor.Scale.X, (sbyte)actor.Scale.Y, (sbyte)actor.Scale.Z) / 64f;

    public static Matrix4x4 Rotation(FieldActor actor, bool yUp = false) => Rotation(actor, actor.PoseHeading(), yUp);

    internal static Matrix4x4 Rotation(FieldActor actor, float heading, bool yUp = false)
    {
        float unit = (yUp ? -1 : 1) * MathF.Tau / 256;
        return Matrix4x4.CreateRotationX(actor.Pitch * unit) * Matrix4x4.CreateRotationY(heading) * Matrix4x4.CreateRotationZ(actor.Roll * unit);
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

    // A renderer can move attachment points to its displayed skeleton. Resolve this
    // before caching the carrier, including when a child is drawn before its parent.
    internal Action<int, FieldActor, FieldActorPose, bool>? PrepareAppearance { get; set; }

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
            world = Matrix4x4.CreateScale(FieldActorPose.ModelScale(actor)) * FieldActorPose.Rotation(actor) * Matrix4x4.CreateTranslation(actor.Position);
        }

        bool walking = moving?.Contains(id) ?? (actor.PreviousPosition.HasValue && actor.PreviousPosition.Value != actor.Position);
        Matrix4x4[] transforms = Sample(resources, field, model, actor, frame, anchor, walking);
        if (actor.LookAt is Vector3 target)
        {
            int neck = resources.Catalog.Geometry.Dimensions(actor.Model).NeckBone;
            AdjustGaze(model, transforms, world, actor, neck, target);
        }
        if (actor.RiderOffset is Vector3 seat && actor.AnimationLeader is int leader && state.Actors.TryGetValue(leader, out FieldActor? mount) && mount.Model >= 0)
        {
            FieldActorPose carrier = Resolve(resources, field, state, leader, frame, moving);
            int root = model.FindNode("bone000");
            if (root < 0)
            {
                throw new InvalidDataException($"Missing rider root on field actor {id}.");
            }
            Vector3 destination = carrier.Attachment(0, Vector3.Zero).Translation + seat;
            world.Translation = carrier.World.Translation;
            Vector3 currentRoot = Vector3.Transform(transforms[root].Translation, world);
            TranslateBranch(model, transforms, root, world, destination - currentRoot);
        }
        float scaleY = anchor < 0 ? -(sbyte)actor.Scale.Y / 64f : 1;
        Vector3 shift = resources.FieldActors.RootShift(field.Id, actor.Model, scaleY);
        if (shift != Vector3.Zero)
        {
            int root = model.FindNode("bone000");
            if (root < 0)
            {
                throw new InvalidDataException($"Missing model offset root on field actor {id}.");
            }

            // Unity's local Translate uses the animated direction without inheriting
            // model scale. Convert that Y-up direction to the field basis before yaw.
            if (Matrix4x4.Decompose(transforms[root], out _, out Quaternion rotation, out _))
            {
                Vector3 direction = Vector3.Transform(shift, rotation);
                direction.Y = -direction.Y;
                TranslateBranch(model, transforms, root, world, Vector3.TransformNormal(direction, FieldActorPose.Rotation(actor)));
            }
        }
        if (actor.TurnOffset is Vector3 offset && actor.PlayingTurn && actor.Animation.FrameCount > 1)
        {
            int root = model.FindNode("bone000");
            if (root < 0)
            {
                throw new InvalidDataException($"Missing turn root on field actor {id}.");
            }
            float fraction = Math.Clamp(actor.Animation.Frame / (float)(actor.Animation.FrameCount - 1), 0, 1);
            TranslateBranch(model, transforms, root, world, offset * fraction);
        }
        FieldActorPose pose = new(model, transforms, world);
        PrepareAppearance?.Invoke(id, actor, pose, walking);
        current[id] = pose;
        return pose;
    }

    private static void TranslateBranch(UnityModel model, Matrix4x4[] transforms, int bone, Matrix4x4 world, Vector3 displacement)
    {
        if (!Matrix4x4.Invert(world, out Matrix4x4 inverse))
        {
            return;
        }

        Vector3 local = Vector3.TransformNormal(displacement, inverse);
        model.TransformBranch(transforms, bone, Matrix4x4.CreateTranslation(local));
    }

    private static void AdjustGaze(UnityModel model, Matrix4x4[] transforms, Matrix4x4 world, FieldActor actor, int neck, Vector3 target)
    {
        int joint = model.FindNode("bone" + neck.ToString("D3", CultureInfo.InvariantCulture));
        if (joint < 0 || !Matrix4x4.Invert(transforms[joint], out Matrix4x4 inverse))
        {
            return;
        }

        Matrix4x4 bind = transforms[joint];
        Vector3 delta = target - Vector3.Transform(bind.Translation, world);
        float horizontal = new Vector2(delta.X, delta.Z).Length();
        float pitch = MathF.Atan2(delta.Y, horizontal);
        int heading = actor.TurnRemaining > 0 ? actor.TurnTarget * 16 : actor.Direction * 16 + actor.WalkRemainder;
        float yaw = heading * MathF.Tau / 4096 - MathF.Atan2(-delta.X, -delta.Z);

        // Unity applies yaw in world space but pitch around the animated joint's local X.
        // Convert through the rotation alone, without the model's reflected field scale.
        Matrix4x4 basis = FieldActorPose.Rotation(actor, yUp: true);
        Matrix4x4 rotated = Matrix4x4.CreateRotationX(pitch) * bind * basis * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.Transpose(basis);
        rotated.Translation = bind.Translation;
        model.TransformBranch(transforms, joint, inverse * rotated);
    }

    private static Matrix4x4[] Sample(Ff9Resources resources, FieldResources field, UnityModel model, FieldActor actor, int frame, int anchor, bool moving)
    {
        FieldAnimationState animation = actor.Animation;
        int clipId = actor.CurrentMotion(moving);
        if (animation.Clip < 0 && clipId <= 0)
        {
            return model.Transforms(anchor: anchor);
        }

        UnityAnimationClip clip = field.Motions?.Read(clipId) ?? resources.ReadAnimation(clipId);
        return model.Transforms(clip, animation.SampleTime(clip, frame), anchor);
    }
}
