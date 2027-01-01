using Memoria.FF8.Resources.Localization;
using System.Collections.Immutable;

namespace Memoria.FF8.Resources;

/// <summary>The sole encoded-resource and decoded-texture entry point. The host owns publication timing.</summary>
public sealed partial class ResourceService : IResourceChangeFeed, IResourceLanguageSource
{
    private sealed record Publication(long Generation, ImmutableDictionary<TextureKey, TextureValue> Values, ImmutableDictionary<ResourceKey, StaticTextResource> Texts, ImmutableDictionary<ResourceKey, EncodedResource> Encoded, ImmutableArray<string> ExclusiveScopes, LocalizationCatalog Localization, ImmutableDictionary<string, LocalizedTextAlias> TextAliases)
    {
        public long CatalogGeneration { get; init; }
    }
    private readonly IResourceSource source;
    private readonly Dictionary<TextureKey, TextureBuildContext> contexts = [];
    private readonly Dictionary<TextureKey, TextureTransformContext> transforms = [];
    private readonly Dictionary<TextureKey, AssetHandle<TextureValue>> handles = [];
    private readonly Dictionary<TextureKey, int> owners = [];
    private readonly List<Action<ResourceChangeSet>> subscribers = [];
    private readonly object encodedGate = new();
    private readonly HashSet<ResourceKey> consumedResources = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Albeoris.Games.FF8.Imaging.PixelImage, Albeoris.Games.FF8.Imaging.PixelImage[]> imageDependencies = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Albeoris.Games.FF8.Imaging.PixelImage, TextureSourceSnapshot[]> imageSourceSnapshots = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Albeoris.Games.FF8.Imaging.PixelImage, Func<IReadOnlyList<TextureSourceSnapshot>>> imageSourceFactories = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextureBuildContext, TextureValue> installedOriginals = new();
    private Publication published = new(0, ImmutableDictionary<TextureKey, TextureValue>.Empty, ImmutableDictionary<ResourceKey, StaticTextResource>.Empty, ImmutableDictionary<ResourceKey, EncodedResource>.Empty, [], LocalizationCatalog.Empty, ImmutableDictionary<string, LocalizedTextAlias>.Empty);
    private ITextureReplacementResolver? resolver;
    private bool notifying;
    private long mutationVersion;

    public ResourceService(IResourceSource source, string? resourceLanguage = null)
    {
        this.source = source;
        ResourceLanguage = Memoria.FF8.Platform.GameResourceLanguages.Normalize(resourceLanguage) ?? (source as IResourceLanguageSource)?.ResourceLanguage ?? source.Descriptor.Language;
    }

    public string ResourceLanguage { get; }
    public ResourceSourceDescriptor Source => source.Descriptor;

    // Capture on the publisher. The new owner resolves its own texture contexts and opens its own installed source.
    internal Func<IResourceSource, ResourceService> CaptureDetachedOwner()
    {
        Publication catalog = Volatile.Read(ref published) with { Values = ImmutableDictionary<TextureKey, TextureValue>.Empty };
        ITextureReplacementResolver? publishedResolver = resolver;
        string language = ResourceLanguage;
        return installed => new ResourceService(installed, language) { published = catalog, resolver = publishedResolver };
    }

    public T? GetSource<T>() where T : class => (source as IResourceSourceProvider)?.GetSource(typeof(T), this) as T ?? source as T;
    public string TextLanguage(ResourceKey key, string? fallback = null) => Volatile.Read(ref published).Encoded.GetValueOrDefault(key)?.TextLanguage ?? fallback ?? Source.Language;
    public bool HasEncodedReplacement(ResourceKey key) => Volatile.Read(ref published).Encoded.ContainsKey(key);
    public LocalizationCatalog Localization => Volatile.Read(ref published).Localization;
    public BoundLocalizationText ResolveText(string key, string original)
    {
        Publication current = Volatile.Read(ref published);
        (key, original) = ResolveAlias(current.TextAliases, key, original);
        return current.Localization.ResolveText(key, original);
    }

    public string Localize(string key, string original)
    {
        if (!LocalizationTextTrace.Enabled)
        {
            Publication current = Volatile.Read(ref published);
            (key, original) = ResolveAlias(current.TextAliases, key, original);
            return SystemTextCatalog.KeysForCatalogKey(key) is { } aliases ? current.Localization.ResolveAliases(aliases, original) : current.Localization.Resolve(key, original);
        }
        BoundLocalizationText resolved = ResolveText(key, original);
        return LocalizationTextTrace.Attach(resolved.Text, resolved.Binding);
    }
    public PreparedResources PrepareLocalization(LocalizationCatalog localization)
    {
        if (notifying)
        {
            throw new InvalidOperationException("Prepare localization outside resource notifications.");
        }
        Publication current = published;
        if (current.Localization.ArtworkFingerprint == localization.ArtworkFingerprint)
        {
            return new(this, mutationVersion, resolver, ImmutableDictionary<TextureKey, TextureValue>.Empty, current.Texts, current.Encoded, current.ExclusiveScopes, [], localization, current.TextAliases);
        }
        long version = mutationVersion;
        HashSet<TextureKey> affected = current.Localization.ArtworkFingerprints.Keys.Union(localization.ArtworkFingerprints.Keys).Where(key => current.Localization.ArtworkFingerprints.GetValueOrDefault(key) != localization.ArtworkFingerprints.GetValueOrDefault(key) && contexts.ContainsKey(key)).ToHashSet();
        if (affected.Count == 0)
        {
            return new(this, version, resolver, ImmutableDictionary<TextureKey, TextureValue>.Empty, current.Texts, current.Encoded, current.ExclusiveScopes, [], localization, current.TextAliases);
        }
        ImmutableDictionary<TextureKey, TextureValue>.Builder values = current.Values.ToBuilder();
        foreach (TextureKey key in affected)
        {
            values[key] = Resolve(contexts[key], resolver, localization);
        }
        BuildTransforms(values, affected);
        return new(this, version, resolver, affected.ToImmutableDictionary(key => key, key => values[key]), current.Texts, current.Encoded, current.ExclusiveScopes, [], localization, current.TextAliases);
    }
    public long Generation => Volatile.Read(ref published).Generation;
    /// <summary>Advances only when a prepared resolver, encoded-resource or localization catalog is committed; native texture context updates and residency changes do not advance it.</summary>
    public long CatalogGeneration => Volatile.Read(ref published).CatalogGeneration;
    public int ResidentTextureCount => handles.Count;
    public event Action<TextureKey, Exception>? ReplacementFailed;

