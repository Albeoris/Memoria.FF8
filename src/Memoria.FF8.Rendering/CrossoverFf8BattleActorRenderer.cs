using System.Buffers;
using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

/// <summary>An original FFVIII pose and its placement in the host arena's world space.</summary>
public sealed record CrossoverFf8BattleActorVisual(BattleModel Body, BattleModel? Weapon, NativeBattleGraphicsModel Model, Matrix4x4 OriginToHost)
{
    // Bank switches retain the original meshes but replace both animation streams.
    internal NativeBattleGraphicsResource? AnimationBank { get; init; }
    internal NativeBattlePoseSource BodyPose => AnimationBank?.PoseSource ?? Body.NativePoseSource ?? throw new InvalidDataException("A visiting actor requires its original body skeleton.");
    internal NativeBattlePoseSource WeaponPose => AnimationBank?.LinkedPoseSource ?? Weapon?.NativePoseSource ?? throw new InvalidDataException("A visiting actor requires its original linked weapon skeleton.");
    public int? HostSlot { get; init; }
    public NativeBattleModelTextureBinding? BodyTextures { get; init; }
    public NativeBattleEffectTextureState? Textures { get; init; }
    public NativeBattleActionMatrix? DetachedWeapon { get; init; }
    public bool SuppressEquipment { get; init; }
    public NativeBattleShadowSource? ShadowSource { get; init; }
    public bool ShadowSuppressed { get; init; }
    public CrossoverNativeActorColor? NativeColor { get; init; }
    public float ShadowGroundOffsetY { get; init; }
}

