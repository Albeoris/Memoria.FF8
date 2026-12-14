using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEyePlaneReplacementTests
{
    private static readonly Rgba32 OpenColor = new(91, 32, 17, 255);
    private static readonly Rgba32 ClosedColor = new(14, 73, 29, 255);

    [Fact]
    public void InstalledBodyEyePrimitivesSelectTheirOriginalOpenClosedAndReopenedMaterial()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(directory), "Select optional Remastered resources with MEMORIA_FF8_REMASTERED_GAME_DIR.");
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        ResourceService resources = new(source);
        using BattleAssets assets = new(directory!, resources);
        BattleModel model = assets.LoadModel("d3c007.dat");
        ResourceTextureList textures = Assert.IsType<ResourceTextureList>(model.Textures);
        NativeBattleModelTextureLoad load = NativeBattleModelTextures.Prepare507400(model.NativeBodyTexturePack!, 0);
        NativeBattleEffectTextureState state = NativeBattleModelTextures.Enqueue507400(NativeBattleEffectTextureState.FromColdProcess(), load).Drain505D20().State;
        IReadOnlyList<NativeBattleTextureReplacement> replacements = NativeBattleTextureReplacements.Bind(model, load.Binding);
        NativeBattleTextureReplacement material = replacements.First(candidate => candidate.RequiresCompleteMaterialWords && ReferenceEquals(candidate.Image, textures.GetTexture(1).Image));
        PixelImage open = textures.GetTexture(1).Image;
        PixelImage closed = textures.GetTexture(1).Variants!["eyes-closed"];
        Check(open);
        Copy(1);
        Check(closed);
        state = NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(state));
        Check(closed);
        Copy(0);
        Check(open);

        void Copy(int variant)
        {
            NativeBattleTextureCopy copy = NativeBattleTextureMotion.Plan50C780(model.NativeTextureAnimations, load.AllocatedSlots, 0, variant)!;
            state = state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
        }

        void Check(PixelImage expected)
        {
            int rowIndex = (material.Page & 31) + ((material.Page >> 7) & 3) * 32;
            NativeBattlePcTextureWindowPixels retained = NativeBattlePcTextureWindowPixels.Capture(rowIndex, new(0, 0, 256, 256), state);
            NativeBattleModelTextureProofs proofs = new();
            foreach ((int x, int y) in new[] { (15, 29), (50, 60) })
            {
                PixelImage native = NativeBattleEffectTextureReader.DecodePcRegion(state, material.Page, material.Clut, material.U + x, material.V + y, 1, 1);
                PixelImage selected = NativeBattleEffectTextureReader.ApplyModelReplacements(native, state, material.Page, material.Clut, material.U + x, material.V + y, null, replacements);
                Assert.Equal((3, 3), (selected.Width, selected.Height));
                for (int row = 0; row < 3; row++)
                {
                    for (int column = 0; column < 3; column++)
                    {
                        Assert.Equal(expected[x * 3 + column, y * 3 + row], selected[column, row]);
                    }
                }
                for (int repeat = 0; repeat < 2; repeat++)
                {
                    NativeBattleSamplerTexture sampler = Assert.IsType<NativeBattleSamplerTexture>(NativeBattleEffectTextureReader.TrySelectModelBinding(state, material.Page, material.Clut, 0, 0, 256, 256, retained, replacements, null, new(material.U + x, material.V + y, 1, 1), proofs));
                    Assert.Equal(ReferenceEquals(expected, closed) ? 0.5f : 0f, sampler.OffsetU);
                }
            }
        }
    }

    [Fact]
    public void SelectedOriginalBodyCatalogMapsClosedPlanesThroughItsActualNativeCopyTargets()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? catalog = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_EYE_MODEL_CATALOG");
        Assert.SkipUnless(Directory.Exists(directory) && File.Exists(catalog), "Select original resources and an optional body model JSON array with MEMORIA_FF8_GAME_DIR and MEMORIA_FF8_BATTLE_EYE_MODEL_CATALOG.");
        string[] names = JsonSerializer.Deserialize<string[]>(File.ReadAllText(catalog!)) ?? throw new InvalidDataException("The body model catalog must be a JSON string array.");
        Assert.NotEmpty(names);
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        ResourceService resources = new(source);
        using BattleAssets assets = new(directory!, resources);
        foreach (string name in names)
        {
            Assert.Matches(@"\Ad[0-9a-f]c[0-9]{3}\.dat\z", name);
            BattleModel model = assets.LoadModel(name);
            NativeBattleModelTextureLoad load = NativeBattleModelTextures.Prepare507400(model.NativeBodyTexturePack!, 0);
            NativeBattleEffectTextureState state = NativeBattleModelTextures.Enqueue507400(NativeBattleEffectTextureState.FromColdProcess(), load).Drain505D20().State;
            NativeBattleTextureCopy open = NativeBattleTextureMotion.Plan50C780(model.NativeTextureAnimations, load.AllocatedSlots, 0, 0) ?? throw new InvalidDataException($"Body {name} has no native open copy.");
            NativeBattleTextureCopy closed = NativeBattleTextureMotion.Plan50C780(model.NativeTextureAnimations, load.AllocatedSlots, 0, 1) ?? throw new InvalidDataException($"Body {name} has no native closed copy.");
            resources.Prepare(new Planes(false)).Commit();
            IReadOnlyList<NativeBattleTextureReplacement> baseline = NativeBattleTextureReplacements.Bind(model, load.Binding);
            Assert.NotEmpty(baseline);
            resources.Prepare(new Planes()).Commit();
            IReadOnlyList<NativeBattleTextureReplacement> replacements = NativeBattleTextureReplacements.Bind(model, load.Binding);
            Assert.True(replacements.Count > baseline.Count, $"Body {name} has no proved closed-plane copy candidate.");
            state = Copy(state, closed);
            int changed = 0;
            foreach (NativeBattleTextureReplacement material in baseline)
            {
                PixelImage original = NativeBattleEffectTextureReader.DecodePcRegion(state, material.Page, material.Clut, material.U, material.V, material.Width, material.Height);
                PixelImage selected = NativeBattleEffectTextureReader.ApplyModelReplacements(original, state, material.Page, material.Clut, material.U, material.V, null, replacements);
                int closedPixels = 0;
                for (int y = 0; y < selected.Height; y++)
                {
                    for (int x = 0; x < selected.Width; x++)
                    {
                        if (selected[x, y] != ClosedColor)
                        {
                            continue;
                        }
                        changed++;
                        closedPixels++;
                    }
                }
                Assert.True(closedPixels == 0 || closedPixels == selected.Width * selected.Height, $"Body {name} selected a partial HD plane.");
            }
            Assert.True(changed > 0, $"Body {name} never samples its proved closed-plane destination.");
            state = Copy(state, open);
            foreach (NativeBattleTextureReplacement material in baseline)
            {
                PixelImage original = NativeBattleEffectTextureReader.DecodePcRegion(state, material.Page, material.Clut, material.U, material.V, material.Width, material.Height);
                PixelImage selected = NativeBattleEffectTextureReader.ApplyModelReplacements(original, state, material.Page, material.Clut, material.U, material.V, null, replacements);
                Assert.All(selected.Pixels, color => Assert.Equal(OpenColor, color));
            }
        }

        static NativeBattleEffectTextureState Copy(NativeBattleEffectTextureState state, NativeBattleTextureCopy copy) => state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void ActualCopiedWordsSelectTheWholeClosedPlaneOnEitherMaterial(int target, bool distinctOpenCopy)
    {
        using InMemoryResourceSource source = new(new("synthetic", GameDataEdition.Classic, []));
        ResourceService resources = new(source);
        AssetHandle<TextureValue>[] handles = Enumerable.Range(0, 2).Select(index => resources.GetTexture(new(new(new("battle/d0c000.dat"), $"texture/{index}"), source.Descriptor, 1, "classic-battle", 8, 8, () => new(8, 8)))).ToArray();
        BattleModel model = Model(new ResourceTextureList(handles), target, distinctOpenCopy);
        NativeBattleModelTextureLoad load = NativeBattleModelTextures.Prepare507400(model.NativeBodyTexturePack!, 15);
        NativeBattleEffectTextureState state = NativeBattleModelTextures.Enqueue507400(NativeBattleEffectTextureState.FromColdProcess(), load).Drain505D20().State;
        resources.Prepare(new Planes()).Commit();
        IReadOnlyList<NativeBattleTextureReplacement> replacements = NativeBattleTextureReplacements.Bind(model, load.Binding);
        Assert.Equal(distinctOpenCopy ? 4 : 3, replacements.Count);
        PixelImage closedPlane = replacements.Single(replacement => replacement.Image.Pixels.Contains(ClosedColor)).Image;
        Assert.Same(closedPlane, NativeBattleTextureReplacements.Bind(model, load.Binding).Single(replacement => replacement.Image.Pixels.Contains(ClosedColor)).Image);
        NativeBattleModelTextureBinding independentBinding = new(load.Binding.PaletteRows);
        Assert.Same(closedPlane, NativeBattleTextureReplacements.Bind(model, independentBinding).Single(replacement => replacement.Image.Pixels.Contains(ClosedColor)).Image);
        BattleModel independentModel = model with { Name = "d1c001.dat" };
        Assert.Same(closedPlane, NativeBattleTextureReplacements.Bind(independentModel, load.Binding).Single(replacement => replacement.Image.Pixels.Contains(ClosedColor)).Image);
        foreach (int descriptorDimension in new[] { 5, 6 })
        {
            byte[] motion = model.NativeTextureAnimations!.Value.ToArray();
            motion[descriptorDimension] = 0;
            BattleModel emptyCopy = model with { NativeTextureAnimations = motion.ToImmutableArray() };
            Assert.Equal(2, NativeBattleTextureReplacements.Bind(emptyCopy, load.Binding).Count);
        }
        NativeBattleTextureReplacement baseline = replacements.First(replacement => replacement.Clut >> 6 == 228 + target);
        Assert.All(Sample(state).Pixels, color => Assert.Equal(OpenColor, color));
        Assert.All(SampleUnchangedCorner(state).Pixels, color => Assert.Equal(OpenColor, color));
        CheckSampler(0);
        NativeBattleTextureCopy copy = NativeBattleTextureMotion.Plan50C780(model.NativeTextureAnimations, load.AllocatedSlots, 0, 1)!;
        state = state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
        PixelImage selected = Sample(state);
        Assert.All(SampleUnchangedCorner(state).Pixels, color => Assert.Equal(ClosedColor, color));
        CheckSampler(0.5f);
        Assert.Equal((16, 16), (selected.Width, selected.Height));
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                Assert.Equal(ClosedColor, selected[x, y]);
            }
        }
        int pageX = (baseline.Page & 15) * 64;
        int pageY = (baseline.Page & 16) * 16;
        NativeBattleEffectTextureState unrelated = NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(state)).Upload45BD30((short)pageX, (short)(pageY + baseline.V), 1, 1, [9, 9]);
        PixelImage native = Decode(unrelated);
        Assert.Same(native, NativeBattleEffectTextureReader.ApplyModelReplacements(native, unrelated, baseline.Page, baseline.Clut, baseline.U, baseline.V, null, replacements));
        int paletteX = (baseline.Clut & 63) * 16;
        int paletteY = baseline.Clut >> 6;
        NativeBattleEffectTextureState changedPalette = NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(state)).Upload45BD30((short)paletteX, (short)paletteY, 1, 1, [9, 9]);
        native = Decode(changedPalette);
        Assert.Same(native, NativeBattleEffectTextureReader.ApplyModelReplacements(native, changedPalette, baseline.Page, baseline.Clut, baseline.U, baseline.V, null, replacements));
        copy = NativeBattleTextureMotion.Plan50C780(model.NativeTextureAnimations, load.AllocatedSlots, 0, 0)!;
        state = state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
        Assert.All(Sample(state).Pixels, color => Assert.Equal(OpenColor, color));
        Assert.All(SampleUnchangedCorner(state).Pixels, color => Assert.Equal(OpenColor, color));
        CheckSampler(0);
        Rgba32 changedClosedColor = new(113, 47, 81, 255);
        resources.Prepare(new Planes(closedColor: changedClosedColor)).Commit();
        PixelImage republished = NativeBattleTextureReplacements.Bind(model, load.Binding).Single(replacement => replacement.Image.Pixels.Contains(changedClosedColor)).Image;
        Assert.NotSame(closedPlane, republished);
        Assert.Equal(changedClosedColor, republished[4, 2]);
        Assert.Same(republished, NativeBattleTextureReplacements.Bind(model, load.Binding).Single(replacement => replacement.Image.Pixels.Contains(changedClosedColor)).Image);
        resources.Prepare(null).Commit();
        Assert.Empty(NativeBattleTextureReplacements.Bind(model, load.Binding));

        PixelImage Decode(NativeBattleEffectTextureState current) => NativeBattleEffectTextureReader.DecodePcRegion(current, baseline.Page, baseline.Clut, baseline.U, baseline.V, 8, 8);
        PixelImage Sample(NativeBattleEffectTextureState current) => NativeBattleEffectTextureReader.ApplyModelReplacements(Decode(current), current, baseline.Page, baseline.Clut, baseline.U, baseline.V, null, replacements);
        PixelImage SampleUnchangedCorner(NativeBattleEffectTextureState current)
        {
            PixelImage native = NativeBattleEffectTextureReader.DecodePcRegion(current, baseline.Page, baseline.Clut, baseline.U, baseline.V, 1, 1);
            return NativeBattleEffectTextureReader.ApplyModelReplacements(native, current, baseline.Page, baseline.Clut, baseline.U, baseline.V, null, replacements);
        }
        void CheckSampler(float offset)
        {
            int row = (baseline.Page & 31) + ((baseline.Page >> 7) & 3) * 32;
            NativeBattlePcTextureWindowPixels retained = NativeBattlePcTextureWindowPixels.Capture(row, new(0, 0, 256, 256), state);
            NativeBattleModelTextureProofs proofs = new();
            for (int repeat = 0; repeat < 2; repeat++)
            {
                NativeBattleSamplerTexture sampler = Assert.IsType<NativeBattleSamplerTexture>(NativeBattleEffectTextureReader.TrySelectModelBinding(state, baseline.Page, baseline.Clut, 0, 0, 256, 256, retained, replacements, null, new(baseline.U, baseline.V, 1, 1), proofs));
                Assert.Equal(offset, sampler.OffsetU);
            }
        }
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(97, 95, 1, 96)]
    [InlineData(97, 90, 96, 97)]
    [InlineData(112, 90, 1, 96)]
    [InlineData(128, 126, 1, 128)]
    public void Linked_strip_can_only_replace_unused_body_padding(int timHeight, int lastV, byte copyV, int ownedHeight)
    {
        using InMemoryResourceSource source = new(new("synthetic", GameDataEdition.Remastered, []));
        ResourceService resources = new(source);
        AssetHandle<TextureValue>[] handles = Enumerable.Range(0, 2).Select(index => resources.GetTexture(new(new(new("battle/d0c000.dat"), $"texture/{index}"), source.Descriptor, 1, "classic-battle", 8, index == 0 ? 8 : timHeight, () => new(8, index == 0 ? 8 : timHeight)))).ToArray();
        resources.Prepare(new Planes()).Commit();
        BattleModel model = Model(new ResourceTextureList(handles), 1, true, timHeight, lastV, copyV);
        NativeBattleModelTextureLoad load = NativeBattleModelTextures.Prepare507400(model.NativeBodyTexturePack!, 0);
        NativeBattleEffectTextureState state = NativeBattleModelTextures.Enqueue507400(NativeBattleEffectTextureState.FromColdProcess(), load).Drain505D20().State;
        IReadOnlyList<NativeBattleTextureReplacement> replacements = NativeBattleTextureReplacements.Bind(model, load.Binding);
        NativeBattleTextureReplacement body = replacements.First(item => item.RequiresCompleteMaterialWords);
        Assert.Equal(ownedHeight, body.Height);
        Assert.Equal(timHeight, body.LogicalImageHeight);
        NativeBattleTextureCopy copy = NativeBattleTextureMotion.Plan50C780(model.NativeTextureAnimations, load.AllocatedSlots, 0, 1)!;
        state = state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
        NativeBattleModelTextureProofs proofs = new();
        Check(true);
        state = state.Upload45BD30(640, 224, 4, 32, new byte[4 * 32 * 2]);
        Check(ownedHeight == 96);
        state = state.Upload45BD30(640, 223, 1, 1, [9, 9]);
        Check(false);

        void Check(bool expectHd)
        {
            int row = (body.Page & 31) + ((body.Page >> 7) & 3) * 32;
            NativeBattlePcTextureWindowPixels retained = NativeBattlePcTextureWindowPixels.Capture(row, new(0, 0, 256, 256), state);
            NativeBattlePrimitiveTextureWindow corner = new(body.U, body.V, 1, 1);
            NativeBattleSamplerTexture? sampler = NativeBattleEffectTextureReader.TrySelectModelBinding(state, body.Page, body.Clut, 0, 0, 256, 256, retained, replacements, null, corner, proofs);
            PixelImage native = NativeBattleEffectTextureReader.DecodePcRegion(state, body.Page, body.Clut, body.U, body.V, 1, 1);
            PixelImage selected = NativeBattleEffectTextureReader.ApplyModelReplacements(native, state, body.Page, body.Clut, body.U, body.V, null, replacements);
            if (expectHd)
            {
                Assert.Equal(0.5f, sampler!.Value.OffsetU);
                Assert.Equal(256f / timHeight, sampler.Value.ScaleV);
                Assert.All(selected.Pixels, pixel => Assert.Equal(ClosedColor, pixel));
            }
            else
            {
                Assert.Null(sampler);
                Assert.Same(native, selected);
            }
        }
    }

    private static BattleModel Model(ResourceTextureList textures, int target, bool distinctOpenCopy, int secondHeight = 8, int lastV = 0, byte copyV = 1)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write(2);
        writer.Write(12);
        writer.Write(620);
        for (int index = 0; index < 2; index++)
        {
            writer.Write(16);
            writer.Write(9);
            writer.Write(524);
            writer.Write((ushort)0);
            writer.Write((ushort)(224 + index));
            writer.Write((ushort)256);
            writer.Write((ushort)1);
            for (int color = 0; color < 256; color++)
            {
                writer.Write((ushort)(color == 1 ? 31 : color == 2 ? 992 : 0));
            }
            int height = index == 0 ? 8 : secondHeight;
            writer.Write(12 + 8 * height);
            writer.Write((ushort)640);
            writer.Write((ushort)(128 * index));
            writer.Write((ushort)4);
            writer.Write((ushort)height);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    writer.Write((ushort)(x == 2 && y == 4 ? 0x0202 : distinctOpenCopy && index == target && x == 1 && y == 1 ? 0x0303 : 0x0101));
                }
            }
        }
        BattleMesh[] meshes = Enumerable.Range(0, 2).Select(index => new BattleMesh([], [new([], [Vector2.Zero, new(0, index * lastV)], index, default) { NativeMaterial = new(0x8A, (ushort)((224 + index) << 6), [Vector2.Zero, new(0, index * lastV)]) }])).ToArray();
        return new("d0c000.dat", [], meshes, textures, [], 1)
        {
            NativeBodyTexturePack = new("synthetic:body", stream.ToArray().ToImmutableArray()),
            NativeTextureAnimations = new byte[] { 2, 0, (byte)target, 1, copyV, 1, 1, 1, 0, 0, 1, 4, 2, 4 }.ToImmutableArray()
        };
    }

    private sealed class Planes(bool includeClosed = true, Rgba32? closedColor = null) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            int width = context.LogicalWidth * 2;
            int height = context.LogicalHeight * 2;
            PixelImage open = new(width, height, Enumerable.Repeat(OpenColor, width * height).ToArray());
            PixelImage closed = new(width, height, Enumerable.Repeat(closedColor ?? ClosedColor, width * height).ToArray());
            PixelImage atlas = new(width * 2, height);
            for (int y = 0; y < height; y++)
            {
                open.Pixels.AsSpan(y * width, width).CopyTo(atlas.Pixels.AsSpan(y * width * 2, width));
                closed.Pixels.AsSpan(y * width, width).CopyTo(atlas.Pixels.AsSpan(y * width * 2 + width, width));
            }
            return new(open, "synthetic:planes", context.LogicalWidth, context.LogicalHeight, Variants: includeClosed ? new Dictionary<string, PixelImage> { ["eyes-closed"] = closed } : null)
            {
                NativeBattleSampling = new(TextureNativeBattleAllocation.CharacterAtlas, new(() => atlas), 0, 0, width, height) { AlternateXOffset = includeClosed ? width : null }
            };
        }
    }
}
