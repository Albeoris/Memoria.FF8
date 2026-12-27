using System.Globalization;
using System.Numerics;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleRenderer
{
    internal ICrossoverAppearance? AppearanceProvider { get; set; }
    private readonly UnitySkinCache skins = new();
    private readonly ActorPasses passes = new(resources);

    private sealed class ActorPasses
    {
        private readonly Ff9Resources resources;
        private TriangleDetail? stone;
        public readonly UnityRenderState Body;
        public readonly UnityRenderState Fade;
        public readonly UnityRenderState Shadow;
        public readonly int[] Queues;

        public ActorPasses(Ff9Resources resources)
        {
            this.resources = resources;
            Body = Pass("StatusEffect", 0.5f, true);
            Fade = Pass("Abr_1", 0);
            Shadow = Pass("Abr_2", 0);
            Queues = new[] { Body.Queue, Fade.Queue, Shadow.Queue }.Distinct().Order().ToArray();

            UnityRenderState Pass(string name, float threshold, bool signed = false)
            {
                UnityRenderState pass = UnityRenderState.From(resources.ReadShaderPass("PSX/BattleMap_" + name));
                return pass with { Material = pass.Material with { MinimumAlpha = threshold, SignedAdd = signed } };
            }
        }

        public UnityRenderState Surface(bool fade, bool petrified)
        {
            if (fade)
            {
                return Fade;
            }
            if (!petrified)
            {
                return Body;
            }
            if (stone == null)
            {
                UnityTexture2D texture = resources.ReadBattleDetail();
                stone = new TriangleDetail(UnityTextureCache.Decode(texture), Vector2.One, Vector2.Zero, 0, 0.5f, 1) { Luminance = true, Sampler = texture.Sampler() };
            }
            return Body with { Material = Body.Material with { Detail = stone } };
        }
    }

    private sealed record Pose(UnityModel Model, Matrix4x4[] Transforms, Matrix4x4 World, bool Hidden, float Intensity)
    {
        internal CrossoverPose GuestPose { get; init; }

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

    private void DrawActor(ITriangleRenderer renderer, View view, BattleSceneFrame scene, BattleUnit unit, int queue)
    {
        if (unit.MasterSlot != unit.Slot)
        {
            if (queue == passes.Body.Queue)
            {
                BattleUnit main = scene.Units.Single(candidate => candidate.Slot == unit.MasterSlot);
                Pose shared = Resolve(scene, main);
                actors[unit.Slot] = shared;
                Vector3 joint = shared.Bone(unit.TargetBone).Translation;
                centers[unit.Slot] = view.Project(Vector3.Transform(joint, view.Camera));
                if (!shared.Hidden && !unit.Hidden)
                {
                    figureJoints[unit.Slot] = joint;
                    ProjectCountdown(view, unit, shared, effects.ActorPose(main.Slot));
                }
            }
            return;
        }
        Pose pose = Resolve(scene, unit);
        bool dissolving = unit.Knockout?.FadeRate != null;
        if (!pose.Hidden && unit.ShadowVisible && queue == (dissolving ? passes.Fade.Queue : passes.Shadow.Queue))
        {
            DrawShadow(renderer, view, unit, pose);
        }
        Ff9BattleEffectPose? effect = effects.ActorPose(unit.Slot);
        bool petrified = unit.Has(BattleCondition.Petrify);
        UnityRenderState body = passes.Surface(unit.SequenceFade.HasValue || dissolving || effect?.Translucent == true, petrified);
        UnityRenderState weaponState = passes.Surface(unit.SequenceFade.HasValue || dissolving || effect?.WeaponTranslucent == true, petrified);
        if (queue != body.Queue && queue != weaponState.Queue)
        {
            return;
        }
        Vector3 actorLight = ActorLight(unit, Math.Max(0, scene.Frame - 1) + resultFrame.GetValueOrDefault());
        BattleModelCatalog models = resources.Catalog.BattleModels;
        BattleWeaponMount? mount = unit.Monster is { } monster ? models.EnemyWeapon(monster.ModelId) : null;
        bool mapped = unit.Member is { } member && AppearanceProvider?.HasCharacter(member.Slot) == true;
        if (body.Queue == queue)
        {
            ProjectCountdown(view, unit, pose, effect);
            int hidden = (effect?.HiddenMeshes ?? unit.HiddenMeshes) | (mount?.HiddenMeshes ?? 0);
            int vanished = mount.HasValue && unit.Has(BattleCondition.Vanish) ? ushort.MaxValue : unit.VanishedMeshes;
            DrawBody(renderer, view, unit, pose, hidden, vanished, Light(effect?.ColorOffset), body, mapped ? AppearanceProvider : null);
        }
        if (mapped)
        {
            return;
        }
        ItemWeapon? equipment = mount is { } enemy ? resources.Party.Weapons[enemy.Weapon] : unit.Weapon;
        bool weaponHidden = effect?.WeaponHidden == true || mount.HasValue && (effect?.HiddenMeshes ?? unit.HiddenMeshes) == ushort.MaxValue;
        if (weaponState.Queue == queue && !pose.Hidden && !weaponHidden && equipment?.Model is string name)
        {
            if (!weapons.TryGetValue(name, out IReadOnlyList<UnityModelPart>? weapon))
            {
                weapons.Add(name, weapon = resources.ReadWeapon(name).Pose());
            }
            int bone = mount?.Bone ?? models.WeaponBone(unit.Member!.SerialId);
            Matrix4x4 weaponCamera = pose.Bone(bone) * view.Camera;
            Vector3 weaponLight = Light(effect?.WeaponColorOffset);
            foreach (UnityModelPart part in weapon)
            {
                DrawMesh(renderer, view, part, weaponCamera, new Vector4(weaponLight, 1), Vector2.Zero, weaponState, affine: true);
            }
        }

        Vector3 Light(Vector3? offset) => Vector3.Clamp(actorLight + offset.GetValueOrDefault(), Vector3.Zero, new Vector3(255)) * (pose.Intensity / 255);
    }

    private void DrawBody(ITriangleRenderer renderer, View view, BattleUnit unit, Pose pose, int hiddenMeshes, int vanishedMeshes, Vector3 light, UnityRenderState state, ICrossoverAppearance? provider)
    {
        UnityModel model = pose.Model;
        int geometry = unit.Member is { } player ? resources.Catalog.BattleModels.PlayerGeometry(player.SerialId, unit.TranceModel) : unit.Monster!.ModelId;
        bool? shortHair = resources.Party.Appearance.BattleHair(resources.Catalog.Geometry, geometry, unit.Member?.SerialId);
        if (provider is null)
        {
            textures.Animate(unit.Slot, geometry, model, unit.TextureFrame + resultFrame.GetValueOrDefault(), unit.TextureAnimations, blink: false);
        }
        Matrix4x4 camera = pose.World * view.Camera;
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        bool visible = false;
        foreach (UnityModelPart part in skins.Update(model, pose.Transforms))
        {
            if (hiddenMeshes == ushort.MaxValue || !Ff9ModelVisibility.ActorVisible(model, part.NodeIndex, false, shortHair, unit.Member?.SerialId != 1, hiddenMeshes))
            {
                continue;
            }
            foreach (int i in part.Indices)
            {
                min = Vector3.Min(min, part.Vertices[i]);
                max = Vector3.Max(max, part.Vertices[i]);
            }
            if (!pose.Hidden && (vanishedMeshes == 0 || Ff9ModelVisibility.GroupVisible(model, part.NodeIndex, vanishedMeshes)))
            {
                visible = true;
                if (provider is null)
                {
                    DrawMesh(renderer, view, part, camera, new Vector4(light, 1), Vector2.Zero, state, affine: true);
                }
            }
        }

        if (visible && provider is not null)
        {
            CrossoverActorMesh mesh = provider.Sample(unit.Member!.Slot, pose.GuestPose);
            Matrix4x4 transform = mesh.Fit(CrossoverUnityActor.HostHeight(model)) * camera;
            foreach (CrossoverActorPart part in mesh.Parts)
            {
                TriangleMaterial material = state.Material with { Texture = part.Material.Texture, Sampler = part.Material.Sampler };
                ReadOnlySpan<CameraSpaceVertex> vertices = cameraMesh.Transform(part.Positions, part.Uvs, transform, new Vector4(light, 1), Vector2.One, Vector2.Zero, colors: part.Colors);
                CameraSpaceMesh.Draw(renderer, vertices, part.Indices, view.Width, view.Height, view.Focal, material, cull: false, affine: true);
            }
        }

        Vector3 center = min.X <= max.X ? (min + max) * 0.5f : Vector3.Zero;
        centers[unit.Slot] = view.Project(Vector3.Transform(center, camera));
        if (!pose.Hidden)
        {
            int bone = model.FindNode("bone" + unit.TargetBone.ToString("D3", CultureInfo.InvariantCulture));
            Vector3 local = bone < 0 ? center : pose.Transforms[bone].Translation;
            figureJoints[unit.Slot] = Vector3.Transform(local, pose.World);
        }
    }

    private Pose Resolve(BattleSceneFrame scene, BattleUnit unit)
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
        if (scene.Battle.VisualAttachment(unit) is { } attachment)
        {
            BattleUnit other = scene.Units.Single(candidate => candidate.Slot == attachment.Parent);
            world = Resolve(scene, other).Bone(attachment.Bone);
            anchor = model.FindNode("bone000");
        }
        else
        {
            Vector3 position = effect?.Position ?? Ff9BattlePose.Origin(unit, players, scene.Battle.Resources.Scene.Patterns[scene.Battle.PatternIndex], Math.Max(0, scene.Frame - 1));
            world = Ff9BattleEffectRig.World(unit, position, effect);
        }

        int motion = effect?.Motion ?? Ff9BattlePose.StandMotion(unit);
        UnityAnimationClip clip = effect?.AnimationId is int animation ? effects.Rig.Clip(animation) : effects.Rig.Clip(unit, motion);
        int tick = Ff9BattlePose.AnimationTick(unit, openingFrame, resultFrame.GetValueOrDefault());
        int motionFrame = effect?.MotionFrame ?? tick;
        float sample = effect != null ? Ff9BattleEffectRig.SampleTime(clip, effect) : Ff9BattleEffectRig.SampleTime(clip, tick);
        float intensity = 1;
        if (resultFrame is int elapsedTicks && scene.Battle.Result == 1)
        {
            if (scene.Battle.VictoryPose && unit.Member is { VictoryPose: > 0 } && unit.CanFight && !unit.Expelled)
            {
                motion = CrossoverUnityActor.Win;
                motionFrame = elapsedTicks;
                clip = effects.Rig.Clip(unit, motion);
                if (elapsedTicks >= clip.FrameCount)
                {
                    elapsedTicks -= clip.FrameCount;
                    motion = CrossoverUnityActor.WinLoop;
                    clip = effects.Rig.Clip(unit, motion);
                    elapsedTicks %= clip.FrameCount;
                }
                sample = clip.DurationSeconds * elapsedTicks / clip.FrameCount;
            }
        }
        else if (unit.Knockout is { } fall)
        {
            clip = effects.Rig.Clip(unit, fall.Motion);
            motion = fall.Motion;
            motionFrame = fall.Frame;
            sample = Ff9BattleEffectRig.SampleTime(clip, fall.Frame, loop: false);
            intensity = (fall.FadeRate ?? 32) / 32f;
        }
        else if (effect == null && LastHit(scene, unit) is { } impact)
        {
            UnityAnimationClip hit = effects.Rig.Clip(unit, impact.Motion);
            int elapsed = Math.Max(0, scene.Frame - impact.Frame - 1) + resultFrame.GetValueOrDefault();
            if (elapsed < hit.FrameCount)
            {
                clip = hit;
                motion = impact.Motion;
                motionFrame = elapsed;
                sample = Ff9BattleEffectRig.SampleTime(hit, elapsed, loop: false);
            }
        }
        if (unit.SequenceFade is int fadeLevel)
        {
            intensity *= fadeLevel / 32f;
        }
        CrossoverMotion guestMotion = CrossoverUnityActor.BattleMotion(motion, unit.Alive);
        CrossoverPose sampled = new(guestMotion, motionFrame, guestMotion is CrossoverMotion.Hit or CrossoverMotion.Knockout or CrossoverMotion.Attack or CrossoverMotion.Cast or CrossoverMotion.Item ? clip.FrameCount : 0);
        Pose pose = new(model, model.Transforms(clip, sample, anchor), world, (effect?.Hidden ?? unit.Hidden) || intensity <= 0, intensity)
        {
            GuestPose = GuestPose(sampled, unit.Slot, scene.Frame - 1, scene.Battle.CurrentTiming, scene.Battle.PerformingGuestCommand, scene.Battle.GuestChargeFrame(unit.Slot))
        };
        actors[unit.Slot] = pose;
        return pose;
    }

    internal static CrossoverPose GuestPose(CrossoverPose sampled, int slot, int tick, BattleCommandTiming? timing, BattleGuestCommand? command, int? chargeFrame)
    {
        if (sampled.Motion is CrossoverMotion.Hit or CrossoverMotion.Knockout or CrossoverMotion.Victory or CrossoverMotion.Escape)
        {
            return sampled;
        }
        if (chargeFrame is int charging)
        {
            return new(CrossoverMotion.Summon, charging);
        }
        if (timing == null || timing.Slot != slot || tick < timing.Start || tick >= timing.End)
        {
            return sampled;
        }
        CrossoverMotion motion = timing.Kind switch
        {
            BattleActionKind.Steal => CrossoverMotion.Steal,
            BattleActionKind.Throw => CrossoverMotion.Throw,
            BattleActionKind.Spell when command is { UseWeapon: true, Steal: true } => CrossoverMotion.Mug,
            BattleActionKind.Attack or BattleActionKind.Spell when command?.UseWeapon == true => CrossoverMotion.Attack,
            BattleActionKind.Spell when command?.Steal == true && command.Attack.Program == 0 => CrossoverMotion.Steal,
            BattleActionKind.Spell when command?.Charge != null => CrossoverMotion.Summon,
            BattleActionKind.Spell when command is { Presentation: null } => (command.Attack.Category & 8) != 0 ? CrossoverMotion.Attack : CrossoverMotion.Cast,
            _ => sampled.Motion
        };
        if (motion is not (CrossoverMotion.Attack or CrossoverMotion.Steal or CrossoverMotion.Mug or CrossoverMotion.Throw or CrossoverMotion.Cast or CrossoverMotion.Summon))
        {
            return sampled;
        }
        if (command is { Presentation: null } || motion is CrossoverMotion.Steal or CrossoverMotion.Throw)
        {
            return new(motion, tick - timing.Start, timing.End - timing.Start, timing.Impact - timing.Start);
        }
        int contact = timing.Impact - tick + checked((int)sampled.Frame);
        return sampled with { Motion = motion, Contact = contact };
    }

    private static BattleImpact? LastHit(BattleSceneFrame scene, BattleUnit unit)
    {
        BattleImpact? result = null;
        for (int i = 0; i < scene.Units.Count; i++)
        {
            BattleUnit target = scene.Units[i];
            if (target.MasterSlot == unit.Slot && target.LastImpact is { HasHitMotion: true } hit && (!result.HasValue || result.Value.Frame < hit.Frame))
            {
                result = target == unit ? hit : hit with { Motion = 2 + unit.StandAnimation };
            }
        }
        return result;
    }
}
