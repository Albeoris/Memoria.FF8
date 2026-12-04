namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleSamplerTests
{
    [Fact]
    public void Fresh_translucent_container_and_rectangle_material_changes_follow_the_ordered_stream()
    {
        NativeBattleSamplerState state = new();
        NativeBattlePrimitiveDrawMode polygon = new(0x3B) { TextureSelection = Window(27) };
        NativeBattlePrimitiveDrawMode rectangle = polygon with { SamplerUsesSpriteTileCache = true };
        NativeBattleSamplerBinding original = NativeBattleSamplerBinding.ForVram(NativeBattleSamplerAllocation.PrimaryIndexed, 0x0B, 27, false);
        state.ApplyDraw(0, 0x66, rectangle);
        Assert.Null(state.PassLinear);

        state.ApplyDraw(2, 0x2E, polygon);
        Assert.True(state.Resolve(original).Linear);
        state.ApplyDraw(2, 0x66, polygon with { SamplerUsesSpriteTileCache = false });
        Assert.True(state.Resolve(original).Linear);

        state.ApplyDraw(2, 0x66, rectangle);
        Assert.False(state.Resolve(original).Linear);
        state.ApplyDraw(2, 0x2E, polygon);
        Assert.False(state.Resolve(original).Linear);
    }

    [Fact]
    public void Controls_and_skipped_commands_do_not_invalidate_the_current_semitransparent_material()
    {
        NativeBattleSamplerState state = new();
        NativeBattlePrimitiveDrawMode mode = new(0x3B) { TextureSelection = Window(27), SamplerUsesSpriteTileCache = false };

        state.ApplyDraw(2, 0x2E, mode);
        state.ApplyDraw(2, 0xE1, mode);
        state.ApplyDraw(2, 0xE2, mode);
        state.ApplyDraw(2, 0x80, mode);
        state.ApplyDraw(2, 0x2C, mode);
        state.ApplyDraw(2, 0x66, mode);
        Assert.True(state.PassLinear);

        state.ApplyDraw(2, 0x22, new(null));
        state.ApplyDraw(2, 0x66, mode);
        Assert.False(state.PassLinear);
    }

    [Fact]
    public void Opaque_group_one_uses_linear_and_the_auxiliary_group_zero_uses_nearest()
    {
        NativeBattleSamplerState state = new();
        NativeBattlePrimitiveDrawMode mode = new(0x8A) { TextureSelection = Window(42) };
        NativeBattleSamplerBinding monster = NativeBattleSamplerBinding.ForVram(NativeBattleSamplerAllocation.BattleAtlas, 0x0B, 10, true);

        state.ApplyDraw(1, 0x2C, mode);
        Assert.Equal(new(NativeBattleSamplerAllocation.BattleAtlas, true, false), state.Resolve(monster));
        NativeBattleSamplerState auxiliary = state;
        auxiliary.Apply(NativeBattleSamplerTransition.OpaqueQueued0);
        Assert.Equal(new(NativeBattleSamplerAllocation.BattleAtlas, false, false), auxiliary.Resolve(monster));
        auxiliary.Apply(NativeBattleSamplerTransition.OpaqueQueued2);
        Assert.False(auxiliary.Resolve(monster).Linear);
        Assert.True(state.Resolve(monster).Linear);
    }

    [Fact]
    public void Local_opt_in_requires_eligibility_and_never_changes_wrap()
    {
        NativeBattleSamplerState state = new();
        state.Apply(NativeBattleSamplerTransition.OpaqueQueued0);
        NativeBattleSamplerBinding direct = NativeBattleSamplerBinding.ForDirectFile(NativeBattleSamplerAllocation.PngClampToEdge, 1);
        Assert.True(state.Resolve(direct).Linear);
        Assert.False(state.Resolve(direct with { AlternateSystemEnabled = false }).Linear);
        Assert.Equal(NativeBattleSamplerAddress.ClampToEdge, state.Resolve(direct).Address);
        Assert.Null(state.Resolve(new(NativeBattleSamplerAllocation.PngRepeat)).Linear);
    }

    [Fact]
    public void Late_rebind_checks_the_selected_half_and_primary_handle()
    {
        NativeBattleSamplerState state = new();
        state.Apply(NativeBattleSamplerTransition.OpaqueQueued0);
        NativeBattleSamplerBinding binding = NativeBattleSamplerBinding.ForVram(NativeBattleSamplerAllocation.BattleAtlas, 0x13, 14, true) with { LowHalfSize = 999, HighHalfSize = 1000, PrimaryHandlePresent = true };
        Assert.Equal(new(NativeBattleSamplerAllocation.PrimaryIndexed, true, true), state.Resolve(binding, 0.499f));
        Assert.Equal(new(NativeBattleSamplerAllocation.BattleAtlas, false, false), state.Resolve(binding, 0.5f));
        Assert.False(state.Resolve(binding with { PrimaryHandlePresent = false }, 0.4f).RebindPrimary);
        Assert.Null(state.Resolve(binding with { LowHalfSize = null }, 0.4f).RebindPrimary);
    }

    [Fact]
    public void Resident_effect_uses_repeat_only_when_the_late_rebind_changes_the_object()
    {
        NativeBattleSamplerState state = new();
        state.Apply(NativeBattleSamplerTransition.OpaqueQueued0);
        NativeBattleSamplerBinding binding = NativeBattleSamplerBinding.ForVram(NativeBattleSamplerAllocation.BattleAtlas, 0x0B, 29, true) with
        {
            PrimaryHandlePresent = true,
            ResidentResources = [new(29, 0, 902)]
        };
        Assert.Equal(NativeBattleSamplerAddress.LegacyClamp, state.Resolve(binding, 0.49f).Address);
        Assert.Equal(NativeBattleSamplerAddress.Repeat, state.Resolve(binding, 0.5f).Address);
        Assert.Null(state.Resolve(binding with { ResidentResources = [new(29, 1, 902)] }, 0.5f).RebindPrimary);
    }

    private static NativeBattlePcTextureWindowSelection Window(int row) => new(row, 0, 0, 0, 256, 256, 1f / 256, 1f / 256, false, false);
}
