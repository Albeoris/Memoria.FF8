using System.Numerics;
using System.Runtime.InteropServices;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FF8.Rendering;

public sealed partial class FieldRenderer
{
    private readonly Dictionary<FieldModel, FieldModelNormals> normalTopology = new(ReferenceEqualityComparer.Instance);
    private Dictionary<int, LitActorPose> litActorPoses = [];
    private Dictionary<int, LitActorPose> previousLitActorPoses = [];
    private Vector3[] lightingFaceNormals = [];
    private readonly Dictionary<int, FieldActorShadowState> lightingShadowStates = [];
    private readonly HashSet<int> nativeShadowFallbackActors = [];
    private readonly HashSet<int> shadowReceiverIds = [];
    private readonly HashSet<int> visitedShadowReceivers = [];
    private readonly Queue<int> pendingShadowReceivers = new();
    private readonly List<WalkmeshTriangle> nativeShadowReceiverDiagnostics = [];
    private readonly List<FieldShadowReceiverGeometry> authoredShadowReceivers = [];
    private readonly List<FieldShadowTriangle> shadowCasters = [];
    private readonly List<Vector3> sunlightReceiverVertices = [];
    private FieldLightingScene? effectiveLighting;

    /// <summary>Native lighting remains active until this field has at least one authored source, including disabled sources.</summary>
    public FieldLightingScene? ActiveLighting { get; set; }
    public bool UsesAuthoredLighting => effectiveLighting is not null;
    public string? LightingUnavailableReason { get; private set; }
    public string? LightingShadowDiagnostic { get; private set; }
    public IReadOnlyDictionary<int, FieldActorShadowState> LightingShadowStates => lightingShadowStates;
    public IReadOnlyList<WalkmeshTriangle> LightingNativeShadowReceivers => nativeShadowReceiverDiagnostics;

    public Vector2? ProjectWorldPoint(Vector3 world)
    {
        ProjectedPoint point = ProjectFieldWorld(world);
        return !OutsideWorldDepth(point.Depth) && float.IsFinite(point.X) && float.IsFinite(point.Y) ? new Vector2(point.X, point.Y) : null;
    }

    public bool TryScreenRay(Vector2 screen, out Vector3 origin, out Vector3 direction)
    {
        if (renderedSceneCamera is not null)
        {
            return TrySceneScreenRay(screen, out origin, out direction);
        }
        Matrix4x4 view = new(camera.AxisX.X, camera.AxisY.X, camera.AxisZ.X, 0, camera.AxisX.Y, camera.AxisY.Y, camera.AxisZ.Y, 0, camera.AxisX.Z, camera.AxisY.Z, camera.AxisZ.Z, 0, camera.Translation.X, camera.Translation.Y, camera.Translation.Z, 1);
        if (!Matrix4x4.Invert(view, out Matrix4x4 inverse))
        {
            origin = direction = default;
            return false;
        }
        float x = ((screen.X - HorizontalOrigin) / scale - drawingOrigin.X - actorScrollOffset.X - camera.Pan.X) / camera.FocalLength;
        float y = ((screen.Y - offsetY) / verticalScale - drawingOrigin.Y - actorScrollOffset.Y - camera.Pan.Y) / camera.FocalLength;
        origin = inverse.Translation;
        direction = Vector3.Normalize(Vector3.TransformNormal(new Vector3(x, y, 1), inverse));
        return float.IsFinite(direction.LengthSquared());
    }

    public bool TryPickGround(Vector2 screen, out Vector3 position)
    {
        return TryPickGround(screen, out position, out _);
    }

    public bool TryPickGround(Vector2 screen, out Vector3 position, out int triangleIndex)
    {
        position = default;
        triangleIndex = -1;
        float nearest = float.PositiveInfinity;
        foreach (var hit in PickGroundIntersections(screen))
        {
            if (hit.Distance < nearest)
            {
                position = hit.Position;
                triangleIndex = hit.Triangle;
                nearest = hit.Distance;
            }
        }
        return triangleIndex >= 0;
    }

