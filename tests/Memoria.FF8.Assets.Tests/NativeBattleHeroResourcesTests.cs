using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleHeroResourcesTests
{
    [Fact]
    public void Effect309_binding_keeps_its_owned_ACTs_and_fan_in_selected_memory()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleHeroProfile profile = NativeBattleHeroProfile.ForEffect(309);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([309])[308];
        NativeBattleHeroResources hero = Assert.IsType<NativeBattleHeroResources>(binding.HeroResources);
        Assert.Same(game.ReadNativeHeroResources(309), hero);
        Assert.Equal(0x10244E4u, hero.Main.Address);
        Assert.Equal(0x1024D6Cu, hero.Orbit.Address);
        Assert.Equal(NativeBattleHeroProfile.TextureName, binding.InitializerAsset!.Name);
        Assert.Equal(300188u, hero.Sound);
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(profile.MainSource, 0x888), hero.Main.Data.ToArray());
        Assert.Equal(memory.Read(profile.OrbitSource, 0x7BC), hero.Orbit.Data.ToArray());
        Assert.Equal(memory.Read(profile.FanSource, 0x2B8), hero.Fan.ToArray());
    }

    [Fact]
    public void Selected_Holy_War_resources_keep_the_original_ACT_sources_fan_and_sound()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleHeroResources holy = game.ReadNativeHeroResources(310);
        Assert.Equal(0x10231D8u, holy.Main.Address);
        Assert.Equal(0x1023A60u, holy.Orbit.Address);
        Assert.Equal(0x888, holy.Main.Data.Length);
        Assert.Equal(0x7BC, holy.Orbit.Data.Length);
        Assert.Equal(0x2B8, holy.Fan.Length);
        Assert.Equal(300188u, holy.Sound);
        Assert.Same(holy, game.ReadNativeHeroResources(310));
    }

    [Fact]
    public void Original_resources_admit_both_distinct_native_addresses_and_the_complete_typed_timelines()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select installed original resources to check the Hero modules.");
        using GameAssets game = new(directory!);
        NativeBattleHeroResources hero = game.ReadNativeHeroResources(309);
        NativeBattleHeroResources holy = game.ReadNativeHeroResources(310);
        Assert.Equal(0x10244E4u, hero.Main.Address);
        Assert.Equal(0x10231D8u, holy.Main.Address);
        Assert.Equal(0x1024D6Cu, hero.Orbit.Address);
        Assert.Equal(0x1023A60u, holy.Orbit.Address);
        Assert.Equal(0x888, hero.Main.Data.Length);
        Assert.Equal(0x7BC, hero.Orbit.Data.Length);
        Assert.Equal(0x2B8, hero.Fan.Length);
        Assert.Equal(hero.Main.Data.ToArray(), holy.Main.Data.ToArray());
        Assert.Equal(hero.Orbit.Data.ToArray(), holy.Orbit.Data.ToArray());
        Assert.Equal(hero.Fan.ToArray(), holy.Fan.ToArray());
        Assert.Equal(300188u, hero.Sound);
        Assert.Equal(hero.Sound, holy.Sound);
        int geometry = BinaryPrimitives.ReadInt32LittleEndian(hero.Main.Data.AsSpan().Slice(8));
        int firstFace = geometry + BinaryPrimitives.ReadInt32LittleEndian(hero.Main.Data.AsSpan().Slice(geometry)) + 16;
        ushort[] encoded = Enumerable.Range(0, 16).SelectMany(face => Enumerable.Range(0, 4).Select(corner => BinaryPrimitives.ReadUInt16LittleEndian(hero.Main.Data.AsSpan().Slice(firstFace + face * 24 + 4 + corner * 2)))).ToArray();
        Assert.Contains((ushort)2, encoded);
        Assert.Contains((ushort)48, encoded);
        Assert.All(encoded, value =>
        {
            Assert.Equal(0, value & 1);
            Assert.InRange(value * 4, 0, 25 * 8 - 8);
        });
        Assert.Same(hero, game.ReadNativeHeroResources(309));
        Assert.Same(holy, game.ReadNativeHeroResources(310));
        Assert.Throws<NotSupportedException>(() => game.ReadNativeHeroResources(308));
    }
}
