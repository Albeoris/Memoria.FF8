using System.Globalization;
using System.Numerics;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleRenderer
{
    private readonly UnitySkinCache skins = new();
    private static readonly UnityRenderState SequenceBlend = new(0, new TriangleMaterial(null, TriangleBlend.QuarterAdd, TriangleDepthComparison.GreaterEqual, false, 0.5f, TriangleSampler.LinearWrap), true);

    private sealed record Pose(UnityModel Model, Matrix4x4[] Transforms, Matrix4x4 World, bool Hidden, float Intensity)
    {
        public Matrix4x4 Bone(int index)
        {
            string name = "bone" + index.ToString("D3", CultureInfo.InvariantCulture);
            int node = Model.FindNode(name);
            if (node < 0)
            {
                throw new InvalidDataException($"Missing battle joint {name} on model {Model.Name}.");
            }
            return Transforms[node] * World;
        }
    }

    private void DrawActor(ITriangleRenderer renderer, View view, Ff9Battle battle, BattleUnit unit)
    {
        Pose pose = Resolve(battle, unit);
        UnityModel model = pose.Model;
        Ff9BattleEffectPose? effect = effects.ActorPose(unit.Slot);
        UnityRenderState? state = unit.SequenceFade.HasValue || effect?.Translucent == true ? SequenceBlend : null;
        Vector3 light = (environment.Light + (effect?.ColorOffset ?? Vector3.Zero)) * (pose.Intensity / 128);
        int geometry = unit.Member is { } player ? resources.Catalog.BattleModels.PlayerGeometry(player.SerialId) : unit.Monster!.ModelId;
        textures.Animate(unit.Slot, geometry, model, battle.Frame + victoryFrame.GetValueOrDefault(), unit.TextureAnimations, blink: false);
        if (!pose.Hidden && unit.ShadowVisible)
        {
            DrawShadow(renderer, view, unit, pose);
        }
        Matrix4x4 camera = pose.World * view.Camera;
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        foreach (UnityModelPart part in skins.Update(model, pose.Transforms))
        {
            if (!Visible(model, part.NodeIndex, effect?.HiddenMeshes ?? unit.HiddenMeshes))
            {
                continue;
            }
            foreach (int i in part.Indices)
            {
                min = Vector3.Min(min, part.Vertices[i]);
                max = Vector3.Max(max, part.Vertices[i]);
            }
            if (!pose.Hidden)
            {
                DrawMesh(renderer, view, part, camera, light, state: state);
            }
        }

        Vector3 center = min.X <= max.X ? (min + max) * 0.5f : Vector3.Zero;
        centers[unit.Slot] = view.Project(Vector3.Transform(center, camera));
        if (!pose.Hidden && unit.Weapon?.Model is string name && unit.Member is { } member)
        {
            if (!weapons.TryGetValue(name, out IReadOnlyList<UnityModelPart>? weapon))
            {
                weapons.Add(name, weapon = resources.ReadWeapon(name).Pose());
            }
            Matrix4x4 weaponCamera = pose.Bone(resources.Catalog.BattleModels.WeaponBone(member.SerialId)) * view.Camera;
            Vector3 weaponLight = (environment.Light + (effect?.WeaponColorOffset ?? Vector3.Zero)) * (pose.Intensity / 128);
            UnityRenderState? weaponState = unit.SequenceFade.HasValue || effect?.WeaponTranslucent == true ? SequenceBlend : null;
            foreach (UnityModelPart part in weapon)
            {
                DrawMesh(renderer, view, part, weaponCamera, weaponLight, state: weaponState);
            }
        }
    }

    private Pose Resolve(Ff9Battle battle, BattleUnit unit)
    {
        if (actors.TryGetValue(unit.Slot, out Pose? cached))
        {
            return cached ?? throw new InvalidDataException($"Battle attachment cycle at slot {unit.Slot}.");
        }
        actors.Add(unit.Slot, null);
        UnityModel model = effects.Rig.Model(unit);

        Ff9BattleEffectPose? effect = effects.ActorPose(unit.Slot);
        Matrix4x4 world;
        int anchor = -1;
        if (unit.AttachedTo is int owner)
        {
            BattleUnit other = battle.Units.Single(candidate => candidate.Slot == owner);
            world = Resolve(battle, other).Bone(unit.AttachmentBone);
            anchor = model.FindNode("bone000");
        }
        else
        {
            Vector3 position = effect?.Position ?? Ff9BattlePose.Origin(unit, players, battle.Resources.Scene.Patterns[battle.PatternIndex]);
            world = Ff9BattleEffectRig.World(unit, position, effect?.Heading ?? unit.Heading, effect?.Scale);
        }

        int motion = effect?.Motion ?? StandMotion(unit);
        UnityAnimationClip clip = effect?.AnimationId is int animation ? effects.Rig.Clip(animation) : effects.Rig.Clip(unit, motion);
        float seconds = (battle.Frame + openingFrame + victoryFrame.GetValueOrDefault()) / (float)Ff9Session.FieldTicksPerSecond;
        float sample = effect != null ? Ff9BattleEffectRig.SampleTime(clip, effect) : clip.DurationSeconds > 0 ? seconds % clip.DurationSeconds : 0;
        float intensity = 1;
        if (victoryFrame is int elapsedTicks)
        {
            if (battle.VictoryPose && unit.Member is { VictoryPose: > 0 } && unit.CanFight && !unit.Expelled)
            {
                clip = effects.Rig.Clip(unit, 18);
                sample = elapsedTicks / (float)Ff9Session.FieldTicksPerSecond;
                if (sample >= clip.DurationSeconds)
                {
                    sample -= clip.DurationSeconds;
                    clip = effects.Rig.Clip(unit, 19);
                    sample = clip.DurationSeconds > 0 ? sample % clip.DurationSeconds : 0;
                }
            }
        }
        else if (effect == null && unit.LastImpact is { Damage: > 0 } impact)
        {
            UnityAnimationClip hit = effects.Rig.Clip(unit, impact.Motion);
            float elapsed = Math.Max(0, battle.Frame - impact.Frame - 1) / (float)Ff9Session.FieldTicksPerSecond;
            if (elapsed < hit.DurationSeconds)
            {
                clip = hit;
                sample = elapsed;
            }
            else if (!unit.Alive && unit.Monster is { } enemy && (enemy.Flags & 1) == 0)
            {
                // Death on hit freezes the final damage key. Other monsters play
                // a separate collapse clip before the sixteen-step fade.
                bool collapse = (enemy.Flags & 2) == 0;
                clip = collapse ? effects.Rig.Clip(unit, 4 + unit.StandAnimation) : hit;
                float afterHit = elapsed - hit.DurationSeconds;
                sample = collapse ? Math.Min(afterHit, clip.DurationSeconds) : hit.DurationSeconds;
                float fade = (afterHit - (collapse ? clip.DurationSeconds : 0)) * Ff9Session.FieldTicksPerSecond;
                intensity = 1 - Math.Clamp(fade / 16, 0, 1);
            }
        }
        if (unit.SequenceFade is int fadeLevel)
        {
            intensity *= fadeLevel / 32f;
        }
        Pose pose = new(model, model.Transforms(clip, sample, anchor), world, (effect?.Hidden ?? unit.Hidden) || intensity <= 0, intensity);
        actors[unit.Slot] = pose;
        return pose;
    }

    private static int StandMotion(BattleUnit unit)
    {
        if (!unit.IsPlayer)
        {
            return unit.StandAnimation;
        }
        if (!unit.Alive)
        {
            return 4;
        }
        if ((unit.Status & (1 << 15)) != 0)
        {
            return 13;
        }
        return (unit.Status & (1 << 9)) != 0 ? 1 : unit.StandAnimation;
    }

    private static bool Visible(UnityModel model, int index, int hiddenMeshes)
    {
        while (index >= 0)
        {
            UnityModelNode node = model.Nodes[index];
            if (node.Name == "field_model" || !node.Active)
            {
                return false;
            }
            if (node.Name.StartsWith("mesh", StringComparison.Ordinal) && int.TryParse(node.Name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int mesh) && mesh < 32 && (hiddenMeshes & (1 << mesh)) != 0)
            {
                return false;
            }
            index = node.ParentIndex;
        }
        return true;
    }
}
