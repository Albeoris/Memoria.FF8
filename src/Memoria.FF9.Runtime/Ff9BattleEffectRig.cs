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

    public UnityAnimationClip Clip(BattleUnit actor, int motion)
    {
        return Clip(Ff9BattlePose.Motion(resources, actor, motion));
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

    public static Matrix4x4 World(BattleUnit unit, Vector3 position, float heading, int? scale = null)
    {
        position.Y = -position.Y;
        return Matrix4x4.CreateScale(Ff9BattlePose.Scale(unit, scale) / 4096f) * Matrix4x4.CreateRotationZ(MathF.PI) * Matrix4x4.CreateRotationY(heading * MathF.PI / 180) * Matrix4x4.CreateTranslation(position);
    }

    public Vector3 Joint(BattleUnit unit, Ff9BattleEffectPose pose, int bone, bool? tranceModel = null)
    {
        UnityModel model = Model(unit, tranceModel);
        int node = model.FindNode("bone" + bone.ToString("D3", CultureInfo.InvariantCulture));
        if (node < 0)
        {
            return Vector3.Zero;
        }

        UnityAnimationClip clip = pose.AnimationId is int animation ? Clip(animation) : Clip(unit, pose.Motion);
        float time = SampleTime(clip, pose);
        Vector3 local = model.Transforms(clip, time)[node].Translation;
        Vector3 world = Vector3.Transform(local, World(unit, pose.Position, pose.Heading, pose.Scale));
        return new Vector3(world.X, -world.Y, world.Z);
    }

    public static float SampleTime(UnityAnimationClip clip, Ff9BattleEffectPose pose)
    {
        if (clip.DurationSeconds <= 0)
        {
            return 0;
        }
        float seconds = pose.MotionFrame / clip.SampleRate;
        return pose.AnimationId.HasValue ? Math.Min(seconds, clip.DurationSeconds) : seconds % clip.DurationSeconds;
    }

    public void Clear()
    {
        clips.Clear();
        models.Clear();
    }
}