public static class CrossoverFf8BattleActorRenderer
{
    private static readonly NativeBattleActionMatrix Identity = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);

    public static void DrawShadow(ITriangleRenderer renderer, CrossoverFf8BattleActorVisual visual, Func<Vector3, Vector3> cameraTransform, int width, int height, float focal)
    {
        NativeBattleGraphicsModel model = visual.Model;
        if (visual.ShadowSuppressed || visual.ShadowSource is not { } source || (model.Flags0 & 0x26) != 2 || (model.Flags2 is ushort flags && (flags & 0xA4) != 0) || model.Color44 == 0x32000000)
        {
            return;
        }
        NativeBattlePoseSource pose = visual.BodyPose;
        NativeBattleEffectLocalBounds bounds = NativeBattlePoseMatrices.ShadowBounds5086F0(pose, NativeBattleBodyBoneMatrices.Require(model, pose));
        NativeBattleShadowGeometry geometry = NativeBattlePoseMatrices.ShadowGeometry5088A0(model, bounds, Identity, source, true);
        uint color = model.Color44 ?? throw new InvalidDataException("Mixed actor shadow requires the retained native shadow color.");
        Vector4 center = new((color & 255) / 255f, (color >> 8 & 255) / 255f, (color >> 16 & 255) / 255f, 1);
        Vector4 edge = new(0, 0, 0, 1);
        if (!Matrix4x4.Decompose(visual.OriginToHost, out Vector3 scale, out _, out _) || scale.X <= 0 || MathF.Abs(scale.X - scale.Y) > 0.00001f || MathF.Abs(scale.X - scale.Z) > 0.00001f)
        {
            throw new NotSupportedException("Mixed native shadow depth requires a uniform positive origin-to-host scale.");
        }
        NativeBattlePilotVisualGeometry nativeDepth = new(default, default, default, default, default, 3) { DepthQuantum = 4, DepthOffset = -300 };
        float Depth(float value) => nativeDepth.SampleDepth(value / scale.X) * scale.X;
        Vector3 World(int index)
        {
            Vector3 transformed = NativeBattlePilotVisualGeometry.Transform(geometry.CameraMatrix, geometry.Vertices[index]);
            return Vector3.Transform(transformed, visual.OriginToHost) - new Vector3(0, visual.ShadowGroundOffsetY, 0);
        }
        for (int index = 1; index <= 8; index++)
        {
            BattleFloorShadowSubmission.Draw(renderer, World(0), World(index), World(index + 1), center, edge, edge, cameraTransform, width, height, focal, TriangleBlend.Subtract, Depth);
        }
    }

    public static void Draw(ITriangleRenderer renderer, CrossoverFf8BattleActorVisual visual, Func<Vector3, Vector3> cameraTransform, int width, int height, float focal)
    {
        DrawWithBounds(renderer, visual, cameraTransform, width, height, focal, false);
    }

    internal static Vector4? DrawWithBounds(ITriangleRenderer renderer, CrossoverFf8BattleActorVisual visual, Func<Vector3, Vector3> cameraTransform, int width, int height, float focal, bool captureBounds)
    {
        Ff7BattleScreenBounds bounds = default;
        if ((visual.BodyTextures is null) != (visual.Textures is null))
        {
            throw new InvalidDataException("Mixed source texture animation requires both its model binding and VRAM owner.");
        }
        if ((visual.Model.Flags0 & 6) != 2 || ((visual.Model.Flags2 ?? throw new InvalidDataException("Mixed actor rendering requires native model flags.")) & 0x84) != 0)
        {
            return null;
        }
        VisitGeometry(visual, DrawMesh, presentationMeshes: true);
        return bounds.Value;

        void DrawMesh(BattleMesh mesh, IReadOnlyList<PixelImage> textures, ImmutableArray<NativeBattleActionMatrix> bones, bool bodyOwner)
        {
            int count = mesh.Vertices.Count;
            Vector3[]? rented = null;
            Span<Vector3> cameraPositions = count <= 256 ? stackalloc Vector3[count] : (rented = ArrayPool<Vector3>.Shared.Rent(count)).AsSpan(0, count);
            try
            {
                FillWorldVertices(visual, mesh, bones, cameraPositions);
                for (int index = 0; index < count; index++)
                {
                    cameraPositions[index] = cameraTransform(cameraPositions[index]);
                    if (captureBounds)
                    {
                        bounds.Add(cameraPositions[index], width, height, focal);
                    }
                }
                DrawFaces(mesh, textures, bodyOwner, cameraPositions);
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<Vector3>.Shared.Return(rented);
                }
            }
        }

        void DrawFaces(BattleMesh mesh, IReadOnlyList<PixelImage> textures, bool bodyOwner, ReadOnlySpan<Vector3> cameraPositions)
        {
            for (int faceIndex = 0; faceIndex < mesh.Faces.Count; faceIndex++)
            {
                BattleFace face = mesh.Faces[faceIndex];
                BattleModel? geometryOwner = bodyOwner ? visual.Body : visual.Weapon;
                bool editableGeometry = geometryOwner is { EditableOverride: not null, NativeGeometryBytes: not null };
                NativeBattleFaceMaterialView? nativeMaterial = editableGeometry ? null : BindTextureMaterial(face, visual, bodyOwner, drawLinkedWeapon: true);
                bool overrideColor = (visual.NativeColor is not null || (visual.Model.Flags0 & 0x800) != 0) && face.NativePolygon.Length == (face.Vertices.Length == 4 ? 20 : 16);
                uint? rawColor = overrideColor ? visual.NativeColor?.Color ?? visual.Model.Color40 : null;
                int blend = (nativeMaterial?.TexturePage ?? face.NativeMaterial?.TexturePage ?? 0) >> 5 & 3;
                bool alternate = rawColor is not null && blend == 2;
                PixelImage texture = textures[face.Texture];
                if (nativeMaterial is { } bound && visual.Textures is not null)
                {
                    texture = BattleActorTexturePages.GetPc(visual.Textures, bound.TexturePage, bound.Clut, alternate ? (byte)0 : null);
                }
                Vector2 textureSize = new(texture.Width, texture.Height);
                Vector4 tint = new(face.Color.R / 128f, face.Color.G / 128f, face.Color.B / 128f, face.Color.A / 255f);
                CrossoverNativeActorColor? actorColor = rawColor is { } color ? new(color) : null;
                if (actorColor is { } selected)
                {
                    NativeBattlePrimitiveColor diffuse = selected.Diffuse(blend);
                    tint = new(diffuse.Rgb / 255f, diffuse.Alpha / 255f);
                }
                TriangleMaterial material = new(texture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, 1f / 255, TriangleSampler.PointClamp) { PreserveTargetAlpha = false, TextureSelectsAlpha = false };
                material = actorColor?.ApplyMaterial(material, blend) ?? material;
                CameraSpaceVertex a = Vertex(0, cameraPositions, face, nativeMaterial, textureSize, tint);
                CameraSpaceVertex b = Vertex(1, cameraPositions, face, nativeMaterial, textureSize, tint);
                CameraSpaceVertex c = Vertex(2, cameraPositions, face, nativeMaterial, textureSize, tint);
                if (face.Vertices.Length == 4)
                {
                    CameraSpaceVertex d = Vertex(3, cameraPositions, face, nativeMaterial, textureSize, tint);
                    CameraSpaceTriangleSubmission.Draw(renderer, a, b, d, width, height, focal, material, cull: true, clockwiseFront: true);
                    CameraSpaceTriangleSubmission.Draw(renderer, d, c, a, width, height, focal, material, cull: true, clockwiseFront: true);
                }
                else
                {
                    CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, width, height, focal, material, cull: true, clockwiseFront: true);
                }
            }
        }

        static CameraSpaceVertex Vertex(int index, ReadOnlySpan<Vector3> positions, BattleFace face, NativeBattleFaceMaterialView? material, Vector2 textureSize, Vector4 tint)
        {
            return new(positions[face.Vertices[index]], (material?.ReadUv(index) ?? face.Uv[index]) / textureSize, tint * (face.VertexColors?[index] ?? Vector4.One));
        }
    }

    public static Ff7BattleActorGeometry CaptureActorGeometry(CrossoverFf8BattleActorVisual visual)
    {
        return CaptureActorPoseGeometry(visual).Materialize();
    }

    public static Ff7BattleActorGeometry CaptureActorPoseGeometry(CrossoverFf8BattleActorVisual visual)
    {
        ImmutableArray<Vector3>.Builder skeleton = ImmutableArray.CreateBuilder<Vector3>();
        ImmutableArray<(Vector3 Start, Vector3 End)>.Builder segments = ImmutableArray.CreateBuilder<(Vector3 Start, Vector3 End)>();
        NativeBattleGraphicsModel model = visual.Model;
        NativeBattlePoseSource source = visual.BodyPose;
        NativeBattleActionMatrix world = model.GeometryWorldMatrix ?? throw new InvalidDataException("Mixed actor geometry requires the published native world matrix.");
        Vector3 root = Transform(visual, world, default);
        skeleton.Add(root);
        foreach (NativeBattleActionMatrix bone in NativeBattleBodyBoneMatrices.Require(model, source))
        {
            skeleton.Add(Transform(visual, NativeBattleGfMatrices.Compose56C2F0(world, bone), default));
        }
        for (int bone = 0; bone < source.BoneCount; bone++)
        {
            NativeBattleVector first = NativeBattlePoseMatrices.ReadBone(model, source, checked((byte)bone), 0);
            NativeBattleVector second = NativeBattlePoseMatrices.ReadBone(model, source, checked((byte)bone), 4096);
            segments.Add((Vector3.Transform(new(first.X, first.Y, first.Z), visual.OriginToHost), Vector3.Transform(new(second.X, second.Y, second.Z), visual.OriginToHost)));
        }
        Ff7BattleActorGeometry pose = new([], skeleton.ToImmutable())
        {
            GuestRoot = root,
            GuestEffectAnchor = EffectAnchor(visual),
            Bones = segments.ToImmutable()
        };
        return pose with { DeferredMesh = new(() => CaptureActorMesh(visual, pose)) };
    }

    private static Ff7BattleActorGeometry CaptureActorMesh(CrossoverFf8BattleActorVisual visual, Ff7BattleActorGeometry pose)
    {
        ImmutableArray<(Vector3 A, Vector3 B, Vector3 C)>.Builder faces = ImmutableArray.CreateBuilder<(Vector3 A, Vector3 B, Vector3 C)>();
        ImmutableArray<NativeBattleForeignSurface>.Builder surfaces = ImmutableArray.CreateBuilder<NativeBattleForeignSurface>();
        VisitGeometry(visual, (mesh, textures, bones, bodyOwner) =>
        {
            Vector3[] vertices = WorldVertices(visual, mesh, bones);
            for (int index = 0; index < mesh.Faces.Count; index++)
            {
                BattleFace face = mesh.Faces[index];
                Vector3 a = vertices[face.Vertices[0]];
                Vector3 b = vertices[face.Vertices[1]];
                Vector3 c = vertices[face.Vertices[2]];
                NativeBattleFaceMaterialView? nativeMaterial = BindTextureMaterial(face, visual, bodyOwner, drawLinkedWeapon: false);
                NativeBattleSamplerTexture sampling = ReadModelTextureSampling(textures, face.Texture);
                PixelImage texture = sampling.Image;
                if (nativeMaterial is { } bound)
                {
                    texture = BattleActorTexturePages.GetPc(visual.Textures ?? throw new InvalidDataException("Mixed actor geometry requires its texture owner."), bound.TexturePage, bound.Clut);
                }
                Vector2 textureSize = new(texture.Width, texture.Height);
                Vector4 tint = new(face.Color.R / 128f, face.Color.G / 128f, face.Color.B / 128f, face.Color.A / 255f);
                NativeBattleForeignRenderMaterial material = new(new(texture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, 1f / 255, TriangleSampler.PointClamp) { PreserveTargetAlpha = false, TextureSelectsAlpha = false }, true);
                Vector2 Uv(int corner) => nativeMaterial?.ReadUv(corner) is { } uv ? uv / textureSize : face.Uv[corner] * new Vector2(sampling.ScaleU, sampling.ScaleV) + new Vector2(sampling.OffsetU, sampling.OffsetV);
                Vector4 Color(int corner) => tint * (face.VertexColors?[corner] ?? Vector4.One);
                NativeBattleForeignSurface Surface(int first, int second, int third) => new(material, [Uv(first), Uv(second), Uv(third)], [Color(first), Color(second), Color(third)]);
                if (face.Vertices.Length == 4)
                {
                    Vector3 d = vertices[face.Vertices[3]];
                    faces.Add((a, b, d));
                    faces.Add((d, c, a));
                    surfaces.Add(Surface(0, 1, 3));
                    surfaces.Add(Surface(3, 2, 0));
                }
                else
                {
                    faces.Add((a, b, c));
                    surfaces.Add(Surface(0, 1, 2));
                }
            }
        }, presentationMeshes: true);
        return pose with { GuestFaces = faces.ToImmutable(), GuestSurfaces = surfaces.ToImmutable() };
    }

    internal static NativeBattleSamplerTexture ReadModelTextureSampling(IReadOnlyList<PixelImage> textures, int index)
    {
        if (textures is ResourceTextureList resources)
        {
            var value = resources.GetTexture(index);
            NativeBattleSamplerTexture sampling = NativeBattleSamplerTexture.FromTexture(value);
            return sampling with { ScaleU = sampling.ScaleU / value.LogicalWidth, ScaleV = sampling.ScaleV / value.LogicalHeight };
        }
        PixelImage image = textures[index];
        return new(image, default, 1f / image.Width, 1f / image.Height, 0, 0);
    }

    private static NativeBattleFaceMaterialView? BindTextureMaterial(BattleFace face, CrossoverFf8BattleActorVisual visual, bool bodyOwner, bool drawLinkedWeapon)
    {
        NativeBattleModelTextureBinding? slots = bodyOwner ? visual.BodyTextures : drawLinkedWeapon && visual.Textures is not null ? visual.Model.LinkedTextureSlots : null;
        if (slots is not { } binding)
        {
            return null;
        }
        NativeBattleFaceMaterial material = face.NativeMaterial ?? throw new InvalidDataException(drawLinkedWeapon ? "Mixed source texture animation requires original polygon materials." : "Mixed actor geometry requires its original material.");
        return NativeBattleFaceMaterialBinding.Read507550(material, binding);
    }

    public static Vector3 EffectAnchor(CrossoverFf8BattleActorVisual visual)
    {
        NativeBattlePoseSource source = visual.BodyPose;
        NativeBattleModuleAnchor anchor = NativeBattlePoseMatrices.ReadAnchor(visual.Model, source);
        return Vector3.Transform(new(anchor.X, anchor.Y, anchor.Z), visual.OriginToHost);
    }

    internal static void VisitGeometry(CrossoverFf8BattleActorVisual visual, Action<BattleMesh, IReadOnlyList<PixelImage>, ImmutableArray<NativeBattleActionMatrix>, bool> visit, bool presentationMeshes = false)
    {
        NativeBattleGraphicsModel model = visual.Model;
        if (model.ModelId4 is null)
        {
            throw new InvalidDataException("Actor geometry requires its native FFVIII model identity.");
        }
        NativeBattleActionMatrix world = model.GeometryWorldMatrix ?? throw new InvalidDataException("Mixed actor rendering requires the published native world matrix.");
        NativeBattlePoseSource bodySource = visual.BodyPose;
        ImmutableArray<NativeBattleActionMatrix> bodyBones = NativeBattleBodyBoneMatrices.Require(model, bodySource).Select(bone => NativeBattleGfMatrices.Compose56C2F0(world, bone)).ToImmutableArray();
        uint bodyMask = model.SequenceState?.MeshMask124 ?? throw new InvalidDataException("Mixed actor rendering requires the native object mask.");
        IReadOnlyList<BattleMesh> bodyMeshes = ReadMeshes(visual.Body);
        BattleModel? weapon = visual.Weapon;
        IReadOnlyList<BattleMesh> weaponMeshes = weapon is null ? [] : ReadMeshes(weapon);
        bool sharedSkeleton = weapon is not null && (weapon.NativeWeaponUsesBodySkeleton ?? throw new InvalidDataException("Mixed actor rendering requires the original weapon skeleton binding."));
        if (sharedSkeleton && (bodyMeshes.Count < 2 || weaponMeshes.Count != 1))
        {
            throw new InvalidDataException("A shared-skeleton weapon must replace body object 1 with its original single object.");
        }
        for (int objectIndex = 0; objectIndex < bodyMeshes.Count; objectIndex++)
        {
            if ((bodyMask & (1u << (objectIndex & 31))) == 0)
            {
                continue;
            }
            bool weaponObject = sharedSkeleton && objectIndex == 1;
            if (weaponObject && visual.SuppressEquipment)
            {
                continue;
            }
            visit(weaponObject ? weaponMeshes[0] : bodyMeshes[objectIndex], weaponObject ? weapon!.Textures : visual.Body.Textures, bodyBones, !weaponObject);
        }
        if (weapon is not null && !sharedSkeleton && !visual.SuppressEquipment && (visual.DetachedWeapon is not null || (model.Flags0 & 0x200) == 0))
        {
            NativeBattlePoseSource weaponSource = visual.WeaponPose;
            ImmutableArray<NativeBattleActionMatrix> weaponBones = visual.DetachedWeapon is { } detached ? Enumerable.Repeat(detached, weaponSource.BoneCount).ToImmutableArray() : NativeBattlePoseMatrices.LinkedGeometryMatrices502D40(model, weaponSource, Identity);
            foreach (BattleMesh mesh in weaponMeshes)
            {
                visit(mesh, weapon.Textures, weaponBones, false);
            }
        }

        IReadOnlyList<BattleMesh> ReadMeshes(BattleModel source)
        {
            return presentationMeshes && source is { EditableOverride: not null, NativeGeometryBytes: not null } ? source.Meshes : source.NativeControlMeshes ?? source.Meshes;
        }
    }

    internal static Vector3[] WorldVertices(CrossoverFf8BattleActorVisual visual, BattleMesh mesh, ImmutableArray<NativeBattleActionMatrix> bones)
    {
        Vector3[] positions = new Vector3[mesh.Vertices.Count];
        FillWorldVertices(visual, mesh, bones, positions);
        return positions;
    }

    private static void FillWorldVertices(CrossoverFf8BattleActorVisual visual, BattleMesh mesh, ImmutableArray<NativeBattleActionMatrix> bones, Span<Vector3> positions)
    {
        for (int index = 0; index < positions.Length; index++)
        {
            BattleVertex vertex = mesh.Vertices[index];
            NativeBattleVector position = vertex.NativePosition ?? throw new InvalidDataException("Mixed actor rendering requires the original model vertex WORDs.");
            positions[index] = Transform(visual, bones[vertex.Bone], position);
        }
    }

    private static Vector3 Transform(CrossoverFf8BattleActorVisual visual, NativeBattleActionMatrix matrix, NativeBattleVector position)
    {
        NativeBattleFullMacVertex posed = NativeBattleGfMatrices.TransformMac460840(matrix, position);
        return Vector3.Transform(new(posed.X, posed.Y, posed.Z), visual.OriginToHost);
    }
}
