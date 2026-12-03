using System.Buffers.Binary;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeChocoboWorldAnimationStateTests
{
    [Fact]
    public void Validates_recorded_frame_hold_and_position_in_synthetic_clips()
    {
        byte[] clips = [1, 0, 2, 0, 2, 0, 12, 0x20, 0xBF, 0xB0, 13, 0];
        byte[] channel = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(channel.AsSpan(4), 12);
        BinaryPrimitives.WriteUInt16LittleEndian(channel.AsSpan(6), 4);
        channel[9] = 2;
        channel[10] = 2;
        Assert.True(NativeChocoboWorldAnimationState.IsValidActiveChannel(channel, clips));
        Assert.Equal(6, NativeChocoboWorldAnimationState.ReadActiveChannelReadiness(channel, clips));
        Assert.Null(NativeChocoboWorldAnimationState.ReadActiveChannelReadiness(channel, clips[..^1]));
        channel[10] = 3;
        Assert.False(NativeChocoboWorldAnimationState.IsValidActiveChannel(channel, clips));
        BinaryPrimitives.WriteUInt16LittleEndian(channel.AsSpan(4), 13);
        BinaryPrimitives.WriteUInt16LittleEndian(channel.AsSpan(6), 6);
        channel[9] = 1;
        channel[12] = 255;
        channel[13] = 2;
        Assert.True(NativeChocoboWorldAnimationState.IsValidActiveChannel(channel, clips));
        Assert.Equal(3, NativeChocoboWorldAnimationState.ReadActiveChannelReadiness(channel, clips));
        channel[13] = 1;
        Assert.False(NativeChocoboWorldAnimationState.IsValidActiveChannel(channel, clips));
        Assert.False(NativeChocoboWorldAnimationState.IsValidActiveChannel(channel, clips[..^1]));
    }

    [Fact]
    public void Rejects_unknown_installation_and_invalid_bank_index()
    {
        string unknown = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "unknown.exe");
        Assert.False(NativeChocoboWorldAnimationState.TryValidateImported(unknown, new byte[512], 0));
        Assert.False(NativeChocoboWorldAnimationState.TryValidateImported(unknown, new byte[512], 2));
        Assert.Null(NativeChocoboWorldAnimationState.TryReadReadinessTicks(unknown, new byte[512], 0, 0));
    }

    [Fact]
    public void Selected_pc_bank_preserves_valid_installed_animation_without_touching_source()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF8_CHOCOBO_WORLD_SAVE");
        Assert.SkipUnless(directory is not null && path is not null, "Select installed Classic resources and a PC Chocobo World save.");
        byte[] external = File.ReadAllBytes(path!);
        Assert.SkipUnless(NativeChocoboWorldReader.HasPcCompanionEnvelope(external) || external.Length == 514, "Select a PC companion image for native channel validation.");
        var imported = NativeChocoboWorldReader.ReadPcCompanion(external);
        string executablePath = Path.Combine(directory!, "Chocobo_EN.exe");
        byte[] world = imported.RawWorld.ToArray();
        Assert.True(NativeChocoboWorldAnimationState.TryValidateImported(executablePath, world, imported.SelectedBank));
        Assert.Equal(imported.RawWorld.ToArray(), world);

        int offset = imported.SelectedBank * 256 + 128;
        BinaryPrimitives.WriteUInt32LittleEndian(world.AsSpan(offset), uint.MaxValue);
        Assert.False(NativeChocoboWorldAnimationState.TryValidateImported(executablePath, world, imported.SelectedBank));
        Assert.Equal(external, File.ReadAllBytes(path!));
    }
}
