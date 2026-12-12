using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public readonly record struct BattleVertex(Vector3 Position, int Bone)
{
    public Memoria.FF8.Runtime.NativeBattleVector? NativePosition { get; init; }
}
public sealed record NativeBattleFaceMaterial(ushort TexturePage, ushort Clut, Vector2[] Uv);
public sealed record BattleFace(int[] Vertices, Vector2[] Uv, int Texture, Rgba32 Color)
{
    public Vector4[]? VertexColors { get; init; }
    public NativeBattleFaceMaterial? NativeMaterial { get; init; }
    public System.Collections.Immutable.ImmutableArray<byte> NativePolygon { get; init; }
}
public sealed record BattleMesh(IReadOnlyList<BattleVertex> Vertices, IReadOnlyList<BattleFace> Faces)
{
    public int? NativeStageGroup { get; init; }
    public System.Collections.Immutable.ImmutableArray<Memoria.FF8.Runtime.NativeBattleRawVertexGroup>? NativePackedVertexGroups { get; init; }
    public System.Collections.Immutable.ImmutableArray<short>? NativeBoneGroups { get; init; }
}
public sealed record BattleBone(int Parent, float Length);
public sealed record BattlePose(Vector3 Translation, IReadOnlyList<Vector3> Rotations, IReadOnlyList<Vector3> Scales);
public sealed record BattleAnimation(IReadOnlyList<BattlePose> Frames);
public sealed record BattleModel(string Name, IReadOnlyList<BattleBone> Bones, IReadOnlyList<BattleMesh> Meshes, IReadOnlyList<PixelImage> Textures, IReadOnlyList<BattleAnimation> Animations, float Scale)
{
    public ResourceSourceDescriptor? TextureSourceDescriptor { get; init; }
    public EditableModel? EditableOverride { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public FieldVisualRig? VisualRig { get; init; }
    internal IReadOnlyList<BattleMesh>? VisualMeshes { get; init; }
    internal IReadOnlyList<PixelImage>? VisualTextures { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<BattleMesh> PresentationMeshes => VisualMeshes ?? Meshes;
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<PixelImage> PresentationTextures => VisualTextures ?? Textures;
    public IReadOnlyList<BattleMesh>? NativeControlMeshes { get; init; }
    public System.Collections.Immutable.ImmutableArray<byte>? NativeGeometryBytes { get; init; }
    public System.Collections.Immutable.ImmutableArray<Memoria.FF8.Runtime.NativeBattleRawMesh>? NativeRenderGeometry { get; init; }
    public IReadOnlyList<TextureSourceRegion> TextureRegions { get; init; } = [];
    public IReadOnlyList<TextureSourceAddress> TextureSourceAddresses { get; init; } = [];

    public BattleSequenceSet? Sequences { get; init; }
    public Memoria.FF8.Runtime.NativeBattlePoseSource? NativePoseSource { get; init; }
    public Memoria.FF8.Runtime.NativeBattleCameraBank? NativeActionCameraBank { get; init; }
    public System.Collections.Immutable.ImmutableArray<byte>? NativeTextureAnimations { get; init; }
    public Memoria.FF8.Runtime.NativeBattleEffectHeapAllocation? NativeBodyTexturePack { get; init; }
    public Memoria.FF8.Runtime.NativeBattleEffectHeapAllocation? NativeWeaponTexturePack { get; init; }
    public bool? NativeWeaponUsesBodySkeleton { get; init; }

    public IReadOnlyList<Vector3[]> Pose(int animation, float frame, bool loop = true)
    {
        if (VisualRig is not null)
        {
            IReadOnlyList<BattlePose> native = Animations[animation].Frames;
            float time = loop ? Math.Max(0, frame) % native.Count : Math.Clamp(frame, 0, native.Count - 1);
            int index = (int)MathF.Floor(time);
            int nextIndex = loop ? (index + 1) % native.Count : Math.Min(index + 1, native.Count - 1);
            FieldVisualPhase phase = new(index, nextIndex, time - index);
            Matrix4x4[] globals = Transforms(native[index], native[nextIndex], phase.Fraction);
            return PoseVisual(globals, animation, native.Count, phase);
        }
        if (EditableOverride is { } edited)
        {
            float seconds = frame / ModelExchange.FramesPerSecond;
            if (loop && (uint)animation < edited.Animations.Count && edited.Animations[animation].Duration > 0)
            {
                seconds %= edited.Animations[animation].Duration + 1 / ModelExchange.FramesPerSecond;
            }
            return ModelExchange.NativeBattlePartPose(edited, ModelExchange.Pose(edited, animation, seconds));
        }
        if ((uint)animation >= Animations.Count)
        {
            throw new NotSupportedException($"Battle model {Name} has no animation {animation}.");
        }
        IReadOnlyList<BattlePose> frames = Animations[animation].Frames;
        float position = loop ? Math.Max(0, frame) : Math.Clamp(frame, 0, frames.Count - 1);
        int current = (int)MathF.Floor(position) % frames.Count;
        int next = loop ? (current + 1) % frames.Count : Math.Min(current + 1, frames.Count - 1);
        float blend = position - MathF.Floor(position);
        Matrix4x4[] transforms = Transforms(frames[current]);
        Matrix4x4[] nextTransforms = Transforms(frames[next]);
        return Meshes.Select(mesh => mesh.Vertices.Select(vertex => Vector3.Lerp(Vector3.Transform(vertex.Position, transforms[vertex.Bone]), Vector3.Transform(vertex.Position, nextTransforms[vertex.Bone]), blend) * Scale).ToArray()).ToArray();
    }

    private Matrix4x4[] Transforms(BattlePose pose, BattlePose? next = null, float fraction = 0)
    {
        Matrix4x4[] result = new Matrix4x4[Bones.Count];
        for (int bone = 0; bone < result.Length; bone++)
        {
            Matrix4x4 rotation = Rotation(pose.Rotations[bone]);
            if (next is not null && fraction > 0)
            {
                Quaternion first = Quaternion.CreateFromRotationMatrix(rotation);
                Quaternion second = Quaternion.CreateFromRotationMatrix(Rotation(next.Rotations[bone]));
                rotation = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(first, second, fraction));
            }
            Matrix4x4 local = next is null ? Matrix4x4.CreateScale(pose.Scales[bone]) * rotation : rotation;
            int parent = Bones[bone].Parent;
            if (parent < 0)
            {
                Vector3 root = next is null ? pose.Translation : Vector3.Lerp(pose.Translation, next.Translation, fraction);
                local.Translation = new Vector3(-root.X, -root.Y, root.Z);
                result[bone] = local;
            }
            else
            {
                local.Translation = new Vector3(0, 0, Bones[parent].Length);
                result[bone] = local * result[parent];
            }
        }
        return result;

        static Matrix4x4 Rotation(Vector3 angles) => Matrix4x4.CreateRotationZ(angles.Z) * Matrix4x4.CreateRotationX(-angles.X) * Matrix4x4.CreateRotationY(-angles.Y);
    }

    public IReadOnlyList<Vector3[]> PoseNative(Memoria.FF8.Runtime.NativeBattleDecodedPose native, int animation = 0, int frame = 0, int frameCount = 1)
    {
        if (native.Bones.Length != Bones.Count)
        {
            throw new InvalidDataException("Native pose does not match its original skeleton.");
        }
        BattlePose pose = new(new Vector3(native.Translation.X, native.Translation.Y, native.Translation.Z) / 100f, native.Bones.Select(bone => new Vector3(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z) * (MathF.Tau / 4096)).ToArray(), native.Bones.Select(bone => new Vector3(bone.Scale.X, bone.Scale.Y, bone.Scale.Z) / 1024f).ToArray());
        Matrix4x4[] transforms = Transforms(pose);
        if (VisualRig is not null)
        {
            return PoseVisual(transforms, animation, frameCount, new(frame, frame, 0));
        }
        if (EditableOverride is { } edited)
        {
            int[] joints = ModelExchange.NativeJointOrder(edited);
            if (joints.Length != transforms.Length)
            {
                throw new NotSupportedException("The imported skeleton does not match the native pose. Play the imported model's animation clips instead.");
            }
            Matrix4x4[] editedTransforms = ModelExchange.Globals(edited.Bones);
            for (int index = 0; index < joints.Length; index++)
            {
                Matrix4x4 transform = transforms[index];
                transform.Translation *= Scale;
                editedTransforms[joints[index]] = ModelExchange.ConvertTransform(transform);
            }
            return ModelExchange.NativeBattlePartPose(edited, ModelExchange.PoseWithTransforms(edited, editedTransforms));
        }
        //TODO(TD-009): GPU-independent geometry still uses floating-point skinning; native effect anchors use the integer508C90 matrices.
        return Meshes.Select(mesh => mesh.Vertices.Select(vertex => Vector3.Transform(vertex.Position, transforms[vertex.Bone]) * Scale).ToArray()).ToArray();
    }

    private IReadOnlyList<Vector3[]> PoseVisual(Matrix4x4[] native, int animation, int count, FieldVisualPhase phase)
    {
        FieldVisualRig rig = VisualRig!;
        Matrix4x4[] visual = rig.Sample(native, animation, count, phase, native[0].Translation * Scale, Vector3.Zero);
        EditableModel geometry = rig.ModelAtPhase(animation, count, phase);
        return ModelExchange.NativeBattlePartPose(geometry, ModelExchange.PoseWithTransforms(geometry, visual.Select(ModelExchange.ConvertTransform).ToArray()));
    }
}

public sealed record BattleStageCamera(Vector3 NativeEye, Vector3 NativeTarget, int FocalLength);
public sealed record BattleStage(int Id, IReadOnlyList<BattleMesh> Meshes, IReadOnlyList<PixelImage> Textures)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public EditableModel? VisualOverride { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<(ushort Page, ushort Clut), AssetHandle<TextureValue>> NativePages { get; init; } = new Dictionary<(ushort Page, ushort Clut), AssetHandle<TextureValue>>();
    public IReadOnlyList<TextureSourceRegion> TextureRegions { get; init; } = [];
    public IReadOnlyList<TextureSourceAddress> TextureSourceAddresses { get; init; } = [];
    public Memoria.FF8.Runtime.NativeBattleStageSource? NativeSource { get; init; }
    public Memoria.FF8.Runtime.NativeBattleCameraBank? NativeCameraBank { get; init; }
    public System.Collections.Immutable.ImmutableArray<byte> NativeCameraControl { get; init; } = [];
    public IReadOnlyDictionary<int, BattleStageCamera> IntroductionCameras { get; init; } = new Dictionary<int, BattleStageCamera>();
}
public sealed record BattleEnemyPlacement(int Slot, int ModelId, Vector3 Position, int Level, bool Hidden, bool Untargetable)
{
    public Memoria.FF8.Runtime.NativeBattleVector? NativePosition { get; init; }
    public int NativeModelId => ModelId + 16;
    public bool IsEnemyModel => NativeModelId >= 16;
    public bool Enabled { get; init; } = true;
    public bool InitiallySuspended { get; init; }
}
public sealed record BattleEncounter(int Id, int StageId, byte Flags, byte PrimaryCamera, byte AlternativeCamera, IReadOnlyList<BattleEnemyPlacement> Enemies)
{
    public IReadOnlyList<BattleEnemyPlacement> Slots { get; init; } = Enemies;
}



