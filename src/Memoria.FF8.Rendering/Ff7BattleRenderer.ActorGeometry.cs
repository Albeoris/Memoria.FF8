using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed record Ff7BattleActorFace(Vector3 A, Vector3 B, Vector3 C, int Part, int Group, int Polygon, PcRenderState Material)
{
    public NativeBattleForeignSurface? Surface { get; init; }
    public ImmutableArray<int> VertexIndices { get; init; } = [];
}
public sealed record NativeBattleForeignRenderMaterial(TriangleMaterial Material, bool Cull) : INativeBattleForeignMaterial;
public sealed record Ff7BattleActorGeometry(ImmutableArray<Ff7BattleActorFace> Faces, ImmutableArray<Vector3> SkeletonPoints)
{
    public ImmutableArray<Vector3> Vertices { get; init; } = [];
    public Vector3? GuestRoot { get; init; }
    public Vector3? GuestEffectAnchor { get; init; }
    public ImmutableArray<(Vector3 A, Vector3 B, Vector3 C)> GuestFaces { get; init; } = [];
    public ImmutableArray<NativeBattleForeignSurface> GuestSurfaces { get; init; } = [];
    public ImmutableArray<(Vector3 Start, Vector3 End)> Bones { get; init; } = [];
    public ImmutableArray<int> BoneParents { get; init; } = [];
    public ImmutableArray<Matrix4x4> BoneTransforms { get; init; } = [];
    internal Lazy<Ff7BattleActorGeometry>? DeferredMesh { get; init; }
    public bool HasDeferredMesh => DeferredMesh is not null;

    public Ff7BattleActorGeometry Materialize()
    {
        return DeferredMesh?.Value ?? this;
    }

    public IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> FaceVertices()
        => GuestFaces.IsEmpty ? Faces.Select(face => (face.A, face.B, face.C)) : GuestFaces;
}

public sealed partial class Ff7BattleRenderer
{
    public Ff7BattleActorGeometry CaptureActorGeometry(Ff7BattleActorVisual actor)
    {
        return CaptureActorPoseGeometry(actor).Materialize();
    }

    internal (Ff7BattleActorVisual[] Frames, int? Contact) ReadActionPoses(Ff7BattleActorVisual actor, int action, Func<BattleActionInstruction, byte?> reactionDelay)
    {
        BattleActionBank bank = BattleActionBank.Read(Read(archive, actor.ModelPrefix + "ab"));
        BattleActionSequence sequence = BattleActionSequence.Read(bank, LoadActor(actor.ModelPrefix).Data, action);
        BattleActionPoseState pose = new();
        HashSet<BattleActionPoseState> visited = [];
        List<Ff7BattleActorVisual> frames = [];
        int? contact = null;
        while (!pose.Completed && visited.Add(pose))
        {
            BattleActionPoseUpdate update = sequence.Advance(pose, effectReady: true);
            pose = update.State;
            foreach (BattleActionInstruction instruction in update.Events)
            {
                if (reactionDelay(instruction) is byte delay)
                {
                    contact = Math.Min(contact ?? int.MaxValue, frames.Count + delay);
                }
            }
            if (!pose.Completed && pose.ClipIndex >= 0)
            {
                frames.Add(actor with { ClipIndex = pose.ClipIndex, ClipFrame = pose.ClipFrame });
            }
        }
        if (frames.Count == 0)
        {
            throw new InvalidDataException($"The FFVII action {action} has no body clip.");
        }
        return (frames.ToArray(), contact < frames.Count ? contact : null);
    }

    public Ff7BattleActorGeometry CaptureActorPoseGeometry(Ff7BattleActorVisual actor)
    {
        List<ActorPartPose> parts = [];
        ImmutableArray<Vector3> skeleton = [];
        ImmutableArray<Matrix4x4> boneTransforms = [];
        VisitActorGeometry(actor, (model, textures, transform) => parts.Add(new(model, textures, transform)), points => skeleton = points, transforms => boneTransforms = transforms);
        Ff7BattleActorGeometry pose = new([], skeleton)
        {
            Bones = Enumerable.Range(0, (skeleton.Length - 1) / 2).Select(index => (skeleton[index * 2 + 1], skeleton[index * 2 + 2])).ToImmutableArray(),
            BoneParents = LoadActor(actor.ModelPrefix).Data.Bones.Select(bone => bone.Parent).ToImmutableArray(),
            BoneTransforms = boneTransforms
        };
        return pose with { DeferredMesh = new(() => CaptureActorMesh(modelTextures, actor.ModelModifiers, pose, parts)) };
    }

