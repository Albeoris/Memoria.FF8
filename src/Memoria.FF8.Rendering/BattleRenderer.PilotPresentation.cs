using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public readonly record struct NativeBattlePilotSubmission(long SourceCallback, long NextSourceCallback, long Generation, ushort? Effect, float Alpha, ulong WorldSignature, ulong ProjectedSignature, ulong MaterialSignature, int Corners, int ContinuousCorners, int CoveredContinuousCorners, int DiscreteCorners, string? FallbackReason, int FallbackCount);

public sealed partial class BattleRenderer
{
    private NativeBattlePilotSubmission pilotSubmission;
    public bool PilotDiagnosticsEnabled { get; set; }
    public NativeBattlePilotSubmission PilotSubmission => pilotSubmission;

    public void ObservePilotSource(NativeBattlePreparedPresentation frame, NativeBattlePreparedPresentation? next, float alpha, bool compatibleRequested = false)
    {
        if (PilotDiagnosticsEnabled)
        {
            pilotSubmission = pilotSubmission with { SourceCallback = frame.Callback, NextSourceCallback = next?.Callback ?? frame.Callback, Generation = frame.PilotGeneration, Effect = frame.PilotEffect, Alpha = next is null ? 0 : alpha, FallbackReason = compatibleRequested ? LastPilotFallbackReason : null, FallbackCount = compatibleRequested ? LastPilotFallbackCount : 0 };
        }
    }

    private void BeginPilotSubmission()
    {
        if (PilotDiagnosticsEnabled)
        {
            pilotSubmission = pilotSubmission with { WorldSignature = 14695981039346656037UL, ProjectedSignature = 14695981039346656037UL, MaterialSignature = 14695981039346656037UL, Corners = 0, ContinuousCorners = 0, CoveredContinuousCorners = 0, DiscreteCorners = 0 };
        }
    }

    private void ObservePilotSubmittedTriangle(in NativeBattleLogicalCommandView command, NativeBattlePrimitiveDrawMode drawMode, byte pass, PrimitiveVertex a, PrimitiveVertex b, PrimitiveVertex c, int cornerA, int cornerB, int cornerC)
    {
        if (command.Pilot is not { IsEmpty: false } geometry || !NativeBattleSmoothPresentation.Supports(geometry.Identity.Effect))
        {
            return;
        }
        ulong material = PilotHash(pilotSubmission.MaterialSignature, command.Opcode);
        material = PilotHash(material, pass);
        material = PilotHash(material, drawMode.TexturePage ?? 0);
        material = PilotHash(material, drawMode.TextureWindowBits ?? 0);
        if ((command.Opcode & 4) != 0)
        {
            material = PilotHash(material, command.WordSpan[2] >> 16);
        }
        pilotSubmission = pilotSubmission with { MaterialSignature = material };
        ObservePilotSubmittedCorner(command, cornerA, new(a.X, a.Y), new(a.Z, a.ReciprocalW), a.Uv, a.Color, a.Alpha);
        ObservePilotSubmittedCorner(command, cornerB, new(b.X, b.Y), new(b.Z, b.ReciprocalW), b.Uv, b.Color, b.Alpha);
        ObservePilotSubmittedCorner(command, cornerC, new(c.X, c.Y), new(c.Z, c.ReciprocalW), c.Uv, c.Color, c.Alpha);
    }

