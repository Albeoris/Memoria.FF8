using System.Numerics;

namespace Memoria.FF8.Assets.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class ExtendedFieldPoseInterpolationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(ModelImportTarget.LocalRotationDelta)]
    public void ExtraChainFollowsTheEffectiveNativeSubrangeAndFaceControl(string? restPolicy)
    {
        (FieldModel native, FieldModel extended) = CreateModel(restPolicy);
        Vector3 face = new(-0.2f, 0.6f, 1.1f);
        FieldAnimationBlend sample = new(2, 3, 0.5f, 1, 3, true);
        Matrix4x4[] expectedNative = native.ReadPresentationBoneTransforms(0, 3, face, 17, sample);
        Matrix4x4[] actual = extended.ReadPresentationBoneTransforms(0, 3, face, 17, sample);
        Assert.Equal(4, actual.Length);
        Near(new(11, 0, 17), actual[0].Translation);
        Assert.Equal(expectedNative, actual[..native.Bones.Count]);
        Assert.Equal(native.GetFirstControlBoneAnchor(0, 2, 17, face), extended.GetFirstControlBoneAnchor(0, 2, 17, face));

        IReadOnlyList<EditableBone> bones = extended.EditableOverride!.Bones;
        Matrix4x4 upper = NativeLocal(bones[2]) * expectedNative[1];
        Matrix4x4 lower = NativeLocal(bones[3]) * upper;
        Near(upper.Translation, actual[2].Translation);
        Near(lower.Translation, actual[3].Translation);
        Near(Vector3.TransformNormal(Vector3.UnitX, lower), Vector3.TransformNormal(Vector3.UnitX, actual[3]));
        Vector3[] posed = extended.PoseInterpolated(0, 2, 3, 0.5f, face, 17, firstFrame: 1, terminalFrame: 3, loop: true);
        Matrix4x4[] expected = [.. expectedNative, upper, lower];
        Near(WeightedPosition(expected), posed[0]);
        Near(WeightedNormal(expected), extended.PosePresentationNormals(actual)![0]);
        Near(Vector3.Transform(new Vector3(1, 1, 2), expectedNative[0]), posed[2]);

        Matrix4x4[] held = extended.ReadPresentationBoneTransforms(0, 2, face, 17, null);
        Near(WeightedPosition(held), extended.Pose(0, 2, face, 17)[0]);
        Assert.True(Vector3.Distance(posed[0], extended.Pose(0, 2, face, 17)[0]) > 1);
    }

    [Fact]
    public void SpringOnAnExtraJointDeformsWeightedPositionsAndNormals()
    {
        (_, FieldModel model) = CreateModel(null);
        Matrix4x4[] animated = model.ReadPresentationBoneTransforms(0, 1, null, 0, null);
        FieldSpringBoneSimulation simulation = new(model.GetSpringBoneParents(), [new(2, Vector3.UnitZ, 0, 0, Vector3.UnitY * 90)]);
        Matrix4x4[] bent = simulation.Step(animated, Matrix4x4.Identity, 1f / 30);
        Assert.True(Vector3.Distance(animated[3].Translation, bent[3].Translation) > 0.01f);
        Assert.Equal(animated[1], bent[1]);
        Near(WeightedPosition(bent), model.PoseSpringPresentationBones(bent, null)[0]);
        Near(WeightedNormal(bent), model.PoseSpringPresentationNormals(bent)![0]);
    }

    [Fact]
    public void ControlGroupUsesSummedNativeAncestorWeightsWithAStableTieBreak()
    {
        (_, FieldModel model) = CreateModel(null);
        Assert.Equal([1, 0, 0], model.Vertices.Select(vertex => vertex.Bone).ToArray());
    }

    private static (FieldModel Native, FieldModel Extended) CreateModel(string? restPolicy)
    {
        float[] x = [-10, 2, 20, 90];
        AnimationFrame[] frames = x.Select((value, frame) => new AnimationFrame(new(value, 0, 0), [new(0.1f * frame, 0, 0.25f * frame), new(0, 0.1f * frame, 0)])).ToArray();
        FieldModel native = new("field", [new(-1, 4), new(0, 2)], [], [], [], [new(frames)]) { ControlBones = new(1, -1, 1, 0) };
        EditableModel stock = ModelExchange.FromField(native);
        EditableBone upper = new("upper", 1, new(3, -1, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.8f), new(1, 1.5f, 1));
        EditableBone lower = new("lower", 2, new(1, -3, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.5f), Vector3.One);
        EditableVertex vertex = new(new(1, 2, -1), Vector3.UnitY, Vector2.Zero, new(2, 3, 0, 0), new(0.25f, 0.375f, 0.375f, 0), Vector4.One);
        EditableVertex tie = vertex with { Weights = new(0.25f, 0.25f, 0.5f, 0) };
        EditableVertex root = vertex with { Joints = Vector4.Zero, Weights = Vector4.UnitX };
        EditableMesh mesh = new("panel", [vertex, tie, root], [0, 1, 2], -1, Matrix4x4.Identity)
        {
            Skinned = true,
            InverseBindMatrices = new Dictionary<int, Matrix4x4> { [0] = Matrix4x4.Identity, [2] = Matrix4x4.Identity, [3] = Matrix4x4.Identity }
        };
        EditableModel edited = stock with { Bones = [.. stock.Bones, upper, lower], Meshes = [mesh], ImportTarget = new(3, "field/sample/0", "geometry") { FieldRestRotation = restPolicy } };
        return (native, ModelExchange.ToField(edited, native));
    }

    private static Matrix4x4 NativeLocal(EditableBone bone)
    {
        Matrix4x4 toGltf = Matrix4x4.CreateRotationX(-MathF.PI / 2);
        Matrix4x4 local = Matrix4x4.CreateScale(bone.Scale) * Matrix4x4.CreateFromQuaternion(bone.Rotation) * Matrix4x4.CreateTranslation(bone.Translation);
        return toGltf * local * Matrix4x4.Transpose(toGltf);
    }

    private static Vector3 WeightedPosition(Matrix4x4[] transforms)
    {
        Vector3 point = new(1, 1, 2);
        return 0.25f * Vector3.Transform(point, transforms[2]) + 0.375f * Vector3.Transform(point, transforms[3]) + 0.375f * Vector3.Transform(point, transforms[0]);
    }

    private static Vector3 WeightedNormal(Matrix4x4[] transforms)
    {
        Vector3 Normal(int index)
        {
            Assert.True(Matrix4x4.Invert(transforms[index], out Matrix4x4 inverse));
            return Vector3.TransformNormal(Vector3.UnitZ, Matrix4x4.Transpose(inverse));
        }
        return Vector3.Normalize(0.25f * Normal(2) + 0.375f * Normal(3) + 0.375f * Normal(0));
    }

    private static void Near(Vector3 expected, Vector3 actual)
    {
        Assert.InRange(Vector3.Distance(expected, actual), 0, 0.0001f);
    }
}
