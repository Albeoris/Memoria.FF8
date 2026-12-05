using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF7.Formats;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Ff7FieldModelResources = Memoria.FF7.Resources.Ff7FieldModelResources;

namespace Memoria.FF8;

/// <summary>An explicit appearance profile. Bindings affect poses only; FF7 retains frame and event completion ownership.</summary>
internal sealed partial class Ff7ModelAppearance : IFf7ActorAppearance
{
    private readonly Dictionary<string, Ff7ModelAppearance> variants = new(StringComparer.OrdinalIgnoreCase);
    private readonly string nativeHrc;
    private readonly Matrix4x4 targetToFf7;
    private float? calibrationSourceScale;
    private IReadOnlySet<string> nativeFieldLocomotion = new HashSet<string>();
    private bool useFieldGaits;
    private readonly IReadOnlyDictionary<string, int> clips;
    private readonly FieldModel geometry;
    private readonly FieldModel animatedGeometry;
    private readonly Ff7SemanticRetargeter? retargeter;
    private readonly HashSet<string> loopingClips;
    private readonly bool holdUnmappedAnimations;
    private readonly ConditionalWeakTable<Ff7FieldModelResources, Dictionary<(int Entity, int Model, Ff7ActorPoseDomain Domain), Matrix4x4[]>> compatiblePoses = new();

    public Ff7ModelAppearance(FieldModel geometry, string nativeHrc, Matrix4x4 targetToFf7, IReadOnlyDictionary<string, int> animationBindings, Ff7SemanticRetargeter? retargeter = null, IEnumerable<string>? loopingAnimations = null, bool holdUnmappedAnimations = false, IReadOnlyList<ModelAnimation>? selectedClips = null)
    {
        this.geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
        springParents = geometry.SpringBones.Count > 0 ? geometry.GetSpringBoneParents() : [];
        animatedGeometry = selectedClips is null || ReferenceEquals(selectedClips, geometry.Animations) ? geometry : geometry with { Animations = selectedClips };
        this.nativeHrc = nativeHrc;
        this.targetToFf7 = targetToFf7;
        this.retargeter = retargeter;
        this.holdUnmappedAnimations = holdUnmappedAnimations;
        loopingClips = new(loopingAnimations ?? [], StringComparer.OrdinalIgnoreCase);
        clips = new Dictionary<string, int>(animationBindings, StringComparer.OrdinalIgnoreCase);
        if (!Matrix4x4.Invert(targetToFf7, out _) || !Finite(targetToFf7))
        {
            throw new ArgumentException("A field appearance requires an explicit finite invertible source-to-FF7 basis/scale calibration.", nameof(targetToFf7));
        }
        if (animatedGeometry.Animations.Count != geometry.Animations.Count || clips.Values.Any(slot => (uint)slot >= geometry.Animations.Count))
        {
            throw new InvalidDataException("Appearance bindings must select existing slots on the target field rig.");
        }
    }

    public bool SupportsPartVisibility => true;
    public bool SupportsVertexColorBindings => true;
    internal Ff7AppearanceMappingException? MappingGap { get; init; }
    internal string? ExpectedSourceRig { get; init; }

    public bool TryCreate(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out IReadOnlyList<Ff7AppearanceTriangle> triangles)
    {
        return TryCreateCore(actor, descriptor, original, true, out triangles, out _);
    }

    public bool TrySampleVertices(Ff7ActorVisual pose, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out IReadOnlyList<Vector3> worldVertices)
    {
        return TryCreateCore(pose with { ModelEffects = null }, descriptor, original, false, out _, out worldVertices);
    }

    public bool TrySampleVertices(Ff7ActorVisual pose, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, Vector3 modelLocalScale, out IReadOnlyList<Vector3> worldVertices)
    {
        if (!float.IsFinite(modelLocalScale.X) || !float.IsFinite(modelLocalScale.Y) || !float.IsFinite(modelLocalScale.Z))
        {
            throw new ArgumentException("Appearance effect sampling requires finite model-local scaling.", nameof(modelLocalScale));
        }
        return TryCreateCore(pose with { ModelEffects = null }, descriptor, original, false, out _, out worldVertices, modelLocalScale);
    }