    /// <summary>Capture on the resource owner thread. Derived handles expand to stable authored sources.</summary>
    /// <summary>Captures resident source descriptions on the owner thread without decoding. Background consumers must copy metadata only and must not invoke image, variant, or authoring callbacks.</summary>
    public IReadOnlyList<TextureBuildContext> CaptureTextureContextsForPreparation() => contexts.Values.ToArray();

    public IReadOnlyList<TextureSourceSnapshot> CaptureTextureSources(IEnumerable<TextureKey>? keys = null)
    {
        if (notifying)
        {
            throw new InvalidOperationException("Capture texture sources outside resource notifications.");
        }
        Publication current = Volatile.Read(ref published);
        HashSet<TextureKey> sources = [];
        HashSet<TextureKey> visited = [];
        void Include(TextureKey key)
        {
            if (!visited.Add(key))
            {
                return;
            }
            if (contexts.ContainsKey(key))
            {
                sources.Add(key);
            }
            else if (transforms.TryGetValue(key, out TextureTransformContext? transform))
            {
                foreach (TextureKey dependency in transform.Dependencies)
                {
                    Include(dependency);
                }
            }
        }
        foreach (TextureKey key in keys ?? contexts.Keys)
        {
            Include(key);
        }
        return sources.OrderBy(key => key.Owner.Path, StringComparer.Ordinal).ThenBy(key => key.Subresource, StringComparer.Ordinal).ThenBy(key => key.Palette).Select(key => new TextureSourceSnapshot(contexts[key], current.Values[key], current.Generation) { InstalledOriginal = ResolveOriginalForExport(contexts[key]) }).ToArray();
    }

    /// <summary>Resolve a catalog source without making it resident. Call on its owning resource thread.</summary>
    public TextureValue ResolveForExport(TextureBuildContext context) => (context.ResolvedForAuthoring?.Invoke() ?? Resolve(context, resolver)).RequireNativePaletteForExport(context);

    public void ValidateNativePaletteForExport(TextureBuildContext context)
    {
        if (context.NativeAlias?.FieldPaletteSlot is >= 0)
        {
            return;
        }
        if (context.ResolvedForAuthoring is { } captured)
        {
            if (captured().NativePaletteVariants is not null)
            {
                context.RequireNativePaletteSlotForExport();
            }
            return;
        }
        TextureReplacement? localized = published.Localization.ResolveArtwork(context);
        TexturePaletteBinding binding = localized?.PaletteBinding ?? resolver?.DescribePaletteBinding(context) ?? TexturePaletteBinding.Missing;
        if (binding == TexturePaletteBinding.Missing && source is ITextureReplacementResolver installed)
        {
            binding = installed.DescribePaletteBinding(context);
        }
        if (binding == TexturePaletteBinding.RequiresSlot)
        {
            context.RequireNativePaletteSlotForExport();
        }
    }

    /// <summary>The selected installed provider may supply HD images over native fallback bytes. User/localization mods do not participate.</summary>
    public TextureValue ResolveOriginalForExport(TextureBuildContext context)
    {
        TextureValue value = ResolveOriginalBase(context);
        return context.RequestedVariant is { } variant && value.Variants?.TryGetValue(variant, out var image) == true ? value with { Image = image, MipLevels = null, Animation = null } : value;
    }

    private TextureValue ResolveOriginalBase(TextureBuildContext context) => installedOriginals.GetValue(context, ResolveOriginalCore);

    private TextureValue ResolveOriginalCore(TextureBuildContext context)
    {
        if (context.OriginalForAuthoring is { } read)
        {
            return read();
        }
        TextureReplacement? replacement = (source as ITextureReplacementResolver)?.Resolve(context);
        if (replacement is null)
        {
            return new(context.Original, context.LogicalWidth, context.LogicalHeight, context.Source.Id, Variants: context.NativeVariants?.Invoke());
        }
        return BuildTextureValue(context, replacement, false, _ => new(context.Original, context.LogicalWidth, context.LogicalHeight, context.Source.Id));
    }

    public IReadOnlyList<EncodedResource> CaptureEncodedResources() => Volatile.Read(ref published).Encoded.Values.ToArray();

    public IReadOnlyDictionary<TextureKey, TextureValue> CaptureTextureValues(IEnumerable<TextureKey> keys)
    {
        Publication current = Volatile.Read(ref published);
        return keys.Distinct().Where(current.Values.ContainsKey).ToImmutableDictionary(key => key, key => current.Values[key]);
    }

