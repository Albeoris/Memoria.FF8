using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.Battle;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

internal enum CrossoverMotion
{
    Standing,
    Walking,
    Running,
    Battle,
    Weakened,
    Attack,
    Cast,
    Summon,
    Steal,
    Mug,
    Item,
    Throw,
    Victory,
    Escape,
    Guard,
    Hit,
    Knockout
}

internal static class CrossoverMotions
{
    internal static bool IsBattle(this CrossoverMotion motion) => motion is not (CrossoverMotion.Standing or CrossoverMotion.Walking or CrossoverMotion.Running);

    internal static bool Loops(this CrossoverMotion motion) => !motion.IsBattle() || motion is CrossoverMotion.Battle or CrossoverMotion.Weakened or CrossoverMotion.Escape or CrossoverMotion.Guard;

    internal static CrossoverMotion Technique(BattleTechnique technique) => technique switch
    {
        { Stock: not null } => CrossoverMotion.Throw,
        { Theft: CombatTheft.Steal } => CrossoverMotion.Steal,
        { Theft: CombatTheft.Mug } => CrossoverMotion.Mug,
        { Inspect: true } => CrossoverMotion.Cast,
        { Contact.Physical: false } => CrossoverMotion.Cast,
        _ => CrossoverMotion.Attack
    };
}

/// <summary>One host motion, with optional timing for a finite sequence and its delivery callback.</summary>
internal readonly record struct CrossoverPose(CrossoverMotion Motion, long Frame, int FrameCount = 0, int? Contact = null, bool Trance = false)
{
    internal Ff9FieldSource? Field { get; init; }

    internal int Index(int count, int? delivery = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        long elapsed = Math.Max(0, Frame);
        if (Motion.Loops())
        {
            return (int)(elapsed % count);
        }
        if (FrameCount == 1 && Contact == 0 && delivery is int single && (uint)single < count)
        {
            return single;
        }
        if (FrameCount < 2)
        {
            return (int)Math.Min(count - 1, elapsed);
        }
        int last = FrameCount - 1;
        int tick = (int)Math.Min(elapsed, last);
        if (Contact is int impact && impact >= 0 && impact <= last && delivery is int hit && (uint)hit < count)
        {
            return tick == impact ? hit : tick < impact ? Scale(tick, impact, hit) : hit + Scale(tick - impact, last - impact, count - hit - 1);
        }
        return Scale(tick, last, count - 1);

        static int Scale(int tick, int end, int target) => (int)(((long)tick * target + end / 2) / end);
    }
}

internal sealed record Ff9FieldSource(string Geometry, FieldActorPose Pose);

internal interface ICrossoverAppearance
{
    bool HasCharacter(int storyCharacter);
    int FieldCharacter(string? modelName);
    CrossoverActorMesh Sample(int storyCharacter, CrossoverMotion motion, long frame);
    CrossoverActorMesh Sample(int storyCharacter, CrossoverPose pose) => Sample(storyCharacter, pose.Motion, pose.Frame);
}

internal sealed record CrossoverActorPart(Vector3[] Positions, Vector2[] Uvs, int[] Indices, TriangleMaterial Material, Vector4[]? Colors = null)
{
    private static readonly PixelImage UntexturedSurface = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
    internal PixelImage Texture => Material.Texture ?? UntexturedSurface;
    internal Vector4 Color(int index) => Colors?[index] ?? Vector4.One;
}

/// <summary>Posed, textured actor geometry in local Y-down coordinates. The host owns placement and camera projection.</summary>
internal sealed record CrossoverActorMesh(CrossoverActorPart[] Parts, float Height)
{
    internal Matrix4x4 Fit(float hostHeight)
    {
        if (!(hostHeight > 0) || !float.IsFinite(hostHeight) || !(Height > 0) || !float.IsFinite(Height))
        {
            throw new InvalidDataException("A character appearance requires finite, positive model heights.");
        }
        return Matrix4x4.CreateScale(hostHeight / Height);
    }

    internal static float Measure(IEnumerable<Vector3> positions)
    {
        float min = float.PositiveInfinity;
        float max = float.NegativeInfinity;
        foreach (Vector3 position in positions)
        {
            min = Math.Min(min, position.Y);
            max = Math.Max(max, position.Y);
        }
        return max - min;
    }

    internal static CrossoverActorMesh FromGeometry(Ff7BattleActorGeometry geometry, Matrix4x4 basis, float? height)
    {
        Dictionary<TriangleMaterial, PartBuilder> groups = [];
        foreach (Ff7BattleActorFace face in geometry.Faces)
        {
            Add(face.A, face.B, face.C, face.Surface);
        }
        for (int i = 0; i < geometry.GuestFaces.Length; i++)
        {
            var face = geometry.GuestFaces[i];
            Add(face.A, face.B, face.C, geometry.GuestSurfaces[i]);
        }
        CrossoverActorPart[] parts = groups.Select(pair => pair.Value.Build(pair.Key)).ToArray();
        return new(parts, height ?? Measure(parts.SelectMany(part => part.Positions)));

        void Add(Vector3 a, Vector3 b, Vector3 c, NativeBattleForeignSurface? surface)
        {
            if (surface?.Material is not NativeBattleForeignRenderMaterial binding)
            {
                throw new InvalidDataException("The selected character model has no bound surface.");
            }
            if (!groups.TryGetValue(binding.Material, out PartBuilder? group))
            {
                groups.Add(binding.Material, group = new PartBuilder());
            }
            group.Positions.Add(Vector3.Transform(a, basis));
            group.Positions.Add(Vector3.Transform(b, basis));
            group.Positions.Add(Vector3.Transform(c, basis));
            group.Uvs.AddRange(surface.Uv);
            group.Colors.AddRange(surface.Colors);
        }
    }

    private sealed class PartBuilder
    {
        internal readonly List<Vector3> Positions = [];
        internal readonly List<Vector2> Uvs = [];
        internal readonly List<Vector4> Colors = [];

        internal CrossoverActorPart Build(TriangleMaterial material)
        {
            return new(Positions.ToArray(), Uvs.ToArray(), Enumerable.Range(0, Positions.Count).ToArray(), material, Colors.ToArray());
        }
    }
}
