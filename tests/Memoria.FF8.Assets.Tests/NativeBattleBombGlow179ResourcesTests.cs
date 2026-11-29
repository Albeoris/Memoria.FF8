using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleBombGlow179ResourcesTests
{
    [Fact]
    public void Bomb_Glow_binds_its_selected_camera_TIM_spark_and_palette()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([179])[178];
        NativeBattleEffectInitializerAsset initializer = Assert.IsType<NativeBattleEffectInitializerAsset>(binding.InitializerAsset);
        Assert.Equal("mag178.tim", initializer.Name);
        Assert.NotEmpty(initializer.Data);
        NativeBattleBombGlow179Resources resources = Assert.IsType<NativeBattleBombGlow179Resources>(binding.BombGlow179Resources);
        Assert.Same(resources, game.ReadNativeBombGlow179Resources());
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(0xD445C8, 0x138), resources.Camera.Data.ToArray());
        Assert.Equal(0xD44700u, resources.Spark.Address);
        Assert.Equal(memory.Read(0xD44700, resources.Spark.Bytes.Length), resources.Spark.Bytes.ToArray());
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(0xD44968, 4)), resources.Sound);
        byte[] palette = memory.Read(0xD44970, 32);
        Assert.Equal(8, resources.Colors.Length);
        for (int index = 0; index < resources.Colors.Length; index++)
        {
            Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(palette.AsSpan(index * sizeof(uint))), resources.Colors[index]);
        }
        resources.Spark.Validate();
        NativeBattleCameraProjection projection = new(new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 4096, 4096), 216, 160, 108);
        NativeBattleModuleDraw draw = new(NativeBattleModuleDrawKind.Sprite, 0) { Resource = resources.Spark, SpriteFrame = resources.Spark.SpriteFrame(0), Anchor = new(0, 0, 0, 0), Scale = 4096, Direction = -4096, SpriteYScale = -4096, SpriteFlags = 2 };
        Assert.NotEmpty(NativeBattleModulePackets.EmitSprite571DC0(draw, projection, 0, 17, 2).Primitives);
    }
}
