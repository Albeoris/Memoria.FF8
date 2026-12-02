namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeEffectPresentationSelectionTests
{
    [Fact]
    public void Element_routes_preserve_stock_and_install_only_the_selected_initializers()
    {
        NativeBattleEffectInitializerAsset stock = new("stock.tim", [1]);
        NativeBattleEffectInitializerAsset water = new("water.tim", [2]);
        NativeBattleEffectBinding binding = new(25, 1, 2)
        {
            InitializerResource = new(stock.Name, 3),
            InitializerAsset = stock,
            PresentationVariant = new(water, 64, null, null)
        };
        Assert.Equal(stock, BattlePresentationProcess.SelectPresentationVariant(binding, null).InitializerAsset);
        Assert.Equal(stock, BattlePresentationProcess.SelectPresentationVariant(binding, new(65, 0, 0, 2)).InitializerAsset);
        NativeBattleEffectBinding selected = BattlePresentationProcess.SelectPresentationVariant(binding, new(64, 0, 0, 2));
        Assert.Equal(water, selected.InitializerAsset);
        Assert.Equal(new NativeBattleEffectInitializerResource(water.Name, 3), selected.InitializerResource);
        Assert.Null(selected.PresentationVariant);
        Assert.Equal(water, NativeBattleTestSnapshots.Independent(selected).InitializerAsset);
    }

    [Theory]
    [InlineData(99, 2, 0, 78, false)]
    [InlineData(99, 2, 0, 79, true)]
    [InlineData(91, 8, 1, null, false)]
    [InlineData(91, 8, 0, null, true)]
    [InlineData(29, 8, 254, null, false)]
    [InlineData(29, 8, 253, null, true)]
    [InlineData(115, 2, 0, null, false)]
    [InlineData(115, 247, 0, null, false)]
    [InlineData(115, 8, 0, null, true)]
    [InlineData(116, 2, 0, null, true)]
    public void Panning_is_suppressed_only_for_each_reached_model_and_action_selector(byte model, byte command, byte status, int? prompt, bool keep)
    {
        NativeBattleActionCameraRules rules = new(string.Empty, [], [], [])
        {
            EnemyPanning = [new(99, null, null, null, 78), new(91, null, null, true, null), new(29, null, 254, null, null), new(115, 2, null, null, null), new(115, 247, null, null, null)]
        };
        Assert.Equal(keep, rules.KeepCastingCamera(true, model, new(0, status, 0, command, (byte?)prompt)));
        Assert.True(rules.KeepCastingCamera(true, model, null));
        Assert.False(rules.KeepCastingCamera(false, model, new(0, status, 0, command, (byte?)prompt)));
    }
}
