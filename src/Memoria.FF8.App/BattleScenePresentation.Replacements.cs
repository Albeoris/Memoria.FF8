using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class BattleScenePresentation
{
    private (BattleStage Stage, object[] Materials, IReadOnlyList<NativeBattleTextureReplacement> Replacements)? stageReplacementBinding;
    private BattleStage? boundStage;
    private ImmutableArray<NativeBattlePreparedActor> boundActors;
    private long boundTextureGeneration;
    private NativeBattleTextureReplacement[] boundReplacements = [];
    private int[] animatedStageSlots = [];
    private PreparedBattleEffectImages? preparedEffectImages;
    private BattleEffectTexturePreparationSource? battleContentSource;
    private DemasterTextureResolver.BattleContentRetention? battleContentRetention;
    private NativeBattleEffectTextureSource? encounterEffectTextures;
    private BattleResourceLease<BattleStage>? stageLease;
    private int? leasedStageId;

    private BattleStage ReadStage(int stageId)
    {
        if (leasedStageId != stageId)
        {
            BattleResourceLease<BattleStage> next = LiveAssets.AcquireStage(stageId);
            try
            {
                _ = next.Value;
            }
            catch
            {
                next.Dispose();
                throw;
            }
            stageLease?.Dispose();
            stageLease = next;
            leasedStageId = stageId;
        }
        return stageLease!.Value;
    }

    internal void RetainBattleContent(BattleEffectTexturePreparationSource? source)
    {
        if (battleContentRetention is not null || source?.CreateBattleContentRetention() is not { } retained)
        {
            return;
        }
        battleContentRetention = retained;
        battleContentSource = source;
        encounterEffectTextures = LiveAssets.CreateEncounterEffectTextureSource(retained);
    }

    internal void ReleaseBattleContent(bool retireArena = true)
    {
        modelTexturePublication?.Retire(renderer);
        modelTexturePublication = null;
        battleContentRetention?.Dispose();
        encounterEffectTextures?.Dispose();
        battleContentRetention = null;
        encounterEffectTextures = null;
        battleContentSource = null;
        if (retireArena)
        {
            stageLease?.Dispose();
            stageLease = null;
            leasedStageId = null;
            foreach (BattleResourceLease<BattleModel> model in enemyModelLeases.Values)
            {
                model.Dispose();
            }
            enemyModelLeases.Clear();
            models.Clear();
            weapons.Clear();
            activeVisualModels.Clear();
            replacementBindings.Clear();
            stageReplacementBinding = null;
            boundStage = null;
            boundActors = default;
            boundReplacements = [];
            animatedStageSlots = [];
            renderedModelReplacements = null;
        }
    }

    internal Action? CaptureEdenOpeningPreparation(BattleSession battle, IReadOnlySet<int> guardianEffects, GameAssets game)
    {
        if (!guardianEffects.Contains(NativeBattleEffectIdentity.IndexFromBindingEffect(NativeBattlePcTextureUploadSource.EdenEffect)) ||
            battleContentSource is not { HasCurrentCatalog: true } source || battleContentRetention is not { IsActive: true } retention ||
            battle.Presentation?.NativeEffectMemory?.Textures is not { } entryTextures)
        {
            return null;
        }
        try
        {
            NativeBattleEffectBinding binding = game.ReadBattleEffectBinding(NativeBattlePcTextureUploadSource.EdenEffect);
            ImmutableArray<byte> edge = NativeBattlePcTextureUploadSource.CaptureEdenOpeningEdge(entryTextures);
            return () => source.PrepareEdenOpening(retention, binding, edge);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private INativeBattleEffectTextureSource CurrentEffectTextureSource()
    {
        if (battleContentSource?.HasCurrentCatalog == false)
        {
            ReleaseBattleContent(retireArena: false);
        }
        return recordingEffectTextures ?? encounterEffectTextures ?? LiveAssets.EffectTextureSource;
    }

    internal void RetainPreparedEffectImages(PreparedBattleEffectImages? prepared)
    {
        preparedEffectImages = prepared?.Source.IsCurrent == true ? prepared : null;
    }

    internal IReadOnlyList<PixelImage> PrepareEntryTextures(int stageId, bool filtering, bool useGpu, out int stageImageCount, Action<PixelImage>? deferFallback = null)
    {
        IReadOnlyList<NativeBattleTextureReplacement> stage = PrepareStageReplacements(ReadStage(stageId));
        foreach (NativeBattleTextureReplacement replacement in stage)
        {
            bool wholePage = CanPreloadStagePage(replacement);
            PrepareFallback(replacement.Image, wholePage);
            if (replacement.Animation is { } animation)
            {
                foreach (PixelImage frame in animation.Frames.Skip(1))
                {
                    PrepareFallback(frame, wholePage);
                }
            }
        }
        if (!useGpu)
        {
            stageImageCount = 0;
            return [];
        }
        const long maximumBytes = 256L * 1024 * 1024;
        const int maximumImages = 64;
        StageTexturePreload stagePlan = PlanEntryStageTextures(stage, maximumImages, maximumBytes);
        long bytes = stagePlan.Bytes;
        List<PixelImage> result = new(stagePlan.Images);
        HashSet<PixelImage> seen = new(result, ReferenceEqualityComparer.Instance);
        stageImageCount = result.Count;
        foreach (BattleModel? model in models.Values.Concat(weapons.Values))
        {
            if (model?.Textures is not ResourceTextureList textures)
            {
                continue;
            }
            for (int index = 0; index < textures.Count && bytes < maximumBytes && result.Count < maximumImages; index++)
            {
                TextureValue value = textures.GetTexture(index);
                if (filtering && value.NativeBattleSampling is { } sampling)
                {
                    Add(sampling.Image.Value);
                    continue;
                }
                if (!value.IsReplacement)
                {
                    continue;
                }
                // Point binding uses the authored material crop, which can differ from its filtered atlas.
                Add(value.Image);
                if (value.Variants is { } variants)
                {
                    foreach ((string name, PixelImage image) in variants)
                    {
                        if (name == "eyes-closed" || name.StartsWith("palette/", StringComparison.Ordinal))
                        {
                            Add(image);
                        }
                    }
                }
            }
        }
        long remainingActorBytes = maximumBytes - (bytes - stagePlan.Bytes);
#if MEMORIA_DX12
        // Incomplete cycles may still use the existing bounded spare preload time.
        const long maximumAnimationBytes = 32L * 1024 * 1024;
        const int maximumAnimationImages = 8;
        long animationBytes = 0;
        int animationImages = 0;
        foreach (TextureAnimation animation in stagePlan.DeferredAnimations)
        {
            foreach (PixelImage frame in animation.Frames.Skip(1))
            {
                if (animationImages == maximumAnimationImages)
                {
                    break;
                }
                if (StagePageBlockUploadBytes(frame, allowMultipleTransfers: false) is long size && size <= maximumAnimationBytes - animationBytes && Add(frame, size))
                {
                    animationBytes += size;
                    animationImages++;
                }
            }
        }
#endif
        AppendExpandedWeaponAtlases(filtering, definitions.Values, weapons, result, seen, maximumImages, remainingActorBytes);
        return result;

        void PrepareFallback(PixelImage image, bool wholePage)
        {
            bool canUploadEncoded = useGpu && wholePage && StagePageBlockUploadBytes(image) is not null;
            if (!canUploadEncoded && Bc7TextureLevel.Find(image) is not null && deferFallback is not null)
            {
                deferFallback(image);
            }
            else
            {
                PrepareEntryTextureFallback(image, canUploadEncoded);
            }
        }

        bool Add(PixelImage image, long? uploadBytes = null)
        {
            long size = uploadBytes ?? (long)image.Width * image.Height * 4;
            if (result.Count < maximumImages && size <= maximumBytes - bytes && seen.Add(image))
            {
                PrepareFallback(image, wholePage: true);
                result.Add(image);
                bytes += size;
                return true;
            }
            return false;
        }
    }

    internal static void PrepareEntryTextureFallback(PixelImage image, bool canUploadEncoded)
    {
        if (!canUploadEncoded && Bc7TextureLevel.Find(image) is not null)
        {
            // This runs on the entry preparation worker. Preserve the authored pixel
            // and alpha conversion while keeping software BC7 decode off the draw thread.
            _ = image.Pixels;
        }
    }

    internal static void AppendExpandedWeaponAtlases(bool filtering, IReadOnlyCollection<BattleCombatantDefinition> actors, IReadOnlyDictionary<string, BattleModel?> weapons, List<PixelImage> images, HashSet<PixelImage> seen, int maximumImages, long remainingBytes)
    {
        if (!filtering || actors.Count(actor => actor.IsPlayer && actor.InitialActive) <= 3 || images.Count >= maximumImages || remainingBytes <= 0)
        {
            return;
        }
        foreach (BattleCombatantDefinition actor in actors)
        {
            if (actor is not { IsPlayer: true, InitialActive: true, WeaponId: not null } || !weapons.TryGetValue(actor.Id, out BattleModel? weapon) ||
                weapon is not { NativeWeaponTexturePack: not null, Textures: ResourceTextureList textures } || weapon.NativeGeometryBytes is not null && weapon.EditableOverride is not null)
            {
                continue;
            }
            for (int index = 0; index < textures.Count && images.Count < maximumImages && remainingBytes > 0; index++)
            {
                // The ordinary material pass already opens these sampler atlases. Do not materialize extra sources here.
                if (textures.GetTexture(index) is not { IsReplacement: true, Animation: null, NativeBattleSampling: { Allocation: TextureNativeBattleAllocation.CharacterAtlas, Image.IsValueCreated: true } sampling })
                {
                    continue;
                }
                PixelImage image = sampling.Image.Value;
                long size = (long)image.Width * image.Height * 4;
                if (size <= remainingBytes && Bc7TextureLevel.Find(image) is null && TextureRegionUpdates.Find(image) is null && seen.Add(image))
                {
                    images.Add(image);
                    remainingBytes -= size;
                }
            }
        }
    }

    internal sealed record StageTexturePreload(IReadOnlyList<PixelImage> Images, long Bytes, IReadOnlyList<TextureAnimation> DeferredAnimations);

    internal static StageTexturePreload PlanEntryStageTextures(IReadOnlyList<NativeBattleTextureReplacement> stage, int maximumImages, long maximumBytes)
    {
        List<PixelImage> required = [];
        HashSet<PixelImage> seen = new(ReferenceEqualityComparer.Instance);
        List<TextureAnimation> deferred = [];
        long bytes = 0;
#if MEMORIA_DX12
        bool completeOpening = true;
#endif
        foreach (NativeBattleTextureReplacement page in stage)
        {
            if (!CanPreloadStagePage(page) || seen.Contains(page.Image))
            {
                continue;
            }
            long size = StagePageBlockUploadBytes(page.Image) ?? (long)page.Image.Width * page.Image.Height * 4;
            if (required.Count == maximumImages || size > maximumBytes - bytes)
            {
#if MEMORIA_DX12
                completeOpening = false;
#endif
                continue;
            }
            required.Add(page.Image);
            seen.Add(page.Image);
            bytes += size;
        }
#if MEMORIA_DX12
        // Eligible complete cycles share the stage gate. Each frame uses the same bounded upload slices as the opening page.
        List<PixelImage> planned = [];
        HashSet<PixelImage> unique = new(ReferenceEqualityComparer.Instance);
        foreach (NativeBattleTextureReplacement page in stage)
        {
            if (!CanPreloadStagePage(page) || page.Animation is not { } animation)
            {
                continue;
            }
            planned.Clear();
            unique.Clear();
            long cycleBytes = 0;
            bool complete = completeOpening;
            if (complete)
            {
                foreach (PixelImage frame in animation.Frames)
                {
                    if (seen.Contains(frame) || !unique.Add(frame))
                    {
                        continue;
                    }
                    if (required.Count + planned.Count == maximumImages || StagePageBlockUploadBytes(frame) is not long size || size > maximumBytes - bytes - cycleBytes)
                    {
                        complete = false;
                        break;
                    }
                    planned.Add(frame);
                    cycleBytes += size;
                }
            }
            if (complete)
            {
                required.AddRange(planned);
                seen.UnionWith(planned);
                bytes += cycleBytes;
            }
            else
            {
                deferred.Add(animation);
            }
        }
#endif
        return new(required, bytes, deferred);
    }

    private static bool CanPreloadStagePage(NativeBattleTextureReplacement replacement) =>
        replacement.SourceOwner is not null && replacement.LogicalImageWidth == 256 && replacement.LogicalImageHeight == 256 &&
        replacement.ImageSourceX == replacement.U && replacement.ImageSourceY == replacement.V && replacement.Image.Width >= 256 && replacement.Image.Height >= 256;

    private static long? StagePageBlockUploadBytes(PixelImage image, bool allowMultipleTransfers = true)
    {
#if MEMORIA_DX12
        if (GpuTriangleRenderer.CanPreloadDx12BlockTexture(image, allowMultipleTransfers))
        {
            return Bc7TextureLevel.Find(image)?.Blocks.Length;
        }
#endif
        return null;
    }

    internal IReadOnlyList<NativeBattleTextureReplacement> NativeModelReplacements(NativeBattlePreparedPresentation prepared)
    {
        if (preparedEffectImages?.Source.IsCurrent == false)
        {
            preparedEffectImages = null;
        }
        // The stage's model override source can change independently of the texture publication.
        BattleAssets battleAssets = LiveAssets;
        BattleStage? stage = prepared.StageResourceId is int stageId ? ReadStage(stageId) : null;
        long generation = battleAssets.TextureGeneration;
        if (boundActors.IsDefault || !ReferenceEquals(boundStage, stage) || boundTextureGeneration != generation || (boundActors != prepared.Actors && !boundActors.AsSpan().SequenceEqual(prepared.Actors.AsSpan())))
        {
            BindModelReplacements(stage, prepared.Actors);
            boundStage = stage;
            boundTextureGeneration = generation;
        }
        boundActors = prepared.Actors;
        if (animatedStageSlots.Length == 0)
        {
            return boundReplacements;
        }
        long startCallback = prepared.StageTextureAnimationStartCallback ?? throw new NotSupportedException("Animated stage pages require their retained presentation clock epoch; explicitly migrate this snapshot or load the original stage resource.");
        TimeSpan clock = BattlePresentationTiming.ElapsedForCallbacks(Math.Max(0, prepared.Callback - startCallback));
        NativeBattleTextureReplacement[]? changed = null;
        foreach (int slot in animatedStageSlots)
        {
            NativeBattleTextureReplacement replacement = boundReplacements[slot];
            PixelImage image = replacement.Animation!.At(clock);
            if (!ReferenceEquals(replacement.Image, image))
            {
                changed ??= (NativeBattleTextureReplacement[])boundReplacements.Clone();
                changed[slot] = replacement with { Image = image };
            }
        }
        if (changed is not null)
        {
            boundReplacements = changed;
        }
        return boundReplacements;
    }

    private void BindModelReplacements(BattleStage? stage, ImmutableArray<NativeBattlePreparedActor> actors)
    {
        List<NativeBattleTextureReplacement> result = [];
        // Entry callbacks can publish a frame before the native stage load.
        if (stage is not null)
        {
            result.AddRange(PrepareStageReplacements(stage));
        }
        int stageSlots = result.Count;
        foreach (NativeBattlePreparedActor actor in actors)
        {
            string actorId = actor.Id;
            if (!definitions.ContainsKey(actorId))
            {
                definitions.Add(actorId, new() { Id = actor.Id, Name = actor.Name, IsPlayer = actor.IsPlayer, ModelId = actor.ModelId, Costume = actor.Costume, WeaponId = actor.WeaponId, SceneSlot = actor.SceneSlot });
            }
            EnsureActorResources(actorId, actor.GuardianFormVisual);
            Add(actorId, models[actorId], actor.BodyTextures, false);
            if (weapons[actorId] is { } weapon && actor.LinkedTextures is { } weaponBinding)
            {
                Add(actorId, weapon, weaponBinding, true);
            }
        }
        animatedStageSlots = Enumerable.Range(0, stageSlots).Where(index => result[index].Animation is not null).ToArray();
        // A texture publication can leave every bound material unchanged. Keep its sampler cache identity.
        ReadOnlySpan<NativeBattleTextureReplacement> next = CollectionsMarshal.AsSpan(result);
        if (!next.SequenceEqual(boundReplacements, ReferenceEqualityComparer.Instance))
        {
            boundReplacements = result.ToArray();
        }

        void Add(string actorId, BattleModel model, NativeBattleModelTextureBinding binding, bool weapon)
        {
            var key = (actorId, model, binding, weapon);
            object[] materials = Materials(model.Textures);
            if (!replacementBindings.TryGetValue(key, out var cached) || !cached.Materials.SequenceEqual(materials))
            {
                cached = (materials, NativeBattleTextureReplacements.Bind(model, binding, weapon).Select(replacement => replacement with { ActorId = actorId }).ToArray());
                replacementBindings[key] = cached;
            }
            result.AddRange(cached.Replacements);
        }
    }

    private IReadOnlyList<NativeBattleTextureReplacement> PrepareStageReplacements(BattleStage stage)
    {
        object[] materials = [.. Materials(stage.Textures), .. stage.NativePages.Values.Select(handle => (object)handle.Value)];
        if (stageReplacementBinding is not { } binding || !ReferenceEquals(binding.Stage, stage) || !binding.Materials.SequenceEqual(materials))
        {
            binding = (stage, materials, NativeBattleTextureReplacements.Bind(stage));
            stageReplacementBinding = binding;
        }
        return binding.Replacements;
    }

    private static object[] Materials(IReadOnlyList<PixelImage> textures) => textures is ResourceTextureList resources ? Enumerable.Range(0, resources.Count).Select(index => (object)resources.GetTexture(index)).ToArray() : textures.Cast<object>().ToArray();
}
