using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public readonly record struct Ff7BattlePoseBlend(int PreviousFrame, float Fraction);

public sealed record Ff7BattleActorVisual(string ModelPrefix, Vector3 Position, float FacingRadians, int ClipIndex, int ClipFrame, int? WeaponIndex = null, BattleLimitAnimation? Limit = null)
{
    public Ff7BattlePoseBlend? PoseBlend { get; init; }
    public int? Slot { get; init; }
    internal int? PartyCharacter { get; init; }
    internal CrossoverPose GuestPose { get; init; } = new(CrossoverMotion.Battle, 0);
    public Ff7BattleActorModelModifiers? ModelModifiers { get; init; }
    public bool ShadowSuppressed { get; init; }
    public Matrix4x4? PresentationTransform { get; init; }
    public CrossoverNativeActorColor? NativeColor { get; init; }
}
public sealed record Ff7BattleRenderFrame(SceneCameraPlacement Camera, IReadOnlyList<Ff7BattleActorVisual> Actors, Ff7BattleFireState? Fire = null, Ff7BattleIceState? Ice = null, Ff7BattleBoltState? Bolt = null, Ff7BattleCureState? Cure = null, Ff7BattleBraverState? Braver = null)
{
    public bool CaptureActorBounds { get; init; }
    public CrossoverFf8BattleActorVisual? Guest { get; init; }
    public CrossoverNativeEffectVisual? GuestEffects { get; init; }
    public IReadOnlyList<CrossoverFf8BattleActorVisual> Guests { get; init; } = [];
    public IReadOnlyList<CrossoverNativeEffectVisual> GuestEffectLayers { get; init; } = [];
    public Ff7BattleBeatRushState? BeatRush { get; init; }
    public Ff7BattleBigShotState? BigShot { get; init; }
    public IReadOnlyList<Ff7BattleHitmarkState>? Hitmarks { get; init; }
    public Ff7BattleSmokeShotState? SmokeShot { get; init; }
    public Ff7BattleDestroyedState? Destroyed { get; init; }
    public Ff7BattleSmogState? Smog { get; init; }
    public Ff7BattleSecondaryState? SecondaryEffects { get; init; }
    public Ff7BattleSearchScopeState? SearchScope { get; init; }
    public Ff7BattleStageFadeState? StageFade { get; init; }
    public Ff7BattleRocketState? Rockets { get; init; }
    public Ff7BattlePrimaryState? PrimaryEffects { get; init; }
    public Ff7BattleSummonModelDraw? SummonModel { get; init; }
    public Ff7BattleSummonAnimation? SummonAnimation { get; init; }
    public Ff7BattleProjectileBlend? ProjectileBlend { get; init; }
    public Ff7BattleSummonBlend? SummonBlend { get; init; }
    public IReadOnlySet<NativeBattleArenaPrimitiveId> SuppressArenaPrimitives { get; init; } = ImmutableHashSet<NativeBattleArenaPrimitiveId>.Empty;
}

/// <summary>Submits original FFVII stage and rigid actor geometry without advancing the battle.</summary>
public sealed partial class Ff7BattleRenderer
{
    internal ICrossoverAppearance? AppearanceProvider { get; set; }
    private readonly Dictionary<string, float> partyHeights = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Vector4> actorBounds = [];
    private readonly List<CameraPart> actorParts = [];
    private readonly Ff7ModelMaterialState actorMaterial = new();
    private Vector3[] actorCameraPositions = [];
    private int[]? arenaPartOffsets;
    private Vector3[] arenaCameraPositions = [];
    private CameraView? arenaProjection;

    private readonly record struct CameraPart(PcPolygonModel Model, IReadOnlyList<PcTexture> Textures, int Start);

    public bool TryGetActorBounds(int slot, out Vector4 bounds) => actorBounds.TryGetValue(slot, out bounds);

    private readonly LgpArchive archive;
    private readonly Ff7BattleArenaResources arena;
    private readonly bool groundDepthEnabled;
    private readonly LgpArchive? magicArchive;
    private readonly PcTexture? cureTexture;
    private readonly PcTexture? grenadeTexture;
    private readonly Dictionary<(ushort Clut, byte AtlasY), Ff7BattleBillboardRenderer> particleStrips = [];
    private Ff7BattleBillboardRenderer? braverShine;
    private Ff7BattleBillboardRenderer? braverImpact;
    private PixelImage? braverTrail;
    private Ff7BattleBillboardRenderer? fire;
    private Ff7BattleBillboardRenderer? lightning;
    private Ff7BattleBillboardRenderer? sparks;
    private PcPolygonModel? shockwave;
    private PcTexture[]? shockwaveTextures;
    private PcPolygonModel? ice;
    private readonly Dictionary<string, ActorModel> actors = new(StringComparer.OrdinalIgnoreCase);
    private readonly ArenaResourceCache? resourceCache;
    private readonly Ff7ModelTextureCache modelTextures = new();
    private readonly PcTexture[] arenaTextures;

    private readonly Ff7Installation? effectInstallation;

    private Ff7Installation EffectInstallation() => effectInstallation ?? throw new InvalidOperationException("FFVII effect requires the installation supplying the original battle tables.");

    public Ff7BattleRenderer(LgpArchive archive, int locationId, LgpArchive? magicArchive = null, PcTexture? cureTexture = null, PcTexture? grenadeTexture = null, Ff7BattleShadowResources? shadow = null, Ff7Installation? effectInstallation = null)
        : this(archive, Ff7BattleArenaResources.Load(archive, locationId), magicArchive, cureTexture, grenadeTexture, shadow, effectInstallation: effectInstallation)
    {
    }

    public static Ff7BattleRenderer ForActorModel(LgpArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        Ff7BattleArenaResources empty = new(-1, string.Empty, default, default, [], []);
        return new(archive, empty, null, null, null, null);
    }

