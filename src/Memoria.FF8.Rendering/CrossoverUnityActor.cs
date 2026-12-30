using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

/// <summary>Samples the installed rig directly. Neither field nor battle scripts are executed by an appearance.</summary>
internal sealed class CrossoverUnityActor
{
    // PlayerMotionIndex selects a column of the installed btl_mot table, not a Unity clip ID.
    private const int Idle = 0;
    private const int Weakened = 1;
    private const int Damage = 2;
    private const int HeavyDamage = 3;
    private const int Disabled = 4;
    private const int Defence = 13;
    private const int Escape = 17;
    internal const int Win = 18;
    internal const int WinLoop = 19;
    private const int Attack = 23;
    private const int Chant = 27;
    private const int Magic = 28;
    private const int Item = 31;

    internal static CrossoverMotion BattleMotion(int motion, bool alive)
    {
        if (!alive && motion is not (Damage or HeavyDamage))
        {
            return CrossoverMotion.Knockout;
        }
        return motion switch
        {
            Weakened => CrossoverMotion.Weakened,
            Damage or HeavyDamage => CrossoverMotion.Hit,
            Disabled => CrossoverMotion.Knockout,
            Attack => CrossoverMotion.Attack,
            Escape => CrossoverMotion.Escape,
            Defence => CrossoverMotion.Guard,
            Win or WinLoop => CrossoverMotion.Victory,
            Chant or Magic => CrossoverMotion.Cast,
            Item => CrossoverMotion.Item,
            _ => CrossoverMotion.Battle
        };
    }

    private readonly Ff9ModelTextures textures;
    private readonly UnitySkinCache skins = new();
    private readonly UnityModel model;
    internal UnityModel Model => model;
    internal string Geometry { get; }
    internal Matrix4x4[] ReferencePose() => model.Transforms(idle);
    private readonly bool? shortHair;
    private readonly bool battleEquipment;
    private readonly bool field;
    private readonly Dictionary<CrossoverMotion, UnityAnimationClip> clips = [];
    private readonly UnityAnimationClip idle;
    private readonly UnityAnimationClip? victoryLoop;
    private readonly IReadOnlyList<UnityModelPart> weapon = [];
    private readonly int weaponNode;
    private readonly float height;
    private sealed record Height(float Value);
    private static readonly ConditionalWeakTable<UnityModel, Height> Heights = new();

    internal static float HostHeight(UnityModel model)
    {
        return Heights.GetValue(model, static key => new Height(CrossoverActorMesh.Measure(key.Pose().SelectMany(part => part.Vertices)))).Value;
    }