    private void ObservePilotSubmittedCorner(in NativeBattleLogicalCommandView command, int corner, Vector2 position, NativeBattlePrimitiveDepthVertex depth, Vector2 uv, Vector3 color, float alpha)
    {
        if (!PilotDiagnosticsEnabled || command.Pilot is not { IsEmpty: false } geometry || !NativeBattleSmoothPresentation.Supports(geometry.Identity.Effect))
        {
            return;
        }
        Vector3 world = geometry.Corner(corner);
        bool covered = false;
        if (activePilotInterval is { } interval && geometry.Continuous && interval.TryGetLaterGeometry(geometry.Identity, out NativeBattlePilotGeometryReference next) && next.Continuous && geometry.CornerCount == next.CornerCount)
        {
            world = NativeBattlePilotVisualGeometry.SampleCorner(geometry, next, corner, pilotAlpha);
            covered = true;
        }
        ulong worldHash = PilotHash(pilotSubmission.WorldSignature, geometry.Identity.Bank);
        if (geometry.Identity.ModelOwner is { } modelOwner)
        {
            (uint domain, string identity) = modelOwner switch
            {
                BattlePartyActorModel owner => (1u, owner.Actor.ActorId),
                BattleEnemyActorModel owner => (2u, owner.Actor.ActorId),
                BattleForeignPartyModel owner => (3u, owner.Presentation.Key),
                BattleForeignEnemyModel owner => (4u, owner.Presentation.Key),
                _ => throw new InvalidDataException("The visual identity has an unsupported model owner.")
            };
            worldHash = PilotHash(worldHash, (ulong)domain);
            foreach (char value in identity)
            {
                worldHash = PilotHash(worldHash, (ulong)value);
            }
        }
        else
        {
            worldHash = PilotHash(worldHash, unchecked((uint)geometry.Identity.Slot));
        }
        worldHash = PilotHash(worldHash, unchecked((ulong)geometry.Identity.Generation));
        worldHash = PilotHash(worldHash, unchecked((uint)geometry.Identity.Primitive));
        worldHash = PilotHash(worldHash, (uint)corner);
        worldHash = PilotHash(PilotHash(PilotHash(worldHash, world.X), world.Y), world.Z);
        ulong projected = PilotHash(PilotHash(PilotHash(PilotHash(pilotSubmission.ProjectedSignature, position.X), position.Y), depth.Depth), depth.ReciprocalW);
        ulong material = PilotHash(PilotHash(PilotHash(PilotHash(PilotHash(PilotHash(pilotSubmission.MaterialSignature, uv.X), uv.Y), color.X), color.Y), color.Z), alpha);
        pilotSubmission = pilotSubmission with { WorldSignature = worldHash, ProjectedSignature = projected, MaterialSignature = material, Corners = pilotSubmission.Corners + 1, ContinuousCorners = pilotSubmission.ContinuousCorners + (geometry.Continuous ? 1 : 0), CoveredContinuousCorners = pilotSubmission.CoveredContinuousCorners + (covered ? 1 : 0), DiscreteCorners = pilotSubmission.DiscreteCorners + (geometry.Continuous ? 0 : 1) };
    }

    private static ulong PilotHash(ulong hash, float value) => PilotHash(hash, BitConverter.SingleToUInt32Bits(value));
    private static ulong PilotHash(ulong hash, ulong value) => unchecked((hash ^ value) * 1099511628211UL);

    private readonly record struct NativeBattlePilotTextureMaterial(PixelImage? Image, NativeTextureSampling Sampling);

    private readonly record struct NativeBattlePilotPrimitiveStorage(Dictionary<NativeBattlePilotVisualIdentity, NativeBattlePilotGeometryReference>? Geometry, NativeBattlePilotCornerSampler[]? Samplers, NativeBattlePilotTextureMaterial[]? Materials, NativeBattlePilotGeometryRanges? GeometryRanges);

    private static int GrowPilotStorage(int capacity, int required, int maximum)
    {
        int next = Math.Max(required, capacity + capacity / 4);
        return Math.Min(maximum, (next + 255) & ~255);
    }

    private sealed class NativeBattlePilotInterval(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later, string? fallbackReason, int fallbackCount, int earlierMissing, int laterMissing)
    {
        internal const int MaximumCachedCommands = 16384;
        private Dictionary<NativeBattlePilotVisualIdentity, NativeBattlePilotGeometryReference>? geometry;
        private NativeBattlePilotGeometryRanges? geometryRanges;
        private NativeBattlePilotCornerSampler[] polygonSamplers = [];
        private NativeBattlePilotTextureMaterial[] polygonMaterials = [];
        private IReadOnlyList<NativeBattleTextureReplacement>? materialReplacements;
        private NativeBattlePrimitiveCapabilities? materialCapabilities;
        private INativeBattleEffectTextureSource? materialSource;
        private long materialGeneration;
        private bool materialFiltering;
        private bool materialDevicePalette;
        private bool materialsPrepared;
        private bool geometryPrepared;
        private NativeBattlePilotStageCommands? stage;
        private bool stagePrepared;
        private int? firstVisibleRow;
        internal NativeBattlePilotStageCommands? SampledStage { get; private set; }
        internal NativeBattlePreparedPresentation Earlier { get; } = earlier;
        internal NativeBattlePreparedPresentation Later { get; } = later;
        internal string? FallbackReason { get; } = fallbackReason;
        internal int FallbackCount { get; } = fallbackCount;
        internal int EarlierMissing { get; } = earlierMissing;
        internal int LaterMissing { get; } = laterMissing;