    private bool TryCreateCore(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, bool createTriangles, out IReadOnlyList<Ff7AppearanceTriangle> triangles, out IReadOnlyList<Vector3> worldVertices, Vector3? modelLocalScale = null, float springDeltaSeconds = 0)
    {
        triangles = [];
        worldVertices = [];
        bool advanceSprings = springDeltaSeconds > 0;
        if (!Path.GetFileName(descriptor.Hrc).Equals(nativeHrc, StringComparison.OrdinalIgnoreCase))
        {
            if (variants.TryGetValue(Path.GetFileName(descriptor.Hrc), out Ff7ModelAppearance? variant))
            {
                return variant.TryCreateCore(actor, descriptor, original, createTriangles, out triangles, out worldVertices, modelLocalScale, springDeltaSeconds);
            }
            if (actor.PartyCharacter == 0)
            {
                throw new NotSupportedException("The story Cloud actor requires an explicit compatible source rig in the selected appearance profile.");
            }
            return false;
        }
        if ((uint)actor.AnimationIndex >= descriptor.Animations.Count || actor.AnimationFrame16 < 0)
        {
            throw new InvalidDataException("Mapped FF7 actor has an invalid native clip/phase.");
        }
        string originalName = Path.GetFileNameWithoutExtension(descriptor.Animations[actor.AnimationIndex]) + ".a";
        PcFieldAnimation sourceClip = original.Animations[originalName];
        float sourceFrame = actor.AnimationFrame16 / 16f;
        if (sourceFrame >= sourceClip.Frames.Count)
        {
            throw new InvalidDataException("Mapped FF7 phase lies beyond its original clip; the simulation must own looping/completion.");
        }
        retargeter?.ValidateSource(original);
        if (holdUnmappedAnimations)
        {
            // A donor mapping gap never admits invalid native source animation data.
            if (ExpectedSourceRig is null || ExpectedSourceRig != Ff7SemanticRetargeter.HierarchyIdentity(original.Hierarchy))
            {
                throw new InvalidDataException("The original ordered named rig does not match the selected appearance profile.");
            }
            if (!Path.GetFileNameWithoutExtension(original.HrcName).Equals(Path.GetFileNameWithoutExtension(descriptor.Hrc), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Mapped FF7 animation resources do not belong to the selected native HRC.");
            }
            _ = Ff7FieldPoseSampler.Sample(original, sourceClip, actor.PosePhase, Ff7FieldRenderer.ModelBasis(descriptor).M11);
        }
        FieldModel target = geometry;
        Matrix4x4[] pose;
        var poseOwner = (actor.EntityId, actor.ModelIndex, actor.PoseDomain);
        Dictionary<(int Entity, int Model, Ff7ActorPoseDomain Domain), Matrix4x4[]>? actorPoses = holdUnmappedAnimations ? compatiblePoses.GetValue(original, _ => []) : null;
        try
        {
            bool hasFieldGait = useFieldGaits && actor.FieldGait is Ff7FieldGait.Walk or Ff7FieldGait.Run;
            bool fullFieldLoop = actor.PoseDomain == Ff7ActorPoseDomain.Field && (actor.AnimationLoop || hasFieldGait) && (actor.LastAnimationFrame < 0 || actor.LastAnimationFrame >= sourceClip.Frames.Count - 1);
            bool useFieldGait = fullFieldLoop && hasFieldGait;
            int slot = actor.FieldGait == Ff7FieldGait.Run ? 2 : 1;
            if (useFieldGait || (!nativeFieldLocomotion.Contains(originalName) || fullFieldLoop) && clips.TryGetValue(originalName, out slot))
            {
                target = animatedGeometry;
                int targetFrames = target.Animations[slot].Frames.Count;
                bool loop = useFieldGait || loopingClips.Contains(originalName);
                if (actor.AnimationBlend is { } blend)
                {
                    float previousFrame = MapAnimationPhase(blend.PreviousFrame, sourceClip.Frames.Count, targetFrames, loop);
                    float currentFrame = MapAnimationPhase(blend.CurrentFrame, sourceClip.Frames.Count, targetFrames, loop);
                    if (loop && currentFrame < previousFrame)
                    {
                        currentFrame += targetFrames;
                    }
                    pose = target.ReadPresentationBoneTransforms(slot, currentFrame, null, 0, new(previousFrame, currentFrame, blend.Fraction, 0, null, loop));
                }
                else
                {
                    float targetFrame = fullFieldLoop && loop && actor.FieldLoopClock.Step16 > 0
                        ? MapFieldLoopPhase(sourceFrame, sourceClip.Frames.Count, targetFrames, actor.FieldLoopClock)
                        : MapAnimationPhase(sourceFrame, sourceClip.Frames.Count, targetFrames, loop);
                    pose = target.ReadPresentationBoneTransforms(slot, targetFrame, null, 0, new(targetFrame, targetFrame, 0, 0, null, loop));
                }
            }
            else if (retargeter is not null)
            {
                pose = retargeter.PoseBones(original, sourceClip, actor.PosePhase);
            }
            else
            {
                if (!holdUnmappedAnimations)
                {
                    throw new NotSupportedException($"FF7 appearance motion '{originalName}' has no admitted target field animation binding or semantic retarget profile.");
                }
                throw MappingGap ?? new Ff7AppearanceMappingException($"FF7 appearance motion '{originalName}' has no admitted target field animation binding or semantic retarget profile.");
            }
            if (holdUnmappedAnimations && (springParents.Length == 0 || advanceSprings || actor.SpringSample is null))
            {
                actorPoses![poseOwner] = pose;
            }
        }
        catch (Ff7AppearanceMappingException) when (holdUnmappedAnimations)
        {
            target = geometry;
            pose = actorPoses!.TryGetValue(poseOwner, out Matrix4x4[]? compatible) ? compatible : geometry.ReadPresentationBoneTransforms(0, 0, null, 0, null);
        }
        float descriptorRatio = 1;
        if (calibrationSourceScale is float referenceScale)
        {
            descriptorRatio = Ff7FieldRenderer.ModelBasis(descriptor).M11 / referenceScale;
            if (!float.IsFinite(descriptorRatio) || descriptorRatio <= 0)
            {
                throw new InvalidDataException("Mapped FF7 descriptor scale must remain finite and positive.");
            }
        }
        Matrix4x4 world = targetToFf7 * Matrix4x4.CreateScale(descriptorRatio) * Matrix4x4.CreateRotationZ(actor.Direction * MathF.Tau / 256) * Matrix4x4.CreateTranslation(actor.X4096 / 4096f, actor.Y4096 / 4096f, actor.Z4096 / 4096f);
        Vector3[]? springPose = springParents.Length > 0 ? PoseFieldSprings(actor, target, pose, world, springDeltaSeconds) : null;
        if (advanceSprings)
        {
            return true;
        }
        Vector3[] posed = springPose ?? target.PoseSpringPresentationBones(pose, null);
        if (posed.Any(vertex => !float.IsFinite(vertex.X) || !float.IsFinite(vertex.Y) || !float.IsFinite(vertex.Z)))
        {
            throw new InvalidDataException("The compatible source pose exceeds finite target geometry coordinates.");
        }
        Vector3[] vertices = posed.Select(vertex => Vector3.Transform(vertex * (modelLocalScale ?? Vector3.One), world)).ToArray();
        worldVertices = Array.AsReadOnly(vertices);
        if (!createTriangles)
        {
            return true;
        }
        var (eyeMaterial, winkMaterial) = ResolveEyeMaterials(actor, target);
        bool[]? visibleBones = null;
        if (actor.ModelEffects is { } effects)
        {
            if (effects.RequiresOriginalTopology && effects.VertexColor is not null || effects.SuppressNativeLighting || retargeter is null)
            {
                throw new NotSupportedException("Mapped model effects require an admitted semantic part-visibility profile; source vertex colors and lighting mutations have no target binding.");
            }
            visibleBones = retargeter.TargetPartVisibility(original, effects.PartVisible);
        }
        List<Ff7AppearanceTriangle> output = [];
        foreach (ModelFace face in target.Faces)
        {
            if (visibleBones is not null)
            {
                int cornerCount = Math.Min(face.Vertices.Length, face.Quad ? 4 : 3);
                bool anyVisible = false;
                bool anyHidden = false;
                for (int corner = 0; corner < cornerCount; corner++)
                {
                    bool cornerVisible = visibleBones[target.Vertices[face.Vertices[corner]].Bone];
                    anyVisible |= cornerVisible;
                    anyHidden |= !cornerVisible;
                }
                if (anyVisible == anyHidden)
                {
                    throw new NotSupportedException("Mapped part visibility crosses a target face's anatomical attachment owners; an explicit face-part binding is required.");
                }
                if (!anyVisible)
                {
                    continue;
                }
            }
            if ((uint)face.Texture >= target.Textures.Count)
            {
                throw new InvalidDataException("Mapped target field face references an absent texture.");
            }
            var image = face.Texture == 0 && eyeMaterial is not null ? eyeMaterial : target.Textures[face.Texture];
            if (face.Texture == 0 && winkMaterial is not null && eyeHeadBone is int head && UsesWinkingEye(target, face, head, actor.NativeEyeLeft == 2))
            {
                image = winkMaterial;
            }
            Ff7WorldVertex Vertex(int corner)
            {
                Vector2 uv = face.TextureCoordinates[corner] / ResourceTextureList.LogicalSize(target.Textures, face.Texture);
                int index = face.Vertices[corner];
                return new(vertices[index], uv, face.VertexColors?[corner] ?? Vector4.One) { AppearanceVertexIndex = index };
            }
            TriangleMaterial material = new(image, face.SemiTransparent ? TriangleBlend.HalfAdd : TriangleBlend.Replace, TriangleDepthComparison.LessEqual, true, Sampler: TriangleSampler.PointClamp) { PreserveTargetAlpha = false };
            Ff7WorldVertex a = Vertex(0);
            Ff7WorldVertex b = Vertex(1);
            Ff7WorldVertex c = Vertex(2);
            var frontFace = (a.Position, b.Position, c.Position);
            AddTriangle(a, b, c, material, frontFace);
            if (face.Quad)
            {
                AddTriangle(b, Vertex(3), c, material, frontFace);
            }
        }
        // Preserve the target field appearance: MCH geometry has no normal channel and its textures/vertex colors already own its shading.
        void AddTriangle(Ff7WorldVertex a, Ff7WorldVertex b, Ff7WorldVertex c, TriangleMaterial material, (Vector3 A, Vector3 B, Vector3 C) frontFace)
        {
            Vector3 normal = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            if (normal.LengthSquared() == 0)
            {
                return;
            }
            output.Add(new(a, b, c, material) { FrontFace = frontFace });
        }
        triangles = output.AsReadOnly();
        return true;
    }

    /// <summary>Explicit appearance policy: match the original neutral visible height and foot anchor, retaining the caller's admitted target basis.</summary>
    public static Matrix4x4 MatchOriginalNeutralBounds(FieldModel target, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, Matrix4x4 targetBasis)
    {
        Matrix4x4 originalBasis = Ff7FieldRenderer.ModelBasis(descriptor);
        IReadOnlyList<Matrix4x4> pose = Ff7FieldRenderer.Pose(original, original.ReadAppearanceReference(descriptor), 0, originalBasis.M11);
        Vector3[] originalVertices = original.Geometry.SelectMany(part => part.Polygon.Vertices.Select(vertex => Vector3.Transform(vertex, pose[part.BoneIndex] * originalBasis))).ToArray();
        Vector3[] targetVertices = target.Pose(0, 0).Select(vertex => Vector3.Transform(vertex, targetBasis)).ToArray();
        float sourceMin = originalVertices.Min(vertex => vertex.Z);
        float sourceHeight = originalVertices.Max(vertex => vertex.Z) - sourceMin;
        float targetMin = targetVertices.Min(vertex => vertex.Z);
        float targetHeight = targetVertices.Max(vertex => vertex.Z) - targetMin;
        float ratio = sourceHeight / targetHeight;
        Matrix4x4 calibration = targetBasis * Matrix4x4.CreateScale(ratio) * Matrix4x4.CreateTranslation(0, 0, sourceMin - targetMin * ratio);
        if (!float.IsFinite(ratio) || ratio <= 0 || !Finite(calibration) || !Matrix4x4.Invert(calibration, out _))
        {
            throw new InvalidDataException("Neutral appearance bounds cannot establish a finite height/foot-anchor calibration.");
        }
        return calibration;
    }

    internal static float MapAnimationPhase(float sourceFrame, int sourceFrames, int targetFrames, bool loop)
    {
        if (!float.IsFinite(sourceFrame) || sourceFrame < 0 || sourceFrames <= 0 || targetFrames <= 0 || sourceFrame >= sourceFrames)
        {
            throw new InvalidDataException("Appearance phase must remain within its native source clip.");
        }
        return sourceFrames <= 1 ? 0 : loop ? sourceFrame * targetFrames / sourceFrames : Math.Min(sourceFrame, sourceFrames - 1) * (targetFrames - 1f) / (sourceFrames - 1);
    }

    private static float MapFieldLoopPhase(float sourceFrame, int sourceFrames, int targetFrames, Ff7FieldLoopClock clock)
    {
        float last = sourceFrames - 1;
        float step = clock.Step16 / 16f;
        if (!clock.ResetBeforeAdvance)
        {
            // Free playback commits zero and wraps on the first step past the inclusive terminal frame.
            float lastTick = MathF.Floor(last / step);
            float lastSample = lastTick * step;
            float elapsed = sourceFrame <= lastSample ? sourceFrame / step : lastTick + (sourceFrame - lastSample) / (sourceFrames - lastSample);
            return elapsed * targetFrames / (lastTick + 1);
        }

        if (step >= last)
        {
            return MapAnimationPhase(sourceFrame, sourceFrames, targetFrames, loop: true);
        }

        // Scripted playback resets at the last source frame and advances on that same callback.
        // Give the clamped final advance and the wrap one donor step each.
        float ticks = MathF.Ceiling(last / step);
        float penultimate = (ticks - 1) * step;
        float scriptedElapsed;
        if (sourceFrame >= last || sourceFrame < step)
        {
            float unwrapped = sourceFrame < step ? sourceFrame + sourceFrames : sourceFrame;
            scriptedElapsed = ticks - 1 + (unwrapped - last) / (1 + step);
        }
        else if (sourceFrame > penultimate)
        {
            scriptedElapsed = ticks - 2 + (sourceFrame - penultimate) / (last - penultimate);
        }
        else
        {
            scriptedElapsed = sourceFrame / step - 1;
        }
        return scriptedElapsed * targetFrames / ticks;
    }

    private static bool Finite(Matrix4x4 matrix) => new[] { matrix.M11, matrix.M12, matrix.M13, matrix.M14, matrix.M21, matrix.M22, matrix.M23, matrix.M24, matrix.M31, matrix.M32, matrix.M33, matrix.M34, matrix.M41, matrix.M42, matrix.M43, matrix.M44 }.All(float.IsFinite);
}
