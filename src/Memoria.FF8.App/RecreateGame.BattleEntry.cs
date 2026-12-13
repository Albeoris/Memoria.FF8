using System.Diagnostics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private const long LargeBattleEntryYoungPromotionBytes = 128L * 1024 * 1024;
    private sealed record BattleEntryTextures(BattleSession Battle, BattleAssets Assets, long Generation, bool Filtering, IReadOnlyList<PixelImage> Images, int StageImageCount, IReadOnlyList<PixelImage> StatusImages, PreparedBattleEffectImages? EffectImages, Dictionary<PixelImage, PreparedBc7Upload>? DecodedUploads);
    private sealed record BattleEntryArtworkRequest(MonoGameUiCanvas Canvas, ResourceService Resources, long CatalogGeneration, bool PreparePointer);
    private sealed record BattleEntryArtwork(BattleEntryArtworkRequest Request, NativeMenuArtwork Artwork, NativeMenuPointer? Pointer);
    private sealed record PreparedBattlePresentation(GameWorld.PreparedBattleEntry Entry, BattleScenePresentation Scene, BattleEntryTextures Textures, BattleEntryArtwork? Artwork, Action? PublishSounds, double PreparationMilliseconds);

    private NativeBattleEntryTransition? battleEntryTransition;
    private Task<PreparedBattlePresentation>? battleEntryPreparation;
    private Task<BattleEntryTextures>? battleEntryTexturePreparation;
    private Task<PreparedBattlePresentation>? autoPlayBattleEntryPreparation;
    private Texture2D? autoPlayBattleEntrySurface;
    private double? lastAutoPlayBattleAdmissionMilliseconds;
    private Texture2D? battleEntryCapture;
    private Texture2D? battleEntryGradient;
    private RenderTarget2D? battleEntryPrevious;
    private RenderTarget2D? battleEntryNext;
    private int battleEntryRenderedCounter;
    private readonly BlendState battleEntryAdditive = new() { ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One, AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.One };
    private readonly RasterizerState battleEntryScissor = new() { CullMode = CullMode.None, ScissorTestEnable = true };
    private long battleEntryCallbackStarted;
    private long battleEntryStarted;
    private BattleEntryTextures? battlePreload;
    private BattleEntryGcObservation? battleEntryGcStart;
    private (BattleSession Battle, BattleEntryGcObservation? BeforePublication, bool ExpandedFieldRoster)? battleEntryCollection;

    internal readonly record struct BattleEntryGcObservation(int FullCollections, int YoungCollections, long FullBlockingIndex)
    {
        internal int? Gen1Collections { get; init; }

        internal static BattleEntryGcObservation? Capture()
        {
            int full = GC.CollectionCount(2);
            int gen1 = GC.CollectionCount(1);
            int young = GC.CollectionCount(0) - full;
            long fullBlocking = GC.GetGCMemoryInfo(GCKind.FullBlocking).Index;
            int? stableGen1 = GC.CollectionCount(1) == gen1 ? gen1 : null;
            return GC.CollectionCount(2) == full ? new(full, young, fullBlocking) { Gen1Collections = stableGen1 } : null;
        }
    }

    internal readonly record struct BattleEntryPromotion(int Generation, bool Concurrent, long PromotedBytes, long Gen1Bytes)
    {
        internal long CollectionIndex { get; init; }
        internal long Gen1BeforeBytes { get; init; }

        internal static BattleEntryPromotion From(GCMemoryInfo collection)
        {
            if (collection.Index == 0)
            {
                return default;
            }
            GCGenerationInfo gen1 = collection.GenerationInfo[1];
            return new(collection.Generation, collection.Concurrent, collection.PromotedBytes, gen1.SizeAfterBytes)
            {
                CollectionIndex = collection.Index,
                Gen1BeforeBytes = gen1.SizeBeforeBytes
            };
        }
    }

    private void BeginBattleEntry()
    {
        battleEntryCollection = null;
        battleEntryGcStart = BattleEntryGcObservation.Capture();
        ushort flags = world!.CaptureBattleEntryFlags();
        NativeBattleEntryTransition transition = world.CreateBattleEntryTransition();
        int formation = session.State.PendingBattleEncounter!.Formation;
        NativeBattleMusicEntryPreparation music = world.BeginBattleEntryMusic(formation, flags);
        BattleAtbMode mode = session.State.GameplayPreferences.AtbMode;
        byte seed = (byte)System.Security.Cryptography.RandomNumberGenerator.GetInt32(256);
        UploadField(gameplayClock.Total);
        battleEntryCapture = PresentedFieldTexture;
        battleEntryPrevious?.Dispose();
        battleEntryNext?.Dispose();
        battleEntryPrevious = null;
        battleEntryNext = null;
        if (battleEntryCapture is { } capture)
        {
            battleEntryPrevious = new RenderTarget2D(GraphicsDevice, capture.Width, capture.Height);
            battleEntryNext = new RenderTarget2D(GraphicsDevice, capture.Width, capture.Height);
        }
        battleEntryRenderedCounter = -1;
        battleEntryStarted = Stopwatch.GetTimestamp();
        battleEntryCallbackStarted = battleEntryStarted;
        IsFixedTimeStep = false;
        if (battleEntryGradient is null)
        {
            battleEntryGradient = new Texture2D(GraphicsDevice, 256, 1);
            Color[] gradient = new Color[256];
            for (int index = 0; index < gradient.Length; index++)
            {
                gradient[index] = new Color(0, 0, 0, 192 * (255 - index) / 255);
            }
            battleEntryGradient.SetData(gradient);
        }
        // Until completion, only the captured texture is presented. The worker exclusively owns
        // resource preparation; publication, audio callbacks and GPU work remain on the game thread.
        GameWorld entryWorld = world;
        bool filtering = uiPreferences.Graphics.TextureFiltering;
        bool useGpu = battleGpu is not null;
        BattleEntryArtworkRequest? artwork = CaptureBattleEntryArtworkRequest();
        BattleEffectTexturePreparationSource? effectSource = useGpu ? resourceHost?.CaptureBattleEffectTexturePreparation() : null;
        TaskCompletionSource<BattleEntryTextures> textures = new(TaskCreationOptions.RunContinuationsAsynchronously);
        battleEntryTexturePreparation = textures.Task;
        battleEntryPreparation = QueueBattlePresentation(entryWorld, () => entryWorld.PrepareCommittedBattleEntry(formation, flags, seed, mode, music), filtering, useGpu, artwork, effectSource, textures.SetResult);
        battleEntryTransition = transition;
    }

    private Task<PreparedBattlePresentation> QueueBattlePresentation(GameWorld entryWorld, Func<GameWorld.PreparedBattleEntry> prepare, bool filtering, bool useGpu, BattleEntryArtworkRequest? artworkRequest, BattleEffectTexturePreparationSource? effectSource, Action<BattleEntryTextures>? publishTextures = null)
    {
        TaskCompletionSource<PreparedBattlePresentation> publication = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<IReadOnlyCollection<uint>, Action>? prepareSounds = fieldAudio?.CaptureBattleSoundPreparation();
        _ = Task.Run(() =>
        {
            try
            {
                PreparedBattlePresentation prepared = PrepareBattlePresentation(entryWorld, prepare, filtering, useGpu, artworkRequest, effectSource, publishTextures, prepareSounds, out Action? prepareOpening);
                publication.SetResult(prepared);
                // Encoded versions share this worker without becoming a condition for party reveal.
                prepareOpening?.Invoke();
            }
            catch (Exception exception)
            {
                if (!publication.TrySetException(exception))
                {
                    Console.Error.WriteLine(exception);
                }
            }
        });
        return publication.Task;
    }

    private PreparedBattlePresentation PrepareBattlePresentation(GameWorld entryWorld, Func<GameWorld.PreparedBattleEntry> prepare, bool filtering, bool useGpu, BattleEntryArtworkRequest? artworkRequest, BattleEffectTexturePreparationSource? effectSource, Action<BattleEntryTextures>? publishTextures, Func<IReadOnlyCollection<uint>, Action>? prepareSounds, out Action? prepareOpening)
    {
        long start = Stopwatch.GetTimestamp();
        GameWorld.PreparedBattleEntry entry = prepare();
        BattleDefinition definition = entry.Battle.ReadDefinition();
        BattleAssets assets = entryWorld.BattleResources;
        IReadOnlySet<int> guardianEffects = InstalledBattlePresentation.PrepareActionResources(entry.Battle, definition, entryWorld.ValidationAssets);
        BattleScenePresentation scene = new(assets, definition);
        try
        {
            if (guardianEffects.Count != 0)
            {
                scene.RetainBattleContent(effectSource);
            }
            IReadOnlyList<PixelImage> images = scene.PrepareEntryTextures(definition.StageId!.Value, filtering, useGpu, out int stageImageCount);
            IReadOnlyList<PixelImage> statusImages = useGpu ? scene.PrepareEntryStatusTextures(entry.Battle, definition) : [];
            PreparedBattleEffectImages? effectImages = effectSource?.Prepare(guardianEffects, definition.NativeCommonEffectTexture, entryWorld.ValidationAssets, entry.Battle.HasNativeGilgameshSupport);
            Dictionary<PixelImage, PreparedBc7Upload>? decodedUploads = null;
#if MEMORIA_DX12
            if (effectImages is not null)
            {
                decodedUploads = PreparedBc7Upload.Prepare(effectImages.PreloadOrder.Where(image => !GpuTriangleRenderer.CanPreloadDx12BlockTexture(image)), PreparedBc7Upload.MaximumDecodedBytes + effectImages.GilgameshOpeningBytes);
            }
#endif
            BattleEntryTextures textures = new(entry.Battle, assets, assets.TextureGeneration, filtering, images, stageImageCount, statusImages, effectImages, decodedUploads);
            publishTextures?.Invoke(textures);
            EnsureLiveMenuCatalog();
            BattleEntryArtwork? artwork = PrepareBattleEntryArtwork(artworkRequest, definition);
            Action? publishSounds = prepareSounds?.Invoke(entry.Battle.ReadInitialAttackSoundEffects());
            entry.Battle.PrepareInitialAttackPreview();
            if (useGpu)
            {
                entry.Battle.PrepareInitialStagePackets();
            }
            prepareOpening = scene.CaptureEdenOpeningPreparation(entry.Battle, guardianEffects, entryWorld.ValidationAssets);
            return new(entry, scene, textures, artwork, publishSounds, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        catch
        {
            scene.ReleaseBattleContent();
            throw;
        }
    }

    private BattleEntryArtworkRequest? CaptureBattleEntryArtworkRequest()
    {
        return uiCanvas is { } canvas && resourceHost?.Resources is { } resources ? new(canvas, resources, resources.CatalogGeneration, canvas.NeedsBattlePointer) : null;
    }

    private static BattleEntryArtwork? PrepareBattleEntryArtwork(BattleEntryArtworkRequest? request, BattleDefinition definition)
    {
        if (request is null || request.Resources.CatalogGeneration != request.CatalogGeneration)
        {
            return null;
        }
        try
        {
            NativeMenuArtwork artwork = NativeMenuArtwork.LoadForCurrentPublication(request.Resources);
            BattleHudElement.PrepareBattleStatusArtwork(artwork);
            _ = artwork.GetIcon(6);
            _ = artwork.GetIcon(6, 5);
            if (definition.MagicVitals is { } vitals)
            {
                foreach (BattleCombatantDefinition player in definition.Combatants)
                {
                    if (player.IsPlayer && player.InitialActive && player.MagicRecordId is int row && (uint)row < vitals.Records.Length && vitals.Records[row].CharacterId < NativeMenuArtwork.CharacterCount)
                    {
                        _ = artwork.GetCharacterPortrait(vitals.Records[row].CharacterId);
                    }
                }
            }
            return new(request, artwork, request.PreparePointer ? artwork.ReadPointer() : null);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private void PublishBattleEntryArtwork(PreparedBattlePresentation prepared)
    {
        if (prepared.Artwork is { } artwork && ReferenceEquals(artwork.Request.Canvas, uiCanvas))
        {
            BattleEntryArtworkRequest request = artwork.Request;
            request.Canvas.AdoptBattleArtwork(request.CatalogGeneration, artwork.Artwork);
            if (artwork.Pointer is { } pointer)
            {
                request.Canvas.AdoptBattlePointer(request.CatalogGeneration, pointer);
            }
        }
    }

    private async ValueTask PrepareRenderedAutoPlayBattleEntry(GameWorld entryWorld, BattleAtbMode mode, byte seed)
    {
        AutoPlayController owner = autoPlay!;
        GameWorld.AutoPlayBattleAdmission admission;
        using (diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.AutoPlayBattleAdmissionForeground))
        {
            admission = entryWorld.CaptureAutoPlayBattleAdmission();
        }
        autoPlayBattleEntrySurface = PresentedFieldTexture;
        bool filtering = uiPreferences.Graphics.TextureFiltering;
        bool useGpu = battleGpu is not null;
        BattleEntryArtworkRequest? artwork = CaptureBattleEntryArtworkRequest();
        BattleEffectTexturePreparationSource? effectSource = useGpu ? resourceHost?.CaptureBattleEffectTexturePreparation() : null;
        autoPlayBattleEntryPreparation = QueueBattlePresentation(entryWorld, () => entryWorld.PrepareBattleEntry(admission.Occurrence.Formation, admission.Flags, seed, mode), filtering, useGpu, artwork, effectSource);
        PreparedBattlePresentation? prepared = null;
        try
        {
            prepared = await autoPlayBattleEntryPreparation;
            if (!ReferenceEquals(world, entryWorld) || !ReferenceEquals(autoPlay, owner))
            {
                throw new OperationCanceledException("The autoplay battle no longer owns its original scene.");
            }
            using DiagnosticHostPhaseTiming.Scope publication = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.AutoPlayBattleAdmissionForeground);
            entryWorld.PublishAutoPlayBattleAdmission(admission, prepared.Entry);
            prepared.PublishSounds?.Invoke();
            PublishBattleEntryArtwork(prepared);
            lastAutoPlayBattleAdmissionMilliseconds = prepared.PreparationMilliseconds;
            prepared.Scene.RetainPreparedEffectImages(prepared.Textures.EffectImages);
            EnsureBattleHud(prepared.Entry.Battle, prepared.Scene);
            BeginBattleEntryTexturePreload(prepared.Textures);
        }
        finally
        {
            if (prepared is not null && !ReferenceEquals(prepared.Scene, battleScene))
            {
                prepared.Scene.ReleaseBattleContent();
            }
            autoPlayBattleEntryPreparation = null;
            autoPlayBattleEntrySurface = null;
        }
    }

    private void UpdateBattleEntry(GameTime gameTime)
    {
        long started = Stopwatch.GetTimestamp();
        presentationPacer.RequestFrameLimit(uiPreferences.FieldFps);
        updateFrames++;
        if (options.ExitAfterFrames is int frames && updateFrames >= frames || options.ExitAfterSeconds is double duration && gameTime.TotalGameTime.TotalSeconds >= duration)
        {
            ExitGame();
        }
        NativeBattleEntryTransition transition = battleEntryTransition!;
        if (battleEntryTexturePreparation is { IsCompletedSuccessfully: true } prepared)
        {
            battleEntryTexturePreparation = null;
            BeginBattleEntryTexturePreload(prepared.Result);
        }
        AdvanceBattleEntryTexturePreload(battlePreload?.Battle);
        if (Stopwatch.GetElapsedTime(battleEntryCallbackStarted).TotalMilliseconds >= NativeBattleEntryTransition.CallbackMilliseconds)
        {
            if (!transition.Current.Complete)
            {
                transition.Advance();
                battleEntryCallbackStarted = Stopwatch.GetTimestamp();
            }
            // A worker can finish after the texture task check at the start of this update.
            // Admit its queue before publication and finish stage pages during the wipe.
            else if (battleEntryPreparation!.IsCompleted &&
                (!battleEntryPreparation.IsCompletedSuccessfully || battleEntryTexturePreparation is null && battleGpu?.HasBattleStageTexturePreload != true))
            {
                FinishBattleEntry();
            }
        }
        if (battleEntryPreparation?.IsFaulted == true)
        {
            FinishBattleEntry();
        }
        fieldAudio?.Update();
        base.Update(gameTime);
        metrics.Update(started);
    }

    private void FinishBattleEntry()
    {
        PreparedBattlePresentation? prepared = null;
        try
        {
            prepared = battleEntryPreparation!.GetAwaiter().GetResult();
            bool blackPresented = battleEntryRenderedCounter == battleEntryTransition!.CompletionCounter;
            BattleEntryGcObservation? beforePublication = blackPresented ? BattleEntryGcObservation.Capture() : null;
            BattleSession entry = prepared.Entry.Battle;
            bool expandedFieldRoster = blackPresented && session.State.PendingBattleEncounter is { SourceScene: SceneKind.Field } &&
                IsExpandedBattleEntryRoster(entry.Combatants.Count(actor => actor.IsActive && actor.IsPlayer), entry.Combatants.Count(actor => actor.IsActive && !actor.IsPlayer));
            world!.PublishPreparedBattleEntry(prepared.Entry);
            prepared.PublishSounds?.Invoke();
            PublishBattleEntryArtwork(prepared);
            prepared.Scene.RetainPreparedEffectImages(prepared.Textures.EffectImages);
            EnsureBattleHud(world.Battle!, prepared.Scene);
            SynchronizeBattleAudio();
            if (blackPresented)
            {
                battleEntryCollection = (entry, beforePublication, expandedFieldRoster);
            }
            Console.WriteLine(FormattableString.Invariant($"battle-entry preparation-ms={prepared.PreparationMilliseconds:F3} transition-ms={Stopwatch.GetElapsedTime(battleEntryStarted).TotalMilliseconds:F3}"));
        }
        catch (Exception exception) when (exception is Memoria.FF8.Events.EventScriptException or NotSupportedException or IOException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            CancelBattleEntryTexturePreload();
            fieldFaulted = true;
            CaptureErrorIncident(exception, "battle entry");
            error = exception.Message;
            Console.Error.WriteLine(exception);
        }
        finally
        {
            if (prepared is not null && !ReferenceEquals(prepared.Scene, battleScene))
            {
                prepared.Scene.ReleaseBattleContent();
            }
            battleEntryTransition = null;
            battleEntryPreparation = null;
            battleEntryTexturePreparation = null;
            battleEntryCapture = null;
            appliedFrameLimit = null;
            ResetElapsedTime();
        }
    }

    private void CollectAfterBattleEntryPresent()
    {
        if (battleEntryCollection is not { } pending)
        {
            return;
        }
        battleEntryCollection = null;
        BattleSession entry = pending.Battle;
        if (!ReferenceEquals(entry, ActiveBattle) || entry.NativeHostCallbacks != 0 ||
            ReferenceEquals(entry, texturePresentedBattle) && battleScene?.PresentedNativeFrame?.StageResourceId is not null)
        {
            return;
        }
        // The native blank has presented and its render allocations are now visible to the collector.
        BattleEntryGcObservation? blackPresent = BattleEntryGcObservation.Capture();
        int generation = 0;
        GCCollectionMode mode = SelectBattleEntryCollectionMode(battleEntryGcStart, pending.BeforePublication, blackPresent);
        if (pending.ExpandedFieldRoster && blackPresent is { } black)
        {
            GCMemoryInfo latest = GC.GetGCMemoryInfo();
            if (SelectBattleEntryGeneration1(pending.BeforePublication, black, ReadBattleEntryPromotion(latest)) &&
                GC.CollectionCount(1) == black.Gen1Collections && GC.CollectionCount(2) == black.FullCollections && GC.CollectionCount(0) - black.FullCollections == black.YoungCollections &&
                GC.GetGCMemoryInfo().Index == latest.Index)
            {
                // Gen1 also collects Gen0. Make one request while the black surface is displayed.
                generation = 1;
                mode = GCCollectionMode.Forced;
            }
        }
        int collections = GC.CollectionCount(0);
        GC.Collect(generation, mode, blocking: true, compacting: false);
        if (GC.CollectionCount(0) != collections)
        {
            ResetElapsedTime();
        }
    }

    internal static bool IsExpandedBattleEntryRoster(int allies, int enemies)
    {
        const int nativeAllies = 3;
        const int nativeEnemies = 4;
        return allies > nativeAllies && enemies > nativeEnemies;
    }

    internal static bool SelectBattleEntryGeneration1(BattleEntryGcObservation? beforePublication, BattleEntryGcObservation black, BattleEntryPromotion latest)
    {
        return beforePublication is { Gen1Collections: int gen1 } before && black.Gen1Collections == gen1 && black.FullCollections == before.FullCollections &&
            latest is { Generation: 0, Concurrent: false, PromotedBytes: >= LargeBattleEntryYoungPromotionBytes, Gen1Bytes: >= LargeBattleEntryYoungPromotionBytes };
    }

    internal static BattleEntryPromotion ReadBattleEntryPromotion(GCMemoryInfo latest)
    {
        BattleEntryPromotion observed = BattleEntryPromotion.From(latest);
        if (observed is not { Generation: 2, Concurrent: true })
        {
            return observed;
        }
        return SelectRetainedBattleEntryPromotion(observed, BattleEntryPromotion.From(GC.GetGCMemoryInfo(GCKind.Ephemeral)), GC.GetGCMemoryInfo(GCKind.FullBlocking).Index);
    }

    internal static BattleEntryPromotion SelectRetainedBattleEntryPromotion(BattleEntryPromotion latest, BattleEntryPromotion ephemeral, long fullBlockingIndex)
    {
        // A background full collection can leave the entire preceding Gen0 promotion resident in Gen1.
        return latest is { Generation: 2, Concurrent: true } && ephemeral is { Generation: 0, Concurrent: false, CollectionIndex: > 0 } &&
            fullBlockingIndex < ephemeral.CollectionIndex && ephemeral.CollectionIndex < latest.CollectionIndex &&
            latest.Gen1BeforeBytes == latest.Gen1Bytes && latest.Gen1Bytes == ephemeral.Gen1Bytes ? ephemeral : latest;
    }

    internal static GCCollectionMode SelectBattleEntryCollectionMode(BattleEntryGcObservation? wipeStart, BattleEntryGcObservation? beforePublication, BattleEntryGcObservation? blackPresent)
    {
        // A full collection increments the Gen0 counter too. A new background full collection during publication can leave young objects for the first visible frame.
        if (wipeStart is { } start && beforePublication is { } before && blackPresent is { } present &&
            present.FullCollections - before.FullCollections == 1 && present.FullBlockingIndex == before.FullBlockingIndex &&
            present.YoungCollections == start.YoungCollections)
        {
            return GCCollectionMode.Forced;
        }
        return GCCollectionMode.Optimized;
    }

    private void BeginBattleEntryTexturePreload(BattleEntryTextures prepared)
    {
        CancelBattleEntryTexturePreload();
        if (battleGpu is null || prepared.Assets.TextureGeneration != prepared.Generation)
        {
            return;
        }
        PreparedBattleEffectImages? effectImages = prepared.EffectImages?.Source.IsCurrent == true ? prepared.EffectImages : null;
        IReadOnlyList<PixelImage> images = effectImages is null && prepared.StatusImages.Count == 0 ? prepared.Images :
            [.. prepared.Images.Take(prepared.StageImageCount), .. prepared.StatusImages, .. effectImages?.PreloadOrder ?? [], .. prepared.Images.Skip(prepared.StageImageCount)];
        if (images.Count == 0)
        {
            return;
        }
        battlePreload = prepared with { EffectImages = effectImages, DecodedUploads = null };
        battleGpu.BeginBattleTexturePreload(images, effectImages is null ? null : prepared.DecodedUploads, prepared.StageImageCount);
    }

    private void AdvanceBattleEntryTexturePreload(BattleSession? active)
    {
        if (battlePreload is not { } prepared)
        {
            return;
        }
        if (!ReferenceEquals(prepared.Battle, active) || prepared.Assets.TextureGeneration != prepared.Generation ||
            prepared.EffectImages?.Source.IsCurrent == false || uiPreferences.Graphics.TextureFiltering != prepared.Filtering || prepared.Battle.NativeEntryReady || battleGpu?.HasBattleTexturePreload != true)
        {
            CancelBattleEntryTexturePreload();
            return;
        }
        battleGpu.AdvanceBattleTexturePreload();
    }

    private void CancelBattleEntryTexturePreload()
    {
        battleGpu?.CancelBattleTexturePreload();
        battlePreload = null;
    }

    private void DrawBattleEntry(GameTime gameTime)
    {
        if (battleEntryCapture is not { IsDisposed: false } || battleEntryPrevious is not { IsDisposed: false } || battleEntryNext is not { IsDisposed: false })
        {
            DrawHeldSurface(gameTime, null);
            return;
        }
        while (battleEntryRenderedCounter < battleEntryTransition!.Counter)
        {
            RenderBattleEntryCallback(battleEntryTransition.Sample(battleEntryRenderedCounter + 1));
        }
        DrawHeldSurface(gameTime, battleEntryPrevious!);
    }

    private void DrawHeldSurface(GameTime gameTime, Texture2D? surface, float blackOpacity = 0)
    {
        Rectangle bounds = GraphicsDevice.Viewport.Bounds;
        BeginMeasuredFrame();
        GraphicsDevice.Clear(Color.Black);
        text.BeginFrame();
        batch.Begin(samplerState: SamplerState.LinearClamp);
        if (surface is { IsDisposed: false })
        {
            PixelBounds fit = ViewportLayout.Fit(surface.Width, surface.Height, bounds.Width, bounds.Height);
            batch.Draw(surface, new Rectangle(fit.X, fit.Y, fit.Width, fit.Height), Color.White * (1f - blackOpacity));
        }
        DrawFps(bounds);
        if (authoringExitRequested)
        {
            DrawLocalizationAuthoring(bounds);
        }
        DrawWindowCloseConfirmation(bounds);
        batch.End();
        CapturePresentedFrame(gameTime);
        base.Draw(gameTime);
        metrics.Draw();
    }

    private void RenderBattleEntryCallback(NativeBattleEntryTransitionFrame frame)
    {
        RenderTargetBinding[] previousTargets = GraphicsDevice.GetRenderTargets();
        Rectangle previousScissor = GraphicsDevice.ScissorRectangle;
        GraphicsDevice.SetRenderTarget(battleEntryNext);
        float scaleX = battleEntryNext!.Width / 640f;
        float scaleY = battleEntryNext.Height / 480f;
        Vector2 origin = new(0, 16 * scaleY);
        Rectangle crop = new(0, (int)origin.Y, battleEntryNext.Width, (int)(448 * scaleY));
        Rectangle source = new(0, battleEntryCapture!.Height / 30, battleEntryCapture.Width, battleEntryCapture.Height * 14 / 15);
        GraphicsDevice.Clear(Color.Black);
        GraphicsDevice.ScissorRectangle = crop;
        batch.Begin(samplerState: SamplerState.LinearClamp, rasterizerState: battleEntryScissor);
        batch.Draw(pixel, crop, new Color(frame.ClearGray, frame.ClearGray, frame.ClearGray));
        if (frame.CopyCapture)
        {
            Texture2D previous = battleEntryRenderedCounter < 0 ? battleEntryCapture : battleEntryPrevious!;
            batch.Draw(previous, crop, source, Color.White);
        }
        batch.End();
        batch.Begin(blendState: battleEntryAdditive, samplerState: SamplerState.LinearClamp, rasterizerState: battleEntryScissor);
        foreach (NativeBattleEntryQuad quad in frame.Quads)
        {
            Vector2 position = origin + new Vector2(quad.X * scaleX, quad.Y * scaleY);
            Vector2 scale = new(quad.Width * scaleX / source.Width, quad.Height * scaleY / source.Height);
            batch.Draw(battleEntryCapture, position, source, new Color(quad.Gray, quad.Gray, quad.Gray, (byte)255), 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        }
        batch.End();
        batch.Begin(blendState: BlendState.NonPremultiplied, samplerState: SamplerState.LinearClamp, rasterizerState: battleEntryScissor);
        foreach (NativeBattleEntryWipeRow row in frame.WipeRows)
        {
            if (row.X0 == row.X1)
            {
                continue;
            }
            Vector2 position = origin + new Vector2(Math.Min(row.X0, row.X1) * scaleX, row.Y * scaleY);
            Vector2 scale = new(Math.Abs(row.X1 - row.X0) * scaleX / 256, scaleY);
            batch.Draw(battleEntryGradient!, position, null, Color.White, 0, Vector2.Zero, scale, row.X1 < row.X0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
        }
        batch.End();
        GraphicsDevice.SetRenderTargets(previousTargets);
        GraphicsDevice.ScissorRectangle = previousScissor;
        (battleEntryPrevious, battleEntryNext) = (battleEntryNext, battleEntryPrevious);
        battleEntryRenderedCounter = frame.Counter;
    }

    private void DisposeBattleEntry()
    {
        battleEntryCollection = null;
        CancelBattleEntryTexturePreload();
        Task<PreparedBattlePresentation>? pending = battleEntryPreparation ?? autoPlayBattleEntryPreparation;
        if (pending is not null)
        {
            try
            {
                PreparedBattlePresentation prepared = pending.GetAwaiter().GetResult();
                if (!ReferenceEquals(prepared.Scene, battleScene))
                {
                    prepared.Scene.ReleaseBattleContent();
                }
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
            }
        }
        battleEntryTransition = null;
        battleEntryPreparation = null;
        autoPlayBattleEntryPreparation = null;
        battleEntryGradient?.Dispose();
        battleEntryPrevious?.Dispose();
        battleEntryNext?.Dispose();
        battleEntryAdditive.Dispose();
        battleEntryScissor.Dispose();
    }
}