        internal (int FirstSourceIndex, int AvailableOverflowRows) PrepareVisibleRows()
        {
            NativeBattleResolvedCommandList commands = Earlier.Primitives.LastCommands;
            if (commands.Length <= MaximumCachedCommands)
            {
                return default;
            }
            if (firstVisibleRow is int prepared)
            {
                // The verified pass-zero prefix never uses polygon cache slots.
                // Keep the original slots untouched and fill spare slots only on retained presentations.
                return (prepared, Math.Min(prepared, commands.Length - MaximumCachedCommands));
            }
            int first = 0;
            while (first < MaximumCachedCommands && commands[first].Pass == 0)
            {
                first++;
            }
            firstVisibleRow = first;
            return (first, 0);
        }

        internal void SampleStage(float alpha, NativeBattleCameraProjection projection, NativeBattlePilotProjector projector)
        {
            SampledStage = null;
            if (Earlier.PilotStageGroups.IsDefaultOrEmpty)
            {
                return;
            }
            stage ??= new();
            if (!stagePrepared)
            {
                stage.Prepare(Earlier, Later);
                stagePrepared = true;
            }
            if (stage.Sample(Earlier, Later, alpha, projection, projector))
            {
                SampledStage = stage;
            }
        }

        internal void PrepareLaterGeometry()
        {
            if (geometryPrepared)
            {
                return;
            }
            Dictionary<NativeBattlePilotVisualIdentity, NativeBattlePilotGeometryReference> indexed = geometry ??= [];
            NativeBattlePilotGeometryRanges ranged = geometryRanges ??= new();
            try
            {
                if (ranged.TryPrepare(Later.Primitives.LastCommands, indexed))
                {
                    geometryPrepared = true;
                    return;
                }
                ranged.Clear();
                indexed.Clear();
                HashSet<NativeBattlePilotModelPose> poses = [];
                foreach (ref readonly NativeBattleLogicalResolvedCommand resolved in Later.Primitives.LastCommands)
                {
                    if (resolved.Command.Pilot is { IsEmpty: false } pilot)
                    {
                        if (pilot.ModelPose is { } pose && poses.Add(pose))
                        {
                            foreach (NativeBattlePilotGeometryReference surface in pose.Geometry())
                            {
                                indexed[surface.Identity] = surface;
                            }
                        }
                        indexed[pilot.Identity] = pilot;
                    }
                }
                geometryPrepared = true;
            }
            catch
            {
                ranged.Clear();
                indexed.Clear();
                throw;
            }
        }

        internal void ReuseLaterGeometryCapacity(NativeBattlePilotInterval retired)
        {
            ReusePrimitiveStorage(retired.ReleasePrimitiveStorage());
            stage = retired.stage;
            retired.stage = null;
            retired.SampledStage = null;
        }

        internal void ReusePrimitiveStorage(NativeBattlePilotPrimitiveStorage storage)
        {
            geometry = storage.Geometry;
            geometryRanges = storage.GeometryRanges;
            polygonSamplers = storage.Samplers ?? [];
            polygonMaterials = storage.Materials ?? [];
        }

        internal NativeBattlePilotPrimitiveStorage ReleasePrimitiveStorage()
        {
            geometry?.Clear();
            geometryRanges?.Clear();
            Array.Clear(polygonSamplers);
            ClearMaterials();
            NativeBattlePilotPrimitiveStorage retired = new(geometry, polygonSamplers, polygonMaterials, geometryRanges);
            geometry = null;
            geometryRanges = null;
            geometryPrepared = false;
            polygonSamplers = [];
            polygonMaterials = [];
            return retired;
        }

        internal void ClearMaterials()
        {
            Array.Clear(polygonMaterials);
            materialsPrepared = false;
            materialReplacements = null;
            materialSource = null;
        }

