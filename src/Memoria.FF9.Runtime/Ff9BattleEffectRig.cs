using System.Globalization;
using System.Numerics;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>Shares the skeleton, motion clips and transforms between effect callbacks and the arena.</summary>
internal sealed class Ff9BattleEffectRig(Ff9Resources resources)
{
    private readonly Dictionary<int, UnityAnimationClip> clips = [];
    private readonly Dictionary<int, UnityModel> models = [];
    public BattleEffectActorRules Motions => resources.Catalog.BattleModels.EffectActorRules;

    public UnityAnimationClip Clip(BattleUnit actor, int motion)
    {
        return Clip(Ff9BattlePose.Motion(resources, actor, motion));
    }

    // A named sequence or collapse motion can exist in the database
    // without a clip. Its animation clock runs, but it does not sample
    // the skeleton. Required rig and idle clips are still loaded directly.
    public (int Ticks, bool HoldPose) MotionTiming(int id)
    {
        return resources.HasAnimation(id) ? (Clip(id).FrameCount, false) : (1, true);
    }

    public UnityAnimationClip Clip(int id)
    {
        if (!clips.TryGetValue(id, out UnityAnimationClip? clip))
        {
            clip = resources.ReadAnimation(id);
            clips.Add(id, clip);
        }
        return clip;
    }

    public UnityModel Model(BattleUnit unit, bool? tranceModel = null)
    {
        int id = unit.Member is { } member ? resources.Catalog.BattleModels.PlayerModel(member.SerialId, tranceModel ?? unit.TranceModel) : resources.Catalog.Geometry.Resolve(unit.Monster!.ModelId);
        if (!models.TryGetValue(id, out UnityModel? model))
        {
            model = resources.ReadModel(id);
            models.Add(id, model);
        }
        return model;
    }

    public static Matrix4x4 World(BattleUnit unit, Vector3 position, Ff9BattleEffectPose? pose)
    {
        position.Y = -position.Y;
        Vector3 scale = pose?.AxisScale ?? new Vector3(pose?.Scale ?? unit.Scale);
        float heading = pose?.Heading ?? unit.Heading;
        float pitch = pose?.Pitch ?? 0;
        float roll = pose?.Roll ?? 0;
        // The imported rig faces down its local Y axis. Unity applies Euler rotations Z, X, Y.
        Matrix4x4 rotation = Matrix4x4.CreateRotationZ(MathF.PI + roll * MathF.PI / 180) * Matrix4x4.CreateRotationX(pitch * MathF.PI / 180) * Matrix4x4.CreateRotationY(heading * MathF.PI / 180);
        return Matrix4x4.CreateScale(scale / 4096f) * rotation * Matrix4x4.CreateTranslation(position);
    }

    public Matrix4x4 JointMatrix(BattleUnit unit, Ff9BattleEffectPose pose, int bone, bool? tranceModel = null, Matrix4x4? parent = null)
    {
        UnityModel model = Model(unit, tranceModel);
        int node = model.FindNode("bone" + bone.ToString("D3", CultureInfo.InvariantCulture));
        if (node < 0)
        {
            return Matrix4x4.Identity;
        }

        UnityAnimationClip clip = pose.AnimationId is int animation ? Clip(animation) : Clip(unit, pose.Motion);
        float time = SampleTime(clip, pose);
        int anchor = parent.HasValue ? model.FindNode("bone000") : -1;
        return model.TransformNode(node, clip, time, anchor) * (parent ?? World(unit, pose.Position, pose));
    }

    public static float SampleTime(UnityAnimationClip clip, Ff9BattleEffectPose pose)
    {
        return SampleTime(clip, pose.MotionFrame, !pose.AnimationId.HasValue);
    }

    public static float SampleTime(UnityAnimationClip clip, int tick, bool loop = true)
    {
        return SampleTime(tick, clip.FrameCount, clip.DurationSeconds, loop);
    }

    internal static float SampleTime(int tick, int frameCount, float duration, bool loop)
    {
        // The last frame is sampled before the counter resets and advances again.
        int frame = tick <= 0 ? 0 : loop ? (tick - 1) % frameCount + 1 : Math.Min(tick, frameCount);
        return frame / (float)frameCount * duration;
    }

    public void Clear()
    {
        clips.Clear();
        models.Clear();
    }
}
