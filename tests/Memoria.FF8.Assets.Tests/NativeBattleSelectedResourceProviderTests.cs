using System.Collections.Immutable;
using System.Text.Json;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleSelectedResourceProviderTests
{
    [Theory]
    [InlineData(68)]
    [InlineData(92)]
    [InlineData(94)]
    [InlineData(166)]
    [InlineData(174)]
    [InlineData(213)]
    [InlineData(285)]
    [InlineData(318)]
    [InlineData(320)]
    [InlineData(321)]
    [InlineData(324)]
    [InlineData(222)]
    [InlineData(218)]
    [Trait("Category", "GameplayRegression")]
    public void RemainingEffectResourcesReachSelectedMemoryWithoutAClassicContainer(int effect)
    {
        using Source source = new();
        using GameAssets game = new(Path.GetTempPath(), resources: new ResourceService(source));
        if (effect == 222)
        {
            Assert.Throws<NotSupportedException>(() => ReadRemaining(game, effect));
        }
        else
        {
            SelectedReadException error = Assert.Throws<SelectedReadException>(() => ReadRemaining(game, effect));
            Assert.True(error.Count > 0);
        }
        Assert.Equal(0, source.ExecutableRequests);
    }

    [Theory]
    [InlineData(68)]
    [InlineData(92)]
    [InlineData(94)]
    [InlineData(166)]
    [InlineData(174)]
    [InlineData(213)]
    [InlineData(285)]
    [InlineData(318)]
    [InlineData(320)]
    [InlineData(321)]
    [InlineData(324)]
    [InlineData(222)]
    public void RemainingSelectedResourcesMatchClassicValuesAndRetainCacheOwnership(int effect)
    {
        string? classicDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_CLASSIC_GAME_DIR");
        Assert.SkipUnless(classicDirectory is not null, "Select an authenticated Classic installation for cross-edition resource parity.");
        using GameAssets classic = new(classicDirectory!);
        using GameAssets selected = new(TestResources.GameDirectory);
        object expected = ReadRemaining(classic, effect);
        object actual = ReadRemaining(selected, effect);
        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(JsonSerializer.Serialize(expected, expected.GetType()), JsonSerializer.Serialize(actual, actual.GetType()));
        // Scan can publish a selected camera overlay as a value copy; its native source cache is retained separately.
        if (effect != 68)
        {
            Assert.Same(actual, ReadRemaining(selected, effect));
        }
        if (effect != 222)
        {
            NativeBattleEffectBinding binding = selected.ReadNativeEffectCatalogForEffects([checked((ushort)effect)])[effect - 1];
            string property = effect == 92 ? "SearchResources" : effect == 94 ? "Reverse94Resources" : $"Effect{effect}Resources";
            object? bound = typeof(NativeBattleEffectBinding).GetProperty(property)!.GetValue(binding);
            Assert.Equal(JsonSerializer.Serialize(actual, actual.GetType()), JsonSerializer.Serialize(bound, actual.GetType()));
        }
    }

    [Fact]
    public void CinematicDiscoveryIncludesSelectedWaterAndGuardianMaterials()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        System.Reflection.MethodInfo method = typeof(GameAssets).GetMethod("EnumerateEffectTextureCatalog", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        List<TextureCatalogDiagnostic> diagnostics = [];
        IEnumerable<TextureCatalogEntry> discovery = (IEnumerable<TextureCatalogEntry>)method.Invoke(game, [CancellationToken.None, (Action<TextureCatalogDiagnostic>)diagnostics.Add])!;
        TextureCatalogEntry[] cinematic = discovery.Where(entry => entry.Reader == "cinematic").ToArray();
        Assert.Contains(cinematic, entry => entry.Section == 201);
        Assert.Contains(cinematic, entry => entry.Section == 222);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Message.Contains("runtime/native-executable", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(201)]
    [InlineData(222)]
    public void CinematicAuthoringReloadUsesSelectedResourcesThroughDecodedPixels(int effect)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        TextureCatalogEntry locator = new(new("ff8", $"magic/mag{effect - 1:000}_b.00", "texture/0"), "selected cinematic", "effects", "native-effect-source", 1, 1) { Reader = "cinematic", Section = effect };
        IReadOnlyList<TextureBuildContext> sources = game.LoadCatalogTextureUnit(locator);
        Assert.NotEmpty(sources);
        TextureBuildContext source = sources[0];
        Assert.True(source.Original.Width > 0);
        TextureCatalogEntry selected = locator with { Target = TextureTarget.FromContext(source) };
        Assert.Equal(source.Original.Pixels, game.LoadCatalogTexture(selected).Original.Pixels);
        TextureBuildContext crop = new(source.Key, source.Source, source.Revision, "native-effect-texture", source.LogicalWidth, source.LogicalHeight, () => source.Original)
        {
            NativeAlias = new(source.Key.Owner, source.Key.Subresource, source.Key.Palette, 0, 0, source.LogicalWidth, source.LogicalHeight, source.LogicalWidth, source.LogicalHeight)
        };
        TextureValue original = game.Resources.ResolveOriginalForExport(source);
        TextureSourceSnapshot snapshot = new(crop, original, 0) { InstalledOriginal = original };
        Assert.Contains(game.LoadAuthoringTextures(snapshot), context => context.Key == source.Key && context.Original.Pixels.SequenceEqual(source.Original.Pixels));
    }

    private static object ReadRemaining(GameAssets game, int effect) => effect switch
    {
        68 => game.ReadNativeEffect68Resources(),
        92 => game.ReadNativeSearchResources(),
        94 => game.ReadNativeReverse94Resources(),
        166 => game.ReadNativeEffect166Resources(),
        174 => game.ReadNativeEffect174Resources(),
        213 => game.ReadNativeEffect213Resources(),
        285 => game.ReadNativeEffect285Resources(),
        318 => game.ReadNativeEffect318Resources(),
        320 => game.ReadNativeEffect320Resources(),
        321 => game.ReadNativeEffect321Resources(),
        324 => game.ReadNativeEffect324Resources(),
        222 => game.ReadNativeWaterMeshResourceMap(),
        218 => game.ReadNativeEffect218Resources(),
        _ => throw new ArgumentOutOfRangeException(nameof(effect))
    };

    [Theory]
    [InlineData(44)]
    [InlineData(56)]
    [InlineData(128)]
    [InlineData(137)]
    [InlineData(138)]
    [InlineData(151)]
    [InlineData(181)]
    [InlineData(182)]
    [InlineData(186)]
    [InlineData(214)]
    [InlineData(226)]
    public void SelectedResourcesPreserveTheAuthenticatedClassicPublicReaderResult(int effect)
    {
        string? classicDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_CLASSIC_GAME_DIR");
        Assert.SkipUnless(classicDirectory is not null, "Select an authenticated Classic installation for cross-edition resource parity.");
        byte[] executable = File.ReadAllBytes(Path.Combine(classicDirectory!, "FF8_EN.exe"));
        using GameAssets game = new(TestResources.GameDirectory);
        using GameAssets classic = new(classicDirectory!);
        object expected = effect switch
        {
            44 => NativeBattleJunk44ResourcesReader.Read(executable, classic.ReadNativeJunk44Resources().Files),
            56 => NativeBattleAbsorb56ResourcesReader.Read(executable),
            128 => NativeBattleGastricJuice128ResourcesReader.Read(executable),
            137 => NativeBattleOilBlast137ResourcesReader.Read(executable),
            138 => NativeBattleSaliva138ResourcesReader.Read(executable),
            151 => NativeBattleCannonBlow151ResourcesReader.Read(executable),
            181 => NativeBattleAdditional181ResourcesReader.Read(executable),
            182 => NativeBattleAdditional182ResourcesReader.Read(executable),
            186 => NativeBattleBlaster186ResourcesReader.Read(executable),
            214 => NativeBattleGravija214ResourcesReader.Read(executable),
            226 => NativeBattleWhiteWind226ResourcesReader.Read(executable),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        object selected = Read(game, effect);
        Assert.Equal(expected.GetType(), selected.GetType());
        Assert.Equal(JsonSerializer.Serialize(expected, expected.GetType()), JsonSerializer.Serialize(selected, selected.GetType()));
    }

    [Theory]
    [InlineData(44)]
    [InlineData(56)]
    [InlineData(181)]
    [InlineData(182)]
    [InlineData(186)]
    [InlineData(214)]
    [InlineData(226)]
    [InlineData(128)]
    [InlineData(137)]
    [InlineData(138)]
    [InlineData(151)]
    [Trait("Category", "GameplayRegression")]
    public void EffectResourcesReachTheSelectedMemoryInsteadOfRequestingAClassicContainer(int effect)
    {
        using Source source = new();
        using GameAssets game = new(Path.GetTempPath(), resources: new ResourceService(source));
        SelectedReadException error = Assert.Throws<SelectedReadException>(() => Read(game, effect));
        Assert.True(error.Count > 0);
        Assert.Equal(0, source.ExecutableRequests);
    }

    [Theory]
    [InlineData(44)]
    [InlineData(56)]
    [InlineData(181)]
    [InlineData(182)]
    [InlineData(186)]
    [InlineData(214)]
    [InlineData(226)]
    [InlineData(128)]
    [InlineData(137)]
    [InlineData(138)]
    [InlineData(151)]
    public void SelectedEffectCatalogOwnsTheSameCachedResourceAsTheDirectConsumer(int effect)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        object resource = Read(game, effect);
        Assert.Same(resource, Read(game, effect));
        var binding = game.ReadNativeEffectCatalogForEffects([checked((ushort)effect)])[effect - 1];
        object? bound = effect switch
        {
            44 => binding.Junk44Resources,
            56 => binding.Absorb56Resources,
            181 => binding.Additional181Resources,
            182 => binding.Additional182Resources,
            186 => binding.Blaster186Resources,
            214 => binding.Gravija214Resources,
            226 => binding.WhiteWind226Resources,
            128 => binding.GastricJuice128Resources,
            137 => binding.OilBlast137Resources,
            138 => binding.Saliva138Resources,
            151 => binding.CannonBlow151Resources,
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        Assert.Same(resource, bound);
    }

    [Theory]
    [InlineData(0, 0x188, 22)]
    [InlineData(1, 0x194, 26)]
    [InlineData(2, 0x278, 26)]
    public void SelectedWhiteWindProgramsReachTheirActualWorkspaceConsumer(int index, int size, int duration)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleWhiteWind226Resources resources = game.ReadNativeWhiteWind226Resources();
        NativeBattleGfAnimationSource source = index == 0 ? resources.Caster : index == 1 ? resources.Sweep : resources.Target;
        NativeBattleGfAnimationWorkspace workspace = new NativeBattleGfAnimationWorkspace(new byte[size].ToImmutableArray()).Initialize7016B0(source, size);
        string initial = NativeBattleSnapshotJson.Serialize(workspace);
        NativeBattleGfAnimationAdvance first = Advance(workspace);
        Assert.True(first.EmittedNodes > 0);
        NativeBattleGfAnimationWorkspace restored = NativeBattleSnapshotJson.Deserialize<NativeBattleGfAnimationWorkspace>(NativeBattleSnapshotJson.Serialize(first.Workspace))!;
        Assert.Equal(NativeBattleSnapshotJson.Serialize(Advance(first.Workspace)), NativeBattleSnapshotJson.Serialize(Advance(restored)));
        workspace = NativeBattleSnapshotJson.Deserialize<NativeBattleGfAnimationWorkspace>(initial)!;
        for (int frame = 0; frame < duration; frame++)
        {
            NativeBattleGfAnimationAdvance next = Advance(workspace);
            Assert.Equal(duration - frame - 1, next.Remaining);
            workspace = next.Workspace;
        }

        NativeBattleGfAnimationAdvance Advance(NativeBattleGfAnimationWorkspace current) => current.Advance701970(source, 0, (retained, node) => retained);
    }

    private static object Read(GameAssets game, int effect) => effect switch
    {
        44 => game.ReadNativeJunk44Resources(),
        56 => game.ReadNativeAbsorb56Resources(),
        181 => game.ReadNativeAdditional181Resources(),
        182 => game.ReadNativeAdditional182Resources(),
        186 => game.ReadNativeBlaster186Resources(),
        214 => game.ReadNativeGravija214Resources(),
        226 => game.ReadNativeWhiteWind226Resources(),
        128 => game.ReadNativeGastricJuice128Resources(),
        137 => game.ReadNativeOilBlast137Resources(),
        138 => game.ReadNativeSaliva138Resources(),
        151 => game.ReadNativeCannonBlow151Resources(),
        _ => throw new ArgumentOutOfRangeException(nameof(effect))
    };

    private sealed class SelectedReadException(uint address, int count) : Exception
    {
        public uint Address { get; } = address;
        public int Count { get; } = count;
    }

    private sealed class Source : IResourceSource, IGameArchiveSource, IGameNativeMemorySource
    {
        public ResourceSourceDescriptor Descriptor { get; } = new("fixture", GameDataEdition.Remastered, []);
        public string SourceHash => "fixture-native-memory";
        public int ExecutableRequests { get; private set; }

        public ResourceContent? Find(ResourceKey key)
        {
            if (key.Path == "runtime/native-executable")
            {
                ExecutableRequests++;
                throw new NotSupportedException("The selected source supplies guest memory, not a Classic container.");
            }
            if (key.Path.StartsWith("magic/", StringComparison.Ordinal))
            {
                return new(key, "effect", 1, "fixture", () => new MemoryStream([], false));
            }
            return key.Path == "field/mapdata/maplist" ? new(key, "maplist", 1, "fixture", () => new MemoryStream("sample\n"u8.ToArray(), false)) : null;
        }

        public byte[] Read(uint address, int count) => throw new SelectedReadException(address, count);
        public byte[] ReadLoader(uint address, int count) => throw new SelectedReadException(address, count);
        public IFlArchive OpenArchive(string family) => new Archive();

        public void Dispose()
        {
        }
    }

    private sealed class Archive : IFlArchive
    {
        public IReadOnlyList<IFlArchiveEntry> Entries => [];
        public IFlArchiveEntry AddEntry(string relativePath) => throw new NotSupportedException();
        public void RemoveEntry(string relativePath) => throw new NotSupportedException();
        public void Flush() => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void Dispose()
        {
        }
    }
}