        internal NativeBattlePilotTextureMaterial[]? PrepareMaterials(NativeBattlePrimitiveCapabilities? capabilities, IReadOnlyList<NativeBattleTextureReplacement>? replacements, INativeBattleEffectTextureSource? source, bool sameModels, bool filtering, bool devicePalette, bool diagnostics)
        {
            if (Earlier.Textures?.SceneCopies is not null || source is not (null or NativeBattleEffectTextureSource) || diagnostics)
            {
                if (materialsPrepared)
                {
                    ClearMaterials();
                }
                return null;
            }
            long generation = source?.Generation ?? 0;
            if (!materialsPrepared || !sameModels || !ReferenceEquals(materialReplacements, replacements) || materialCapabilities != capabilities || !ReferenceEquals(materialSource, source) || materialGeneration != generation || materialFiltering != filtering || materialDevicePalette != devicePalette)
            {
                // Every interior phase reads the same earlier texture publication, ordered words and UVs.
                // Resource generation and filtering still determine which image and sampler those words select.
                Array.Clear(polygonMaterials);
                materialReplacements = replacements;
                materialCapabilities = capabilities;
                materialSource = source;
                materialGeneration = generation;
                materialFiltering = filtering;
                materialDevicePalette = devicePalette;
                materialsPrepared = true;
            }
            int capacity = Math.Min(MaximumCachedCommands, Earlier.Primitives.LastCommands.Length);
            if (capacity > polygonMaterials.Length)
            {
                Array.Resize(ref polygonMaterials, GrowPilotStorage(polygonMaterials.Length, capacity, MaximumCachedCommands));
            }
            return polygonMaterials;
        }

        internal bool TryGetLaterGeometry(NativeBattlePilotVisualIdentity identity, out NativeBattlePilotGeometryReference pilot)
        {
            return geometryRanges is { } ranged && ranged.TryGet(identity, out pilot) || geometry!.TryGetValue(identity, out pilot);
        }

        internal NativeBattlePilotCornerSampler PrepareCorners(NativeBattlePilotGeometryReference earlierGeometry, float alpha, int commandIndex)
        {
            // Both caches use the original ordered row or a spare pass-zero prefix slot.
            // Every interior phase reads the same earlier command and the same later geometry.
            if (commandIndex >= 0 && commandIndex < MaximumCachedCommands)
            {
                if (commandIndex >= polygonSamplers.Length)
                {
                    int capacity = GrowPilotStorage(polygonSamplers.Length, Math.Min(MaximumCachedCommands, Earlier.Primitives.LastCommands.Length), MaximumCachedCommands);
                    Array.Resize(ref polygonSamplers, capacity);
                }
                ref NativeBattlePilotCornerSampler cached = ref polygonSamplers[commandIndex];
                if (!cached.IsPrepared)
                {
                    cached = SelectCorners(earlierGeometry, alpha);
                }
                return cached;
            }
            return SelectCorners(earlierGeometry, alpha);
        }

        private NativeBattlePilotCornerSampler SelectCorners(NativeBattlePilotGeometryReference earlierGeometry, float alpha)
        {
            return earlierGeometry.Continuous && TryGetLaterGeometry(earlierGeometry.Identity, out NativeBattlePilotGeometryReference laterGeometry) && laterGeometry.Continuous && earlierGeometry.CornerCount == laterGeometry.CornerCount
                ? NativeBattlePilotVisualGeometry.PrepareCornerSampling(earlierGeometry, laterGeometry, alpha)
                : NativeBattlePilotVisualGeometry.PrepareCornerSampling(earlierGeometry, earlierGeometry, 0);
        }
    }

    private NativeBattlePilotInterval? pilotInterval;
    private NativeBattlePilotInterval? activePilotInterval;
    private NativeBattlePilotPrimitiveStorage idlePilotStorage;
    private NativeBattlePilotProjector pilotProjector;
    private NativeBattlePilotProjectedVertices? pilotProjectedVertices;
    private float pilotAlpha;
    public string? LastPilotFallbackReason { get; private set; }
    public int LastPilotFallbackCount { get; private set; }

    public void ClearNativePilotInterval()
    {
        if (pilotInterval is { } retired && !ReferenceEquals(retired, activePilotInterval))
        {
            RetirePilotStorage(retired);
        }
        pilotInterval = null;
    }

    public bool CanSampleNativePilotInterval(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later)
    {
        NativeBattlePilotInterval? interval = pilotInterval;
        if (interval is null || !ReferenceEquals(interval.Earlier, earlier) || !ReferenceEquals(interval.Later, later))
        {
            NativeBattlePilotInterval replacement = PrepareNativePilotInterval(earlier, later, interval);
            if (interval is not null && !ReferenceEquals(interval, activePilotInterval))
            {
                replacement.ReuseLaterGeometryCapacity(interval);
            }
            else
            {
                replacement.ReusePrimitiveStorage(idlePilotStorage);
                idlePilotStorage = default;
            }
            pilotInterval = interval = replacement;
        }
        LastPilotFallbackCount = interval.FallbackCount;
        LastPilotFallbackReason = interval.FallbackReason;
        return interval.FallbackCount == 0;
    }

