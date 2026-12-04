using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleSamplerBindingTests
{
    [Fact]
    public void Primary_common_image_classifies_from_sampled_provenance_without_registration_order()
    {
        NativeBattleTextureOrigin origin = new("a8def0.tim", 0, NativeBattleTextureRole.Pixels, 4, 64, 256) { Domain = NativeBattleTextureDomain.Battle };
        NativeBattleEffectTextureState state = NativeBattleEffectTextureState.FromColdProcess() with { LiveTextureSources = [new(origin, 704, 256, 64, 256)] };

        NativeBattleSamplerBinding primary = NativeBattleEffectTextureReader.DescribeOriginalBinding(state, 0x3B, 0, 0, 256, 256, coverage: new(64, 64, 64, 64));

        Assert.Equal(NativeBattleSamplerAllocation.PrimaryIndexed, primary.Allocation);
        Assert.Equal(0x0B, primary.VramType);
        Assert.False(primary.LocalLinear);
        NativeBattleSamplerState sampler = new();
        sampler.Apply(NativeBattleSamplerTransition.BeginSemiTransparent);
        Assert.Equal(NativeBattleSamplerAddress.Repeat, sampler.Resolve(primary, 0.25f).Address);
        Assert.True(sampler.Resolve(primary, 0.25f).Linear);
    }

    [Fact]
    public void A_selected_bite_bug_plane_keeps_the_complete_atlas_and_its_native_transform()
    {
        PixelImage atlas = new(768, 768);
        TextureNativeBattleSampling sampling = new(TextureNativeBattleAllocation.MonsterAtlas, new(() => atlas), 0, 384, 384, 384) { DescriptorPage = 10 };
        const string owner = "battle/c0m007.dat";
        NativeBattleEffectTextureState state = NativeBattleEffectTextureState.FromColdProcess();
        NativeBattleTextureReplacement replacement = new(0x8A, 0, 0, 128, 128, 128, new(384, 384), 64, [], []) { NativeBattleSampling = sampling, SourceOwner = owner };
        NativeBattleSamplerTexture selected = Assert.IsType<NativeBattleSamplerTexture>(NativeBattleEffectTextureReader.TrySelectModelBinding(state, 0x8A, 0, 0, 0, 256, 256, null, [replacement], owner, new(16, 144, 64, 64)));
        Assert.Same(atlas, selected.Image);
        Assert.Equal((1f, 1f, 0f, 0f), (selected.ScaleU, selected.ScaleV, selected.OffsetU, selected.OffsetV));
        Assert.Equal(NativeBattleSamplerAllocation.BattleAtlas, selected.Binding.Allocation);
        Assert.Null(NativeBattleEffectTextureReader.TrySelectModelBinding(state, 0x8A, 0, 0, 0, 256, 256, null, [replacement with { NativeBattleSampling = null }], owner, new(16, 144, 64, 64)));
        Assert.Null(NativeBattleEffectTextureReader.TrySelectModelBinding(state, 0x8A, 0, 0, 0, 256, 256, null, [replacement], owner, new(16, 120, 64, 64)));
    }

    [Fact]
    public void Atlas_bank_transform_keeps_samples_beyond_the_physical_right_edge_for_legacy_clamp()
    {
        PixelImage atlas = new(768, 768);
        TextureNativeBattleSampling sampling = new(TextureNativeBattleAllocation.EffectAtlas, new(() => atlas), 672, 0, 192, 384) { DescriptorPage = 29, Resident = new(29, 0, 902) };
        NativeBattleSamplerTexture selected = NativeBattleSamplerTexture.Select(sampling, 64, 128, 0, 0, 64, 128);
        Assert.Equal((0.25f, 0.5f, 0.875f, 0f), (selected.ScaleU, selected.ScaleV, selected.OffsetU, selected.OffsetV));
        NativeBattleSamplerState state = new();
        Assert.True(state.Resolve(selected.Binding, 0.5f).RebindPrimary);
    }
}