    internal CrossoverUnityActor(Ff9Resources resources, PartyMember member, bool battle, IEnumerable<int>? visibleModels = null, bool trance = false)
    {
        textures = new Ff9ModelTextures(resources);
        BattleModelCatalog models = resources.Catalog.BattleModels;
        GeometryCatalog catalog = resources.Catalog.Geometry;
        int serial = member.SerialId;
        int geometry = models.PlayerGeometry(serial, battle && trance);
        battleEquipment = battle && serial != 1;
        if (!battle && catalog.TryPartyField(member.CharacterId, out int fieldModel, out string stem, geometry, visibleModels))
        {
            // A costume may supply only a subset of the character's locomotion clips.
            string costume = catalog.Names[fieldModel][4..];
            ReadLocomotion(costume);
            if (costume != stem)
            {
                ReadLocomotion(stem);
            }
            field = clips.ContainsKey(CrossoverMotion.Standing);
            if (field)
            {
                geometry = fieldModel;
            }
            else
            {
                clips.Clear();
            }

            void ReadLocomotion(string bank)
            {
                Dictionary<string, CrossoverMotion> names = new(StringComparer.OrdinalIgnoreCase)
                {
                    [$"ANH_{bank}_IDLE"] = CrossoverMotion.Standing,
                    [$"ANH_{bank}_WALK"] = CrossoverMotion.Walking,
                    [$"ANH_{bank}_RUN"] = CrossoverMotion.Running
                };
                foreach ((int id, string animation) in resources.Catalog.Animations)
                {
                    if (names.TryGetValue(animation, out CrossoverMotion motion) && !clips.ContainsKey(motion) && resources.HasAnimation(id))
                    {
                        clips.Add(motion, resources.ReadAnimation(id));
                    }
                }
            }
        }
        int resolved = catalog.Resolve(geometry);
        model = resources.ReadModel(resolved);
        Geometry = catalog.Names[resolved];
        shortHair = resources.Party.Appearance.BattleHair(catalog, geometry, serial);
        idle = field ? clips[CrossoverMotion.Standing] : resources.ReadAnimation(models.PlayerMotion(serial, Idle));
        if (battle)
        {
            clips.Add(CrossoverMotion.Weakened, resources.ReadAnimation(models.PlayerMotion(serial, Weakened)));
            clips.Add(CrossoverMotion.Hit, resources.ReadAnimation(models.PlayerMotion(serial, Damage)));
            clips.Add(CrossoverMotion.Attack, resources.ReadAnimation(models.PlayerMotion(serial, Attack)));
            clips.Add(CrossoverMotion.Mug, clips[CrossoverMotion.Attack]);
            clips.Add(CrossoverMotion.Knockout, resources.ReadAnimation(models.PlayerMotion(serial, Disabled)));
            clips.Add(CrossoverMotion.Cast, resources.ReadAnimation(models.PlayerMotion(serial, Magic)));
            clips.Add(CrossoverMotion.Summon, resources.ReadAnimation(models.PlayerMotion(serial, Chant)));
            clips.Add(CrossoverMotion.Item, resources.ReadAnimation(models.PlayerMotion(serial, Item)));
            clips.Add(CrossoverMotion.Throw, clips[CrossoverMotion.Item]);
            clips.Add(CrossoverMotion.Guard, resources.ReadAnimation(models.PlayerMotion(serial, Defence)));
            clips.Add(CrossoverMotion.Escape, resources.ReadAnimation(models.PlayerMotion(serial, Escape)));
            clips.Add(CrossoverMotion.Victory, resources.ReadAnimation(models.PlayerMotion(serial, Win)));
            victoryLoop = resources.ReadAnimation(models.PlayerMotion(serial, WinLoop));
            int item = member.Equipment[0];
            if ((uint)item < resources.Party.Weapons.Length && resources.Party.Weapons[item].Model is string name)
            {
                weapon = resources.ReadWeapon(name).Pose();
                int bone = models.WeaponBone(serial);
                weaponNode = model.FindNode("bone" + bone.ToString("D3", CultureInfo.InvariantCulture));
                if (weaponNode < 0)
                {
                    throw new InvalidDataException($"Missing battle joint {bone} on model {model.Name}.");
                }
            }
        }
        height = CrossoverActorMesh.Measure(Body(model.Transforms(idle)).SelectMany(part => part.Positions));
    }

    internal CrossoverActorMesh Sample(CrossoverMotion motion, long frame) => Sample(new(motion, frame));

    internal CrossoverActorMesh Sample(CrossoverPose pose)
    {
        CrossoverMotion motion = pose.Motion;
        UnityAnimationClip clip = clips.GetValueOrDefault(motion, idle);
        if (motion == CrossoverMotion.Victory && pose.Frame >= clip.FrameCount && victoryLoop is not null)
        {
            pose = new(CrossoverMotion.Battle, pose.Frame - clip.FrameCount);
            clip = victoryLoop;
        }
        float time = Ff9BattleEffectRig.SampleTime(clip, pose.Index(clip.FrameCount), pose.Motion.Loops());
        Matrix4x4[] transforms = model.Transforms(clip, time);
        List<CrossoverActorPart> parts = Body(transforms);
        foreach (UnityModelPart part in weapon)
        {
            Matrix4x4 joint = transforms[weaponNode];
            parts.Add(Part(part, part.Vertices.Select(point => Vector3.Transform(point, joint)).ToArray()));
        }
        return new(parts.ToArray(), height);
    }

    internal List<CrossoverActorPart> Body(Matrix4x4[] transforms)
    {
        List<CrossoverActorPart> parts = [];
        foreach (UnityModelPart part in skins.Update(model, transforms))
        {
            if (Ff9ModelVisibility.ActorVisible(model, part.NodeIndex, field, shortHair, battleEquipment))
            {
                parts.Add(Part(part, part.Vertices));
            }
        }
        return parts;
    }

    private CrossoverActorPart Part(UnityModelPart part, Vector3[] positions)
    {
        return new(positions, part.Uvs, part.Indices, textures.Bind(part, new TriangleMaterial(null, MinimumAlpha: 0.5f)));
    }
}