    private void RetirePilotStorage(NativeBattlePilotInterval interval)
    {
        NativeBattlePilotPrimitiveStorage storage = interval.ReleasePrimitiveStorage();
        const int maximumIdleGeometryCapacity = 32768;
        // An exact-presentation gap may precede the next sampled interval. Keep only empty scratch buffers.
        idlePilotStorage = storage.Geometry?.EnsureCapacity(0) > maximumIdleGeometryCapacity ? storage with { Geometry = null } : storage;
    }

    private static NativeBattlePilotInterval PrepareNativePilotInterval(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later, NativeBattlePilotInterval? previous)
    {
        string? fallbackReason = null;
        int earlierMissing = CountMissing(earlier.Primitives, previous);
        int laterMissing = ReferenceEquals(earlier.Primitives, later.Primitives) ? earlierMissing : CountMissing(later.Primitives, previous);
        int fallbackCount = earlierMissing + laterMissing;
        if (fallbackCount != 0)
        {
            fallbackReason = "The completed interval contains geometry without a world-space presentation contract.";
        }
        if (earlier.PilotCamera is { } earlierCamera && later.PilotCamera is { } laterCamera && !NativeBattlePilotVisualGeometry.CanSampleProjection(earlierCamera, laterCamera))
        {
            fallbackCount++;
            fallbackReason = "The completed interval contains a noninvertible native camera pose basis.";
        }
        else if ((earlier.PilotProjection is { View: not null } earlierProjection && !NativeBattlePilotVisualGeometry.CanCaptureWorld(earlierProjection))
            || (later.PilotProjection is { View: not null } laterProjection && !NativeBattlePilotVisualGeometry.CanCaptureWorld(laterProjection)))
        {
            fallbackCount++;
            fallbackReason = "The completed interval contains a noninvertible native camera view.";
        }
        if (earlier.StageResourceId != later.StageResourceId
            || earlier.StageTextureAnimationStartCallback != later.StageTextureAnimationStartCallback
            || earlier.PilotStageGroups.Length != later.PilotStageGroups.Length
            || earlier.PilotStageGroups.Where((group, index) => !group.CanSample(later.PilotStageGroups[index])).Any())
        {
            fallbackCount++;
            fallbackReason = "The completed interval changes its stage surfaces.";
        }
        return new(earlier, later, fallbackReason, fallbackCount, earlierMissing, laterMissing);

        static int CountMissing(NativeBattlePreparedPrimitiveFrame frame, NativeBattlePilotInterval? previous)
        {
            if (previous is not null)
            {
                if (ReferenceEquals(frame, previous.Later.Primitives))
                {
                    return previous.LaterMissing;
                }
                if (ReferenceEquals(frame, previous.Earlier.Primitives))
                {
                    return previous.EarlierMissing;
                }
            }
            int missing = 0;
            foreach (ref readonly NativeBattleLogicalResolvedCommand resolved in frame.LastCommands)
            {
                if (resolved.Pass == 0)
                {
                    continue;
                }
                NativeBattleLogicalCommandReference command = resolved.Command;
                byte opcode = command.Opcode;
                if (opcode is >= 0xE1 and <= 0xE6 or 0x02 or 0x80)
                {
                    continue;
                }
                bool polygon = (opcode & 0xE0) == 0x20;
                bool tile = (opcode & 0xFC) is 0x60 or 0x68;
                bool line = (opcode & 0xF8) is 0x40 or 0x50;
                int corners = line ? 2 : tile || (opcode & 8) != 0 ? 4 : 3;
                if ((polygon || tile || line) && command.Pilot is { IsEmpty: false } geometry && geometry.CornerCount == corners)
                {
                    continue;
                }
                bool screenFlash = command.ScreenCoverage is not null;
                if (!screenFlash)
                {
                    missing++;
                }
            }
            return missing;
        }
    }

