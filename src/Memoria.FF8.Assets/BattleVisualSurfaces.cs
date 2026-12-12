using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record BattleVisualMaterial(PixelImage Texture, float? AlphaCutoff = null) : INativeBattleForeignMaterial;

internal sealed class BattleVisualSurfaces
{
    private static readonly PixelImage White = new(1, 1, [new Rgba32(255, 255, 255)]);
    private static readonly Matrix4x4 BattleAxes = Matrix4x4.CreateScale(-1, -1, 1);
    private readonly (int Mesh, int A, int B, int C, NativeBattleForeignSurface Surface, bool DoubleSided, bool Transparent)[] faces;

    private BattleVisualSurfaces(EditableModel model)
    {
        List<(int, int, int, int, NativeBattleForeignSurface, bool, bool)> triangles = [];
        for (int part = 0; part < model.Meshes.Count; part++)
        {
            EditableMesh mesh = model.Meshes[part];
            BattleVisualMaterial material = new(mesh.Texture < 0 ? White : model.Textures[mesh.Texture], ModelExchange.GetAlphaCutoff(mesh));
            for (int i = 0; i < mesh.Indices.Count; i += 3)
            {
                int a = mesh.Indices[i];
                int b = mesh.Indices[i + 1];
                int c = mesh.Indices[i + 2];
                NativeBattleForeignSurface surface = new(material, [mesh.Vertices[a].Uv, mesh.Vertices[b].Uv, mesh.Vertices[c].Uv], [mesh.Vertices[a].Color, mesh.Vertices[b].Color, mesh.Vertices[c].Color]);
                triangles.Add((part, a, b, c, surface, mesh.DoubleSided, mesh.Transparent));
            }
        }
        faces = triangles.ToArray();
    }

    internal static IReadOnlyList<BattleVisualTriangle> Stage(EditableModel visual)
    {
        IReadOnlyList<Vector3[]> positions = visual.Meshes.Select(mesh => mesh.Vertices.Select(vertex => ModelExchange.ToNative(vertex.Position) * 100).ToArray()).ToArray();
        return new BattleVisualSurfaces(visual).Triangles(positions).ToArray();
    }

    internal static BattleVisualPose? Actor(BattleModel? model)
    {
        if (model?.VisualRig is not { } rig)
        {
            return null;
        }
        NativeBattlePoseSource source = model.NativePoseSource ?? throw new InvalidDataException("A bound battle actor requires the source skeleton scale.");
        float skeletonScale = BinaryPrimitives.ReadInt16LittleEndian(source.Skeleton.AsSpan(2, 2)) / 4096f;
        // The battle model adapter expresses vertex WORDs in preview units and folds the skeleton scale into the model.
        float units = skeletonScale * 2048 / model.Scale;
        if (!float.IsFinite(units) || units <= 0)
        {
            throw new InvalidDataException("A bound battle actor requires a positive source scale.");
        }
        BattleVisualSurfaces topology = new(rig.Model);
        int? grip = model.NativeWeaponUsesBodySkeleton == true && rig.Model.ImportTarget?.VisualMapping?.Joints.Count == 0 ? SharedGrip(model) : null;
        return (bones, slot, frame, count) =>
        {
            Matrix4x4[] globals = new Matrix4x4[bones.Length];
            for (int index = 0; index < globals.Length; index++)
            {
                Matrix4x4 local = NativeBattlePilotVisualGeometry.ViewMatrix(bones[index]);
                local.Translation /= units;
                globals[index] = BattleAxes * local * BattleAxes;
            }
            FieldVisualPhase phase = new(frame, frame, 0);
            Matrix4x4[] posed = rig.Sample(globals, slot, count, phase, grip.HasValue ? Vector3.Zero : globals[0].Translation, Vector3.Zero);
            EditableModel geometry = rig.ModelAtPhase(slot, count, phase);
            IReadOnlyList<Vector3[]> positions = ModelExchange.PoseWithTransforms(geometry, posed.Select(ModelExchange.ConvertTransform).ToArray());
            foreach (Vector3[] mesh in positions)
            {
                for (int index = 0; index < mesh.Length; index++)
                {
                    mesh[index] = Vector3.Transform(ModelExchange.ToNative(mesh[index]), BattleAxes) * units;
                }
            }
            Matrix4x4? weaponSocket = null;
            if (rig.TryGetSocket(posed, "weapon", out Matrix4x4 socket))
            {
                socket = BattleAxes * socket * BattleAxes;
                socket.Translation *= units;
                weaponSocket = socket;
            }
            Matrix4x4? nativeGrip = grip is int joint ? GripPlacement(bones[joint], skeletonScale) : null;
            return new(topology.Triangles(positions), weaponSocket, nativeGrip);
        };
    }

