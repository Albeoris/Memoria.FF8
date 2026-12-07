using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private readonly record struct NativeBattlePilotActorDraw(int SourceIndex, NativeBattlePilotGeometryReference Geometry, string Actor, NativeBattlePrimitiveDrawMode Mode, ulong Uvs, uint ColorA, uint ColorB, uint ColorC, uint ColorD, float BucketDepth, Vector3 LightOrigin, Vector3 LightNormal, ushort Flags, byte Pass, byte Opcode, byte Viewport, bool Perspective, bool CanLight);
    private readonly record struct NativeBattlePilotActorMaterial(NativeBattlePcTextureWindowPixels? Pixels, ushort Clut, bool Petrified);
    private readonly record struct NativeBattlePilotActorExactCorner(BattleSceneScreenPoint Position, NativeBattlePrimitiveDepthVertex Depth);
    private readonly record struct NativeBattlePilotActorExactDraw(NativeBattlePilotActorExactCorner A, NativeBattlePilotActorExactCorner B, NativeBattlePilotActorExactCorner C, NativeBattlePilotActorExactCorner D, bool Affine);

    private sealed class NativeBattlePilotActorDrawPlan
    {
        // The worker reads only values owned by the completed source frame. Material and device state stay with the renderer.
        private readonly List<NativeBattlePilotActorDraw> rows = [];
        private readonly List<NativeBattlePilotActorMaterial> earlyMaterials = [];
        private readonly List<NativeBattlePilotActorExactDraw> exactRows = [];
        private readonly List<(NativeSoftwareNormalViewportDerived? Derived, NativeSoftwareViewportInputs? Inputs, bool Full)> viewportInputs = [];
        private readonly List<NativeBattlePrimitiveViewportProjector> viewports = [];
        internal ReadOnlySpan<NativeBattlePilotActorDraw> Rows => CollectionsMarshal.AsSpan(rows);
        internal NativeBattlePreparedPresentation? Source { get; private set; }
        internal float VertexWeight { get; private set; }
        internal float BucketMix { get; private set; }

        internal NativeBattlePrimitiveViewportProjector ReadViewport(int index) => viewports[index];
        internal NativeBattlePilotActorMaterial ReadMaterial(int index) => earlyMaterials[index];
        internal ref readonly NativeBattlePilotActorExactDraw ReadExactDraw(int index) => ref CollectionsMarshal.AsSpan(exactRows)[index];

        internal void Clear()
        {
            Source = null;
            rows.Clear();
            earlyMaterials.Clear();
            exactRows.Clear();
            viewportInputs.Clear();
            viewports.Clear();
        }

        internal void Prepare(NativeBattlePreparedPresentation source, PixelBounds bounds, CancellationToken cancellation)
        {
            Clear();
            Source = source;
            if (!source.SceneMotion || source.Textures is not { PresentationTextures: not null, SceneCopies: null } || source.Primitives.LastDepthState is not { } depth ||
                source.Primitives.LastColorState is not { } color || !float.IsFinite(depth.BucketMix) || !float.IsFinite(depth.RemainingWeight))
            {
                return;
            }
            NativeBattlePreparedPrimitiveFrame frame = source.Primitives;
            VertexWeight = (float)((depth.RemainingWeight < 0.99999999 ? depth.RemainingWeight : (double)depth.RemainingWeight - NativeBattlePrimitiveDepthState.DepthBias) / 65536);
            BucketMix = depth.BucketMix;
            float bucketStep = Math.Max((float)(0.9985 / (2 * NativeBattlePrimitiveOrdering.BattleTableLength)), 1f / 65536);
            NativeBattleLogicalCommandView view = default;
            Span<NativeBattlePrimitiveDepthVertex> projected = stackalloc NativeBattlePrimitiveDepthVertex[4];
            int first = 0;
            while (first < frame.LastCommands.Length && frame.LastCommands.ReadPass(first) == 0)
            {
                if ((first & 255) == 0 && cancellation.IsCancellationRequested)
                {
                    Clear();
                    return;
                }
                first++;
            }
            int end = first + Math.Min(frame.LastCommands.Length - first, NativeBattlePilotInterval.MaximumTrackedRows);
            for (int index = first; index < end && rows.Count < NativeBattlePilotInterval.MaximumCachedPolygons; index++)
            {
                if ((index & 255) == 0 && cancellation.IsCancellationRequested)
                {
                    Clear();
                    return;
                }
                if (frame.LastCommands.ReadPass(index) is not (1 or 2))
                {
                    continue;
                }
                NativeBattleLogicalResolvedCommand item = frame.LastCommands.ReadValue(index);
                item.Command.Resolve(ref view);
                byte opcode = view.Opcode;
                bool semi = (opcode & 2) != 0;
                NativeBattlePilotGeometryReference geometry = view.Pilot;
                if ((opcode & 0xE4) != 0x24 || item.Pass != (semi ? 2 : 1) || view.PresentationActorId is not string actor || view.ModelTextureOwner?.ActorId != actor ||
                    !geometry.TryGetPosedPolygonOwner(out _) || !geometry.Continuous || view.SceneCapture is not null || view.ScreenCoverage is not null || frame.ActorOpacity(actor) != 1)
                {
                    continue;
                }
                NativeBattlePrimitiveDrawMode mode = item.DrawMode;
                if (mode.TextureSelection is null || mode.SceneCaptureSample is not null || mode.SceneCopyPalette is not null || mode.SamplerUsesSpriteTileCache == true || mode.BlendMode is not (>= 0 and <= 3))
                {
                    continue;
                }
                bool quad = (opcode & 8) != 0;
                bool gouraud = (opcode & 16) != 0;
                int count = quad ? 4 : 3;
                int stride = gouraud ? 3 : 2;
                ReadOnlySpan<uint> words = view.WordSpan;
                ReadOnlySpan<int> depths = view.VertexPayloadSpan;
                if (words.Length != count * stride + (gouraud ? 0 : 1) || view.HasProjectedCoordinates && view.ProjectedCoordinateSpan.Length != count ||
                    view.OrderingBucket is not int bucket || (uint)bucket >= NativeBattlePrimitiveOrdering.BattleTableLength || depths.Length is not (0 or 4) ||
                    !depths.IsEmpty && depths[0] != 0 && frame.LastDescriptorPerspective is null || !TryAddViewport(mode, view.Flags20, bounds, out byte viewport))
                {
                    continue;
                }
                int blend = mode.BlendMode.Value;
                bool raw = (opcode & 1) != 0;
                uint a = PackColor(color.Textured(words[0], semi, blend, raw));
                uint b = gouraud ? PackColor(color.Textured(words[stride], semi, blend, raw)) : a;
                uint c = gouraud ? PackColor(color.Textured(words[stride * 2], semi, blend, raw)) : a;
                uint d = quad && gouraud ? PackColor(color.Textured(words[stride * 3], semi, blend, raw)) : a;
                ulong uvs = (ushort)words[2] | ((ulong)(ushort)words[2 + stride] << 16) | ((ulong)(ushort)words[2 + stride * 2] << 32);
                if (quad)
                {
                    uvs |= (ulong)(ushort)words[2 + stride * 3] << 48;
                }
                bool lit = view.TextureSourceOwner?.StartsWith("battle/a0stg", StringComparison.OrdinalIgnoreCase) == true || geometry.Identity.Bank is 0x502D40 or 0x507BF0;
                Vector3 origin = default;
                Vector3 normal = default;
                if (lit)
                {
                    origin = geometry.Corner(0);
                    normal = Vector3.Cross(geometry.Corner(1) - origin, geometry.Corner(2) - origin);
                }
                bool perspective = !depths.IsEmpty && depths[0] != 0 && frame.LastDescriptorPerspective == true;
                rows.Add(new(index, geometry, actor, mode, uvs, a, b, c, d, bucket * bucketStep, origin, normal, view.Flags20, item.Pass, opcode, viewport, perspective, lit));
                NativeBattlePcTextureWindowPixels? pixels = null;
                if (view.TextureSourceOwner is null && mode.SampledStagePixels is null && mode.TexturePage is not null && mode.TextureWindowBits is not null &&
                    mode.TexturePixelSnapshot is int snapshot && frame.LastTextureSnapshots is { } snapshots && (uint)snapshot < (uint)snapshots.Length && snapshots[snapshot].SceneCopies is null)
                {
                    pixels = snapshots[snapshot];
                }
                earlyMaterials.Add(new(pixels, (ushort)(words[2] >> 16), frame.PetrifiedEnemyActors?.Contains(actor) == true));
                // Exact endpoint draws retain the authored screen coordinates and proxy depth interpolation inputs.
                depth.Project461220(bucket, perspective, view.Flags20, depths, projected);
                ReadOnlySpan<BattleSceneScreenPoint> points = view.ProjectedCoordinateSpan;
                var pa = ReadExactCorner(words, points, projected, stride, 0);
                var pb = ReadExactCorner(words, points, projected, stride, 1);
                var pc = ReadExactCorner(words, points, projected, stride, 2);
                var pd = quad ? ReadExactCorner(words, points, projected, stride, 3) : default;
                bool affine = pa.Depth.ReciprocalW == 1 && pb.Depth.ReciprocalW == 1 && pc.Depth.ReciprocalW == 1 && (!quad || pd.Depth.ReciprocalW == 1);
                exactRows.Add(new(pa, pb, pc, pd, affine));
            }
            if (cancellation.IsCancellationRequested)
            {
                Clear();
            }
        }

        private static NativeBattlePilotActorExactCorner ReadExactCorner(ReadOnlySpan<uint> words, ReadOnlySpan<BattleSceneScreenPoint> points, ReadOnlySpan<NativeBattlePrimitiveDepthVertex> projected, int stride, int index)
        {
            uint coordinate = words[1 + stride * index];
            BattleSceneScreenPoint point = points.IsEmpty ? new(unchecked((short)coordinate), unchecked((short)(coordinate >> 16))) : points[index];
            return new(point, projected[index]);
        }

        private bool TryAddViewport(NativeBattlePrimitiveDrawMode mode, ushort flags, PixelBounds bounds, out byte viewport)
        {
            var input = (mode.NormalViewport, mode.ViewportInputs, (flags & 1) != 0);
            int index = viewportInputs.IndexOf(input);
            if (index < 0)
            {
                index = viewportInputs.Count;
                if (index > byte.MaxValue || (mode.NormalViewport is null) != (mode.ViewportInputs is null) || mode.ViewportInputs is { Width: <= 0 } or { Height: <= 0 })
                {
                    viewport = 0;
                    return false;
                }
                viewportInputs.Add(input);
                viewports.Add(new(bounds, flags, mode));
            }
            viewport = (byte)index;
            return true;
        }

        private static uint PackColor(NativeBattlePrimitiveColor color) => (byte)color.Rgb.X | ((uint)(byte)color.Rgb.Y << 8) | ((uint)(byte)color.Rgb.Z << 16) | ((uint)color.Alpha << 24);
    }

    private NativeBattlePilotActorDrawPlan? actorDrawPlan;
    private NativeBattlePilotActorDrawPlan? unusedActorDrawPlan;
    private Task<NativeBattlePilotActorDrawPlan>? pendingActorDrawPlan;
    private NativeBattlePreparedPresentation? pendingActorDrawSource;
    private CancellationTokenSource? actorDrawCancellation;

    private void ClearPilotActorDraws()
    {
        actorDrawPlan?.Clear();
        pendingActorDrawSource = null;
        actorDrawCancellation?.Cancel();
        if (pendingActorDrawPlan is { IsCompletedSuccessfully: true } completed)
        {
            completed.Result.Clear();
        }
    }

    private NativeBattlePilotActorDrawPlan? PreparePilotActorDraws(NativeBattlePilotInterval? interval, NativeBattlePilotTextureMaterial[]? materials, bool exact)
    {
        if ((!exact && materials is null) || interval is null || TriangleRenderer is null || PilotDiagnosticsEnabled || !interval.Earlier.SceneMotion)
        {
            return null;
        }
        // Start next-endpoint work after the first interior submission has filled the ordered material slots.
        if (pendingActorDrawPlan is { IsCompleted: true } completed && !ReferenceEquals(pendingActorDrawSource, interval.Later))
        {
            if (completed.IsCompletedSuccessfully)
            {
                NativeBattlePilotActorDrawPlan ready = completed.Result;
                if (ReferenceEquals(pendingActorDrawSource, interval.Earlier) && ReferenceEquals(ready.Source, interval.Earlier))
                {
                    unusedActorDrawPlan = actorDrawPlan;
                    actorDrawPlan = ready;
                }
                else
                {
                    unusedActorDrawPlan = ready;
                }
            }
            else
            {
                _ = completed.Exception;
            }
            pendingActorDrawPlan = null;
            pendingActorDrawSource = null;
            actorDrawCancellation?.Dispose();
            actorDrawCancellation = null;
        }
        if (!exact && pendingActorDrawPlan is null && interval.HasPreparedPolygonRows)
        {
            NativeBattlePilotActorDrawPlan work = unusedActorDrawPlan ?? new();
            unusedActorDrawPlan = null;
            NativeBattlePreparedPresentation later = interval.Later;
            PixelBounds bounds = ProjectionBounds;
            actorDrawCancellation = new();
            CancellationToken cancellation = actorDrawCancellation.Token;
            pendingActorDrawSource = later;
            pendingActorDrawPlan = Task.Run(() =>
            {
                work.Prepare(later, bounds, cancellation);
                return work;
            });
        }
        return ReferenceEquals(actorDrawPlan?.Source, interval.Earlier) ? actorDrawPlan : null;
    }

    private bool SubmitFirstPilotActorDraw(NativeBattlePilotActorDrawPlan plan, int rowIndex, in NativeBattlePilotActorDraw row, NativeBattlePilotInterval interval, NativeBattlePilotTextureMaterial[] materials, NativeBattlePilotActorMaterials actorMaterials, INativeBattleViewportRenderer? viewport, BattleCamera? overlayCamera, ref NativeBattleSamplerState samplerState)
    {
        NativeBattleSamplerState selectedSampler = samplerState;
        if (TextureFiltering)
        {
            selectedSampler.ApplyDraw(row.Pass, row.Opcode, row.Mode);
        }
        if (!TryReadPreparedActorMaterial(row, plan.ReadMaterial(rowIndex), actorMaterials, selectedSampler.PassLinear, !row.Perspective, out NativeBattlePilotTextureMaterial material))
        {
            return false;
        }
        int polygon = interval.GetPolygonRow(row.SourceIndex);
        if ((uint)polygon >= (uint)materials.Length)
        {
            return false;
        }
        NativeBattlePilotTextureMaterial previous = materials[polygon];
        materials[polygon] = material;
        if (SubmitPilotActorDraw(plan, row, interval, materials, viewport, overlayCamera, ref samplerState))
        {
            return true;
        }
        materials[polygon] = previous;
        return false;
    }

    private bool SubmitExactPilotActorDraw(NativeBattlePilotActorDrawPlan plan, int rowIndex, in NativeBattlePilotActorDraw row, NativeBattlePilotActorMaterials actorMaterials, INativeBattleViewportRenderer? viewport, BattleCamera? overlayCamera, ref NativeBattleSamplerState samplerState)
    {
        ref readonly NativeBattlePilotActorExactDraw exact = ref plan.ReadExactDraw(rowIndex);
        NativeBattleSamplerState selectedSampler = samplerState;
        if (TextureFiltering)
        {
            selectedSampler.ApplyDraw(row.Pass, row.Opcode, row.Mode);
        }
        if (!TryReadPreparedActorMaterial(row, plan.ReadMaterial(rowIndex), actorMaterials, selectedSampler.PassLinear, exact.Affine, out NativeBattlePilotTextureMaterial material))
        {
            return false;
        }
        NativeBattlePrimitiveViewportProjector projector = plan.ReadViewport(row.Viewport);
        int blend = row.Pass == 2 ? row.Mode.BlendMode!.Value : -1;
        bool quad = (row.Opcode & 8) != 0;
        TriangleVertex a = SelectExactActorDrawVertex(row, exact.A, row.ColorA, 0, projector, material.Sampling);
        TriangleVertex b = SelectExactActorDrawVertex(row, exact.B, row.ColorB, 1, projector, material.Sampling);
        TriangleVertex c = SelectExactActorDrawVertex(row, exact.C, row.ColorC, 2, projector, material.Sampling);
        TriangleVertex d = quad ? SelectExactActorDrawVertex(row, exact.D, row.ColorD, 3, projector, material.Sampling) : default;
        if (material.Sampling.CoveredModelCrop && !HasPositiveModelCropWeights(a.ReciprocalW, b.ReciprocalW, c.ReciprocalW, quad ? d.ReciprocalW : 1))
        {
            return false;
        }
        samplerState = selectedSampler;
        if (viewport is not null)
        {
            viewport.UseFullViewport = false;
        }
        TriangleMaterial triangle = NativePrimitiveMaterial(material.Image, blend, row.Pass, true, material.Sampling.Sampler) with { NativeAlternatePaletteShift = material.Sampling.DevicePaletteShift, ColorGrade = GetActorDrawGrade(row, blend, overlayCamera) };
        SubmitActorDrawTriangle(row.Actor, a, b, c, triangle);
        if (quad)
        {
            SubmitActorDrawTriangle(row.Actor, b, d, c, triangle);
        }
        return true;
    }

    private static bool TryReadPreparedActorMaterial(in NativeBattlePilotActorDraw row, in NativeBattlePilotActorMaterial expected, NativeBattlePilotActorMaterials actorMaterials, bool? passLinear, bool affine, out NativeBattlePilotTextureMaterial material)
    {
        if (expected.Pixels is { } pixels && actorMaterials.FindActorBank(row.Actor) is { } bank)
        {
            ref readonly NativeBattlePilotActorMaterials.Entry entry = ref CollectionsMarshal.GetValueRefOrNullRef(bank.Materials, row.Geometry.Identity);
            if (!Unsafe.IsNullRef(in entry))
            {
                ref readonly NativeBattlePilotActorMaterials.Inputs inputs = ref entry.Inputs;
                if (inputs.Opcode == row.Opcode && inputs.PassLinear == passLinear && inputs.Affine == affine && inputs.Petrified == expected.Petrified &&
                    inputs.Uvs == row.Uvs && inputs.Clut == expected.Clut && inputs.WindowBits == row.Mode.TextureWindowBits && inputs.Page == row.Mode.TexturePage &&
                    inputs.Window == row.Mode.TextureSelection && inputs.Pixels == pixels)
                {
                    material = entry.Material;
                    return true;
                }
            }
        }
        material = default;
        return false;
    }

    private bool SubmitPilotActorDraw(NativeBattlePilotActorDrawPlan plan, in NativeBattlePilotActorDraw row, NativeBattlePilotInterval interval, NativeBattlePilotTextureMaterial[] materials, INativeBattleViewportRenderer? viewport, BattleCamera? overlayCamera, ref NativeBattleSamplerState samplerState)
    {
        int polygon = interval.ReadPolygonRow(row.SourceIndex);
        if ((uint)polygon >= (uint)materials.Length || materials[polygon] is not { Image: { } image } material)
        {
            return false;
        }
        NativeBattlePilotPolygonSampling binding = interval.PrepareCorners(row.Geometry, pilotAlpha, polygon);
        if (binding.Surface <= 0)
        {
            return false;
        }
        NativeBattlePilotProjectedVertices buffer = pilotProjectedVertices ??= new();
        ReadOnlySpan<Vector3> world = buffer.Prepare(interval, binding.Surface, pilotAlpha, pilotProjector).Span;
        if (world.IsEmpty)
        {
            return false;
        }
        NativeBattlePrimitiveViewportProjector projector = plan.ReadViewport(row.Viewport);
        int blend = row.Pass == 2 ? row.Mode.BlendMode!.Value : -1;
        bool quad = (row.Opcode & 8) != 0;
        TriangleVertex a = SampleActorDrawCorner(row, binding.Selectors, row.ColorA, world, 0, projector, material.Sampling, plan.VertexWeight, plan.BucketMix);
        TriangleVertex b = SampleActorDrawCorner(row, binding.Selectors, row.ColorB, world, 1, projector, material.Sampling, plan.VertexWeight, plan.BucketMix);
        TriangleVertex c = SampleActorDrawCorner(row, binding.Selectors, row.ColorC, world, 2, projector, material.Sampling, plan.VertexWeight, plan.BucketMix);
        TriangleVertex d = quad ? SampleActorDrawCorner(row, binding.Selectors, row.ColorD, world, 3, projector, material.Sampling, plan.VertexWeight, plan.BucketMix) : default;
        if (material.Sampling.CoveredModelCrop && !HasPositiveModelCropWeights(a.ReciprocalW, b.ReciprocalW, c.ReciprocalW, quad ? d.ReciprocalW : 1))
        {
            return false;
        }
        if (TextureFiltering)
        {
            samplerState.ApplyDraw(row.Pass, row.Opcode, row.Mode);
        }
        if (viewport is not null)
        {
            viewport.UseFullViewport = false;
        }
        SceneColorGrade grade = GetActorDrawGrade(row, blend, overlayCamera);
        TriangleMaterial triangle = NativePrimitiveMaterial(image, blend, row.Pass, true, material.Sampling.Sampler) with { NativeAlternatePaletteShift = material.Sampling.DevicePaletteShift, ColorGrade = grade };
        SubmitActorDrawTriangle(row.Actor, a, b, c, triangle);
        if (quad)
        {
            SubmitActorDrawTriangle(row.Actor, b, d, c, triangle);
        }
        return true;
    }

    private SceneColorGrade GetActorDrawGrade(in NativeBattlePilotActorDraw row, int blend, BattleCamera? overlayCamera)
    {
        if (!ColorGrade.Enabled || !row.CanLight || blend is 1 or 3)
        {
            return default;
        }
        SceneColorGrade grade = ColorGrade with { LinearTint = null };
        if (!row.Geometry.ScreenSpace && overlayCamera is { } camera)
        {
            Vector3 normal = row.LightNormal;
            Vector3 nativeEye = camera.Eye * new Vector3(100, -100, -100);
            if (Vector3.Dot(normal, nativeEye - row.LightOrigin) < 0)
            {
                normal = -normal;
            }
            SceneDirectionalLighting sun = SceneSun with { Strength = SceneSun.Strength * FighterSunShare };
            float multiplier = sun.Multiplier(normal);
            if (multiplier != 1)
            {
                grade = grade with { LinearTint = Vector3.One * multiplier };
            }
        }
        return grade;
    }

    private static TriangleVertex SampleActorDrawCorner(in NativeBattlePilotActorDraw row, ulong selectors, uint color, ReadOnlySpan<Vector3> world, int corner, in NativeBattlePrimitiveViewportProjector viewport, in NativeTextureSampling texture, float vertexWeight, float bucketMix)
    {
        Vector3 projected = world[(ushort)(selectors >> (corner * 16))];
        float coordinates = (row.Flags & 1) != 0 ? 0.125f : 1;
        Vector2 position = viewport.Project(projected.X * coordinates, projected.Y * coordinates);
        float z = (projected.Z + 0f) / 1f * 1f;
        float depth = row.Perspective ? (row.Flags & 4) != 0 ? z * NativeBattlePrimitiveDepthState.VertexDepthScale + NativeBattlePrimitiveDepthState.DepthBias : vertexWeight * z + bucketMix * row.BucketDepth + NativeBattlePrimitiveDepthState.DepthBias : row.BucketDepth + NativeBattlePrimitiveDepthState.DepthBias;
        var window = row.Mode.TextureSelection!;
        ushort uv = (ushort)(row.Uvs >> (corner * 16));
        Vector2 textureUv = new((byte)uv * window.ScaleU, (byte)(uv >> 8) * window.ScaleV);
        Vector4 diffuse = new Vector4((byte)color, (byte)(color >> 8), (byte)(color >> 16), (byte)(color >> 24)) / 255f;
        return new(position, depth, row.Perspective ? 1 / z : 1, textureUv * texture.Scale + texture.Offset, diffuse);
    }

    private static TriangleVertex SelectExactActorDrawVertex(in NativeBattlePilotActorDraw row, in NativeBattlePilotActorExactCorner vertex, uint color, int corner, in NativeBattlePrimitiveViewportProjector viewport, in NativeTextureSampling texture)
    {
        Vector2 position = viewport.Project(vertex.Position.X, vertex.Position.Y);
        var window = row.Mode.TextureSelection!;
        ushort uv = (ushort)(row.Uvs >> (corner * 16));
        Vector2 textureUv = new((byte)uv * window.ScaleU, (byte)(uv >> 8) * window.ScaleV);
        Vector4 diffuse = new Vector4((byte)color, (byte)(color >> 8), (byte)(color >> 16), (byte)(color >> 24)) / 255f;
        return new(position, vertex.Depth.Depth, vertex.Depth.ReciprocalW, textureUv * texture.Scale + texture.Offset, diffuse);
    }

    private void SubmitActorDrawTriangle(string actor, in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial triangle)
    {
        float area = (b.Position.X - a.Position.X) * (c.Position.Y - a.Position.Y) - (b.Position.Y - a.Position.Y) * (c.Position.X - a.Position.X);
        if (!float.IsFinite(area) || area == 0)
        {
            return;
        }
        DrawnTriangles++;
        if (area < 0)
        {
            TriangleRenderer!.Draw(a, c, b, triangle);
        }
        else
        {
            TriangleRenderer!.Draw(a, b, c, triangle);
        }
        Vector2 minimum = Vector2.Min(a.Position, Vector2.Min(b.Position, c.Position));
        Vector2 maximum = Vector2.Max(a.Position, Vector2.Max(b.Position, c.Position));
        ExpandActorBounds(actor, new(minimum.X, minimum.Y, maximum.X, maximum.Y));
    }
}