    public byte[] RenderNativePilotPrimitiveFrame(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later, float alpha, BattleCamera? overlayCamera = null, NativeBattlePrimitiveCapabilities? capabilities = null, IReadOnlyList<NativeBattleTextureReplacement>? replacements = null, Func<int, int, bool, PixelImage>? uiTexture = null, INativeBattleEffectTextureSource? effectTextureSource = null)
    {
        return RenderNativePilotPrimitiveFrame(earlier, later, alpha, null, overlayCamera, capabilities, replacements, uiTexture, effectTextureSource);
    }

    internal byte[] RenderNativePilotPrimitiveFrame(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later, float alpha, NativeBattleCameraProjection? sampledProjection, BattleCamera? overlayCamera = null, NativeBattlePrimitiveCapabilities? capabilities = null, IReadOnlyList<NativeBattleTextureReplacement>? replacements = null, Func<int, int, bool, PixelImage>? uiTexture = null, INativeBattleEffectTextureSource? effectTextureSource = null)
    {
        if (!earlier.CanInterpolateMotion || !later.CanInterpolateMotion || earlier.SceneMotion != later.SceneMotion || earlier.PilotEffect != later.PilotEffect || earlier.PilotGeneration != later.PilotGeneration || later.Callback != earlier.Callback + 1 || !float.IsFinite(alpha))
        {
            throw new ArgumentException("Compatible battle motion requires consecutive endpoints from the same supported presentation.");
        }
        pilotAlpha = Math.Clamp(alpha, 0, 1);
        if (!CanSampleNativePilotInterval(earlier, later))
        {
            NativeBattlePreparedPresentation endpoint = pilotAlpha == 1 ? later : earlier;
            return RenderNativePrimitiveFrame(endpoint.Primitives, endpoint.Textures, overlayCamera, capabilities, endpoint.TextureWindows, replacements, endpoint.UiFrame, uiTexture, effectTextureSource);
        }
        if (pilotAlpha is 0 or 1)
        {
            NativeBattlePreparedPresentation endpoint = pilotAlpha == 0 ? earlier : later;
            return RenderNativePrimitiveFrame(endpoint.Primitives, endpoint.Textures, overlayCamera, capabilities, endpoint.TextureWindows, replacements, endpoint.UiFrame, uiTexture, effectTextureSource);
        }
        try
        {
            NativeBattleCameraProjection projection = sampledProjection ?? NativeBattlePilotVisualGeometry.SampleProjection(earlier.PilotProjection!, later.PilotProjection!, earlier.PilotCamera!, later.PilotCamera!, pilotAlpha);
            pilotProjector = NativeBattlePilotVisualGeometry.PrepareProjector(projection);
            NativeBattlePilotInterval interval = pilotInterval!;
            interval.PrepareLaterGeometry();
            interval.SampleStage(pilotAlpha, projection, pilotProjector);
            activePilotInterval = interval;
            return RenderNativePrimitiveFrame(earlier.Primitives, earlier.Textures, overlayCamera, capabilities, earlier.TextureWindows, replacements, earlier.UiFrame, uiTexture, effectTextureSource);
        }
        finally
        {
            pilotProjector = default;
            pilotProjectedVertices?.Clear();
            NativeBattlePilotInterval? retired = activePilotInterval;
            activePilotInterval = null;
            if (retired is not null && !ReferenceEquals(retired, pilotInterval))
            {
                if (pilotInterval is null)
                {
                    RetirePilotStorage(retired);
                }
                else
                {
                    retired.ReleasePrimitiveStorage();
                }
            }
        }
    }

    private struct NativeBattlePilotPrimitiveSample
    {
        internal bool IsActive;
        internal NativeBattlePilotGeometryReference Earlier;
        internal NativeBattlePilotCornerSampler Corners;
        internal ReadOnlyMemory<byte> IndexedSelectors;
        internal ReadOnlyMemory<Vector3> IndexedProjected;
        internal ushort Flags;
        internal float? BucketDepth;
        internal bool Perspective;
        internal float VertexWeight;
        internal float BucketMix;
        internal float CoordinateScale;
        internal bool ScreenSpace;
        internal ushort? FocalOverride;
    }

