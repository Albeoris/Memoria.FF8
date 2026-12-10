using System.Buffers.Binary;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeChocoboWorldExportProjectionTests
{
    [Theory]
    [InlineData(1, 0, 0x417324u, 3)]
    [InlineData(2, 0, 0x416CC4u, 1)]
    [InlineData(2, 1, 0x416CC4u, 9)]
    [InlineData(3, 2, 0x416810u, 2)]
    [InlineData(3, 4, 0x416810u, 3)]
    [InlineData(3, 14, 0x416810u, 45)]
    [InlineData(4, 0, 0x417248u, 5)]
    [InlineData(5, 0, 0x417248u, 9)]
    [InlineData(6, 0, 0x417248u, 15)]
    [InlineData(7, 24, 0x417324u, 3)]
    [InlineData(8, 0, 0x417324u, 5)]
    [InlineData(8, 1, 0x417324u, 14)]
    [InlineData(16, 0, 0x417324u, 13)]
    [InlineData(17, 0, 0x4167FCu, 1)]
    [InlineData(20, 0, 0x417248u, 30)]
    [InlineData(21, 0, 0x416810u, 53)]
    public void Missing_channels_are_initialized_without_changing_the_core_backup_or_participants(int phase, int step, uint resource, int clip)
    {
        byte[] image = CreateImage(phase, step);
        byte[] exported = NativeChocoboWorldExportProjection.WithClassicAnimation(image);
        Assert.Equal(resource, BinaryPrimitives.ReadUInt32LittleEndian(exported.AsSpan(128)));
        Assert.Equal(clip, exported[139]);
        Assert.NotEqual(0, exported[137]);
        Assert.Equal(image[..128], exported[..128]);
        Assert.Equal(image[256..], exported[256..]);
        Assert.All(image[128..256], value => Assert.Equal(0, value));
        Assert.Equal(exported, NativeChocoboWorldExportProjection.WithClassicAnimation(exported));
    }

    [Fact]
    public void Waking_boko_retains_the_rest_background_and_adds_the_native_travel_layer()
    {
        byte[] image = CreateImage(12, 1);
        byte[] exported = NativeChocoboWorldExportProjection.WithClassicAnimation(image);

        Assert.Equal(14, exported[128 + 11]);
        Assert.Equal(15, exported[144 + 11]);
        Assert.Equal(17, exported[160 + 11]);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(exported.AsSpan(176)));
    }

    [Theory]
    [InlineData(6, 9, 10)]
    [InlineData(7, 9, 10)]
    [InlineData(8, 10, 8)]
    [InlineData(9, 12, 8)]
    [InlineData(10, 12, 8)]
    public void Battle_export_initializes_the_native_enemy_clip_and_successor(int step, int current, int next)
    {
        byte[] exported = NativeChocoboWorldExportProjection.WithClassicAnimation(CreateImage(3, step));

        Assert.Equal(current, exported[144 + 11]);
        Assert.Equal(next, exported[144 + 8]);
    }

    [Fact]
    public void Unverified_animation_channels_are_rebuilt_without_dropping_the_opaque_bytes()
    {
        byte[] image = CreateImage(1, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(128), 0xC0FFEEu);
        image[128 + 14] = 0xAC;
        image[128 + 15] = 0x17;
        byte[] projected = NativeChocoboWorldExportProjection.WithClassicAnimation(image);
        Assert.Equal(0x417324u, BinaryPrimitives.ReadUInt32LittleEndian(projected.AsSpan(128)));
        Assert.Equal(new byte[] { 0xAC, 0x17 }, projected[142..144]);
    }

    [Fact]
    public void Installed_classic_executable_accepts_the_generated_animation_descriptors()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? executable = install is null ? null : Path.Combine(install, "Chocobo_EN.exe");
        Assert.SkipUnless(File.Exists(executable), "Configure a Classic English installation to validate the native clip descriptors.");
        (int Phase, int Step)[] phases = [(1, 0), (2, 0), (2, 1), (3, 2), (3, 4), (3, 7), (3, 14), (3, 16), (4, 0), (5, 0), (6, 0), (7, 24), (8, 0), (8, 1), (16, 0), (17, 0), (20, 0), (21, 0)];
        foreach (var (phase, step) in phases)
        {
            byte[] generated = NativeChocoboWorldExportProjection.WithClassicAnimation(CreateImage(phase, step));
            Assert.True(NativeChocoboWorldAnimationState.TryValidateImported(executable!, generated, selectedBank: 0), $"phase {phase}, step {step}");
        }
        byte[] waking = NativeChocoboWorldExportProjection.WithClassicAnimation(CreateImage(8, 1));
        waking.AsSpan(128, 128).CopyTo(waking.AsSpan(384));
        waking[138] = 0;
        Assert.Equal(6, NativeChocoboWorldAnimationState.TryReadReadinessTicks(executable!, waking, selectedBank: 0, channelIndex: 0));
        Assert.Equal(7, NativeChocoboWorldAnimationState.TryReadReadinessTicks(executable!, waking, selectedBank: 1, channelIndex: 0));
        Assert.Equal(0, NativeChocoboWorldAnimationState.TryReadReadinessTicks(executable!, waking, selectedBank: 0, channelIndex: 3));
        var display = NativeChocoboWorldPresentationReader.TryRead(executable!)!.DisplayData!;
        Assert.Equal(6, NativeChocoboWorldAnimationState.TryReadReadinessTicks(display, waking, selectedBank: 0, channelIndex: 0));
        Assert.Equal(7, NativeChocoboWorldAnimationState.TryReadReadinessTicks(display, waking, selectedBank: 1, channelIndex: 0));
        Assert.Equal(0, NativeChocoboWorldAnimationState.TryReadReadinessTicks(display, waking, selectedBank: 0, channelIndex: 3));
        byte[] sample = NativeChocoboWorldExportProjection.WithClassicAnimation(CreateImage(1, 0));
        sample[138]--;
        Assert.Equal(sample, NativeChocoboWorldExportProjection.WithClassicAnimation(sample, executable));
        BinaryPrimitives.WriteUInt32LittleEndian(sample.AsSpan(128), 0xC0FFEEu);
        byte[] repaired = NativeChocoboWorldExportProjection.WithClassicAnimation(sample, executable);
        Assert.Equal(0x417324u, BinaryPrimitives.ReadUInt32LittleEndian(repaired.AsSpan(128)));
    }

    private static byte[] CreateImage(int phase, int step)
    {
        byte[] image = new byte[512];
        image[7] = 4;
        image[15] = 2;
        image[47] = (byte)phase;
        image[48] = 6;
        image[52] = (byte)step;
        image[54] = phase is >= 4 and <= 6 ? (byte)(phase == 4 ? 0 : phase == 5 ? 5 : 6) : (byte)0;
        image[55] = 3;
        image[268] = 0x43;
        image[496] = 0x79;
        image[508] = 0x41;
        return image;
    }
}