    /// <summary>Matches presented CPU images, including packed dependencies, without treating the resident cache as scene use.</summary>
    public IReadOnlyList<TextureSourceSnapshot> CaptureTextureSourcesForImages(IEnumerable<Albeoris.Games.FF8.Imaging.PixelImage> images)
    {
        HashSet<Albeoris.Games.FF8.Imaging.PixelImage> presented = new(images, ReferenceEqualityComparer.Instance);
        Queue<Albeoris.Games.FF8.Imaging.PixelImage> pending = new(presented);
        while (pending.TryDequeue(out var image))
        {
            if (imageDependencies.TryGetValue(image, out var dependencies))
            {
                foreach (var dependency in dependencies)
                {
                    if (presented.Add(dependency))
                    {
                        pending.Enqueue(dependency);
                    }
                }
            }
        }
        Publication current = Volatile.Read(ref published);
        IEnumerable<TextureKey> used = current.Values.Where(pair => presented.Contains(pair.Value.Image) || pair.Value.MipLevels?.Any(presented.Contains) == true || pair.Value.Variants?.Values.Any(presented.Contains) == true || pair.Value.Animation?.Frames.Any(presented.Contains) == true || pair.Value.NativePaletteVariants?.MaterializedValues.Any(value => presented.Contains(value.Image) || value.MipLevels?.Any(presented.Contains) == true) == true).Select(pair => pair.Key);
        List<TextureSourceSnapshot> captured = [.. CaptureTextureSources(used)];
        foreach (var image in presented)
        {
            if (imageSourceSnapshots.TryGetValue(image, out var snapshots))
            {
                captured.AddRange(snapshots);
            }
            if (imageSourceFactories.TryGetValue(image, out var capture))
            {
                captured.AddRange(capture());
            }
        }
        return captured.GroupBy(snapshot => snapshot.Target).Select(group => group.First()).ToArray();
    }

    /// <summary>Attach authored-source provenance to a cropped/composed CPU image without retaining the image itself.</summary>
    public Albeoris.Games.FF8.Imaging.PixelImage RegisterTextureImageDependencies(Albeoris.Games.FF8.Imaging.PixelImage image, IEnumerable<Albeoris.Games.FF8.Imaging.PixelImage> sources)
    {
        var dependencies = sources.Distinct<Albeoris.Games.FF8.Imaging.PixelImage>(ReferenceEqualityComparer.Instance).Where(source => !ReferenceEquals(source, image)).ToArray();
        lock (imageDependencies)
        {
            imageDependencies.Remove(image);
            imageDependencies.Add(image, dependencies);
        }
        return image;
    }

    /// <summary>Source-proved authored descriptors for material images which intentionally never became resident replacement contexts.</summary>
    public void RegisterTextureImageSources(Albeoris.Games.FF8.Imaging.PixelImage image, IEnumerable<TextureSourceSnapshot> sources)
    {
        TextureSourceSnapshot[] snapshots = sources.GroupBy(snapshot => snapshot.Target).Select(group => group.First()).Take(1025).ToArray();
        if (snapshots.Length > 1024)
        {
            throw new InvalidDataException("One presented material exceeds the supported authored-source dependency bound.");
        }
        lock (imageSourceSnapshots)
        {
            imageSourceSnapshots.Remove(image);
            imageSourceSnapshots.Add(image, snapshots);
        }
    }

    public void RegisterTextureImageSourceFactory(Albeoris.Games.FF8.Imaging.PixelImage image, Func<IReadOnlyList<TextureSourceSnapshot>> capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        lock (imageSourceFactories)
        {
            imageSourceFactories.Remove(image);
            imageSourceFactories.Add(image, capture);
        }
    }

    public byte[]? ReadOptionalEncoded(ResourceKey key)
    {
        ResourceContent? content;
        lock (encodedGate)
        {
            consumedResources.Add(key);
            content = Volatile.Read(ref published).Encoded.GetValueOrDefault(key)?.Content;
        }
        return content is null ? null : ReadBytes(content);
    }

    /// <summary>Reads the current encoded bytes for a consumer that rebuilds its presentation on each catalog publication.</summary>
    public byte[]? ReadPublishedEncoded(ResourceKey key)
    {
        ResourceContent? content = Volatile.Read(ref published).Encoded.GetValueOrDefault(key)?.Content;
        return content is null ? null : ReadBytes(content);
    }

    public StaticTextResource? FindText(ResourceKey key) => Volatile.Read(ref published).Texts.GetValueOrDefault(key);

    public string? ReadText(ResourceKey key, int index, string? original = null) => FindText(key)?.At(index) ?? original;

    public ResourceContent Get(ResourceKey key) => Get(key, out _);

    private ResourceContent Get(ResourceKey key, out bool isEncodedReplacement)
    {
        lock (encodedGate)
        {
            consumedResources.Add(key);
            Publication current = Volatile.Read(ref published);
            if (HiddenByScope(key, current.Encoded, current.ExclusiveScopes))
            {
                throw new FileNotFoundException($"Resource {key} is absent from its exclusive resource scope.");
            }
            EncodedResource? replacement = current.Encoded.GetValueOrDefault(key);
            isEncodedReplacement = replacement is not null;
            return replacement?.Content ?? source.Find(key) ?? throw new FileNotFoundException($"Resource {key} is unavailable from {Source.Id}.");
        }
    }

    public ResourcePrefix ReadPrefix(ResourceKey key, int maximumBytes)
    {
        lock (encodedGate)
        {
            return ReadPrefixCore(key, maximumBytes);
        }
    }