    private readonly record struct ActorPartPose(PcPolygonModel Model, IReadOnlyList<PcTexture> Textures, Matrix4x4 Transform);

    internal static Ff7BattleActorGeometry CaptureFieldGeometry(Ff7FieldModelResources model, Ff7FieldPose pose, Ff7ModelTextureCache textures)
    {
        List<ActorPartPose> parts = [];
        foreach (Ff7BoneGeometry part in model.Geometry)
        {
            parts.Add(new(part.Polygon, part.Textures, pose.Bones[part.BoneIndex]));
        }
        return CaptureActorMesh(textures, null, new([], []), parts);
    }

    private static Ff7BattleActorGeometry CaptureActorMesh(Ff7ModelTextureCache modelTextures, Ff7BattleActorModelModifiers? modifiers, Ff7BattleActorGeometry pose, List<ActorPartPose> parts)
    {
        ImmutableArray<Ff7BattleActorFace>.Builder faces = ImmutableArray.CreateBuilder<Ff7BattleActorFace>();
        ImmutableArray<Vector3>.Builder vertices = ImmutableArray.CreateBuilder<Vector3>();
        int part = 0;
        Ff7ModelMaterialState opaqueMaterial = new();
        Ff7ModelMaterialState transparentMaterial = new();
        foreach (ActorPartPose posedPart in parts)
        {
            (PcPolygonModel model, IReadOnlyList<PcTexture> textures, Matrix4x4 transform) = posedPart;
            int vertexStart = vertices.Count;
            foreach (Vector3 vertex in model.Vertices)
            {
                vertices.Add(Vector3.Transform(vertex, transform));
            }
            if (model.Groups.Count != model.RenderStates.Count)
            {
                throw new InvalidDataException("FFVII battle P groups require their original material records.");
            }
            for (int groupIndex = 0; groupIndex < model.Groups.Count; groupIndex++)
            {
                PcModelGroup group = model.Groups[groupIndex];
                PcRenderState material = model.GetRenderState(groupIndex);
                Ff7ModelMaterialState materialState = (material.Options & 0x400) == 0 ? opaqueMaterial : transparentMaterial;
                materialState.Apply(material);
                Albeoris.Games.FF8.Imaging.PixelImage? image = null;
                if (group.TexturesUsed != 0)
                {
                    if ((uint)group.TextureNumber >= textures.Count)
                    {
                        throw new InvalidDataException("The posed host polygon references an absent texture.");
                    }
                    image = modelTextures.Get(textures[group.TextureNumber], group.TextureNumber, modifiers?.TexturePalette);
                }
                NativeBattleForeignRenderMaterial surfaceMaterial = new(new(image, materialState.Blend, materialState.DepthTest ? TriangleDepthComparison.GreaterEqual : TriangleDepthComparison.Always, materialState.DepthWrite, materialState.AlphaReference, materialState.Sampler) { PreserveTargetAlpha = false, TextureSelectsAlpha = false }, materialState.Cull);
                for (int polygonIndex = group.PolygonStart; polygonIndex < group.PolygonStart + group.PolygonCount; polygonIndex++)
                {
                    PcModelPolygon polygon = model.Polygons[polygonIndex];
                    int a = CapturedIndex(polygon.A);
                    int b = CapturedIndex(polygon.B);
                    int c = CapturedIndex(polygon.C);
                    Vector4 first = Color(polygon.A);
                    faces.Add(new(vertices[a], vertices[b], vertices[c], part, groupIndex, polygonIndex, material)
                    {
                        Surface = new(surfaceMaterial, [Uv(polygon.A), Uv(polygon.B), Uv(polygon.C)], [first, materialState.Gouraud ? Color(polygon.B) : first, materialState.Gouraud ? Color(polygon.C) : first]),
                        VertexIndices = [a, b, c]
                    });
                }
                int CapturedIndex(int local)
                {
                    int index = checked(group.VertexStart + local);
                    if (group.VertexStart < 0 || (uint)index >= model.Vertices.Count)
                    {
                        throw new InvalidDataException("A posed FFVII polygon references a vertex outside its model part.");
                    }
                    return checked(vertexStart + index);
                }
                Vector2 Uv(int local) => image is null ? default : ApplyActorUvOffset(model.TextureCoordinates[group.TextureCoordinateStart + local], modifiers?.NativeUvOffset);
                Vector4 Color(int local)
                {
                    int vertex = group.VertexStart + local;
                    uint argb = vertex < model.VertexColors.Count ? model.VertexColors[vertex] : uint.MaxValue;
                    return new((argb >> 16 & 255) / 255f, (argb >> 8 & 255) / 255f, (argb & 255) / 255f, (argb >> 24) / 255f * material.VertexAlpha / 255f);
                }
            }
            part++;
        }
        return pose with { Faces = faces.ToImmutable(), Vertices = vertices.ToImmutable() };
    }

