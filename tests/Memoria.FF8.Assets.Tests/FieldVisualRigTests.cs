using System.Numerics;

namespace Memoria.FF8.Assets.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class FieldVisualRigTests
{
    [Fact]
    public void RetargetUsesGlobalBindDeltasAndKeepsTheVisualHierarchyAndNativeFaceAnchor()
    {
        FieldModel native = Native();
        EditableModel visual = Visual();
        Quaternion axes = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.4f);
        FieldVisualBinding mapping = new([new(0, 2), new(1, 0)], []) { AxisZ = axes.Z, AxisW = axes.W, Scale = 2, Sockets = [new("crest", 1) { OffsetX = 0.25f, OffsetZ = 1 }] };
        FieldModel model = FieldVisualRig.Bind(native, visual, mapping);
        Vector3 face = new(-0.2f, 0.6f, 1.1f);
        Matrix4x4[] source = native.ReadPresentationBoneTransforms(0, 3, face, 6, null);
        Matrix4x4[] posed = model.ReadPresentationBoneTransforms(0, 3, face, 6, null);
        Matrix4x4[] targetRest = ModelExchange.Globals(visual.Bones);
        Matrix4x4 rest = ModelExchange.ToNativeTransform(targetRest[0]);
        rest.Translation = Vector3.Zero;
        Matrix4x4 nativeRest = native.ReadBindTransforms()[1];
        nativeRest.Translation = Vector3.Zero;
        Matrix4x4 expected = rest * Matrix4x4.CreateFromQuaternion(axes) * Matrix4x4.Transpose(nativeRest) * source[1];
        Near(Vector3.TransformNormal(Vector3.UnitZ, expected) * 2, Vector3.TransformNormal(Vector3.UnitZ, posed[0]));
        Assert.InRange(Vector3.Distance(posed[0].Translation, posed[2].Translation), 15.999f, 16.001f);
        Near(Vector3.Transform(ModelExchange.ToNative(visual.Bones[1].Translation), posed[0]), posed[1].Translation);
        Assert.Same(native.Bones, model.Bones);
        Assert.Same(native.Animations, model.Animations);
        Near(native.GetFirstControlBoneAnchor(0, 3, 6, face), model.GetFirstControlBoneAnchor(0, 3, 6, face));
        Assert.True(model.IsAdditionalControlVertex(0));
        Assert.Equal([2, 0, -1], model.GetSpringBoneParents());
        Assert.True(model.VisualRig!.TryGetSocket(posed, "crest", out Matrix4x4 socket));
        Near(Vector3.Transform(new Vector3(0.25f, 0, 1), posed[1]), socket.Translation);
        Assert.False(model.VisualRig.TryGetSocket(posed, "missing", out _));
        Assert.True(Vector3.Distance(model.Pose(0, 3, face, 6)[0], model.Pose(0, 3, Vector3.Zero, 6)[0]) > 0.05f);
    }

    [Fact]
    public void MixedSlotKeepsAuthoredRootAndTailWhileSpineUsesItsNativeFaceControl()
    {
        FieldModel native = Native();
        EditableModel visual = Visual();
        FieldVisualBinding mapping = new([new(1, 0)], [new(0, 0), new(1, null)]);
        FieldModel model = FieldVisualRig.Bind(native, visual, mapping);
        Vector3 face = new(0, 0, 0.7f);
        Matrix4x4[] posed = model.ReadPresentationBoneTransforms(0, 2, face, 6, null);
        Near(new(20, 0, 6), posed[2].Translation);
        Matrix4x4[] otherFace = model.ReadPresentationBoneTransforms(0, 2, Vector3.Zero, 6, null);
        Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, posed[0]), Vector3.TransformNormal(Vector3.UnitX, otherFace[0])) > 0.2f);
        Assert.True(Matrix4x4.Invert(posed[0], out Matrix4x4 parentInverse));
        Matrix4x4 authoredTail = ModelExchange.ToNativeTransform(Matrix4x4.CreateRotationX(0.9f));
        Near(Vector3.TransformNormal(Vector3.UnitZ, authoredTail), Vector3.TransformNormal(Vector3.UnitZ, posed[1] * parentInverse));

        Matrix4x4[] rest = model.ReadPresentationBoneTransforms(1, 2, face, 6, null);
        Near(new(102, 0, 6), rest[2].Translation);
        Near(Vector3.TransformNormal(Vector3.UnitX, ModelExchange.ToNativeTransform(ModelExchange.Globals(visual.Bones)[0])), Vector3.TransformNormal(Vector3.UnitX, rest[0]));
        EditableAnimation keyedSpine = visual.Animations[0] with { Channels = [.. visual.Animations[0].Channels, new(0, "rotation", [0], [new(0, 0, 0, 1)])] };
        FieldModel keyed = FieldVisualRig.Bind(native, visual with { Animations = [keyedSpine] }, mapping);
        Assert.Equal(keyed.ReadPresentationBoneTransforms(0, 2, face, 0, null)[0], keyed.ReadPresentationBoneTransforms(0, 2, Vector3.Zero, 0, null)[0]);
    }

    [Fact]
    public void AuthoredClipUsesTheNativeSubrangeHoldAndInterpolatesAcrossItsLoopSeam()
    {
        FieldModel model = FieldVisualRig.Bind(Native(), Visual(), new([], [new(0, 0)], true));
        FieldAnimationBlend seam = new(3, 4, 0.5f, 1, 4, true);
        Matrix4x4[] midpoint = model.ReadPresentationBoneTransforms(0, 4, null, 0, seam);
        Near(new(20, 0, 0), midpoint[2].Translation);
        Matrix4x4[] held = model.ReadPresentationBoneTransforms(0, 4, null, 0, seam with { Loop = false });
        Near(new(30, 0, 0), held[2].Translation);
        Vector3[] posed = model.PoseInterpolated(0, 3, 4, 0.5f, firstFrame: 1, terminalFrame: 4, loop: true);
        Near(model.Pose(0, 2)[0], posed[0]);
        Assert.NotNull(model.PosePresentationNormals(midpoint));
        FieldSpringBoneSimulation springs = new(model.GetSpringBoneParents(), [new(0, Vector3.UnitZ, 0, 0, Vector3.UnitY * 90)]);
        Matrix4x4[] simulated = springs.Step(midpoint, Matrix4x4.Identity, 1f / 30);
        Assert.True(Vector3.Distance(posed[0], model.PoseSpringPresentationBones(simulated, null)[0]) > 0.01f);
    }

    [Fact]
    public void StaticMeshKeepsItsOwnTransformAndUsesNativeMotionWithNoControlGroup()
    {
        FieldModel native = Native() with { ControlBones = new(-1, -1, -1, 0) };
        EditableModel visual = Visual();
        EditableMesh mesh = visual.Meshes[0] with { Skinned = false, Node = -1, Transform = Matrix4x4.CreateTranslation(2, 0, 0) };
        EditableModel prop = visual with { Bones = [], Meshes = [mesh], Animations = [] };
        FieldModel model = FieldVisualRig.Bind(native, prop, new([], [], true) { Scale = 2, OffsetY = 3 });
        Vector3 nativePoint = ModelExchange.ToNative(Vector3.Transform(mesh.Vertices[0].Position, mesh.Transform));
        Near(nativePoint * 2 + new Vector3(103, 3, 4), model.Pose(0, 3, null, 4)[0]);
        Assert.False(model.IsAdditionalControlVertex(0));
    }

    [Fact]
    public void AuthoredMorphUsesTheSlotPhaseBeforeSkinningInEveryPresentationSample()
    {
        EditableModel visual = Visual();
        EditableMesh mesh = visual.Meshes[0];
        EditableMorphTarget shape = new("flare", Enumerable.Repeat(Vector3.UnitX * 4, mesh.Vertices.Count).ToArray(), Enumerable.Repeat(Vector3.UnitY, mesh.Vertices.Count).ToArray());
        EditableAnimation clip = visual.Animations[0] with { MorphChannels = [new(0, 1, [0, 2], [0, 1])] };
        visual = visual with { Meshes = [mesh with { MorphNode = 0, MorphWeights = [0.25f], MorphTargets = [shape] }], Animations = [clip] };
        FieldModel model = FieldVisualRig.Bind(Native(), visual, new([], [new(0, 0)], true));
        FieldAnimationBlend seam = new(3, 4, 0.5f, 1, 4, true);
        EditableModel midpoint = model.ReadPresentationGeometry(0, 4, seam)!;
        Near(mesh.Vertices[0].Position + Vector3.UnitX * 2, midpoint.Meshes[0].Vertices[0].Position);
        Near(Vector3.Normalize(mesh.Vertices[0].Normal + Vector3.UnitY * 0.5f), midpoint.Meshes[0].Vertices[0].Normal);
        Near(mesh.Vertices[0].Position + Vector3.UnitX, model.ReadPresentationGeometry(1, 3, null)!.Meshes[0].Vertices[0].Position);
        Matrix4x4[] globals = model.ReadPresentationBoneTransforms(0, 4, null, 0, seam);
        Near(model.PoseSpringPresentationBones(globals, null, midpoint)[0], model.PoseInterpolated(0, 3, 4, 0.5f, firstFrame: 1, terminalFrame: 4, loop: true)[0]);
        Assert.True(Vector3.Distance(model.PosePresentationNormals(globals)![0], model.PoseSpringPresentationNormals(globals, midpoint)![0]) > 0.05f);
    }

    [Fact]
    public void BindingRejectsUncoveredSlotsAmbiguousTargetsAndInvalidTransforms()
    {
        FieldModel native = Native();
        EditableModel visual = Visual();
        Assert.Throws<InvalidDataException>(() => FieldVisualRig.Bind(native, visual, new([], [new(0, 0)])));
        Assert.Throws<InvalidDataException>(() => FieldVisualRig.Bind(native, visual, new([new(0, 1), new(1, 1)], [])));
        Assert.Throws<InvalidDataException>(() => FieldVisualRig.Bind(native, visual, new([], [new(0, 2)], true)));
        Assert.Throws<InvalidDataException>(() => FieldVisualRig.Bind(native, visual, new([], [], true) { Scale = float.NaN }));
    }

    private static FieldModel Native()
    {
        ModelAnimation clip = new(Enumerable.Range(0, 5).Select(frame => new AnimationFrame(new(100 + frame, 0, 0), [new(0.1f * frame, 0, 0.25f * frame), new(0, 0.1f * frame, 0)])).ToArray());
        return new("actor", [new(-1, 3), new(0, 1)], [], [], [], [clip, clip]) { ControlBones = new(1, -1, 1, 0) };
    }

    private static EditableModel Visual()
    {
        EditableBone[] bones =
        [
            new("spine", 2, new(0, 8, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f), Vector3.One),
            new("tail", 0, new(3, 0, 0), Quaternion.Identity, Vector3.One),
            new("base", -1, Vector3.Zero, Quaternion.Identity, Vector3.One)
        ];
        EditableVertex vertex = new(new(1, 0, 2), Vector3.UnitZ, Vector2.Zero, new(1, 0, 0, 0), new(0.7f, 0.3f, 0, 0), Vector4.One);
        EditableMesh mesh = new("body", [vertex, vertex with { Position = Vector3.Zero }, vertex with { Position = Vector3.UnitY }], [0, 1, 2], -1, Matrix4x4.Identity) { Skinned = true };
        Quaternion tail = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.9f);
        EditableAnimation clip = new("gesture", [new(2, "translation", [0, 2], [Vector4.Zero, new(40, 0, 0, 0)]), new(1, "rotation", [0], [new(tail.X, tail.Y, tail.Z, tail.W)])]);
        return new("creature", "field", bones, [mesh], [], [clip], default);
    }

    private static void Near(Vector3 expected, Vector3 actual) => Assert.InRange(Vector3.Distance(expected, actual), 0, 0.0001f);
}
