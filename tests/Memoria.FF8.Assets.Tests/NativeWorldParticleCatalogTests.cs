using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeWorldParticleCatalogTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OriginalEmittersSelectByTypeFromExtendedOrReorderedCatalogs(bool reorder)
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        NativeWorldForestTables tables = assets.ForestTables;
        NativeWorldForestEffect[] catalog = reorder ? tables.Effects.Reverse().ToArray() : [.. tables.Effects, tables.GetEffect(2)];
        NativeWorldForestState initial = NativeWorldForestState.Create(0, 0);
        NativeWorldPathPosition position = new(1000, 0, 2000);
        NativeGardenWorldObject garden = new(64, 0, position, 0, 0, 0);
        NativeRagnarokWorldObject ship = new(1, 0, position, 0, 0, 0);
        byte[] random = new byte[256];
        Compare(effects => initial.Advance(0, position.X, position.Y, -position.Z, 0, 32, random, effects), 4);
        Compare(effects => initial.EmitChocoboParticles(17, 0, 1, 0, 0, position, 0, 32, random, effects).Forest, 4);
        Compare(effects => initial.AdvanceGarden(33, garden, 0, 1, random, effects), 10);
        Compare(effects => initial.AdvanceGarden(8, garden, 0, 1, random, effects), 19);
        Compare(effects => initial.EmitCactuarBurst(position, random, effects), 14);
        Compare(effects => initial.AdvanceRagnarok(33, ship, 0, 2, default, 0, tables.RagnarokThrustOffsets, random, effects), 12, 13, 15);
        Compare(effects => initial.AdvanceRagnarok(9, ship, 0, 2, default, 0, tables.RagnarokThrustOffsets, random, effects), 12, 13, 20);
        Compare(effects => initial.AdvanceRagnarok(8, ship, 0, 2, default, 0, tables.RagnarokThrustOffsets, random, effects), 12, 13, 19);

        void Compare(Func<IReadOnlyList<NativeWorldForestEffect>, NativeWorldForestState> advance, params byte[] emittedTypes)
        {
            NativeWorldForestState original = advance(tables.Effects);
            foreach (byte type in emittedTypes)
            {
                Assert.Contains(original.Particles, particle => particle.Type == type);
            }
            Assert.True(NativeWorldForestState.ContentEquals(original, advance(catalog)));
        }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(10)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(19)]
    [InlineData(20)]
    public void MissingRequiredRowIsRejectedEvenWithAnUnrelatedRecordInItsPlace(byte missingType)
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        NativeWorldForestTables tables = assets.ForestTables;
        NativeWorldForestEffect[] catalog = tables.Effects.Select(effect => effect.Type == missingType ? tables.GetEffect(2) : effect).ToArray();
        NativeWorldForestState initial = NativeWorldForestState.Create(0, 0);
        NativeWorldPathPosition position = new(1000, 0, 2000);
        NativeGardenWorldObject garden = new(64, 0, position, 0, 0, 0);
        NativeRagnarokWorldObject ship = new(1, 0, position, 0, 0, 0);
        byte[] random = new byte[256];
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() =>
        {
            _ = missingType switch
            {
                4 => initial.Advance(0, position.X, position.Y, -position.Z, 0, 32, random, catalog),
                10 => initial.AdvanceGarden(6, garden, 0, 0, random, catalog),
                14 => initial.EmitCactuarBurst(position, random, catalog),
                19 => initial.AdvanceGarden(8, garden, 0, 1, random, catalog),
                _ => initial.AdvanceRagnarok(missingType == 15 ? (byte)33 : (byte)9, ship, 0, 2, default, 0, tables.RagnarokThrustOffsets, random, catalog)
            };
        });
        Assert.Contains($"type {missingType}", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LiveSplashRequiresItsOwnRecordUntilItExpires()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        NativeWorldForestTables tables = assets.ForestTables;
        NativeWorldForestState splash = NativeWorldForestState.Create(0, 0).EmitWaterSplash(30, 1, 304, 8, default, tables.Random, tables.AllEffects);
        Assert.NotEmpty(splash.Particles);
        Assert.Throws<InvalidDataException>(() => splash.AdvanceParticlesOnly(tables.Effects));
        NativeWorldForestState advanced = splash.AdvanceParticlesOnly(tables.AllEffects);
        Assert.All(advanced.Particles, particle => Assert.Equal((byte)1, particle.Age));
        NativeWorldForestEffect shadowedRecord = tables.GetEffect(2) with { Shrink = 0 };
        Assert.True(NativeWorldForestState.ContentEquals(advanced, splash.AdvanceParticlesOnly([.. tables.AllEffects, shadowedRecord])));

        NativeWorldForestState expired = splash with { Particles = splash.Particles.Select(particle => particle with { Age = particle.Lifetime }).ToArray() };
        Assert.All(expired.AdvanceParticlesOnly(tables.Effects).Particles, particle => Assert.False(particle.Visible));
    }
}
