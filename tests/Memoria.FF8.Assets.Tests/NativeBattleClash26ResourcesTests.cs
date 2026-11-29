using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleClash26ResourcesTests
{
    [Fact]
    public void OriginalBridgeXatmClashUsesTheSelectedEffectResources()
    {
        using BattleAssets battle = new(TestResources.GameDirectory);
        using GameAssets game = new(TestResources.GameDirectory);
        Assert.Equal(92, Assert.Single(battle.LoadEncounter(26).Slots, slot => slot.Enabled).ModelId);
        NativeBattleAiDefinition ai = battle.ReadEnemyAi(92, 10);
        NativeBattleAiAbility attack = ai.Abilities[16 * ai.LevelBand + 1];
        Assert.Equal((8, 12), ((int)attack.Command, (int)attack.Id));
        BattleNativeAction action = Assert.Single(battle.NativeActions, item => item.Command == attack.Command && item.ActionId == attack.Id);
        Assert.Equal(26, action.MagicId);

        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([26])[25];
        Assert.Equal(0x8885D0u, binding.Entry);
        NativeBattleClash26Resources resources = Assert.IsType<NativeBattleClash26Resources>(binding.Clash26Resources);
        Assert.Same(resources, game.ReadNativeClash26Resources());
        Assert.Equal(new uint[] { 0x16104B4, 0x160FA94, 0x160FF3C }, resources.Meshes.Select(mesh => mesh.Address));
        Assert.All(resources.Sprites, sprite => Assert.NotEmpty(sprite.ProjectedFrame571C80(0).Quads));
        Assert.Equal(12, resources.Fade.Length);
        Assert.Equal(0xFFu, resources.FlashScript[^1] >> 24);
    }
}
