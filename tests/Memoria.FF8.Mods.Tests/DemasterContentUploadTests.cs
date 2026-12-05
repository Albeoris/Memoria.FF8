using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using ImageMagick;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class DemasterContentUploadTests
{
    private static readonly ResourceSourceDescriptor Source = new("test", GameDataEdition.Remastered, ["demaster-content-upload"]);

    [Theory]
    [InlineData(98U)]
    [InlineData(99U)]
    public void WholeBc7ContentKeepsOriginalBlocksUntilPixelsAreExposed(uint format)
    {
        TextureBuildContext context = Context();
        string path = Target(context) + ".dds";
        byte[] bytes = Bc7Dds(format);
        ModFile file = new("Demaster/Test", ModFormat.Demaster, path, 1, () => bytes);
        DemasterTextureResolver resolver = Resolver(file);
        TextureReplacement whole = Assert.IsType<TextureReplacement>(resolver.Resolve(context));
        Assert.Same(whole.Image, resolver.Resolve(Context())!.Image);
        IReadOnlyList<PixelImage> levels = Assert.IsAssignableFrom<IReadOnlyList<PixelImage>>(whole.MipLevels);
        Assert.Equal(new[] { (32, 16), (16, 8), (8, 4) }, levels.Select(level => (level.Width, level.Height)));
        DecodedTextureImage reference = TextureImageDecoder.Decode(bytes, path);
        for (int level = 0; level < levels.Count; level++)
        {
            PixelImage image = levels[level];
            Assert.False(image.HasExposedPixels);
            Bc7TextureLevel retained = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(image));
            Assert.Equal(image.Width * 4, retained.RowPitch);
            Assert.Equal(image.Width * image.Height, retained.Blocks.Length);
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    Assert.Equal(reference.MipLevels[level][x, y], retained.ReadTexel(x, y));
                }
            }
            Assert.False(image.HasExposedPixels);
            Assert.Same(retained, Bc7TextureLevel.Find(image));
            Assert.Equal(reference.MipLevels[level].Pixels, image.Pixels);
            Assert.Null(Bc7TextureLevel.Find(image));
        }
        Rgba32 replacementColor = new(7, 11, 13, 17);
        whole.Image.Pixels[0] = replacementColor;
        Assert.Equal(replacementColor, resolver.Resolve(Context())!.Image[0, 0]);
        Assert.Null(Bc7TextureLevel.Find(whole.Image));
    }

    [Fact]
    public void MixedBc7ModesMatchTheWholeDecoderWhileAlternatingTextureVersions()
    {
        TextureBuildContext context = Context();
        string path = Target(context) + ".dds";
        Random random = new(39201);
        var frames = new List<(IReadOnlyList<PixelImage> Sampled, IReadOnlyList<PixelImage> Expected)>();
        foreach (uint format in new uint[] { 98, 99 })
        {
            byte[] bytes = Bc7Dds(format);
            for (int offset = 148, index = 0; offset < bytes.Length; offset += 16, index++)
            {
                random.NextBytes(bytes.AsSpan(offset, 16));
                int mode = 1 << (index & 7);
                bytes[offset] = (byte)((bytes[offset] & ~(mode * 2 - 1)) | mode);
            }
            ModFile file = new("Demaster/Test", ModFormat.Demaster, path, format, () => bytes);
            TextureReplacement replacement = Assert.IsType<TextureReplacement>(Resolver(file).Resolve(context));
            IReadOnlyList<PixelImage> levels = Assert.IsAssignableFrom<IReadOnlyList<PixelImage>>(replacement.MipLevels);
            frames.Add((levels, TextureImageDecoder.Decode(bytes, path).MipLevels));
        }

        for (int level = 0; level < frames[0].Sampled.Count; level++)
        {
            int width = frames[0].Sampled[level].Width;
            int height = frames[0].Sampled[level].Height;
            Bc7TextureLevel[] samplers = frames.Select(frame => Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(frame.Sampled[level]))).ToArray();
            for (int y = height - 1; y >= 0; y--)
            {
                for (int x = width - 1; x >= 0; x--)
                {
                    for (int frame = 0; frame < frames.Count; frame++)
                    {
                        Assert.Equal(frames[frame].Expected[level][x, y], samplers[frame].ReadTexel(x, y));
                    }
                }
            }
            Assert.All(frames, frame => Assert.False(frame.Sampled[level].HasExposedPixels));
        }
    }

    [Fact]
    public void PartialBc7ContentUsesExactWritableCropOfEveryRepresentableLevel()
    {
        TextureBuildContext wholeContext = Context();
        TextureBuildContext cropContext = Context(x: 2, y: 2, regionWidth: 4, regionHeight: 4);
        byte[] bytes = Bc7Dds(99);
        ModFile file = new("Demaster/Test", ModFormat.Demaster, Target(wholeContext) + ".dds", 1, () => bytes);
        DemasterTextureResolver resolver = Resolver(file);
        TextureReplacement whole = Assert.IsType<TextureReplacement>(resolver.Resolve(wholeContext));
        Assert.False(whole.Image.HasExposedPixels);
        TextureReplacement crop = Assert.IsType<TextureReplacement>(resolver.Resolve(cropContext));
        IReadOnlyList<PixelImage> levels = Assert.IsAssignableFrom<IReadOnlyList<PixelImage>>(crop.MipLevels);
        Assert.Equal(new[] { 8, 4, 2 }, levels.Select(level => level.Width));
        DecodedTextureImage reference = TextureImageDecoder.Decode(bytes, file.RelativePath);
        for (int level = 0; level < levels.Count; level++)
        {
            PixelImage image = levels[level];
            Assert.Equal(reference.MipLevels[level][4 >> level, 4 >> level], image[0, 0]);
            Assert.Null(Bc7TextureLevel.Find(image));
        }
        Assert.True(whole.Image.HasExposedPixels);
        Assert.Null(Bc7TextureLevel.Find(whole.Image));
    }

    [Fact]
    public void WholeBc7ContentAndEntryPreparationUseTheSameVersionedSource()
    {
        TextureBuildContext context = Context();
        string physical = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(physical, Bc7Dds(99));
            int opens = 0;
            ModFile file = new("Demaster/Test", ModFormat.Demaster, Target(context) + ".dds", 1, () => throw new InvalidOperationException("Complete content must read the prepared file version."))
            {
                OpenTextureVersion = () =>
                {
                    opens++;
                    return File.OpenRead(physical);
                }
            };
            DemasterTextureResolver resolver = Resolver(file);
            DecodedModImage prepared = Assert.IsType<DecodedModImage>(resolver.PrepareContentUpload(context.Source, context.NativeUpload!, 4096));
            TextureReplacement normal = Assert.IsType<TextureReplacement>(resolver.Resolve(context));
            Assert.Same(prepared.Image, normal.Image);
            Assert.NotNull(Bc7TextureLevel.Find(normal.Image));
            Assert.False(normal.Image.HasExposedPixels);
            Assert.Equal(2, opens);
        }
        finally
        {
            File.Delete(physical);
        }
    }

    [Fact]
    public void TheCurrentBattleReusesTheEncodedSourceAfterItsDecodedMipChainIsCollected()
    {
        string physical = Path.GetTempFileName();
        try
        {
            byte[] expected = Bc7Dds(99);
            File.WriteAllBytes(physical, expected);
            int opens = 0;
            ModFile file = new("Demaster/Test", ModFormat.Demaster, Target(Context()) + ".dds", 1, () => throw new InvalidOperationException())
            {
                ContentStamp = (expected.Length, 0),
                OpenTextureVersion = () =>
                {
                    opens++;
                    return File.OpenRead(physical);
                }
            };
            DemasterTextureResolver resolver = Resolver(file);
            using DemasterTextureResolver.BattleContentRetention retention = new(resolver, expected.Length);
            WeakReference<PixelImage>[] references = Observe(file, retention);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.All(references, reference => Assert.False(reference.TryGetTarget(out _)));

            TextureSourceUpload upload = new(16, 8, 4, 0, () => new byte[512]) { ContentRetentionScope = retention };
            TextureReplacement resolved = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(upload: upload)));
            Assert.False(resolved.Image.HasExposedPixels);
            Assert.Equal(1, opens);
            Bc7TextureLevel mip = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(resolved.Image));
            Assert.Equal(expected.AsSpan(148, 512).ToArray(), mip.Blocks.ToArray());
        }
        finally
        {
            File.Delete(physical);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference<PixelImage>[] Observe(ModFile file, DemasterTextureResolver.BattleContentRetention retention)
        {
            return ModImageDecoder.DecodeContent(file, true, retention).MipLevels.Select(level => new WeakReference<PixelImage>(level)).ToArray();
        }
    }

    [Fact]
    public void EncodedOpeningRetainsOnlyTheMatchingVersionAndServesTheLiveUpload()
    {
        string physical = Path.GetTempFileName();
        try
        {
            byte[] expected = Bc7Dds(99);
            File.WriteAllBytes(physical, expected);
            int opens = 0;
            ModFile selected = new("Demaster/Test", ModFormat.Demaster, Target(Context()) + ".dds", 1, () => throw new InvalidOperationException())
            {
                ContentStamp = (expected.Length, 0),
                OpenTextureVersion = () =>
                {
                    opens++;
                    return File.OpenRead(physical);
                }
            };
            DemasterTextureResolver resolver = Resolver(selected);
            using DemasterTextureResolver.BattleContentRetention retention = new(resolver, expected.Length);
            TextureBuildContext context = Context(upload: new(16, 8, 4, 0, () => new byte[512]) { ContentRetentionScope = retention });
            TextureBuildContext changed = Context(pixels: Enumerable.Repeat((byte)127, 512).ToArray());
            Assert.Equal(0, retention.PrepareUpload(changed.Source, changed.NativeUpload!, expected.Length));
            Assert.Equal(0, retention.PrepareUpload(context.Source, context.NativeUpload!, expected.Length - 1));
            Assert.Equal(0, opens);

            Assert.Equal(expected.Length, retention.PrepareUpload(context.Source, context.NativeUpload!, expected.Length));
            Assert.Equal(expected.Length, retention.PrepareUpload(context.Source, context.NativeUpload!, expected.Length));
            TextureReplacement resolved = Assert.IsType<TextureReplacement>(resolver.Resolve(context));
            Assert.False(resolved.Image.HasExposedPixels);
            Assert.Equal(expected.AsSpan(148, 512).ToArray(), Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(resolved.Image)).Blocks.ToArray());
            Assert.Equal(1, opens);

            retention.Dispose();
            Assert.Equal(0, retention.PrepareUpload(context.Source, context.NativeUpload!, expected.Length));
            Assert.Equal(1, opens);
        }
        finally
        {
            File.Delete(physical);
        }
    }

    [Fact]
    public void CompressedPreparationHandsTheSameDeferredBlocksToTheFirstLiveUpload()
    {
        string physical = Path.GetTempFileName();
        try
        {
            byte[] expected = Bc7Dds(99);
            File.WriteAllBytes(physical, expected);
            int opens = 0;
            ModFile selected = new("Demaster/Test", ModFormat.Demaster, Target(Context()) + ".dds", 1, () => throw new InvalidOperationException())
            {
                ContentStamp = (expected.Length, 0),
                OpenTextureVersion = () =>
                {
                    opens++;
                    return File.OpenRead(physical);
                }
            };
            DemasterTextureResolver resolver = Resolver(selected);
            using DemasterTextureResolver.BattleContentRetention retention = new(resolver, expected.Length);
            TextureBuildContext context = Context(upload: new(16, 8, 4, 0, () => new byte[512]) { ContentRetentionScope = retention });
            Assert.Equal(0, retention.PrepareCompressedUpload(context.Source, context.NativeUpload!, expected.Length - 1));
            Assert.Equal(0, opens);

            Assert.Equal(expected.Length, retention.PrepareCompressedUpload(context.Source, context.NativeUpload!, expected.Length));
            Assert.Equal(0, retention.PrepareCompressedUpload(context.Source, context.NativeUpload!, expected.Length));
            byte[] encoded = Assert.IsType<byte[]>(retention.Read(selected));
            WeakReference<PixelImage> prepared = ObserveFirstImage(selected, retention);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            TextureReplacement resolved = Assert.IsType<TextureReplacement>(resolver.Resolve(context));
            Assert.True(prepared.TryGetTarget(out PixelImage? image));
            Assert.Same(image, resolved.Image);
            Assert.False(resolved.Image.HasExposedPixels);
            Bc7TextureLevel mip = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(resolved.Image));
            Assert.True(Unsafe.AreSame(ref MemoryMarshal.GetReference(mip.Blocks), ref encoded[148]));
            Assert.Null(retention.ConsumePreparedUpload(selected));
            Assert.Equal(1, opens);

            retention.Dispose();
            Assert.Null(retention.Read(selected));
            Assert.Equal(expected.AsSpan(148, 512).ToArray(), mip.Blocks.ToArray());
        }
        finally
        {
            File.Delete(physical);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference<PixelImage> ObserveFirstImage(ModFile file, DemasterTextureResolver.BattleContentRetention retention)
        {
            return new(ModImageDecoder.DecodeContent(file, true, retention).Image);
        }
    }

    [Fact]
    public async Task RetiringAnInFlightPreparationDoesNotPublishToANewFileVersion()
    {
        string physical = Path.GetTempFileName();
        try
        {
            byte[] original = Bc7Dds(99);
            File.WriteAllBytes(physical, original);
            TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int oldOpens = 0;
            string path = Target(Context()) + ".dds";
            ModFile old = new("Demaster/Test", ModFormat.Demaster, path, 1, () => throw new InvalidOperationException())
            {
                ContentStamp = (original.Length, 0),
                OpenTextureVersion = () =>
                {
                    oldOpens++;
                    reading.SetResult();
                    finish.Task.GetAwaiter().GetResult();
                    return File.OpenRead(physical);
                }
            };
            DemasterTextureResolver oldResolver = Resolver(old);
            using DemasterTextureResolver.BattleContentRetention retired = new(oldResolver, original.Length);
            TextureBuildContext context = Context(upload: new(16, 8, 4, 0, () => new byte[512]) { ContentRetentionScope = retired });
            Task<long> worker = Task.Run(() => retired.PrepareCompressedUpload(context.Source, context.NativeUpload!, original.Length));
            try
            {
                await reading.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                retired.Dispose();
            }
            finally
            {
                finish.SetResult();
                await worker;
            }
            Assert.Null(retired.ConsumePreparedUpload(old));
            Assert.Null(retired.Read(old));
            Assert.Equal(1, oldOpens);

            byte[] modified = Bc7Dds(98);
            File.WriteAllBytes(physical, modified);
            int newOpens = 0;
            ModFile latest = new("Demaster/Test", ModFormat.Demaster, path, 2, () => throw new InvalidOperationException())
            {
                ContentStamp = (modified.Length, 1),
                OpenTextureVersion = () =>
                {
                    newOpens++;
                    return File.OpenRead(physical);
                }
            };
            DemasterTextureResolver latestResolver = Resolver(latest);
            Assert.Equal(0, retired.PrepareCompressedUpload(context.Source, context.NativeUpload!, original.Length));
            using DemasterTextureResolver.BattleContentRetention current = new(latestResolver, modified.Length);
            TextureBuildContext changed = Context(upload: new(16, 8, 4, 0, () => new byte[512]) { ContentRetentionScope = current });
            Assert.Equal(modified.Length, current.PrepareCompressedUpload(changed.Source, changed.NativeUpload!, modified.Length));
            TextureReplacement resolved = Assert.IsType<TextureReplacement>(latestResolver.Resolve(changed));
            Assert.EndsWith("@2", resolved.Provenance, StringComparison.Ordinal);
            Assert.Equal(1, newOpens);
        }
        finally
        {
            File.Delete(physical);
        }
    }

    [Fact]
    public void OptionalPreparationPreservesVersionsReservedForEarlierLiveUploads()
    {
        string physical = Path.GetTempFileName();
        try
        {
            byte[] encoded = Bc7Dds(99);
            File.WriteAllBytes(physical, encoded);
            int opens = 0;
            TextureBuildContext earlier = Context();
            TextureBuildContext later = Context(pixels: Enumerable.Repeat((byte)127, 512).ToArray());
            ModFile first = Version(earlier);
            ModFile second = Version(later);
            DemasterTextureResolver resolver = Resolver(first, second);
            using DemasterTextureResolver.BattleContentRetention retention = new(resolver, encoded.Length);

            Assert.Equal(encoded.Length, retention.PrepareCompressedUpload(earlier.Source, earlier.NativeUpload!, encoded.Length));
            Assert.Equal(0, retention.PrepareUpload(later.Source, later.NativeUpload!, encoded.Length));
            Assert.Equal(0, retention.PrepareCompressedUpload(later.Source, later.NativeUpload!, encoded.Length));
            Assert.Equal(1, opens);
            Assert.NotNull(retention.ConsumePreparedUpload(first));
            Assert.Equal(encoded, retention.Read(first));
            Assert.Equal(1, opens);

            Assert.Equal(encoded, retention.Read(second));
            Assert.Equal(2, opens);
            Assert.Equal(encoded, retention.Read(first));
            Assert.Equal(3, opens);

            ModFile Version(TextureBuildContext context) => new("Demaster/Test", ModFormat.Demaster, Target(context) + ".dds", 1, () => throw new InvalidOperationException())
            {
                ContentStamp = (encoded.Length, 0),
                OpenTextureVersion = () =>
                {
                    opens++;
                    return File.OpenRead(physical);
                }
            };
        }
        finally
        {
            File.Delete(physical);
        }
    }

    [Fact]
    public void EncodedBattleRetentionEvictsByByteBudgetAndDistinguishesFileVersions()
    {
        string firstPath = Path.GetTempFileName();
        string secondPath = Path.GetTempFileName();
        try
        {
            byte[] first = [1, 2, 3];
            byte[] second = [3, 2, 1];
            File.WriteAllBytes(firstPath, first);
            File.WriteAllBytes(secondPath, second);
            int opens = 0;
            ModFile original = Version(1, firstPath);
            ModFile changed = Version(2, secondPath);
            using DemasterTextureResolver.BattleContentRetention retention = new(Resolver(original), 3);

            Assert.Equal(first, retention.Read(original));
            Assert.Equal(first, retention.Read(original));
            Assert.Equal(1, opens);
            Assert.Equal(second, retention.Read(changed));
            Assert.Equal(first, retention.Read(original));
            Assert.Equal(3, opens);
            retention.Dispose();
            Assert.Null(retention.Read(original));
            Assert.Equal(3, opens);

            ModFile Version(long revision, string path) => new("Demaster/Test", ModFormat.Demaster, "hashOutput/source.dds", revision, () => throw new InvalidOperationException())
            {
                ContentStamp = (3, revision),
                OpenTextureVersion = () =>
                {
                    opens++;
                    return File.OpenRead(path);
                }
            };
        }
        finally
        {
            File.Delete(firstPath);
            File.Delete(secondPath);
        }
    }

    [Fact]
    public void WholeBc7VersionSurvivesACollectedDecodeAndDistinguishesAReplacement()
    {
        string physical = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(physical, Bc7Dds(99));
            ModFile original = Version(1);
            (object identity, WeakReference<PixelImage>[] references) = Observe(original);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.All(references, reference => Assert.False(reference.TryGetTarget(out _)));

            DecodedModImage reloaded = ModImageDecoder.DecodeWholeContent(original);
            Assert.Equal(new[] { 0, 1, 2 }, reloaded.MipLevels.Select(level => Bc7TextureLevel.Find(level)!.MipIndex));
            Assert.All(reloaded.MipLevels, level => Assert.Same(identity, Bc7TextureLevel.Find(level)!.FileVersion));
            reloaded.Image[0, 0] = new(7, 11, 13, 17);
            Assert.Null(Bc7TextureLevel.Find(reloaded.Image));
            Assert.Same(identity, Bc7TextureLevel.Find(reloaded.MipLevels[1])!.FileVersion);

            File.WriteAllBytes(physical, Bc7Dds(98));
            DecodedModImage changed = ModImageDecoder.DecodeWholeContent(Version(2));
            Assert.NotSame(identity, Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(changed.Image)).FileVersion);

            ModFile Version(long revision) => new("Demaster/Test", ModFormat.Demaster, "hashOutput/source.dds", revision, () => throw new InvalidOperationException())
            {
                OpenTextureVersion = () => File.OpenRead(physical)
            };
        }
        finally
        {
            File.Delete(physical);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (object Identity, WeakReference<PixelImage>[] Mips) Observe(ModFile file)
        {
            DecodedModImage decoded = ModImageDecoder.DecodeWholeContent(file);
            object identity = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(decoded.Image)).FileVersion!;
            return (identity, decoded.MipLevels.Select(level => new WeakReference<PixelImage>(level)).ToArray());
        }
    }

    [Fact]
    public void CompressedPreparationAdmitsOnlyTheSelectedVersionWithinBothBudgets()
    {
        TextureBuildContext context = Context();
        string physical = Path.GetTempFileName();
        try
        {
            byte[] bytes = Bc7Dds(98);
            File.WriteAllBytes(physical, bytes);
            const int rgbaBytes = 32 * 16 * 4 + 16 * 8 * 4 + 8 * 4 * 4;
            int opens = 0;
            ModFile file = new("Demaster/Test", ModFormat.Demaster, Target(context) + ".dds", 1, () => throw new InvalidOperationException("Compressed preparation must not materialize CPU pixels."))
            {
                OpenTextureVersion = () =>
                {
                    opens++;
                    return File.OpenRead(physical);
                }
            };
            DemasterTextureResolver resolver = Resolver(file);
            TextureBuildContext unknown = Context(pixels: Enumerable.Repeat((byte)127, 512).ToArray());
            Assert.Null(resolver.PrepareCompressedContentUpload(unknown.Source, unknown.NativeUpload!, bytes.Length, rgbaBytes));
            Assert.Equal(0, opens);
            Assert.Null(resolver.PrepareCompressedContentUpload(context.Source, context.NativeUpload!, bytes.Length - 1, rgbaBytes));
            Assert.Null(resolver.PrepareCompressedContentUpload(context.Source, context.NativeUpload!, bytes.Length, rgbaBytes - 1));
            var prepared = resolver.PrepareCompressedContentUpload(context.Source, context.NativeUpload!, bytes.Length, rgbaBytes);
            Assert.NotNull(prepared);
            Assert.Equal((bytes.Length, rgbaBytes), (prepared.Value.EncodedBytes, prepared.Value.MaterializationBytes));
            Assert.False(prepared.Value.Image.Image.HasExposedPixels);
            Assert.Equal(3, opens);
            TextureReplacement live = Assert.IsType<TextureReplacement>(resolver.Resolve(context));
            Assert.Same(prepared.Value.Image.Image, live.Image);
            Assert.Equal(3, opens);
        }
        finally
        {
            File.Delete(physical);
        }
    }

    [Fact]
    public void CompleteUploadSharesDecodedPixelsAndMipsAcrossResolverGenerations()
    {
        TextureBuildContext context = Context();
        ModFile file = Dds(Target(context) + ".dds", 32, 16);
        DecodedModImage decoded = ModImageDecoder.Decode(file);
        TextureReplacement first = Assert.IsType<TextureReplacement>(Resolver(file).Resolve(context));
        TextureReplacement second = Assert.IsType<TextureReplacement>(Resolver(file).Resolve(Context()));
        Assert.Same(decoded.Image, first.Image);
        Assert.Same(first.Image, second.Image);
        Assert.Equal(decoded.MipLevels.Count, first.MipLevels!.Count);
        Assert.Equal(first.MipLevels.Count, second.MipLevels!.Count);
        for (int level = 0; level < decoded.MipLevels.Count; level++)
        {
            Assert.Same(decoded.MipLevels[level], first.MipLevels[level]);
            Assert.Same(first.MipLevels[level], second.MipLevels[level]);
        }
    }

    [Fact]
    public void SelectedUploadRetainsItsDecodedMipChainAcrossRetiredContexts()
    {
        string stem = Target(Context());
        DemasterTextureResolver resolver = Resolver(Dds(stem + ".dds", 32, 16));
        WeakReference<PixelImage>[] previous = ResolveMipReferences(resolver);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);

        TextureReplacement next = Assert.IsType<TextureReplacement>(resolver.Resolve(Context()));
        for (int level = 0; level < previous.Length; level++)
        {
            Assert.True(previous[level].TryGetTarget(out PixelImage? image));
            Assert.Same(image, next.MipLevels![level]);
        }

        TextureReplacement updated = Assert.IsType<TextureReplacement>(Resolver(Dds(stem + ".dds", 48, 24)).Resolve(Context()));
        Assert.NotSame(next.Image, updated.Image);
        Assert.Equal(48, updated.Image.Width);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<PixelImage>[] ResolveMipReferences(DemasterTextureResolver resolver)
    {
        TextureReplacement replacement = Assert.IsType<TextureReplacement>(resolver.Resolve(Context()));
        return replacement.MipLevels!.Select(image => new WeakReference<PixelImage>(image)).ToArray();
    }

    [Fact]
    public void NativeRectangleCropsEveryRepresentableMipAndPreservesLogicalCanvas()
    {
        TextureBuildContext context = Context(x: 2, y: 2, regionWidth: 4, regionHeight: 4, logicalWidth: 12, logicalHeight: 20);
        TextureReplacement replacement = Assert.IsType<TextureReplacement>(Resolver(Dds(Target(context) + ".dds", 32, 16)).Resolve(context));
        Assert.Equal((8, 8, 12, 20), (replacement.Image.Width, replacement.Image.Height, replacement.LogicalWidth, replacement.LogicalHeight));
        Assert.Equal(new Rgba32(4, 4, 0), replacement.Image[0, 0]);
        Assert.Equal(new[] { 8, 4, 2 }, replacement.MipLevels!.Select(mip => mip.Width));
        Assert.Equal(new Rgba32(1, 1, 2), replacement.MipLevels![2][0, 0]);
        Assert.Null(replacement.Animation);
    }

    [Fact]
    public void DdsWinsBeforePngAndCatalogOwnsTheWinningPackage()
    {
        TextureBuildContext context = Context();
        string stem = Target(context);
        TextureReplacement replacement = Assert.IsType<TextureReplacement>(Resolver(Png(stem + ".png", 32, 16), Dds(stem + ".dds", 32, 16)).Resolve(context));
        Assert.Contains(stem + ".dds@1", replacement.Provenance);
        replacement = Assert.IsType<TextureReplacement>(Resolver(Png(stem + ".png", 32, 16)).Resolve(context));
        Assert.Contains(stem + ".png@1", replacement.Provenance);
        ModFile preferredImage = Dds(stem + ".dds", 48, 24);
        ModFile preferred = new("Demaster/Preferred", ModFormat.Demaster, preferredImage.RelativePath, 1, preferredImage.ReadBytes);
        replacement = Assert.IsType<TextureReplacement>(Resolver(preferred, Dds(stem + ".dds", 32, 16)).Resolve(context));
        Assert.StartsWith("Demaster/Preferred/", replacement.Provenance);
        Assert.Equal(48, replacement.Image.Width);
    }

    [Fact]
    public void CorruptPreferredFileDoesNotFallThroughAndReportsOwnership()
    {
        TextureBuildContext context = Context();
        string stem = Target(context);
        ModFile corrupt = new("Demaster/Broken", ModFormat.Demaster, stem + ".dds", 1, () => [0]);
        ModTextureLoadException failure = Assert.Throws<ModTextureLoadException>(() => Resolver(corrupt, Png(stem + ".png", 32, 16)).Resolve(context));
        Assert.Equal((corrupt.PackageId, corrupt.RelativePath), (failure.PackageId, failure.RelativePath));
    }

    [Theory]
    [InlineData(15, 8)]
    [InlineData(16, 16)]
    [InlineData(24, 12)]
    [InlineData(32, 8)]
    public void ArtworkRequiresEqualPositiveIntegralCanvasScale(int width, int height)
    {
        TextureBuildContext context = Context();
        Assert.Throws<ModTextureLoadException>(() => Resolver(Png(Target(context) + ".png", width, height)).Resolve(context));
    }

    [Fact]
    public void UnpublishedOrInvalidMetadataNeverReadsPixelsOrArtwork()
    {
        ModFile lazy = new("Demaster/Test", ModFormat.Demaster, "hashOutput/0000000000000000_HD.dds", 1, () => throw new InvalidOperationException("Artwork must stay lazy."));
        foreach ((int width, int height, int bpp, int x, int y, int regionWidth, int regionHeight) in new[] { (1024, 8, 4, 0, 0, 4, 4), (16, 8, 2, 0, 0, 4, 4), (16, 8, 4, -1, 0, 4, 4), (16, 8, 4, 0, 0, 17, 4), (16, 8, 4, 0, 7, 4, 2), (16, 8, 4, 0, 0, 0, 4) })
        {
            TextureSourceUpload upload = new(width, height, bpp, 0, () => throw new InvalidOperationException("Pixels must stay lazy."), x, y, regionWidth, regionHeight);
            Assert.Null(Resolver(lazy).Resolve(Context(upload: upload)));
        }
        Assert.Null(Resolver(lazy).Resolve(Context(published: false, upload: new(16, 8, 4, 0, () => throw new InvalidOperationException("Pixels must stay lazy.")))));
        Assert.Null(Resolver(lazy).Resolve(Context(upload: new(16, 8, 4, 0, () => new byte[511]))));
    }

    [Fact]
    public void DifferentUploadFramesUseTheirOwnContentAndRepeatedContextStaysRecognized()
    {
        TextureBuildContext first = Context(pixels: new byte[512]);
        TextureBuildContext second = Context(pixels: Enumerable.Repeat((byte)127, 512).ToArray());
        DemasterTextureResolver resolver = Resolver(Png(Target(first) + ".png", 32, 16), Png(Target(second) + ".png", 48, 24));
        Assert.Equal(32, resolver.Resolve(first)!.Image.Width);
        Assert.Equal(48, resolver.Resolve(second)!.Image.Width);
        Assert.Equal(32, resolver.Resolve(first)!.Image.Width);
    }

    [Fact]
    public void BoundedUploadWriterRecognizesTheSameNativeBytesAsOwnedMemory()
    {
        byte[] source = Enumerable.Range(0, 480).Select(index => (byte)(13 * index)).ToArray();
        TextureSourceUpload owned = new(15, 8, 4, 7, () => source);
        int writes = 0;
        TextureSourceUpload writable = new(15, 8, 4, 7, destination =>
        {
            Assert.Equal(480, destination.Length);
            source.CopyTo(destination);
            writes++;
        });
        TextureBuildContext context = Context(upload: writable);
        DemasterTextureResolver resolver = Resolver(Png(Target(Context(upload: owned)) + ".png", 30, 16));

        Assert.Equal(30, resolver.Resolve(context)!.Image.Width);
        Assert.Equal(30, resolver.Resolve(context)!.Image.Width);
        Assert.Equal(1, writes);
    }

    [Fact]
    public void EmptyOrMalformedContentCatalogDoesNotReadNativePixels()
    {
        TextureBuildContext context = Context(upload: new(16, 8, 4, 0, () => throw new InvalidOperationException("No content targets are enabled.")));
        Assert.Null(Resolver().Resolve(context));
        ModFile malformed = new("Demaster/Test", ModFormat.Demaster, "hashOutput/not-a-fingerprint_HD.png", 1, () => throw new InvalidOperationException("Malformed target must stay lazy."));
        Assert.Null(Resolver(malformed).Resolve(context));
    }

    [Fact]
    public void InspectionRequiresCanonicalContentNamesAndPublishedLayoutWithoutOpeningFiles()
    {
        string[] valid = ["hashOutput/0123456789ABCDEF_HD.dds", "hashOutput/abcdef0123456789_HD.png"];
        string[] invalid = ["hashOutput/0123456789ABCDE_HD.dds", "hashOutput/0123456789ABCDEFG_HD.dds", "hashOutput/0123456789ABCDEG_HD.dds", "hashOutput/0123456789ABCDEF.dds", "hashOutput/0123456789ABCDEF_HD.dds.bak", "hashOutput/sub/0123456789ABCDEF_HD.dds"];
        ModCatalogSnapshot catalog = new(1, [], valid.Concat(invalid).Select(path => new ModFile("Demaster/Test", ModFormat.Demaster, path, 1, () => throw new InvalidOperationException("Inspection must stay lazy."))).ToArray());
        DemasterInspection inspection = DemasterTextureResolver.Inspect(Source, catalog);
        Assert.Single(inspection.UsablePackageIds);
        Assert.Equal(invalid.Order(), inspection.Diagnostics.Select(diagnostic => diagnostic.RelativePath).Order());
        Assert.Equal(valid.Length + invalid.Length, DemasterTextureResolver.Inspect(new("unpublished", GameDataEdition.Remastered, []), catalog).Diagnostics.Count);
    }

    [Fact]
    public void ConflictingLowHalfIsRejectedBeforeArtworkRead()
    {
        TextureBuildContext context = Context();
        TextureSourceUpload upload = context.NativeUpload!;
        Assert.True(DemasterTextureFingerprint.TryCalculate(upload.Pixels.Span, upload.Width, upload.Height, upload.BytesPerPixel, upload.NativeMode, out DemasterTextureFingerprint fingerprint));
        ModFile lazy = new("Demaster/Test", ModFormat.Demaster, Target(context) + ".dds", 1, () => throw new InvalidOperationException("Collision must precede decoding."));
        DemasterTextureResolver resolver = Resolver(lazy);
        Dictionary<ulong, ulong> recognized = (Dictionary<ulong, ulong>)typeof(DemasterTextureResolver).GetField("contentUploadHashes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(resolver)!;
        recognized.Add(fingerprint.High64, fingerprint.Low64 ^ 1);
        ModTextureLoadException failure = Assert.Throws<ModTextureLoadException>(() => resolver.Resolve(context));
        Assert.Contains("collid", failure.InnerException!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(lazy.RelativePath, failure.RelativePath);
    }

    private static TextureBuildContext Context(int x = 0, int y = 0, int regionWidth = 16, int regionHeight = 8, int logicalWidth = 16, int logicalHeight = 8, bool published = true, byte[]? pixels = null, TextureSourceUpload? upload = null)
    {
        return new(new(new("test/native.bin"), "frame/0"), published ? Source : new("test", GameDataEdition.Remastered, []), 1, "test-content", logicalWidth, logicalHeight, () => throw new InvalidOperationException("Original image must stay lazy."))
        {
            NativeUpload = upload ?? new(16, 8, 4, 0, () => pixels ?? new byte[512], x, y, regionWidth, regionHeight)
        };
    }

    private static string Target(TextureBuildContext context)
    {
        TextureSourceUpload upload = context.NativeUpload!;
        Assert.True(DemasterTextureFingerprint.TryCalculate(upload.Pixels.Span, upload.Width, upload.Height, upload.BytesPerPixel, upload.NativeMode, out DemasterTextureFingerprint fingerprint));
        return $"hashOutput/{fingerprint.High64:X16}_HD";
    }

    private static DemasterTextureResolver Resolver(params ModFile[] files) => new(new(1, [], files));

    private static ModFile Png(string path, int width, int height)
    {
        using MagickImage image = new(MagickColors.Blue, (uint)width, (uint)height);
        byte[] bytes = image.ToByteArray(MagickFormat.Png);
        return new("Demaster/Test", ModFormat.Demaster, path, 1, () => bytes);
    }

    private static ModFile Dds(string path, int width, int height)
    {
        using MemoryStream stream = new();
        byte[] header = new byte[128];
        Write(0, 0x20534444);
        Write(4, 124);
        Write(12, (uint)height);
        Write(16, (uint)width);
        Write(28, (uint)(1 + (int)Math.Floor(Math.Log2(Math.Max(width, height)))));
        Write(76, 32);
        Write(80, 0x41);
        Write(88, 32);
        Write(92, 0xFF);
        Write(96, 0xFF00);
        Write(100, 0xFF0000);
        Write(104, 0xFF000000);
        stream.Write(header);
        for (int level = 0; ; level++, width = Math.Max(1, width / 2), height = Math.Max(1, height / 2))
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    stream.WriteByte((byte)x);
                    stream.WriteByte((byte)y);
                    stream.WriteByte((byte)level);
                    stream.WriteByte(255);
                }
            }
            if (width == 1 && height == 1)
            {
                break;
            }
        }
        byte[] bytes = stream.ToArray();
        return new("Demaster/Test", ModFormat.Demaster, path, 1, () => bytes);

        void Write(int offset, uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(offset, 4), value);
        }
    }

    private static byte[] Bc7Dds(uint format)
    {
        byte[] bytes = new byte[148 + 512 + 128 + 32];
        foreach ((int offset, uint value) in new (int, uint)[] { (0, 0x20534444), (4, 124), (12, 16), (16, 32), (28, 3), (76, 32), (80, 4), (84, 0x30315844), (128, format), (132, 3), (140, 1) })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        }
        for (int block = 148; block < bytes.Length; block += 16)
        {
            bytes[block] = 0x40;
            bytes[block + 3] = unchecked((byte)block);
            bytes[block + 8] = 0x73;
        }
        return bytes;
    }
}
