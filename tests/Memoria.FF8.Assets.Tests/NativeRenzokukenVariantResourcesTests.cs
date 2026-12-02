using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeRenzokukenVariantResourcesTests
{
    [Fact]
    public void Effect339_binds_its_selected_ACT_geometry_and_both_target_resources()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([339])[338];
        NativeBattleRenzokuken160Resources resources = Assert.IsType<NativeBattleRenzokuken160Resources>(binding.RenzokukenSpecialResources);
        Assert.Same(game.ReadNativeRenzokukenLateSpecialResources(339), resources);
        Assert.Same(game.ReadNativeRenzokukenResources().Single(resource => resource.MagicId == 339), resources.ActorResource);
        Assert.Equal(new uint[] { 0xE58FCC, 0xE5CC50 }, resources.ActorResource.TargetResources.Select(target => target.ResourceAddress));
        Assert.Equal(resources.ActorResource.Timeline.InputThresholds.Length, resources.ContactLeadFrames.Length);
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(0xE55F10, 0x888), resources.Animation.Data.ToArray());
        Assert.Equal(5, resources.Meshes.Length);
        Assert.All(resources.Meshes, mesh => Assert.Equal(memory.Read(mesh.Address, mesh.Bytes.Length), mesh.Bytes.ToArray()));
    }

    [Fact]
    public void OriginalSpecial161UsesItsSelectedPairedActorAndTargetResources()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([161])[160];
        NativeBattleRenzokuken160Resources resources = Assert.IsType<NativeBattleRenzokuken160Resources>(binding.RenzokukenSpecialResources);
        Assert.Equal(161, resources.ActorResource.MagicId);
        Assert.Same(game.ReadNativeRenzokukenResources().Single(resource => resource.MagicId == 161), resources.ActorResource);
        Assert.Single(resources.ActorResource.TargetResources);
        Assert.Equal(6, resources.ContactLeadFrames.Length);
        Assert.Equal(4, resources.Meshes.Length);
        var sprites = binding.RenzokukenSpecialExtraSprites ?? throw new InvalidDataException("Special Renzokuken requires its original extra sprites.");
        Assert.Equal(2, sprites.Length);
        Assert.Equal(0xDA8D28u, sprites[0].Address);
        Assert.All(sprites, sprite => Assert.NotEmpty(sprite.Bytes));
        Assert.Equal(GameDataResources.ReadNativeMemory(game.Resources).Read(0xE9AEC0, 0x454), resources.Animation.Data.ToArray());
    }

    [Theory]
    [InlineData(141, 5, 4)]
    [InlineData(160, 4, 4)]
    [InlineData(259, 6, 4)]
    [InlineData(332, 7, 5)]
    [InlineData(333, 8, 5)]
    public void OriginalVariantResourcesDecodeTheirOwnActorSpritesMeshesAndContactBanks(ushort effect, int contacts, int meshes)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([effect])[effect - 1];
        NativeBattleRenzokuken160Resources resources = effect switch
        {
            141 => Assert.IsType<NativeBattleRenzokuken160Resources>(binding.Renzokuken141Resources),
            160 => Assert.IsType<NativeBattleRenzokuken160Resources>(binding.Renzokuken160Resources),
            259 => Assert.IsType<NativeBattleRenzokuken160Resources>(binding.Renzokuken259Resources),
            332 => Assert.IsType<NativeBattleRenzokuken160Resources>(binding.Renzokuken332Resources),
            333 => Assert.IsType<NativeBattleRenzokuken160Resources>(binding.Renzokuken333Resources),
            _ => throw new InvalidOperationException()
        };
        Assert.Equal(effect, resources.ActorResource.MagicId);
        Assert.Same(game.ReadNativeRenzokukenResources().Single(resource => resource.MagicId == effect), resources.ActorResource);
        Assert.Equal(contacts, resources.ActorResource.Timeline.InputThresholds.Length);
        Assert.Equal(contacts, resources.ContactLeadFrames.Length);
        Assert.False(resources.Animation.Data.IsDefaultOrEmpty);
        Assert.Equal(3, resources.ParticleSprites.Length);
        Assert.All(resources.ParticleSprites, sprite => Assert.False(sprite.Bytes.IsDefaultOrEmpty));
        Assert.Equal(meshes, resources.Meshes.Length);
        Assert.All(resources.Meshes, mesh => Assert.False(mesh.Bytes.IsDefaultOrEmpty));
        Assert.Equal(meshes, resources.Meshes.Select(mesh => mesh.Address).Distinct().Count());
        Assert.Equal(24, resources.SpiralColors.Length);
        Assert.Equal(8, resources.StreakAgeOffsets.Length);
        Assert.Equal(8, resources.StreakPaletteOffsets.Length);
        if (effect is 332 or 333)
        {
            Assert.Equal(contacts, resources.ContactOffsets!.Value.Length);
        }
        else
        {
            Assert.Null(resources.ContactOffsets);
        }
    }
}