    public static Ff7BattleRenderer ForArena(ArenaResourceCache stages, int locationId, LgpArchive? magicArchive = null, PcTexture? cureTexture = null, PcTexture? grenadeTexture = null, Ff7BattleShadowResources? shadow = null, Ff7Installation? effectInstallation = null)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return new(stages.Archive, stages.Get(locationId), magicArchive, cureTexture, grenadeTexture, shadow, stages, effectInstallation);
    }

    private Ff7BattleRenderer(LgpArchive archive, Ff7BattleArenaResources arena, LgpArchive? magicArchive, PcTexture? cureTexture, PcTexture? grenadeTexture, Ff7BattleShadowResources? shadow, ArenaResourceCache? resourceCache = null, Ff7Installation? effectInstallation = null)
    {
        this.effectInstallation = effectInstallation;
        this.archive = archive;
        this.magicArchive = magicArchive;
        this.cureTexture = cureTexture;
        this.grenadeTexture = grenadeTexture;
        this.shadow = shadow;
        this.arena = arena;
        groundDepthEnabled = shadow?.GroundDepthEnabled ?? (effectInstallation is null || arena.LocationId < 0 || Ff7PcExecutableData.LoadBattleGroundDepthEnabled(effectInstallation, arena.LocationId));
        this.resourceCache = resourceCache;
        arenaTextures = arena.Textures.Select(entry => entry.Texture).ToArray();
    }

    /// <summary>Retains recent original arena and actor inputs for a selected battle archive.</summary>
    public sealed class ArenaResourceCache(LgpArchive archive)
    {
        private const long MaximumEncodedBytesPerArena = 1024 * 1024;
        private const long MaximumEstimatedBytesPerArena = 2 * 1024 * 1024;
        private const long MaximumEncodedActorBytes = 3 * 1024 * 1024;
        private const int ActorCapacity = 12;
        private readonly object gate = new();
        private readonly Dictionary<string, ActorModelResources> actorResources = new(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> actorOrder = [];
        private long encodedActorBytes;
        private Ff7BattleArenaResources? latest;
        private Ff7BattleArenaResources? previous;
        internal LgpArchive Archive { get; } = archive ?? throw new ArgumentNullException(nameof(archive));

        internal Ff7BattleArenaResources Get(int locationId)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(Archive.IsDisposed, Archive);
                if (latest?.LocationId == locationId)
                {
                    return latest;
                }
                if (previous?.LocationId == locationId)
                {
                    (latest, previous) = (previous, latest);
                    return latest!;
                }
                Ff7BattleArenaResources arena = Ff7BattleArenaResources.Load(Archive, locationId);
                if (CanRetain(arena))
                {
                    previous = latest;
                    latest = arena;
                }
                return arena;
            }
        }

        internal ActorModelResources GetActor(string prefix)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(Archive.IsDisposed, Archive);
                if (actorResources.TryGetValue(prefix, out ActorModelResources? existing))
                {
                    return existing;
                }
                ActorModelResources loaded = LoadActorResources(Archive, prefix);
                if (loaded.EncodedBytes > MaximumEncodedActorBytes)
                {
                    return loaded;
                }
                while (actorOrder.Count >= ActorCapacity || encodedActorBytes + loaded.EncodedBytes > MaximumEncodedActorBytes)
                {
                    string oldest = actorOrder.Dequeue();
                    encodedActorBytes -= actorResources[oldest].EncodedBytes;
                    actorResources.Remove(oldest);
                }
                actorResources.Add(prefix, loaded);
                actorOrder.Enqueue(prefix);
                encodedActorBytes += loaded.EncodedBytes;
                return loaded;
            }
        }

        internal static bool CanRetain(Ff7BattleArenaResources arena)
        {
            if (arena.EncodedByteCount > MaximumEncodedBytesPerArena)
            {
                return false;
            }
            // Budget both the packed payload and its decoded arrays, plus record, reference,
            // collection, and small backing-array overhead. Narrow palettes and small polygons
            // can be individually inexpensive on disk while needing many managed allocations.
            long estimatedBytes = 512 + 2 * arena.EncodedByteCount;
            foreach (Ff7BattleArenaPart part in arena.Geometry)
            {
                PcPolygonModel polygon = part.Polygon;
                estimatedBytes += 640 + 112L * polygon.Polygons.Count + 176L * polygon.Groups.Count + 216L * polygon.RenderStates.Count;
            }
            foreach (Ff7BattleArenaTexture texture in arena.Textures)
            {
                estimatedBytes += 320 + 80L * texture.Texture.Palettes.Count;
            }
            return estimatedBytes <= MaximumEstimatedBytesPerArena;
        }
    }

    public static string PartyModelPrefix(int characterId)
    {
        return Ff7BattleAnimationResources.ModelPrefix(characterId, enemy: false);
    }

    public static string EnemyModelPrefix(int enemyId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(enemyId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(enemyId, 26 * 26);
        return EncodeLetters(enemyId);
    }

    public int GetClipFrameCount(string modelPrefix, int clipIndex, BattleLimitAnimation? limit = null)
    {
        return LoadActor(modelPrefix).GetClip(clipIndex, false, limit).Count;
    }

    public static Vector2? ProjectWorldPoint(SceneCameraPlacement camera, int width, int height, Vector3 world)
    {
        CameraView view = CameraView.Create(camera, width, height);
        Vector3 point = view.Transform(world);
        return point.Z >= 1 ? CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero), width, height, view.Focal).Position : null;
    }

    public void Render(ITriangleRenderer renderer, int width, int height, Ff7BattleRenderFrame frame, Action? afterDraw = null)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Ff7BattlePrimaryState? primary = frame.PrimaryEffects ?? frame.SearchScope?.Primary ?? frame.Cure?.Primary ?? frame.Bolt?.Primary ?? frame.Destroyed?.Primary ?? frame.Fire?.Primary ?? frame.Ice?.Primary ?? frame.Braver?.Primary ?? frame.BeatRush?.Primary ?? frame.BigShot?.Primary ?? frame.SmokeShot?.Primary ?? frame.Smog?.Primary ?? frame.Rockets?.Primary;
        // The presentation uses the committed channels. Only simulation needs the next fade ramp.
        byte stageAlpha = frame.StageFade?.Alpha ?? Ff7BattleStageFade.Alpha(primary?.StageTransparency ?? 0);
        ModelColorBlend? stageTint = null;
        if (stageAlpha != 255)
        {
            stageTint = frame.StageFade is { } fade ? new(fade.Red, fade.Green, fade.Blue, stageAlpha) : new(primary!.StageRed, primary.StageGreen, primary.StageBlue, stageAlpha);
        }
        IReadOnlyList<CrossoverFf8BattleActorVisual> guests = frame.Guests.Count > 0 ? frame.Guests : frame.Guest is { } guest ? [guest] : [];
        IReadOnlyList<CrossoverNativeEffectVisual> guestEffects = frame.GuestEffectLayers.Count > 0 ? frame.GuestEffectLayers : frame.GuestEffects is { } effectLayer ? [effectLayer] : [];
        CrossoverNativeStageColor? guestStageColor = null;
        CrossoverNativeEffectVisual? guestProjection = null;
        bool hideArena = false;
        for (int i = 0; i < guestEffects.Count; i++)
        {
            CrossoverNativeEffectVisual effect = guestEffects[i];
            guestStageColor ??= effect.StageColor;
            hideArena |= effect.HideArena;
            if (effect.NativeSceneProjection)
            {
                guestProjection ??= effect;
            }
        }
        actorBounds.Clear();
        bool captureEscape = PrepareEscapeCapture(primary);
        PreparePandoraCapture(primary);
        SummonStage stage = PrepareSummonStage(renderer, primary);
        Ff7BattlePrimaryWhirlsandSurfaceDraw? whirlsand = PrepareWhirlsandCapture(renderer, primary);
        PrepareTifaCapture(renderer, primary);
        PrepareTentacleCapture(renderer, primary);
        PrepareTimeDamageCapture(primary);
        PrepareIfritCapture(primary);
        CameraView view = CameraView.Create(frame.Camera, width, height);
        view = RotateTypoonView(view, stage.Typoon);
        PrepareOdinCapture(renderer, primary, frame, view);
        ITriangleRenderer world = renderer;
        if (guestProjection is { Memory.PrimitiveProcess.Depth: { } sourceDepth } nativeScene)
        {
            world = new NativeSceneDepthPass(renderer, sourceDepth, nativeScene.Scale, frame.Camera.FocalLength ?? 512);
        }
        renderer.Begin(width, height, new Vector4(0, 0, 0, 1), 0);
        try
        {
            if (primary?.HideScene == true)
            {
                switch (stage.Sky)
                {
                    case Ff7BattlePrimaryZeroSkyDraw zeroSky:
                        DrawZeroSky(world, zeroSky, view);
                        break;
                    case Ff7BattlePrimaryKnightsSkyDraw sky:
                        DrawKnightsSky(world, sky, view);
                        break;
                }
            }
            bool showScene = primary?.HideScene != true || captureEscape;
            ushort actorMask = showScene ? ushort.MaxValue : primary!.SceneActorMask;
            if (showScene)
            {
                if (stage.Ground is not Ff7BattlePrimaryNeoBahamutTerrainDraw { Frame: >= 43 and < 534 } && !hideArena)
                {
                    DrawArena(world, view, stageTint, guestStageColor, frame.SuppressArenaPrimitives.Count == 0 ? null : frame.SuppressArenaPrimitives, primary, hideBackdrop: stage.Typoon is { Age: >= 331 and <= 404 });
                }
                DrawSummonGround(world, stage.Ground, view);
                if (whirlsand is not null)
                {
                    DrawWhirlsandSurface(world, whirlsand, view);
                }
                if (tentacleArena is not null)
                {
                    DrawTentacleTerrain(world, primary!, view);
                }
            }
            if (actorMask != 0)
            {
                for (int i = 0; i < frame.Actors.Count; i++)
                {
                    Ff7BattleActorVisual actor = frame.Actors[i];
                    if (showScene || ActorSelected(actor.Slot, actorMask))
                    {
                        DrawActorShadow(world, actor, view);
                    }
                }
                for (int i = 0; i < guests.Count; i++)
                {
                    CrossoverFf8BattleActorVisual shadowActor = guests[i];
                    if (showScene || ActorSelected(shadowActor.HostSlot, actorMask))
                    {
                        CrossoverFf8BattleActorRenderer.DrawShadow(world, shadowActor, view.Transform, width, height, view.Focal);
                    }
                }
                for (int i = 0; i < frame.Actors.Count; i++)
                {
                    Ff7BattleActorVisual actor = frame.Actors[i];
                    if (actor.ModelModifiers is not { Deferred: true } && (showScene || ActorSelected(actor.Slot, actorMask)))
                    {
                        DrawActor(world, actor, view, frame.CaptureActorBounds);
                    }
                }
                for (int i = 0; i < guests.Count; i++)
                {
                    CrossoverFf8BattleActorVisual actor = guests[i];
                    if (!showScene && !ActorSelected(actor.HostSlot, actorMask))
                    {
                        continue;
                    }
                    Vector4? bounds = CrossoverFf8BattleActorRenderer.DrawWithBounds(world, actor, view.Transform, width, height, view.Focal, frame.CaptureActorBounds && actor.HostSlot.HasValue);
                    if (actor.HostSlot is int slot && bounds is { } modelBounds)
                    {
                        actorBounds[slot] = modelBounds;
                    }
                }
            }
            if (frame.Hitmarks is { } hitmarks)
            {
                for (int i = 0; i < hitmarks.Count; i++)
                {
                    DrawHitmark(renderer, hitmarks[i], view);
                }
            }
            if (frame.SecondaryEffects is { } secondary)
            {
                DrawSecondaryEffects(renderer, secondary, view);
            }
            if (primary is null && frame.Fire is { Sprites.Count: > 0 } effect)
            {
                foreach (Ff7BattleFireSprite sprite in effect.Sprites)
                {
                    DrawFireSprite(renderer, sprite, view);
                }
            }
            if (primary is null && frame.Ice is { Completed: false, Frame: >= 0, Crystals: { } crystals } iceEffect)
            {
                foreach (Ff7BattleIceCrystal crystal in crystals)
                {
                    int localFrame = iceEffect.Frame - crystal.StartedAt;
                    if (localFrame >= 0 && localFrame < Ff7BattleIceEffect.FrameCount)
                    {
                        DrawIceCrystal(renderer, crystal, localFrame, view);
                    }
                }
            }
            if (primary is null && frame.Bolt is { Completed: false, Frame: >= 0 } bolt)
            {
                DrawBolt(renderer, bolt, view);
            }
            if (primary is null && frame.Cure is { Particles.Count: > 0 } cureEffect)
            {
                foreach (Ff7BattleCureParticle particle in cureEffect.Particles)
                {
                    DrawCureParticle(renderer, cureEffect.Kind, particle, view);
                }
            }
            if (primary is null && frame.Braver is { Completed: false } braver)
            {
                DrawBraver(renderer, braver, view);
            }
            if (primary is null && frame.BeatRush is { Completed: false } beatRush)
            {
                DrawBeatRush(renderer, beatRush, view);
            }
            if (primary is null && frame.BigShot is { Completed: false } bigShot)
            {
                DrawBigShot(renderer, bigShot, view);
            }
            if (primary is null && frame.SmokeShot is { Sprites.Count: > 0 } smokeShot)
            {
                for (int i = 0; i < smokeShot.Sprites.Count; i++)
                {
                    DrawSmokeShot(renderer, smokeShot.Sprites[i], smokeShot.Frame, view);
                }
            }
            if (primary is null && frame.Destroyed is { Completed: false } destroyedEffect)
            {
                DrawDestroyed(renderer, destroyedEffect, view);
            }
            if (primary is null && frame.Smog is { Completed: false } smog)
            {
                DrawSmog(renderer, smog, view);
            }
            if (primary is null && frame.SearchScope is { Completed: false } searchScope)
            {
                DrawSearchScope(renderer, searchScope, view);
            }
            if (primary is null && frame.Rockets is { Completed: false } rockets)
            {
                DrawRockets(renderer, rockets, view);
            }
            if (primary is not null)
            {
                DrawPrimaryEffects(renderer, primary, view, frame.ProjectileBlend);
            }
            if (primary?.HideScene != true || primary.SceneActorMask != 0)
            {
                for (int i = 0; i < frame.Actors.Count; i++)
                {
                    Ff7BattleActorVisual actor = frame.Actors[i];
                    if (actor.ModelModifiers is { Deferred: true } && (primary?.HideScene != true || ActorSelected(actor.Slot, primary.SceneActorMask)))
                    {
                        DrawActor(world, actor, view, frame.CaptureActorBounds);
                    }
                }
            }
            if (frame.SummonModel is { } summon)
            {
                DrawSummonModel(renderer, summon, view, frame.SummonAnimation, frame.SummonBlend);
            }
            for (int i = 0; i < guestEffects.Count; i++)
            {
                guestEffects[i].Draw(renderer, frame.Camera, width, height);
            }
            afterDraw?.Invoke();
        }
        finally
        {
            renderer.End();
        }
    }

    private void DrawActor(ITriangleRenderer renderer, Ff7BattleActorVisual actor, CameraView view, bool captureBounds)
    {
        if (actor.ModelModifiers is { Visible: false })
        {
            return;
        }
        byte alpha = actor.ModelModifiers?.Alpha ?? 255;
        ModelColorBlend? tint = actor.ModelModifiers is { Alpha: < 255 } modifiers ? new(modifiers.Red, modifiers.Green, modifiers.Blue, alpha) : null;
        Ff7ModelMaterialState material = actorMaterial;
        material.Reset(cull: true);
        Ff7BattleScreenBounds bounds = default;
        if (actor.PartyCharacter is int character && AppearanceProvider?.HasCharacter(character) == true)
        {
            CrossoverActorMesh mesh = AppearanceProvider.Sample(character, actor.GuestPose);
            if (!partyHeights.TryGetValue(actor.ModelPrefix, out float height))
            {
                Ff7BattleActorVisual neutral = new(actor.ModelPrefix, Vector3.Zero, 0, 0, 0);
                height = CrossoverActorMesh.Measure(CaptureActorGeometry(neutral).Vertices);
                partyHeights.Add(actor.ModelPrefix, height);
            }
            Matrix4x4 transform = mesh.Fit(height) * BattleRigidPose.WorldTransform(actor.Position, actor.FacingRadians, actor.ModelModifiers?.PoseTransform) * (actor.PresentationTransform ?? Matrix4x4.Identity);
            foreach (CrossoverActorPart part in mesh.Parts)
            {
                var positions = new CameraSpaceVertex[part.Positions.Length];
                for (int i = 0; i < positions.Length; i++)
                {
                    Vector3 point = view.Transform(Vector3.Transform(part.Positions[i], transform));
                    Vector4 color = part.Color(i);
                    if (tint is { } blend)
                    {
                        color = Vector4.Lerp(new Vector4(blend.Red, blend.Green, blend.Blue, alpha) / 255, color, alpha / 255f);
                        color.W = alpha / 255f;
                    }
                    positions[i] = new(point, part.Uvs[i], actor.NativeColor?.ApplyHost(color, 0) ?? color);
                    if (captureBounds && alpha != 0)
                    {
                        bounds.Add(point, view.Width, view.Height, view.Focal);
                    }
                }
                TriangleMaterial surface = part.Material with { DepthComparison = TriangleDepthComparison.GreaterEqual, Blend = alpha == 255 ? part.Material.Blend : TriangleBlend.Alpha, TextureSelectsAlpha = false };
                CameraSpaceMesh.Draw(renderer, positions, part.Indices, view.Width, view.Height, view.Focal, surface, cull: false, affine: false);
            }
            if (actor.Slot is int mappedSlot && bounds.Value is { } mappedBounds)
            {
                actorBounds[mappedSlot] = mappedBounds;
            }
            return;
        }
        actorParts.Clear();
        int nextPosition = 0;
        VisitActorGeometry(actor, (model, textures, transform) =>
        {
            actorParts.Add(new(model, textures, nextPosition));
            int end = checked(nextPosition + model.Vertices.Count);
            if (end > actorCameraPositions.Length)
            {
                Array.Resize(ref actorCameraPositions, Math.Max(end, actorCameraPositions.Length * 2));
            }
            WriteCameraPositions(model, transform, view, actorCameraPositions.AsSpan(nextPosition, model.Vertices.Count));
            nextPosition = end;
        });
        // Deferred alpha groups must not update the state inherited by later opaque body or weapon groups.
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (CameraPart part in actorParts)
            {
                ReadOnlyMemory<Vector3> cameraPositions = actorCameraPositions.AsMemory(part.Start, part.Model.Vertices.Count);
                DrawModel(renderer, part.Model, part.Textures, Matrix4x4.Identity, view, material, alpha / 255f, tint, nativeActorColor: actor.NativeColor, actorPalette: actor.ModelModifiers?.TexturePalette, actorTransparentPass: pass != 0, nativeUvOffset: actor.ModelModifiers?.NativeUvOffset, cameraPositions: cameraPositions);
                if (pass == 0 && captureBounds && actor.Slot.HasValue && alpha != 0)
                {
                    foreach (Vector3 vertex in cameraPositions.Span)
                    {
                        bounds.Add(vertex, view.Width, view.Height, view.Focal);
                    }
                }
            }
        }
        if (actor.Slot is int slot && bounds.Value is { } modelBounds)
        {
            actorBounds[slot] = modelBounds;
        }
    }

    private int[] PrepareArenaCameraPositions(CameraView view)
    {
        // Arena parts and vertex rows are read-only and owned by the loaded battle archive.
        if (arenaPartOffsets is not { } offsets)
        {
            offsets = new int[arena.Geometry.Count];
            int vertexCount = 0;
            for (int part = 0; part < offsets.Length; part++)
            {
                offsets[part] = vertexCount;
                vertexCount = checked(vertexCount + arena.Geometry[part].Polygon.Vertices.Count);
            }
            arenaCameraPositions = new Vector3[vertexCount];
            arenaPartOffsets = offsets;
        }
        if (arenaProjection != view)
        {
            for (int part = 0; part < offsets.Length; part++)
            {
                PcPolygonModel model = arena.Geometry[part].Polygon;
                WriteCameraPositions(model, Matrix4x4.Identity, view, arenaCameraPositions.AsSpan(offsets[part], model.Vertices.Count));
            }
            arenaProjection = view;
        }
        return offsets;
    }

    private static void WriteCameraPositions(PcPolygonModel model, Matrix4x4 transform, CameraView view, Span<Vector3> destination)
    {
        for (int vertex = 0; vertex < destination.Length; vertex++)
        {
            destination[vertex] = view.Transform(Vector3.Transform(model.Vertices[vertex], transform));
        }
    }

    private PixelImage BattleModelTexture(PcTexture texture, int textureIndex, ImmutableDictionary<int, uint>? actorPalette)
    {
        return modelTextures.Get(texture, textureIndex, actorPalette);
    }

    private void DrawModel(ITriangleRenderer renderer, PcPolygonModel model, IReadOnlyList<PcTexture> textures, Matrix4x4 transform, CameraView view, Ff7ModelMaterialState material, float opacity = 1, ModelColorBlend? colorBlend = null, CrossoverNativeStageColor? guestStageColor = null, int? arenaPart = null, IReadOnlySet<NativeBattleArenaPrimitiveId>? suppressedArenaPrimitives = null, CrossoverNativeActorColor? nativeActorColor = null, ImmutableDictionary<int, uint>? actorPalette = null, bool? actorTransparentPass = null, ushort? nativeUvOffset = null, ReadOnlyMemory<Vector3> cameraPositions = default, int? effectBlendMode = null, PixelImage? effectTexture = null, (int First, int Second)? suppressedGroups = null)
    {
        if (model.Groups.Count != model.RenderStates.Count)
        {
            throw new InvalidDataException("FFVII battle P groups require their original material records.");
        }
        for (int index = 0; index < model.Groups.Count; index++)
        {
            if (suppressedGroups is { } hidden && (index == hidden.First || index == hidden.Second))
            {
                continue;
            }
            PcModelGroup group = model.Groups[index];
            PcRenderState state = model.GetRenderState(index);
            if (actorTransparentPass is bool transparent && ((state.Options & 0x400) != 0) != transparent)
            {
                continue;
            }
            material.Apply(state);
            float vertexAlpha = state.VertexAlpha;
            if (effectBlendMode is int mode)
            {
                vertexAlpha = material.ApplyEffectBlend(mode);
            }
            PixelImage? image = null;
            if (group.TexturesUsed != 0)
            {
                if ((uint)group.TextureNumber >= textures.Count)
                {
                    throw new InvalidDataException($"FFVII battle P group {index} references absent texture {group.TextureNumber}.");
                }
                image = effectTexture ?? BattleModelTexture(textures[group.TextureNumber], group.TextureNumber, actorPalette);
            }
            TriangleBlend blendMode = effectBlendMode is null && opacity < 1 ? TriangleBlend.Alpha : material.Blend;
            TriangleMaterial triangleMaterial = new(image, blendMode, material.DepthTest ? TriangleDepthComparison.GreaterEqual : TriangleDepthComparison.Always, material.DepthWrite && opacity == 1, material.AlphaReference, material.Sampler) { PreserveTargetAlpha = false, TextureSelectsAlpha = false };
            triangleMaterial = nativeActorColor?.ApplyHostMaterial(triangleMaterial, material.BlendMode) ?? triangleMaterial;
            CameraSpaceVertex Vertex(int local)
            {
                int vertex = group.VertexStart + local;
                uint argb = vertex < model.VertexColors.Count ? model.VertexColors[vertex] : uint.MaxValue;
                argb = guestStageColor?.Apply(argb) ?? argb;
                float red = argb >> 16 & 255;
                float green = argb >> 8 & 255;
                float blue = argb & 255;
                if (colorBlend is { } blend)
                {
                    float originalWeight = blend.OriginalWeight * (1f / 255f);
                    float tintWeight = 1f - originalWeight;
                    red = MathF.Round(red * originalWeight + blend.Red * tintWeight);
                    green = MathF.Round(green * originalWeight + blend.Green * tintWeight);
                    blue = MathF.Round(blue * originalWeight + blend.Blue * tintWeight);
                }
                // ONE/ONE ignores source alpha. Fade the source color without dimming the destination.
                float intensity = effectBlendMode == 1 ? opacity : 1;
                Vector4 color = new(red * intensity / 255f, green * intensity / 255f, blue * intensity / 255f, (argb >> 24) / 255f * vertexAlpha / 255f * (effectBlendMode == 1 ? 1 : opacity));
                color = nativeActorColor?.ApplyHost(color, material.BlendMode) ?? color;
                Vector2 uv = image is null ? Vector2.Zero : ApplyActorUvOffset(model.TextureCoordinates[group.TextureCoordinateStart + local], nativeUvOffset);
                Vector3 position = cameraPositions.IsEmpty ? view.Transform(Vector3.Transform(model.Vertices[vertex], transform)) : cameraPositions.Span[vertex];
                return new(position, uv, color);
            }
            for (int polygonIndex = group.PolygonStart; polygonIndex < group.PolygonStart + group.PolygonCount; polygonIndex++)
            {
                if (arenaPart is { } part && suppressedArenaPrimitives?.Contains(new(part, index, polygonIndex)) == true)
                {
                    continue;
                }
                PcModelPolygon polygon = model.Polygons[polygonIndex];
                CameraSpaceVertex a = Vertex(polygon.A);
                CameraSpaceVertex b = Vertex(polygon.B);
                CameraSpaceVertex c = Vertex(polygon.C);
                if (!material.Gouraud)
                {
                    b = b with { Color = a.Color };
                    c = c with { Color = a.Color };
                }
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, triangleMaterial, material.Cull, clockwiseFront: true);
            }
        }
    }

    private void DrawBraver(ITriangleRenderer renderer, Ff7BattleBraverState effect, CameraView view)
    {
        if (effect.Shine is { } shine)
        {
            braverShine ??= LoadBillboard("shining.s", ["blaver01.tex"], 10, _ => 0, TriangleBlend.Add);
            braverShine.Draw(renderer, effect.Frame - 10, view.Transform(shine.Position), view.Width, view.Height, view.Focal, scale: 4);
        }
        if (effect.Trail is { } current && effect.PreviousTrail is { } previous)
        {
            if (braverTrail is null)
            {
                PcTexture texture = ReadMagicTexture(MagicArchive(), "blaver01.tex");
                byte[] header = texture.Header.ToArray();
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0xD0), (0x7888 >> 6) - BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0xE0)));
                braverTrail = Ff7TextureDecoder.Decode(texture with { Header = header });
            }

            TriangleMaterial material = new(braverTrail, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
            CameraSpaceVertex a = Vertex(current.Base, 0x80, 0x50);
            CameraSpaceVertex b = Vertex(current.Tip, 0xC0, 0x50);
            CameraSpaceVertex c = Vertex(previous.Base, 0x80, 0);
            CameraSpaceVertex d = Vertex(previous.Tip, 0xC0, 0);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);

            CameraSpaceVertex Vertex(Ff7BattleBraverPoint point, int u, int v)
            {
                return new(view.Transform(point.Position), new((u + 0.5f) / braverTrail.Width, (v + 0.5f) / braverTrail.Height));
            }
        }
        if (effect.Impact is { } impact)
        {
            braverImpact ??= LoadBillboard("blaver.s", ["blaver00.tex"], 7, _ => 0, TriangleBlend.Add);
            Ff7BattleBraverPoint point = impact.Anchor;
            braverImpact.Draw(renderer, effect.Frame - 26, SpriteAnchor(point.X, point.Y, point.Z, impact.CollisionRadius, view), view.Width, view.Height, view.Focal);
        }
    }

    private void DrawBolt(ITriangleRenderer renderer, Ff7BattleBoltState bolt, CameraView view)
    {
        if (bolt.Strikes is { } strikes)
        {
            foreach (Ff7BattleBoltStrike strike in strikes)
            {
                int frame = bolt.Frame - strike.StartedAt;
                if (frame is < 0 or >= 16)
                {
                    continue;
                }
                DrawBoltStrike(renderer, strike, frame, view);
            }
        }
        if (bolt.Sparks is { Count: > 0 } active)
        {
            foreach (Ff7BattleBoltSpark spark in active)
            {
                DrawBoltSpark(renderer, spark, view);
            }
        }
    }

    private void DrawBoltStrike(ITriangleRenderer renderer, Ff7BattleBoltStrike strike, int frame, CameraView view)
    {
        const string archivePath = "ff7/data/battle/magic/thunder/";
        shockwave ??= PcPolygonModel.Read(Read(MagicArchive(), archivePath + "thund_3.p"), vertexScale: 25);
        shockwaveTextures ??= [ReadMagicTexture(MagicArchive(), archivePath + "sonic_1.tex")];
        if (frame < 9)
        {
            lightning ??= LoadBillboard("kami_1.s", [archivePath + "thunde00.tex"], 5, _ => 0, TriangleBlend.Add);
            lightning.Draw(renderer, frame / 2, SpriteAnchor(strike.X, strike.Y, strike.Z, strike.CollisionRadius, view), view.Width, view.Height, view.Focal, scale: 2);
        }
        float scale = 1 + frame / 8f;
        float opacity = frame < 8 ? 1 : (16 - frame) / 8f;
        Matrix4x4 transform = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(strike.X, strike.Y, strike.Z);
        DrawModel(renderer, shockwave, shockwaveTextures, transform, view, BeginEffectMaterial(), opacity, effectBlendMode: 1);
    }

    private void DrawBoltSpark(ITriangleRenderer renderer, Ff7BattleBoltSpark spark, CameraView view)
    {
        const string archivePath = "ff7/data/battle/magic/thunder/";
        sparks ??= LoadBillboard(archivePath + "spark_1.s", [archivePath + "thunde01.tex"], 8, _ => 0, TriangleBlend.Add);
        sparks.Draw(renderer, spark.Frame, SpriteAnchor(spark.X, spark.Y, spark.Z, spark.CollisionRadius, view), view.Width, view.Height, view.Focal, scale: 2, flip: spark.Flip);
    }

    private void DrawCureParticle(ITriangleRenderer renderer, Ff7BattleCureKind kind, Ff7BattleCureParticle particle, CameraView view)
    {
        Ff7BattleBillboardRenderer particles = SharedParticleStrip(particle.Clut(kind), particle.AtlasY);
        particles.Draw(renderer, particle.Frame, SpriteAnchor(particle.X, particle.Y, particle.Z, 500, view), view.Width, view.Height, view.Focal, particle.Scale / 4096f);
    }

    private void DrawFireSprite(ITriangleRenderer renderer, Ff7BattleFireSprite sprite, CameraView view)
    {
        fire ??= LoadBillboard("fi_a01.s", ["fire00.tex", "fire01.tex"], Ff7BattleFireEffect.SpriteFrameCount, page => page switch
        {
            0x2C => 0,
            0x2D => 1,
            _ => throw new NotSupportedException($"FFVII Fire billboard uses unsupported texture page 0x{page:X4}.")
        }, TriangleBlend.Add);
        fire.Draw(renderer, sprite.Frame, SpriteAnchor(sprite.X, sprite.Y, sprite.Z, sprite.CollisionRadius, view), view.Width, view.Height, view.Focal);
    }

    private void DrawIceCrystal(ITriangleRenderer renderer, Ff7BattleIceCrystal crystal, int frame, CameraView view)
    {
        float opacity = Ff7BattleIceEffect.Opacity(frame);
        if (opacity == 0 || frame == 0)
        {
            return;
        }
        ice ??= LoadIce();
        Matrix4x4 transform = Matrix4x4.CreateScale(Ff7BattleIceEffect.Scale(frame, crystal.CollisionRadius)) * Matrix4x4.CreateTranslation(crystal.X, crystal.Y, crystal.Z);
        DrawModel(renderer, ice, [], transform, view, BeginEffectMaterial(), opacity, effectBlendMode: 1);
    }

    private Ff7BattleBillboardRenderer LoadBillboard(string name, string[] textures, int frames, Func<ushort, int> selectPage, TriangleBlend blend, bool nativePageOrigin = false, int? paletteOverride = null)
    {
        LgpArchive magic = MagicArchive();
        PcTexture[] pages = textures.Select(texture => ReadMagicTexture(magic, texture)).ToArray();
        Ff7BattleBillboardRenderer renderer = new(BattleBillboard.Read(Read(magic, name)), pages, selectPage, blend, paletteOverride, nativePageOrigin);
        if (renderer.FrameCount != frames)
        {
            throw new InvalidDataException($"FFVII battle billboard '{name}' differs from its native callback duration.");
        }
        return renderer;
    }

    private static bool ActorSelected(int? slot, ushort mask) => slot is >= 0 and < 16 && (mask & (1 << slot.Value)) != 0;

    private static Vector3 SpriteAnchor(short x, short y, short z, int radius, CameraView view)
    {
        return OffsetTowardCamera(view.Transform(new(x, y, z)), radius);
    }

    private static Vector3 OffsetTowardCamera(Vector3 point, int radius)
    {
        int x = (int)point.X;
        int y = (int)-point.Y;
        int z = (int)point.Z;
        float length = MathF.Sqrt((float)((double)x * x + (double)y * y + (double)z * z));
        if (length == 0)
        {
            return Vector3.Zero;
        }
        float unit = 4096f / length;
        int Shift(int component) => (int)((double)component * unit) * -radius >> 12;
        return new(x + Shift(x), -(y + Shift(y)), z + Shift(z));
    }

    private LgpArchive MagicArchive()
    {
        return magicArchive ?? throw new InvalidOperationException("FFVII battle effect presentation requires its original magic archive.");
    }

    private void DrawTranquilizer(ITriangleRenderer renderer, Ff7BattlePrimaryTranquilizerDraw draw, CameraView view)
    {
        Vector3 anchor = view.Transform(new(draw.X, draw.Y, draw.Z));
        SharedParticleStrip(0x7947, 0).Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, brightness: draw.Brightness / 128f);
    }

    private Ff7BattleBillboardRenderer SharedParticleStrip(ushort clut, byte atlasY)
    {
        if (particleStrips.TryGetValue((clut, atlasY), out Ff7BattleBillboardRenderer? particles))
        {
            return particles;
        }
        PcTexture texture = cureTexture ?? throw new InvalidOperationException("FFVII particles require the original shared battle effect texture.");
        IReadOnlyList<BattleBillboardQuad>[] frames = new IReadOnlyList<BattleBillboardQuad>[atlasY == 0x80 ? 8 : 9];
        for (int frame = 0; frame < frames.Length; frame++)
        {
            frames[frame] = [new(0, 0, -16, -16, (short)(frame % 8 * 32), atlasY, 0x3A, clut, 31, 31)];
        }
        particles = new(frames, [texture], _ => 0, TriangleBlend.Add);
        particleStrips.Add((clut, atlasY), particles);
        return particles;
    }

    private PcPolygonModel LoadIce()
    {
        return PcPolygonModel.Read(Read(MagicArchive(), "brizad.p"), vertexScale: 25);
    }

    private ActorModel LoadActor(string prefix)
    {
        if (actors.TryGetValue(prefix, out ActorModel? existing))
        {
            return existing;
        }
        ActorModelResources resources = resourceCache?.GetActor(prefix) ?? LoadActorResources(archive, prefix);
        ActorModel actor = new(resources.Data, resources.Parts, resources.Textures);
        actors.Add(prefix, actor);
        return actor;
    }

    private static ActorModelResources LoadActorResources(LgpArchive archive, string prefix)
    {
        long encodedBytes = 0;
        byte[] header = ReadPart("aa");
        BattleModelData data = BattleModelData.Read(header, ReadPart("da"));
        int textureCount = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24));
        if (textureCount is < 0 or > 10)
        {
            throw new InvalidDataException($"FFVII battle model '{prefix}' has invalid texture count.");
        }
        PcTexture[] textures = new PcTexture[textureCount];
        for (int index = 0; index < textures.Length; index++)
        {
            PcTexture texture = PcTexture.Read(ReadPart(EncodeLetters(2 + index)));
            textures[index] = Ff7BattleTextureName.EnemyName(prefix, index) is { } key ? archive.BindTexture(texture, key) : texture;
        }
        PcPolygonModel?[] parts = new PcPolygonModel?[data.Bones.Count];
        for (int index = 0; index < parts.Length; index++)
        {
            if (data.Bones[index].HasModel)
            {
                parts[index] = PcPolygonModel.Read(ReadPart(EncodeLetters(12 + index)));
            }
        }
        return new(data, parts, textures, encodedBytes);

        byte[] ReadPart(string suffix)
        {
            byte[] bytes = Read(archive, prefix + suffix);
            encodedBytes += bytes.Length;
            return bytes;
        }
    }

    internal sealed record ActorModelResources(BattleModelData Data, PcPolygonModel?[] Parts, PcTexture[] Textures, long EncodedBytes);

    private static BattleClipFrame Frame(IReadOnlyList<BattleClipFrame> clip, int frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        return clip[frame % clip.Count];
    }

    private static string EncodeLetters(int value)
    {
        return new([(char)('a' + value / 26), (char)('a' + value % 26)]);
    }

    private static byte[] Read(LgpArchive archive, string name)
    {
        IReadOnlyList<LgpEntry> entries = archive.Find(name);
        if (entries.Count != 1)
        {
            throw new InvalidDataException($"FFVII battle model resource '{name}' resolves to {entries.Count} members.");
        }
        return archive.ReadEntry(entries[0]);
    }

    private sealed class ActorModel(BattleModelData data, PcPolygonModel?[] parts, PcTexture[] textures)
    {
        private readonly Dictionary<(BattlePackedClip Pack, bool Weapon), IReadOnlyList<BattleClipFrame>> clips = [];
        private readonly Dictionary<int, PcPolygonModel> weapons = [];
        public BattleModelData Data => data;
        public PcPolygonModel?[] Parts => parts;
        public PcTexture[] Textures => textures;

        public bool HasWeaponClip(int index, BattleLimitAnimation? limit)
        {
            return PackedClip(index, true, limit) is { PackedData.Length: > 4 };
        }

        public IReadOnlyList<BattleClipFrame> GetClip(int index, bool weapon, BattleLimitAnimation? limit)
        {
            BattlePackedClip packed = PackedClip(index, weapon, limit) ?? throw new InvalidDataException($"FFVII battle clip {index} is absent from its model bank.");
            if (!clips.TryGetValue((packed, weapon), out IReadOnlyList<BattleClipFrame>? clip))
            {
                clip = BattleClipDecoder.Decode(packed);
                clips.Add((packed, weapon), clip);
            }
            return clip;
        }

        private BattlePackedClip? PackedClip(int index, bool weapon, BattleLimitAnimation? limit)
        {
            if (limit is not null && index >= BattleLimitAnimation.FirstClip)
            {
                IReadOnlyList<BattlePackedClip> overlay = weapon ? limit.Weapon : limit.Body;
                int relative = index - BattleLimitAnimation.FirstClip;
                return relative < overlay.Count ? overlay[relative] : null;
            }

            IReadOnlyList<BattlePackedClip> bank = weapon ? data.WeaponClips : data.BodyClips;
            return (uint)index < bank.Count ? bank[index] : null;
        }

        public PcPolygonModel GetWeapon(LgpArchive archive, string prefix, int index)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, 16);
            if (!weapons.TryGetValue(index, out PcPolygonModel? weapon))
            {
                weapon = PcPolygonModel.Read(Read(archive, prefix + EncodeLetters(62 + index)));
                weapons.Add(index, weapon);
            }
            return weapon;
        }
    }

    private readonly record struct ModelColorBlend(byte Red, byte Green, byte Blue, byte OriginalWeight);

    private readonly record struct CameraView(Vector3 Position, Vector3 Right, Vector3 Up, Vector3 Forward, int Width, int Height, float Focal, Vector2 ProjectionShift, int NativeFocal)
    {
        public static CameraView Create(SceneCameraPlacement camera, int width, int height)
        {
            BattleCameraBasis basis = BattleCameraBasis.Create(camera);
            int nativeFocal = camera.FocalLength ?? 512;
            if (camera.NativeDrawArea)
            {
                PixelBounds projection = CrossoverNativeSpriteRenderer.NativeProjectionBounds(width, height);
                Vector2 scale = new(projection.Width / 320f, projection.Height / (float)CrossoverNativeSpriteRenderer.NativeDrawHeight);
                Vector2 centerOffset = new(projection.X + projection.Width / 2f - width / 2f, projection.Y + projection.Height / 2f - height / 2f);
                float focal = nativeFocal * scale.X;
                return new(basis.Position, basis.Right, basis.Up * (scale.Y / scale.X), basis.Forward, width, height, focal, (camera.ScreenOffset * scale + centerOffset) / focal, nativeFocal);
            }
            return new(basis.Position, basis.Right, basis.Up, basis.Forward, width, height, nativeFocal * height / 240f, camera.ScreenOffset / nativeFocal, nativeFocal);
        }

        public Vector3 Transform(Vector3 world)
        {
            return TransformDirection(world - Position);
        }

        public Vector3 TransformDirection(Vector3 relative)
        {
            float depth = Vector3.Dot(relative, Forward);
            return new(Vector3.Dot(relative, Right) + ProjectionShift.X * depth, Vector3.Dot(relative, Up) - ProjectionShift.Y * depth, depth);
        }
    }
}