    private ResourcePrefix ReadPrefixCore(ResourceKey key, int maximumBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        Publication current = Volatile.Read(ref published);
        if (!current.Encoded.ContainsKey(key) && !EncodedResource.IsInScope(key, current.ExclusiveScopes) && source is IResourcePrefixSource prefixSource && prefixSource.ReadPrefix(key, maximumBytes) is ResourcePrefix prefix)
        {
            if (prefix.Bytes is null || prefix.Bytes.Length > maximumBytes || prefix.Length is long length && (length < 0 || prefix.Bytes.Length > length))
            {
                throw new InvalidDataException("Resource prefix differs from its declared bound or length.");
            }
            consumedResources.Add(key);
            return prefix;
        }
        using Stream stream = Get(key).OpenRead();
        long? size = stream.CanSeek ? stream.Length - stream.Position : null;
        using ResourceTrafficTelemetry.StagingStream bytes = new();
        byte[] buffer = new byte[Math.Min(8192, maximumBytes)];
        while (bytes.Length < maximumBytes)
        {
            int count = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, maximumBytes - bytes.Length));
            if (count == 0)
            {
                size ??= bytes.Length;
                break;
            }
            bytes.Write(buffer, 0, count);
        }
        return new ResourcePrefix(bytes.ToArray(), size);
    }

    public byte[] Read(ResourceKey key) => Read(key, out _);

    public byte[] Read(ResourceKey key, out string? provenance) => Read(key, out provenance, out _);

    public byte[] Read(ResourceKey key, out string? provenance, out bool isEncodedReplacement)
    {
        provenance = null;
        ResourceContent content = Get(key, out isEncodedReplacement);
        provenance = content.Provenance;
        return ReadBytes(content);
    }

    private static byte[] ReadBytes(ResourceContent content)
    {
        using Stream stream = content.OpenRead();
        if (stream is DetachedResourceStream snapshot && snapshot.Position == 0)
        {
            return snapshot.Snapshot;
        }
        using ResourceTrafficTelemetry.StagingStream bytes = new();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    public AssetHandle<TextureValue> GetTexture(TextureBuildContext context, bool retain = false)
    {
        return GetTextureCore(context, retain, false, false, out _)!;
    }

    /// <summary>Resolves and retains replacements normally; a miss does not decode or register the unused native fallback.</summary>
    public AssetHandle<TextureValue>? GetTextureReplacement(TextureBuildContext context, bool retain = false)
    {
        return GetTextureCore(context, retain, true, false, out _);
    }

    /// <summary>Distinguishes a reusable catalog miss from a resolver failure or a previously published fallback.</summary>
    public AssetHandle<TextureValue>? GetTextureReplacement(TextureBuildContext context, out bool stableMiss, bool retain = false)
    {
        return GetTextureCore(context, retain, true, true, out stableMiss);
    }

    private AssetHandle<TextureValue>? GetTextureCore(TextureBuildContext context, bool retain, bool replacementOnly, bool checkStableMiss, out bool stableMiss, PreparedTexture? prepared = null)
    {
        stableMiss = false;
        long expectedVersion = mutationVersion;
        if (notifying)
        {
            throw new InvalidOperationException("Resource mutations must be queued until after change notification.");
        }
        if (transforms.ContainsKey(context.Key))
        {
            throw new InvalidOperationException("A prepared texture cannot also be registered as an original source texture.");
        }
        bool exists = contexts.TryGetValue(context.Key, out TextureBuildContext? previous);
        if (exists && previous!.Revision == context.Revision && previous.Layout == context.Layout && previous.RequestedVariant == context.RequestedVariant)
        {
            if (replacementOnly && !published.Values[context.Key].IsReplacement)
            {
                return null;
            }
            if (retain)
            {
                owners[context.Key]++;
            }
            return handles[context.Key];
        }
        TextureValue? value;
        bool recovered = false;
        try
        {
            if (prepared is not null && prepared.Matches(context))
            {
                BindInstalledOriginalReaders(context);
                value = prepared.Value;
            }
            else
            {
                value = replacementOnly ? ResolveReplacement(context, resolver) : Resolve(context, resolver);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            recovered = true;
            value = replacementOnly ? ResolveReplacement(context, null) : Resolve(context, null);
            ReportReplacementFailure(context.Key, exception);
        }
        if (value is null)
        {
            if (mutationVersion != expectedVersion)
            {
                throw new InvalidOperationException("The source or preparation graph changed while resolving the texture replacement.");
            }
            stableMiss = checkStableMiss && !recovered && resolver?.CanCacheMissing(context) != false &&
                (source is not ITextureReplacementResolver installed || installed.CanCacheMissing(context));
            return null;
        }
        Publication current = published;
        ImmutableDictionary<TextureKey, TextureValue>.Builder candidate = current.Values.ToBuilder();
        candidate[context.Key] = value;
        HashSet<TextureKey>? affected = null;
        if (exists)
        {
            affected = [context.Key];
            BuildTransforms(candidate, affected);
        }
        if (mutationVersion != expectedVersion)
        {
            throw new InvalidOperationException("The source or preparation graph changed while building the texture.");
        }
        contexts[context.Key] = context;
        mutationVersion++;
        Volatile.Write(ref published, current with { Generation = exists ? current.Generation + 1 : current.Generation, Values = candidate.ToImmutable() });
        if (!handles.TryGetValue(context.Key, out AssetHandle<TextureValue>? handle))
        {
            TextureKey key = context.Key;
            handle = new AssetHandle<TextureValue>(() => Volatile.Read(ref published).Values[key], () => Volatile.Read(ref published).Generation) { TextureKey = key };
            handles.Add(key, handle);
            owners.Add(key, 1);
        }
        else if (retain)
        {
            owners[context.Key]++;
        }
        if (affected is not null)
        {
            Notify(new ResourceChangeSet(current.Generation, current.Generation + 1, [.. affected], "Original texture source changed"));
        }
        return handle;
    }

    public AssetHandle<TextureValue> GetTransformedTexture(TextureTransformContext context, bool retain = false)
    {
        if (notifying || contexts.ContainsKey(context.Key))
        {
            throw new InvalidOperationException("Register native texture preparation outside notifications, under its own identity.");
        }
        if (transforms.TryGetValue(context.Key, out TextureTransformContext? previous))
        {
            if (!previous.Dependencies.SequenceEqual(context.Dependencies))
            {
                throw new InvalidOperationException("A prepared texture identity cannot change its source dependencies while resident.");
            }
            if (retain)
            {
                owners[context.Key]++;
            }
            return handles[context.Key];
        }
        long expectedVersion = mutationVersion;
        TextureValue value = context.Build(context.Dependencies.Select(key => published.Values.TryGetValue(key, out TextureValue? dependency) ? dependency : throw new InvalidOperationException($"Missing texture preparation dependency {key}.")).ToArray());
        if (mutationVersion != expectedVersion)
        {
            throw new InvalidOperationException("The source or preparation graph changed while building the derived texture.");
        }
        transforms.Add(context.Key, context);
        foreach (TextureKey dependency in context.Dependencies)
        {
            owners[dependency]++;
        }
        mutationVersion++;
        Volatile.Write(ref published, published with { Values = published.Values.Add(context.Key, value) });
        TextureKey identity = context.Key;
        AssetHandle<TextureValue> handle = new(() => Volatile.Read(ref published).Values[identity], () => Volatile.Read(ref published).Generation) { TextureKey = identity };
        handles.Add(context.Key, handle);
        owners.Add(context.Key, 1);
        return handle;
    }

    /// <summary>Builds every resident binding before replacing the generation, including prior no-matches.</summary>
    public PreparedResources Prepare(ITextureReplacementResolver? nextResolver, IEnumerable<StaticTextResource>? textResources = null, IEnumerable<EncodedResource>? encodedResources = null, LocalizationCatalog? localization = null, IReadOnlyDictionary<string, LocalizedTextAlias>? textAliases = null)
    {
        using PreparationJob job = BeginPrepare(nextResolver, textResources, encodedResources, localization, textAliases);
        while (!job.Advance(TimeSpan.MaxValue, int.MaxValue))
        {
        }
        return job.Prepared!;
    }

    /// <summary>Starts owner-thread preparation without publishing. Each advance yields between complete source or transform units; one unit can exceed the time budget.</summary>
    public PreparationJob BeginPrepare(ITextureReplacementResolver? nextResolver, IEnumerable<StaticTextResource>? textResources = null, IEnumerable<EncodedResource>? encodedResources = null, LocalizationCatalog? localization = null, IReadOnlyDictionary<string, LocalizedTextAlias>? textAliases = null)
    {
        if (notifying)
        {
            throw new InvalidOperationException("Prepare resources outside resource notifications.");
        }
        PreparationJob job = new(this, mutationVersion);
        job.Work = PrepareUnits(job, contexts.ToArray(), new Dictionary<TextureKey, TextureTransformContext>(transforms), nextResolver, textResources?.ToArray(), encodedResources?.ToArray(), localization, textAliases?.ToImmutableDictionary()).GetEnumerator();
        return job;
    }

    private IEnumerable<int> PrepareUnits(PreparationJob job, KeyValuePair<TextureKey, TextureBuildContext>[] sourceContexts, Dictionary<TextureKey, TextureTransformContext> transformContexts, ITextureReplacementResolver? nextResolver, IEnumerable<StaticTextResource>? textResources, IEnumerable<EncodedResource>? encodedResources, LocalizationCatalog? localization, IReadOnlyDictionary<string, LocalizedTextAlias>? textAliases)
    {
        LocalizationCatalog nextLocalization = localization ?? published.Localization;
        ImmutableDictionary<string, LocalizedTextAlias> nextAliases = textAliases is null ? published.TextAliases : ValidateTextAliases(textAliases);
        ImmutableDictionary<ResourceKey, EncodedResource> encoded;
        ImmutableArray<string> exclusiveScopes;
        lock (encodedGate)
        {
            encoded = encodedResources?.ToImmutableDictionary(resource => resource.Key) ?? published.Encoded;
            exclusiveScopes = EncodedResource.ScopePrefixes(encoded.Values);
            ValidateEncodedChanges(encoded, exclusiveScopes);
        }
        ImmutableDictionary<TextureKey, TextureValue>.Builder next = published.Values.ToBuilder();
        HashSet<TextureKey> affected = [];
        ImmutableArray<(TextureKey Key, Exception Exception)>.Builder failures = ImmutableArray.CreateBuilder<(TextureKey Key, Exception Exception)>();
        foreach ((TextureKey key, TextureBuildContext context) in sourceContexts)
        {
            TextureValue value;
            try
            {
                value = Resolve(context, nextResolver, nextLocalization);
            }
            catch (ResourceReplacementRejectedException exception)
            {
                value = Resolve(context, null, nextLocalization);
                failures.Add((key, exception));
            }
            if (!next.TryGetValue(key, out TextureValue? previous) || previous != value)
            {
                next[key] = value;
                affected.Add(key);
            }
            yield return 0;
        }
        foreach (TextureKey key in OrderAffectedTransforms(transformContexts, affected))
        {
            TextureTransformContext transform = transformContexts[key];
            next[key] = BuildPreparedTransform(next, transform);
            yield return 0;
        }
        job.Prepared = new PreparedResources(this, job.ExpectedVersion, nextResolver, affected.ToImmutableDictionary(key => key, key => next[key]), textResources?.ToImmutableDictionary(text => text.Key) ?? published.Texts, encoded, exclusiveScopes, failures.ToImmutable(), nextLocalization, nextAliases);
    }

    private static IReadOnlyList<TextureKey> OrderAffectedTransforms(Dictionary<TextureKey, TextureTransformContext> preparation, HashSet<TextureKey> affected)
    {
        Dictionary<TextureKey, List<TextureKey>> dependents = [];
        foreach ((TextureKey key, TextureTransformContext transform) in preparation)
        {
            foreach (TextureKey dependency in transform.Dependencies)
            {
                if (!dependents.TryGetValue(dependency, out List<TextureKey>? list))
                {
                    list = [];
                    dependents.Add(dependency, list);
                }
                list.Add(key);
            }
        }
        Queue<TextureKey> pending = new(affected);
        while (pending.TryDequeue(out TextureKey dependency))
        {
            foreach (TextureKey key in dependents.GetValueOrDefault(dependency) ?? [])
            {
                if (affected.Add(key))
                {
                    pending.Enqueue(key);
                }
            }
        }
        List<TextureKey> ordered = [];
        HashSet<TextureKey> visiting = [];
        HashSet<TextureKey> visited = [];
        void Visit(TextureKey key)
        {
            if (!affected.Contains(key) || !preparation.TryGetValue(key, out TextureTransformContext? transform) || visited.Contains(key))
            {
                return;
            }
            if (!visiting.Add(key))
            {
                throw new InvalidOperationException($"Missing or cyclic texture preparation dependency {key}.");
            }
            foreach (TextureKey dependency in transform.Dependencies)
            {
                Visit(dependency);
            }
            visiting.Remove(key);
            visited.Add(key);
            ordered.Add(key);
        }
        foreach (TextureKey key in preparation.Keys)
        {
            Visit(key);
        }
        return ordered;
    }

    public sealed class PreparationJob : IDisposable
    {
        private readonly ResourceService owner;
        private bool disposed;
        internal readonly long ExpectedVersion;
        internal IEnumerator<int>? Work;
        public bool Complete { get; private set; }
        public bool IsStale => owner.notifying || owner.mutationVersion != ExpectedVersion;
        public int CompletedUnits { get; private set; }
        public PreparedResources? Prepared { get; internal set; }

        internal PreparationJob(ResourceService owner, long expectedVersion)
        {
            this.owner = owner;
            ExpectedVersion = expectedVersion;
        }

        /// <summary>Runs indivisible units on the resource owner thread. Time is checked between units, so a single decode or atlas build may exceed the budget.</summary>
        public bool Advance(TimeSpan budget, int maximumUnits = 1, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfLessThan(maximumUnits, 1);
            if (budget < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(budget));
            }
            if (Complete)
            {
                return true;
            }
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                for (int unit = 0; unit < maximumUnits; unit++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ValidateOwner();
                    bool moved = Work!.MoveNext();
                    cancellationToken.ThrowIfCancellationRequested();
                    ValidateOwner();
                    if (!moved)
                    {
                        Complete = true;
                        Work.Dispose();
                        Work = null;
                        return true;
                    }
                    CompletedUnits++;
                    if (System.Diagnostics.Stopwatch.GetElapsedTime(started) >= budget)
                    {
                        break;
                    }
                }
                return false;
            }
            catch
            {
                Prepared = null;
                Dispose();
                throw;
            }
        }

        private void ValidateOwner()
        {
            if (IsStale)
            {
                throw new InvalidOperationException("Discard stale resource preparation and prepare the current resident set again.");
            }
        }

        public void Dispose()
        {
            Work?.Dispose();
            Work = null;
            disposed = true;
        }
    }

    private static ImmutableDictionary<string, LocalizedTextAlias> ValidateTextAliases(IReadOnlyDictionary<string, LocalizedTextAlias> aliases)
    {
        ImmutableDictionary<string, LocalizedTextAlias> result = aliases.ToImmutableDictionary(StringComparer.Ordinal);
        foreach ((string key, LocalizedTextAlias alias) in result)
        {
            if (string.IsNullOrWhiteSpace(key) || alias is null || string.IsNullOrWhiteSpace(alias.Key) || alias.Original is null)
            {
                throw new InvalidDataException("Localized text aliases require source and target keys and a native fallback.");
            }
            HashSet<string> visited = new(StringComparer.Ordinal) { key };
            string target = alias.Key;
            while (true)
            {
                if (!visited.Add(target))
                {
                    throw new InvalidDataException($"Localized text alias {key} has a cyclic target.");
                }
                if (!result.TryGetValue(target, out LocalizedTextAlias? next))
                {
                    break;
                }
                if (next is null || string.IsNullOrWhiteSpace(next.Key))
                {
                    throw new InvalidDataException("Localized text aliases require a target key.");
                }
                target = next.Key;
            }
        }
        return result;
    }

    private static (string Key, string Original) ResolveAlias(ImmutableDictionary<string, LocalizedTextAlias> aliases, string key, string original)
    {
        for (int remaining = aliases.Count; remaining > 0 && aliases.TryGetValue(key, out LocalizedTextAlias? alias); remaining--)
        {
            key = alias.Key;
            original = alias.Original;
        }
        return (key, original);
    }

    private ImmutableArray<ResourceKey> ChangedEncodedResources(ImmutableDictionary<ResourceKey, EncodedResource> next, ImmutableArray<string> exclusiveScopes)
    {
        return published.Encoded.Keys.Union(next.Keys).Where(key => ContentChanged(published.Encoded, next, key) || published.Encoded.GetValueOrDefault(key)?.ExclusiveScope != next.GetValueOrDefault(key)?.ExclusiveScope)
            .Union(consumedResources.Where(key => HiddenByScope(key, published.Encoded, published.ExclusiveScopes) != HiddenByScope(key, next, exclusiveScopes))).ToImmutableArray();
    }

    private void ValidateEncodedChanges(ImmutableDictionary<ResourceKey, EncodedResource> next, ImmutableArray<string> exclusiveScopes)
    {
        ImmutableArray<ResourceKey> loaded = consumedResources.Where(key => ContentChanged(published.Encoded, next, key) || HiddenByScope(key, published.Encoded, published.ExclusiveScopes) != HiddenByScope(key, next, exclusiveScopes)).ToImmutableArray();
        if (!loaded.IsEmpty)
        {
            throw new ResourceReloadRequiredException(loaded);
        }
    }

    private static bool ContentChanged(ImmutableDictionary<ResourceKey, EncodedResource> before, ImmutableDictionary<ResourceKey, EncodedResource> after, ResourceKey key) => before.GetValueOrDefault(key)?.Fingerprint != after.GetValueOrDefault(key)?.Fingerprint || before.GetValueOrDefault(key)?.Content.Format != after.GetValueOrDefault(key)?.Content.Format || before.GetValueOrDefault(key)?.TextLanguage != after.GetValueOrDefault(key)?.TextLanguage;

    private static bool HiddenByScope(ResourceKey key, ImmutableDictionary<ResourceKey, EncodedResource> encoded, ImmutableArray<string> exclusiveScopes) => !encoded.ContainsKey(key) && EncodedResource.IsInScope(key, exclusiveScopes);

    private void BuildTransforms(ImmutableDictionary<TextureKey, TextureValue>.Builder next, HashSet<TextureKey> affected)
    {
        Dictionary<TextureKey, TextureTransformContext> preparation = new(transforms);
        IReadOnlyList<TextureKey> ordered = OrderAffectedTransforms(preparation, affected);
        foreach (TextureKey key in ordered)
        {
            next[key] = BuildPreparedTransform(next, preparation[key]);
        }
    }

    private static TextureValue BuildPreparedTransform(ImmutableDictionary<TextureKey, TextureValue>.Builder next, TextureTransformContext transform)
    {
        return transform.Build(transform.Dependencies.Select(dependency => next.TryGetValue(dependency, out TextureValue? value) ? value : throw new InvalidOperationException($"Missing texture preparation dependency {dependency}.")).ToArray());
    }

    /// <summary>Retains an existing texture binding for an independent consumer on the resource owner thread.</summary>
    public IDisposable RetainTextures(IEnumerable<TextureKey> keys)
    {
        if (notifying)
        {
            throw new InvalidOperationException("Resource mutations must be queued until after change notification.");
        }
        TextureKey[] retained = keys.Distinct().ToArray();
        if (retained.Any(key => !owners.ContainsKey(key)))
        {
            throw new InvalidOperationException("A texture binding must be resident before it can be retained.");
        }
        foreach (TextureKey key in retained)
        {
            owners[key]++;
        }
        return new Subscription(() => Release(retained));
    }

    public void Release(IEnumerable<TextureKey> keys)
    {
        if (notifying)
        {
            throw new InvalidOperationException("Resource mutations must be queued until after change notification.");
        }
        foreach (TextureKey key in keys)
        {
            if (!owners.TryGetValue(key, out int count))
            {
                continue;
            }
            if (count > 1)
            {
                owners[key] = count - 1;
                continue;
            }
            handles[key].Freeze(published.Values[key]);
            TextureTransformContext? preparation = transforms.GetValueOrDefault(key);
            contexts.Remove(key);
            transforms.Remove(key);
            handles.Remove(key);
            owners.Remove(key);
            Volatile.Write(ref published, published with { Values = published.Values.Remove(key) });
            mutationVersion++;
            if (preparation is not null)
            {
                Release(preparation.Dependencies);
            }
        }
    }

    public IDisposable Subscribe(Action<ResourceChangeSet> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        subscribers.Add(callback);
        return new Subscription(() => subscribers.Remove(callback));
    }

    private TextureValue Resolve(TextureBuildContext context, ITextureReplacementResolver? replacementResolver, LocalizationCatalog? localization = null)
    {
        return ResolveReplacement(context, replacementResolver, localization) ?? new TextureValue(context.Original, context.LogicalWidth, context.LogicalHeight, context.Source.Id);
    }

    private TextureValue? ResolveReplacement(TextureBuildContext context, ITextureReplacementResolver? replacementResolver, LocalizationCatalog? localization = null)
    {
        BindInstalledOriginalReaders(context);
        TextureReplacement? modReplacement = (localization ?? published.Localization).ResolveArtwork(context) ?? replacementResolver?.Resolve(context);
        TextureReplacement? replacement = modReplacement ?? (source as ITextureReplacementResolver)?.Resolve(context);
        if (replacement is null)
        {
            return null;
        }
        TextureValue value = BuildTextureValue(context, replacement, modReplacement is not null, slot =>
        {
            TextureValue installed = ResolveOriginalBase(context);
            return installed.NativePaletteVariants?.Select(slot) ?? installed;
        });
        return context.RequestedVariant is { } variant && value.Variants is { } variants && variants.TryGetValue(variant, out var image) ? value with { Image = image, MipLevels = null, Animation = null } : value;
    }

    private TextureValue BuildTextureValue(TextureBuildContext context, TextureReplacement replacement, bool isModReplacement, Func<int, TextureValue> fallback)
    {
        if (replacement.NativePaletteVariants is { } variants)
        {
            return new(context.Original, context.LogicalWidth, context.LogicalHeight, context.Source.Id)
            {
                NativePaletteVariants = new(slot =>
                {
                    try
                    {
                        TextureReplacement? selected = variants.Select(slot);
                        return selected is null ? fallback(slot) : BuildTextureValue(context, selected, isModReplacement, fallback);
                    }
                    catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
                    {
                        ReportReplacementFailure(context.Key, exception);
                        return fallback(slot);
                    }
                })
            };
        }
        return new(replacement.Image, replacement.LogicalWidth, replacement.LogicalHeight, replacement.Provenance, replacement.MipLevels, replacement.Variants)
        {
            IsReplacement = true,
            IsModReplacement = isModReplacement,
            Animation = replacement.Animation,
            NativeBattleSampling = replacement.NativeBattleSampling
        };
    }

    private void BindInstalledOriginalReaders(TextureBuildContext context)
    {
        context.ReadInstalledOriginal ??= () => ResolveOriginalForExport(context);
        context.ReadInstalledOriginalBase ??= () => ResolveOriginalBase(context);
    }

    private void ReportReplacementFailure(TextureKey key, Exception exception)
    {
        foreach (Action<TextureKey, Exception> callback in ReplacementFailed?.GetInvocationList() ?? [])
        {
            try
            {
                callback(key, exception);
            }
            catch
            {
                // Failure reporting cannot prevent the valid source texture from loading.
            }
        }
    }

    private void Notify(ResourceChangeSet notification)
    {
        notifying = true;
        try
        {
            foreach (Action<ResourceChangeSet> callback in subscribers.ToArray())
            {
                try
                {
                    callback(notification);
                }
                catch
                {
                    // Consumers cannot roll back a committed group or starve other consumers.
                }
            }
        }
        finally
        {
            notifying = false;
        }
    }

    public sealed class PreparedResources
    {
        public IReadOnlyDictionary<TextureKey, TextureValue> TextureValues => values;

        /// <summary>A non-owning CPU inspection service over the immutable candidate, before live publication.</summary>
        public ResourceService CreateInspectionService()
        {
            Validate();
            ResourceService inspection = new(owner.source, owner.ResourceLanguage);
            inspection.Prepare(resolver, texts.Values, encoded.Values, localization, textAliases).Commit();
            return inspection;
        }
        private readonly ResourceService owner;
        private readonly long expectedVersion;
        private readonly ITextureReplacementResolver? resolver;
        private readonly ImmutableDictionary<TextureKey, TextureValue> values;
        private readonly ImmutableDictionary<ResourceKey, StaticTextResource> texts;
        private readonly ImmutableDictionary<ResourceKey, EncodedResource> encoded;
        private readonly ImmutableArray<string> exclusiveScopes;
        private readonly ImmutableArray<(TextureKey Key, Exception Exception)> failures;
        private readonly LocalizationCatalog localization;
        private readonly ImmutableDictionary<string, LocalizedTextAlias> textAliases;
        private bool committed;
        private ResourceChangeSet? change;

        internal PreparedResources(ResourceService owner, long expectedVersion, ITextureReplacementResolver? resolver, ImmutableDictionary<TextureKey, TextureValue> values, ImmutableDictionary<ResourceKey, StaticTextResource> texts, ImmutableDictionary<ResourceKey, EncodedResource> encoded, ImmutableArray<string> exclusiveScopes, ImmutableArray<(TextureKey Key, Exception Exception)> failures, LocalizationCatalog localization, ImmutableDictionary<string, LocalizedTextAlias> textAliases)
        {
            this.owner = owner;
            this.expectedVersion = expectedVersion;
            this.resolver = resolver;
            this.values = values;
            this.texts = texts;
            this.encoded = encoded;
            this.exclusiveScopes = exclusiveScopes;
            this.failures = failures;
            this.localization = localization;
            this.textAliases = textAliases;
        }

        /// <summary>Publishes the prepared generation after validation and any coordinated external mutation.</summary>
        /// <param name="beforePublish">Runs under the encoded acquisition lock after validation. The callback must not acquire resources or mutate this service.</param>
        public void Commit(string reason = "Texture catalog changed", bool notify = true, Action? beforePublish = null)
        {
            lock (owner.encodedGate)
            {
                Validate();
                beforePublish?.Invoke();
                ImmutableArray<ResourceKey> changedEncoded = owner.ChangedEncodedResources(encoded, exclusiveScopes);
                committed = true;
                owner.mutationVersion++;
                Publication previous = owner.published;
                owner.resolver = resolver;
                Volatile.Write(ref owner.published, new Publication(previous.Generation + 1, previous.Values.SetItems(values), texts, encoded, exclusiveScopes, localization, textAliases) { CatalogGeneration = previous.CatalogGeneration + 1 });
                bool localizationChanged = previous.Localization.Fingerprint != localization.Fingerprint || previous.TextAliases.Count != textAliases.Count || previous.TextAliases.Any(pair => !textAliases.TryGetValue(pair.Key, out LocalizedTextAlias? alias) || pair.Value != alias);
                change = new ResourceChangeSet(previous.Generation, previous.Generation + 1, values.Keys.ToImmutableArray(), reason) { Texts = previous.Texts.Keys.Union(texts.Keys).Concat(localizationChanged ? new[] { new ResourceKey("localization/catalog") } : []).ToImmutableArray(), Resources = changedEncoded };
            }
            if (notify)
            {
                Notify();
            }
        }

        public void Validate()
        {
            lock (owner.encodedGate)
            {
                if (committed || owner.notifying || owner.mutationVersion != expectedVersion)
                {
                    throw new InvalidOperationException("Discard stale resource preparation and prepare the current resident set again.");
                }
                owner.ValidateEncodedChanges(encoded, exclusiveScopes);
            }
        }

        public void Notify()
        {
            if (!committed || change is null)
            {
                return;
            }
            ResourceChangeSet notification = change;
            change = null;
            owner.Notify(notification);
            foreach ((TextureKey key, Exception exception) in failures)
            {
                owner.ReportReplacementFailure(key, exception);
            }
        }
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private Action? action = unsubscribe;
        public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
    }
}