    private void VisitActorGeometry(Ff7BattleActorVisual actor, Action<PcPolygonModel, IReadOnlyList<PcTexture>, Matrix4x4> visit, Action<ImmutableArray<Vector3>>? captureSkeleton = null, Action<ImmutableArray<Matrix4x4>>? captureBones = null)
    {
        ActorModel resource = LoadActor(actor.ModelPrefix);
        Matrix4x4 world = BattleRigidPose.WorldTransform(actor.Position, actor.FacingRadians, actor.ModelModifiers?.PoseTransform);
        if (actor.PresentationTransform is { } presentation)
        {
            world *= presentation;
        }
        IReadOnlyList<BattleClipFrame> clip = resource.GetClip(actor.ClipIndex, false, actor.Limit);
        BattleClipFrame frame = Frame(clip, actor.ClipFrame);
        BattleClipFrame? previous = actor.PoseBlend is { } blend ? Frame(clip, blend.PreviousFrame) : null;
        float fraction = actor.PoseBlend?.Fraction ?? 1;
        int count = resource.Data.Bones.Count;
        Span<Matrix4x4> transforms = count <= 64 ? stackalloc Matrix4x4[count] : new Matrix4x4[count];
        Matrix4x4 root = BattleRigidPose.WriteTransforms(resource.Data, frame, world, transforms, actor.ModelModifiers?.PoseTransform, previous, fraction);
        captureBones?.Invoke(ImmutableArray.Create((ReadOnlySpan<Matrix4x4>)transforms));
        if (captureSkeleton is not null)
        {
            ImmutableArray<Vector3>.Builder points = ImmutableArray.CreateBuilder<Vector3>();
            points.Add(root.Translation);
            for (int bone = 0; bone < transforms.Length; bone++)
            {
                points.Add(Vector3.Transform(Vector3.Zero, transforms[bone]));
                points.Add(Vector3.Transform(new(0, 0, resource.Data.Bones[bone].Length), transforms[bone]));
            }
            captureSkeleton(points.ToImmutable());
        }
        for (int index = 0; index < transforms.Length; index++)
        {
            if (resource.Parts[index] is PcPolygonModel model)
            {
                visit(model, resource.Textures, transforms[index]);
            }
        }
        if (actor.WeaponIndex is int weaponIndex && resource.HasWeaponClip(actor.ClipIndex, actor.Limit))
        {
            IReadOnlyList<BattleClipFrame> weapon = resource.GetClip(actor.ClipIndex, true, actor.Limit);
            BattleClipFrame weaponFrame = Frame(weapon, actor.ClipFrame);
            BattleClipFrame? priorWeapon = actor.PoseBlend is { } weaponBlend ? Frame(weapon, weaponBlend.PreviousFrame) : null;
            if (weaponFrame.Rotations.Count != 1)
            {
                throw new NotSupportedException($"FFVII battle model '{actor.ModelPrefix}' weapon requires a separate multi-joint skeleton.");
            }
            visit(resource.GetWeapon(archive, actor.ModelPrefix, weaponIndex), resource.Textures, BattleRigidPose.FrameTransform(weaponFrame, actor.ModelModifiers?.PoseTransform, priorWeapon, fraction) * world);
        }
    }
}