    internal static BattleVisualPose? EquippedWeapon(BattleModel body, BattleModel? weapon)
    {
        if (weapon is null || weapon.VisualRig is not null || body.VisualRig?.Model.ImportTarget?.VisualMapping?.Sockets.Any(socket => socket.Socket == "weapon") != true)
        {
            return Actor(weapon);
        }
        bool shared = weapon.NativeWeaponUsesBodySkeleton == true;
        int grip = shared ? SharedGrip(weapon) : -1;
        var meshes = weapon.NativeControlMeshes ?? weapon.Meshes;
        var faces = new List<(int Part, int A, int B, int C, NativeBattleForeignSurface Surface)>();
        for (int part = 0; part < meshes.Count; part++)
        {
            foreach (BattleFace face in meshes[part].Faces)
            {
                Add(0, 1, 2);
                if (face.Vertices.Length == 4)
                {
                    Add(2, 1, 3);
                }

                void Add(int a, int b, int c)
                {
                    Vector2 size = ResourceTextureList.LogicalSize(weapon.Textures, face.Texture);
                    Vector4 Tint(int corner) => face.VertexColors?[corner] ?? Vector4.One;
                    var surface = new NativeBattleForeignSurface(new BattleVisualMaterial(weapon.Textures[face.Texture]), [face.Uv[a] / size, face.Uv[b] / size, face.Uv[c] / size], [Tint(a), Tint(b), Tint(c)]);
                    faces.Add((part, face.Vertices[a], face.Vertices[b], face.Vertices[c], surface));
                }
            }
        }
        return (bones, _, _, _) =>
        {
            Matrix4x4 placement = Matrix4x4.Identity;
            Matrix4x4? nativeGrip = null;
            if (shared)
            {
                float scale = BinaryPrimitives.ReadInt16LittleEndian(weapon.NativePoseSource!.Skeleton.AsSpan(2, 2)) / 4096f;
                nativeGrip = GripPlacement(bones[grip], scale);
                if (!Matrix4x4.Invert(nativeGrip.Value, out placement))
                {
                    throw new InvalidDataException("A shared weapon grip is singular.");
                }
            }
            Vector3[][] posed = meshes.Select(mesh => mesh.Vertices.Select(vertex =>
            {
                NativeBattleVector native = vertex.NativePosition ?? throw new InvalidDataException("An equipped native weapon needs its bound vertex coordinates.");
                return Vector3.Transform(NativeBattlePilotVisualGeometry.Transform(bones[vertex.Bone], native), placement);
            }).ToArray()).ToArray();
            return new(faces.Select(face => new BattleVisualTriangle(posed[face.Part][face.A], posed[face.Part][face.B], posed[face.Part][face.C], face.Surface, false, false)), NativeGrip: nativeGrip);
        };
    }

    private static Matrix4x4 GripPlacement(NativeBattleActionMatrix joint, float skeletonScale) => Matrix4x4.CreateScale(1 / skeletonScale) * NativeBattlePilotVisualGeometry.ViewMatrix(joint);

    private static int SharedGrip(BattleModel weapon)
    {
        int[] joints = (weapon.NativeControlMeshes ?? weapon.Meshes).SelectMany(mesh => mesh.Vertices).Select(vertex => vertex.Bone).Distinct().ToArray();
        if (joints.Length == 0)
        {
            throw new InvalidDataException("A shared weapon requires at least one original grip joint.");
        }
        int common = joints[0];
        foreach (int joint in joints.Skip(1))
        {
            HashSet<int> ancestors = [];
            for (int index = joint; index >= 0; index = weapon.Bones[index].Parent)
            {
                ancestors.Add(index);
            }
            while (common >= 0 && !ancestors.Contains(common))
            {
                common = weapon.Bones[common].Parent;
            }
        }
        return common >= 0 ? common : throw new InvalidDataException("The shared weapon has no common skeletal attachment.");
    }

    private IEnumerable<BattleVisualTriangle> Triangles(IReadOnlyList<Vector3[]> positions)
    {
        foreach (var face in faces)
        {
            Vector3[] mesh = positions[face.Mesh];
            yield return new(mesh[face.A], mesh[face.B], mesh[face.C], face.Surface, face.DoubleSided, face.Transparent);
        }
    }
}