    private void PreparePilotPrimitiveSample(in NativeBattleLogicalCommandView command, NativeBattlePrimitiveDepthState depthState, bool perspective, ref NativeBattlePilotPrimitiveSample sample, int commandIndex = -1)
    {
        if (activePilotInterval is not { } interval || command.Pilot is not { IsEmpty: false } earlier)
        {
            sample.IsActive = false;
            return;
        }

        sample.Earlier = earlier;
        sample.Corners = interval.PrepareCorners(earlier, pilotAlpha, commandIndex);
        sample.IndexedProjected = default;
        if (sample.Corners.TryGetIndexedPose(out NativeBattlePilotPoseSurface first, out NativeBattlePilotPoseSurface next, out sample.IndexedSelectors))
        {
            NativeBattlePilotProjectedVertices projected = pilotProjectedVertices ??= new();
            sample.IndexedProjected = projected.Prepare(first, next, pilotAlpha, pilotProjector);
        }
        sample.Perspective = perspective;
        sample.VertexWeight = perspective ? (float)((depthState.RemainingWeight < 0.99999999 ? depthState.RemainingWeight : (double)depthState.RemainingWeight - NativeBattlePrimitiveDepthState.DepthBias) / 65536) : 0;
        sample.Flags = command.Flags20;
        sample.CoordinateScale = (sample.Flags & 1) != 0 ? 0.125f : 1;
        float step = Math.Max((float)(0.9985 / (2 * NativeBattlePrimitiveOrdering.BattleTableLength)), 1f / 65536);
        sample.BucketDepth = command.OrderingBucket is int bucket ? bucket * step : null;
        sample.BucketMix = depthState.BucketMix;
        sample.ScreenSpace = earlier.ScreenSpace;
        sample.FocalOverride = earlier.FocalLengthOverride;
        sample.IsActive = true;
    }

    private bool TrySamplePilotCorner(in NativeBattlePilotPrimitiveSample sample, in NativeBattlePrimitiveViewportProjector viewport, int corner, out Vector2 position, out NativeBattlePrimitiveDepthVertex depthVertex)
    {
        position = default;
        depthVertex = default;
        if (!sample.IsActive)
        {
            return false;
        }
        NativeBattlePilotGeometryReference earlier = sample.Earlier;
        Vector3 projected;
        if (!sample.IndexedProjected.IsEmpty)
        {
            ushort selector = BinaryPrimitives.ReadUInt16LittleEndian(sample.IndexedSelectors.Span[(corner * 2)..]);
            projected = sample.IndexedProjected.Span[corner == 0 ? selector & 0xFFF : selector];
        }
        else
        {
            Vector3 world = sample.Corners.SampleCorner(corner, pilotAlpha);
            projected = sample.ScreenSpace ? world : pilotProjector.Project(world, sample.FocalOverride);
            if (earlier.ProjectionScreenBounds is { } bounds)
            {
                projected.X = Math.Clamp(projected.X, bounds.X, bounds.Z);
                projected.Y = Math.Clamp(projected.Y, bounds.Y, bounds.W);
            }
            projected.X *= earlier.ScreenScale;
            projected.Y *= earlier.ScreenScale;
            if (!earlier.ScreenOffsets.IsDefaultOrEmpty)
            {
                if (earlier.ScreenOffsets.Length != earlier.CornerCount)
                {
                    throw new InvalidDataException("Compatible outline motion requires one authored screen offset per corner.");
                }
                Vector2 offset = earlier.ScreenOffsets[corner];
                projected.X += offset.X;
                projected.Y += offset.Y;
            }
        }
        position = viewport.Project(projected.X * sample.CoordinateScale, projected.Y * sample.CoordinateScale);
        float bucketDepth = sample.BucketDepth ?? throw new InvalidDataException("Compatible battle motion requires the authored ordering bucket.");
        float depth;
        float reciprocalW = 1;
        float vertexDepth = earlier.UseSourceDepths ? (earlier.SourceDepths ?? throw new InvalidDataException("Compatible outline motion requires its retained native depth FIFO."))[corner] : earlier.SampleDepth(projected.Z);
        if (sample.Perspective)
        {
            depth = (sample.Flags & 4) != 0 ? vertexDepth * NativeBattlePrimitiveDepthState.VertexDepthScale + NativeBattlePrimitiveDepthState.DepthBias : sample.VertexWeight * vertexDepth + sample.BucketMix * bucketDepth + NativeBattlePrimitiveDepthState.DepthBias;
            reciprocalW = 1 / vertexDepth;
        }
        else
        {
            depth = bucketDepth + NativeBattlePrimitiveDepthState.DepthBias;
        }
        depthVertex = new(depth, reciprocalW);
        return true;
    }
}