    public IEnumerable<(Vector3 Position, int Triangle, float Distance)> PickGroundIntersections(Vector2 screen)
    {
        if (!TryScreenRay(screen, out Vector3 origin, out Vector3 direction))
        {
            yield break;
        }
        for (int index = 0; index < field.Walkmesh.Triangles.Count; index++)
        {
            WalkmeshTriangle triangle = field.Walkmesh.Triangles[index];
            Vector3 edge1 = triangle.B - triangle.A;
            Vector3 edge2 = triangle.C - triangle.A;
            Vector3 cross = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, cross);
            if (Math.Abs(determinant) < 0.000001f)
            {
                continue;
            }
            Vector3 delta = origin - triangle.A;
            float u = Vector3.Dot(delta, cross) / determinant;
            Vector3 other = Vector3.Cross(delta, edge1);
            float v = Vector3.Dot(direction, other) / determinant;
            float distance = Vector3.Dot(edge2, other) / determinant;
            Vector3 hit = origin + direction * distance;
            if (u >= 0 && v >= 0 && u + v <= 1 && distance > 0 && float.IsFinite(distance) && (renderedSceneCamera is null || !OutsideWorldDepth(SceneCameraPoint(hit).Z)))
            {
                yield return (hit, index, distance);
            }
        }
    }

    private void PrepareLighting(ActorVisual[] actors)
    {
        effectiveLighting = null;
        LightingUnavailableReason = null;
        LightingShadowDiagnostic = null;
        lightingShadowStates.Clear();
        nativeShadowFallbackActors.Clear();
        shadowReceiverIds.Clear();
        visitedShadowReceivers.Clear();
        pendingShadowReceivers.Clear();
        nativeShadowReceiverDiagnostics.Clear();
        authoredShadowReceivers.Clear();
        shadowCasters.Clear();
        sunlightReceiverVertices.Clear();
        IFieldLightingRenderer? backend = TriangleRenderer as IFieldLightingRenderer;
        if (ActiveLighting is null || ActiveLighting.Lights.Count == 0 || !string.Equals(ActiveLighting.FieldName, field.Name, StringComparison.OrdinalIgnoreCase))
        {
            litActorPoses.Clear();
            if (backend?.FieldLightingSupported == true)
            {
                backend.SetFieldLighting(null);
            }
            return;
        }
        if (backend is null || !backend.FieldLightingSupported)
        {
            litActorPoses.Clear();
            LightingUnavailableReason = backend?.FieldLightingUnavailableReason ?? "This renderer does not support authored field lighting.";
            return;
        }
        // Move buffers used again by this frame into its lookup, then release poses for actors that left it.
        (litActorPoses, previousLitActorPoses) = (previousLitActorPoses, litActorPoses);
        litActorPoses.Clear();
        effectiveLighting = ActiveLighting;
        backend.SetFieldLighting(effectiveLighting);
        FieldLight? primary = effectiveLighting.Lights.FirstOrDefault(light => light.Id == effectiveLighting.PrimaryLightId);
        bool customReceiver = false;
        if (primary is { Enabled: true, Intensity: > 0 } && primary.Color != Vector3.Zero)
        {
            customReceiver = customSceneReceivers.Count > 0;
            shadowCasters.AddRange(customSceneCasters);
            foreach (FieldShadowReceiver receiver in effectiveLighting.ShadowReceivers.Where(receiver => receiver.Enabled))
            {
                FieldShadowReceiverGeometry geometry = new(receiver);
                if (!CustomSceneOwnsNativeShadows && geometry.IsWithinReach(primary, receiver.Kind == "wall"))
                {
                    authoredShadowReceivers.Add(geometry);
                }
            }
        }
        foreach (ActorVisual actor in actors)
        {
            lightingShadowStates[actor.ObjectId] = FieldActorShadowState.IntentionalNone;
        }
        foreach (ActorVisual actor in actors)
        {
            if (!actor.Visible || (uint)actor.ModelId >= field.Models.Count)
            {
                continue;
            }
            FieldModel model = field.Models[actor.ModelId];
            if (model.Bones.Count == 0 || model.Faces.Count == 0)
            {
                lightingShadowStates[actor.ObjectId] = FieldActorShadowState.IntentionalNone;
                continue;
            }
            Matrix4x4[]? springBoneTransforms = ActorSpringBoneTransforms(model, actor);
            ReadOnlyMemory<Vector3> pose = ActorPose(model, actor, springBoneTransforms);
            Matrix4x4 modelToField = actor.ModelToField();
            if (!normalTopology.TryGetValue(model, out FieldModelNormals? topology))
            {
                topology = new FieldModelNormals(model, model.Pose(0, 0));
                normalTopology.Add(model, topology);
            }
            if (!previousLitActorPoses.Remove(actor.ObjectId, out LitActorPose? litPose) || !ReferenceEquals(litPose.Model, model) || litPose.World.Length != pose.Length)
            {
                litPose = new(model, new Vector3[pose.Length], topology.CreatePoseBuffer());
            }
            Vector3[] world = litPose.World;
            ReadOnlySpan<Vector3> source = pose.Span;
            for (int vertex = 0; vertex < world.Length; vertex++)
            {
                world[vertex] = Vector3.Transform(source[vertex], modelToField);
            }
            Vector3[]? imported = null;
            if (springBoneTransforms is not null)
            {
                imported = model.PoseSpringPresentationNormals(springBoneTransforms);
            }
            else if (model.HasEditedRestRotations)
            {
                imported = model.PosePresentationNormals(model.ReadPresentationBoneTransforms(actor.AnimationId, actor.AnimationFrame, actor.FirstControlRotation, actor.RootTranslationZ, actor.AnimationBlend));
            }
            else if (model.EditableOverride is { } edited)
            {
                float phase = actor.AnimationBlend is { } blend ? float.Lerp(blend.PreviousFrame, blend.CurrentFrame, blend.Fraction) : actor.AnimationFrame;
                imported = ModelExchange.PoseNativeNormals(edited, actor.AnimationId, phase / edited.NativeFramesPerSecond);
            }
            MemoryMarshal.TryGetArray(pose, out ArraySegment<Vector3> positions);
            if (lightingFaceNormals.Length < model.Faces.Count)
            {
                lightingFaceNormals = new Vector3[model.Faces.Count];
            }
            topology.WritePose(positions, imported, lightingFaceNormals, litPose.Normals);
            foreach (Vector3[] corners in litPose.Normals)
            {
                for (int corner = 0; corner < corners.Length; corner++)
                {
                    corners[corner] = Vector3.TransformNormal(corners[corner], modelToField);
                }
            }
            litActorPoses.Add(actor.ObjectId, litPose);
            if (!CanCastShadow(actor, primary, world))
            {
                continue;
            }
            FieldActorShadowState nativeState = SelectNativeReceiver(actor, primary!, out int support);
            if (nativeState != FieldActorShadowState.IntentionalNone && (!CustomSceneOwnsNativeShadows || nativeState == FieldActorShadowState.NativeFallback))
            {
                nativeShadowFallbackActors.Add(actor.ObjectId);
            }
            if (nativeState == FieldActorShadowState.Silhouette && !CustomSceneOwnsNativeShadows)
            {
                AddShadowReceivers(support, primary!);
            }
            else if (!customReceiver && !authoredShadowReceivers.Any(receiver => receiver.CanReceiveShadow(primary!, world)))
            {
                lightingShadowStates[actor.ObjectId] = CustomSceneOwnsNativeShadows && nativeState == FieldActorShadowState.Silhouette ? FieldActorShadowState.IntentionalNone : nativeState;
                if (nativeState == FieldActorShadowState.NativeFallback)
                {
                    LightingShadowDiagnostic = "Some actors have no matching support walkmesh triangle; their native shadow is gated by the Primary light.";
                }
                continue;
            }
            lightingShadowStates[actor.ObjectId] = FieldActorShadowState.Silhouette;
            AddShadowCasters(actor, model, litPose);
        }
        previousLitActorPoses.Clear();
        if (shadowCasters.Count == 0)
        {
            shadowReceiverIds.Clear();
            authoredShadowReceivers.Clear();
            return;
        }
        bool sunlight = primary?.IsSunlight == true;
        if (sunlight)
        {
            foreach (int id in shadowReceiverIds)
            {
                WalkmeshTriangle triangle = field.Walkmesh.Triangles[id];
                sunlightReceiverVertices.Add(triangle.A);
                sunlightReceiverVertices.Add(triangle.B);
                sunlightReceiverVertices.Add(triangle.C);
            }
            foreach (FieldShadowReceiverGeometry receiver in authoredShadowReceivers)
            {
                sunlightReceiverVertices.AddRange(receiver.Corners);
            }
            foreach (LitActorPose receiver in litActorPoses.Values)
            {
                sunlightReceiverVertices.AddRange(receiver.World);
            }
            sunlightReceiverVertices.AddRange(customSceneReceivers);
        }
        if (!backend.PrepareFieldShadow(shadowCasters, out string? reason, sunlight ? sunlightReceiverVertices : null))
        {
            LightingShadowDiagnostic = reason;
            foreach (ActorVisual actor in actors)
            {
                if (lightingShadowStates[actor.ObjectId] == FieldActorShadowState.Silhouette)
                {
                    lightingShadowStates[actor.ObjectId] = nativeShadowFallbackActors.Contains(actor.ObjectId) ? FieldActorShadowState.NativeFallback : FieldActorShadowState.IntentionalNone;
                }
            }
            shadowReceiverIds.Clear();
            authoredShadowReceivers.Clear();
        }
        foreach (int id in shadowReceiverIds.Order())
        {
            nativeShadowReceiverDiagnostics.Add(field.Walkmesh.Triangles[id]);
        }
    }

    private static bool CanCastShadow(ActorVisual actor, FieldLight? primary, Vector3[] world)
    {
        if (actor.GroundShadowRadii601To608 is { } shape && (shape.Count != 8 || actor.GroundShadowRadius601To608 is not null))
        {
            throw new NotSupportedException("Native ground-shadow shape requires exactly bytes601..608 and one current shape authority.");
        }
        bool zeroRadius = actor.GroundShadowRadii601To608 is { } radii ? radii.All(radius => radius == 0) : actor.GroundShadowRadius601To608 is not > 0;
        return actor.GroundShadowEnabled && !zeroRadius && actor.GroundShadowLevel609 is > 0 && primary is { Enabled: true, Intensity: > 0 } && primary.Color != Vector3.Zero && world.Any(point => FieldLightingMath.Influence(primary, point) > 0);
    }

    private FieldActorShadowState SelectNativeReceiver(ActorVisual actor, FieldLight primary, out int support)
    {
        Vector3 center = actor.GroundShadowCentre ?? new Vector3(actor.X, actor.Y, actor.Z);
        if (!field.Walkmesh.TryPosition(center.X, center.Y, center.Z, 1, out _, out support))
        {
            // A valid native support point is necessary even for the explicitly diagnosed native fallback.
            bool facesLight = primary.IsSunlight ? primary.Direction.Z < 0 : primary.Position.Z > center.Z;
            if (actor.GroundShadowCentre is null || !facesLight)
            {
                return FieldActorShadowState.IntentionalNone;
            }
            return FieldActorShadowState.NativeFallback;
        }
        WalkmeshTriangle ground = field.Walkmesh.Triangles[support];
        Vector3 normal = Vector3.Cross(ground.B - ground.A, ground.C - ground.A);
        if (normal.Z < 0)
        {
            normal = -normal;
        }
        Vector3 incoming = primary.IsSunlight ? -primary.Direction : primary.Position - ground.A;
        if (normal.LengthSquared() < 0.000001f || Vector3.Dot(incoming, normal) <= 0)
        {
            return FieldActorShadowState.IntentionalNone;
        }
        return FieldActorShadowState.Silhouette;
    }

    private void AddShadowReceivers(int support, FieldLight light)
    {
        // All casters share this frame's primary light, so an already visited triangle
        // has the same eligibility and outgoing neighbors for each caster.
        pendingShadowReceivers.Enqueue(support);
        while (pendingShadowReceivers.TryDequeue(out int id))
        {
            if ((uint)id >= field.Walkmesh.Triangles.Count || !visitedShadowReceivers.Add(id))
            {
                continue;
            }
            WalkmeshTriangle triangle = field.Walkmesh.Triangles[id];
            if (Math.Abs(Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A).Z) < 0.01f)
            {
                // Match the walkmesh support query's rejection of vertical or degenerate ground.
                continue;
            }
            if (!light.IsSunlight)
            {
                Vector3 minimum = Vector3.Min(triangle.A, Vector3.Min(triangle.B, triangle.C));
                Vector3 maximum = Vector3.Max(triangle.A, Vector3.Max(triangle.B, triangle.C));
                if (Vector3.DistanceSquared(Vector3.Clamp(light.Position, minimum, maximum), light.Position) >= light.Range * light.Range)
                {
                    continue;
                }
            }
            // Native adjacency is the authority for connected floors; no proximity weld can join stacked floors.
            shadowReceiverIds.Add(id);
            pendingShadowReceivers.Enqueue(triangle.NeighborA);
            pendingShadowReceivers.Enqueue(triangle.NeighborB);
            pendingShadowReceivers.Enqueue(triangle.NeighborC);
        }
    }

    private void AddShadowCasters(ActorVisual actor, FieldModel model, LitActorPose pose)
    {
        if (actor.PrimitiveTransparencyEnabled)
        {
            return;
        }
        Vector4 color = new(1, 1, 1, actor.GroundShadowLevel609!.Value / 255f);
        foreach (ModelFace face in model.Faces)
        {
            if (face.SemiTransparent || actor.AdditionalControlDisabled && face.Vertices.Any(vertex => model.Vertices[vertex].Bone == model.ControlBones.Additional))
            {
                continue;
            }
            var (texture, textureScale) = model.ResolveFaceTexture(face, actor.RegisteredTextures);
            Vector2 size = new(texture.Width, texture.Height);
            TriangleVertex Vertex(int corner) => new(Vector2.Zero, 0, 1, face.TextureCoordinates[corner] * textureScale / size, color) { WorldPosition = pose.World[face.Vertices[corner]] };
            TriangleMaterial material = new(texture, Sampler: TriangleSampler.PointClamp);
            shadowCasters.Add(new(Vertex(0), Vertex(1), Vertex(2), material));
            if (face.Quad)
            {
                shadowCasters.Add(new(Vertex(1), Vertex(3), Vertex(2), material));
            }
        }
    }

    private void QueueLightingReceivers()
    {
        foreach (WalkmeshTriangle receiver in nativeShadowReceiverDiagnostics)
        {
            if (authoredShadowReceivers.Count == 0)
            {
                QueueLightingReceiverTriangle(receiver.A, receiver.B, receiver.C);
                continue;
            }
            QueueLightingReceiverPolygons([receiver.A, receiver.B, receiver.C], authoredShadowReceivers.Count);
        }
        for (int index = 0; index < authoredShadowReceivers.Count; index++)
        {
            QueueLightingReceiverPolygons(authoredShadowReceivers[index].Corners, index);
        }
    }

    private void QueueLightingReceiverPolygons(Vector3[] polygon, int overlapCount)
    {
        List<Vector3[]> polygons = [polygon];
        for (int index = 0; index < overlapCount && polygons.Count > 0; index++)
        {
            authoredShadowReceivers[index].SubtractFrom(polygons);
        }
        foreach (Vector3[] visible in polygons)
        {
            // Clip against the same near depth as FieldCamera.Project before perspective division.
            Vector3[] clipped = new Vector3[visible.Length + 1];
            int count = ClipReceiverNear(visible, clipped);
            for (int index = 1; index + 1 < count; index++)
            {
                if (Vector3.Cross(clipped[index] - clipped[0], clipped[index + 1] - clipped[0]).LengthSquared() > 0.000001f)
                {
                    QueueLightingReceiverTriangle(clipped[0], clipped[index], clipped[index + 1]);
                }
            }
        }
    }

    private int ClipReceiverNear(Vector3[] polygon, Span<Vector3> clipped)
    {
        float near = renderedSceneCamera is null ? 1.01f : MathF.BitIncrement(SceneNearPlane);
        int count = 0;
        Vector3 previous = polygon[^1];
        float previousDepth = SceneCameraPoint(previous).Z;
        foreach (Vector3 point in polygon)
        {
            float depth = SceneCameraPoint(point).Z;
            if ((previousDepth >= near) != (depth >= near))
            {
                clipped[count++] = Vector3.Lerp(previous, point, (near - previousDepth) / (depth - previousDepth));
            }
            if (depth >= near)
            {
                clipped[count++] = point;
            }
            previous = point;
            previousDepth = depth;
        }
        return count;
    }

    private void QueueLightingReceiverTriangle(Vector3 worldA, Vector3 worldB, Vector3 worldC)
    {
        ProjectedPoint a = ProjectFieldWorld(worldA);
        ProjectedPoint b = ProjectFieldWorld(worldB);
        ProjectedPoint c = ProjectFieldWorld(worldC);
        if (OutsideWorldDepth(a.Depth) || OutsideWorldDepth(b.Depth) || OutsideWorldDepth(c.Depth))
        {
            return;
        }
        TriangleMaterial material = GpuMaterial(null, TriangleBlend.Alpha, false) with { ClipRectangle = WorldClip, PerspectiveDepth = !OrthographicScene, FieldLighting = FieldLightingPass.GroundShadow };
        TriangleVertex va = GpuVertex(a, Vector2.Zero, Vector4.One, perspective: !OrthographicScene) with { WorldPosition = worldA };
        TriangleVertex vb = GpuVertex(b, Vector2.Zero, Vector4.One, perspective: !OrthographicScene) with { WorldPosition = worldB };
        TriangleVertex vc = GpuVertex(c, Vector2.Zero, Vector4.One, perspective: !OrthographicScene) with { WorldPosition = worldC };
        QueueDraw(deferredGpuTriangles, MathF.Floor((a.Depth + b.Depth + c.Depth) / 12) * 4, new(va, vb, vc, material));
    }

    private sealed record LitActorPose(FieldModel Model, Vector3[] World, Vector3[][] Normals);

    private void DrawLitModelTriangle(ActorVisual actor, ModelFace face, LitActorPose pose, int faceIndex, int a, int b, int c, Albeoris.Games.FF8.Imaging.PixelImage texture, Vector2 textureScale)
    {
        if (OutsideWorldDepth(projected[face.Vertices[a]].Depth) || OutsideWorldDepth(projected[face.Vertices[b]].Depth) || OutsideWorldDepth(projected[face.Vertices[c]].Depth))
        {
            return;
        }
        TriangleMaterial material = GpuMaterial(texture, TriangleBlend.Replace, true, ModelSampling) with
        {
            DepthComparison = TriangleDepthComparison.Less,
            ClipRectangle = WorldClip,
            PerspectiveDepth = !OrthographicScene,
            FieldLighting = FieldLightingPass.Model,
            ColorGrade = ColorGrade
        };
        Vector4 tint = new((actor.PresentationPolygonColor ?? actor.PolygonColor!.Value) / 128, 1);
        TriangleVertex Vertex(int corner) => GpuVertex(projected[face.Vertices[corner]], face.TextureCoordinates[corner] * textureScale / new Vector2(texture.Width, texture.Height), tint * (face.VertexColors?[corner] ?? Vector4.One), perspective: !OrthographicScene) with { WorldPosition = pose.World[face.Vertices[corner]], WorldNormal = pose.Normals[faceIndex][corner] };
        TriangleRenderer!.Draw(Vertex(a), Vertex(b), Vertex(c), material);
    }
}
