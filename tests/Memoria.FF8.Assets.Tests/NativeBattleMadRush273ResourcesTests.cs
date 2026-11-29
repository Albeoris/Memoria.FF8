using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleMadRush273ResourcesTests
{
    [Fact]
    public void Last_Resort_binds_the_selected_TIM_camera_and_native_animation()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([273])[272];
        NativeBattleEffectInitializerAsset initializer = Assert.IsType<NativeBattleEffectInitializerAsset>(binding.InitializerAsset);
        Assert.Equal("mag272.tim", initializer.Name);
        Assert.NotEmpty(initializer.Data);
        NativeBattleMadRush273Resources resources = Assert.IsType<NativeBattleMadRush273Resources>(binding.MadRush273Resources);
        Assert.Same(resources, game.ReadNativeMadRush273Resources());
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(0x11110D0, 336), resources.Camera.Data.ToArray());
        NativeBattleGfAnimationSource animation = resources.Animation;
        Assert.Equal(memory.Read(0x110E778, 10580), animation.Data.ToArray());
        int directory = BinaryPrimitives.ReadInt32LittleEndian(animation.Data.AsSpan().Slice(4));
        int frames = BinaryPrimitives.ReadInt32LittleEndian(animation.Data.AsSpan().Slice(directory + 4));
        NativeBattleGfAnimationWorkspace workspace = new(new byte[0x2F4].ToImmutableArray());
        workspace = workspace.Initialize7016B0(animation, 0x2F4);
        int emitted = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            NativeBattleGfAnimationAdvance step = workspace.Advance701970(animation, 0, (current, _) => current);
            Assert.Equal(frames - frame - 1, step.Remaining);
            emitted += step.EmittedNodes;
            workspace = step.Workspace;
        }
        Assert.True(emitted > 0);
    }
}
