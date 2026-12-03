using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverNativeModelMaterialRenderingTests
{
    [Fact]
    public void Ordinary_self_cure_draws_native_model_materials_in_a_formation_with_five_enemies()
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guestCount: 1, formationId: 317);
        Ff7BattleSession host = fixture.Host;
        Assert.Equal(5, host.Actors.Count(actor => actor.Actor.Slot >= 4 && (actor.Actor.Conditions & 8) != 0));
        fixture.Ready(0);
        uint hp = fixture.Hp(0);
        Assert.True(hp < host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.MaxHitPoints);
        ushort cure = fixture.Spell("Cure");
        int stock = fixture.Stock(cure);
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, cure, 1));
        CrossoverGuestHostActions guest = fixture.Providers[0];
        bool sawModelMaterial = false;
        bool completed = false;

        for (int tick = 0; tick < 2000; tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.Null(host.GuestAbilityFailure);
            Assert.Null(guest.LastPresentationOmission);
            if (!sawModelMaterial && guest.EffectVisual is { Ordering: { } ordering } visual &&
                ordering.Packets.Any(packet => packet.ModelTextureOwner is not null))
            {
                Assert.True(visual.SkipUnsupportedVisualOperations);
                object sourceVram = visual.Memory!.Textures!.VramPublicationIdentity;
                TriangleCapture capture = new();
                Assert.True(visual.Draw(capture, host.GuestRenderCameraOutput, 320, 240) > 0);
                Assert.True(capture.Textured > 0);
                Assert.Same(sourceVram, visual.Memory.Textures.VramPublicationIdentity);
                sawModelMaterial = true;
            }
            if (fixture.Stock(cure) < stock && host.Action is null && guest.Invocation is null)
            {
                completed = true;
                break;
            }
        }

        Assert.True(sawModelMaterial);
        Assert.True(completed);
        Assert.Equal(stock - 1, fixture.Stock(cure));
        Assert.True(fixture.Hp(0) > hp);
    }

    [Fact]
    public void Isolated_primitive_execution_detaches_global_vram_only_when_pixels_change()
    {
        NativeBattleSoftwarePrimitiveState state = NativeBattleSoftwarePrimitiveState.FromInitializedRenderer().Initialize500400();
        NativeBattleEffectTextureState source = NativeBattleEffectTextureState.FromColdProcess().Upload45BD30(384, 256, 1, 1, [0xFF, 0x7F]);
        object sourceVram = source.VramCaptureIdentity;
        ImmutableArray<uint> handlers = ImmutableArray.CreateRange(new uint[256]).SetItem(2, 0x466EF0);
        NativeBattleSoftwarePrimitiveExecution execution = new(state, source, new(handlers), true, NativeBattlePcTextureWindowCache.Reset4647A0(null), isolateVramWrites: true);
        execution.ApplyEnvironment45B660(1);

        NativeBattleLogicalCommand triangle = new(new("test", 0, 0), 1, 0x20, [0x200000FF, 0x00020002, 0x00020008, 0x00080002], 1, [], null);
        execution.ExecuteNormal(triangle, new(0), 1);
        execution.BeginPass(1);
        Assert.Same(sourceVram, execution.Textures.VramCaptureIdentity);

        NativeBattleLogicalCommand fill = new(new("test", 0, 32), 1, 2, [0x02000000, 0x01000180, 0x01000080], 1, [], null);
        execution.ExecuteSoftware(fill);
        execution.BeginPass(1);
        Assert.NotSame(sourceVram, execution.Textures.VramCaptureIdentity);
        Assert.Equal((ushort)0, execution.Textures.ReadVramWord(384, 256));
        Assert.Equal((ushort)0x7FFF, source.ReadVramWord(384, 256));
        Assert.Equal((ushort)31, source.Upload45BD30(384, 256, 1, 1, [31, 0]).ReadVramWord(384, 256));
    }

    private sealed class TriangleCapture : ITriangleRenderer
    {
        public int Textured { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.Texture is not null)
            {
                Textured++;
            }
        }

        public void End()
        {
        }
    }
}
