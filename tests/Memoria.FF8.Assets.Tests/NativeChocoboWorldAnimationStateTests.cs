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
        Assert.True(NativeChocoboWorldAnimationState.IsUsableChannel(channel, clips));
        Assert.Equal(6, NativeChocoboWorldAnimationState.ReadActiveChannelReadiness(channel, clips));
        Assert.Null(NativeChocoboWorldAnimationState.ReadActiveChannelReadiness(channel, clips[..^1]));
        channel[10] = 3;
        Assert.False(NativeChocoboWorldAnimationState.IsUsableChannel(channel, clips));
        BinaryPrimitives.WriteUInt16LittleEndian(channel.AsSpan(4), 13);
        BinaryPrimitives.WriteUInt16LittleEndian(channel.AsSpan(6), 6);
        channel[9] = 1;
        channel[12] = 255;
        channel[13] = 2;
        Assert.True(NativeChocoboWorldAnimationState.IsUsableChannel(channel, clips));
        Assert.Equal(3, NativeChocoboWorldAnimationState.ReadActiveChannelReadiness(channel, clips));
        channel[13] = 1;
        Assert.False(NativeChocoboWorldAnimationState.IsUsableChannel(channel, clips));
        Assert.False(NativeChocoboWorldAnimationState.IsUsableChannel(channel, clips[..^1]));
    }

    [Fact]
    public void Starts_advances_and_chains_frames_including_clip_zero()
    {
        byte[] clips = [3, 0, 4, 0, 6, 0, 10, 0, 1, 0, 0, 0x70, 2, 0, 12, 0x20, 0xBF, 0xB0, 13, 0, 1, 0, 22, 0];
        byte[] channel = [1, 2, 3, 4, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 31, 32];

        Assert.True(NativeChocoboWorldAnimationState.StartChannel(channel, clips, 1));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 12, 0, 8, 0, 2, 2, 2, 1, 0, 0, 31, 32 }, channel);
        Assert.True(NativeChocoboWorldAnimationState.AdvanceChannel(channel, clips));
        Assert.Equal(1, channel[10]);
        Assert.True(NativeChocoboWorldAnimationState.AdvanceChannel(channel, clips));
        Assert.Equal(0, channel[10]);
        Assert.True(NativeChocoboWorldAnimationState.AdvanceChannel(channel, clips));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 13, 0, 10, 0, 2, 1, 3, 1, 255, 2, 31, 32 }, channel);
        for (int tick = 0; tick < 4; tick++)
        {
            Assert.True(NativeChocoboWorldAnimationState.AdvanceChannel(channel, clips));
        }
        Assert.Equal(new byte[] { 1, 2, 3, 4, 22, 0, 12, 0, 2, 1, 0, 2, 0, 0, 31, 32 }, channel);

        channel[8] = 0;
        Assert.True(NativeChocoboWorldAnimationState.AdvanceChannel(channel, clips));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 0, 0, 6, 0, 0, 1, 7, 0, 0, 0, 31, 32 }, channel);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Missing_link_disables_only_the_resource(int nextClip)
    {
        byte[] clips = [2, 0, 0, 0, 3, 0, 1, 0, 22, 0];
        byte[] channel = [1, 2, 3, 4, 0, 0, 0, 0, (byte)nextClip, 0, 0, 0, 0, 0, 31, 32];
        Assert.True(NativeChocoboWorldAnimationState.StartChannel(channel, clips, 1));
        byte[] expected = channel.ToArray();
        expected.AsSpan(0, 4).Clear();

        Assert.True(NativeChocoboWorldAnimationState.AdvanceChannel(channel, clips));
        Assert.Equal(expected, channel);
        Assert.True(NativeChocoboWorldAnimationState.AdvanceChannel(channel, []));
        Assert.Equal(expected, channel);
    }

    [Fact]
    public void Rejects_truncated_frames_and_invalid_cursors_without_writing()
    {
        byte[] clips = [1, 0, 2, 0, 2, 0, 12, 0, 0, 0x80];
        byte[] channel = [1, 2, 3, 4, 12, 0, 4, 0, 0, 2, 0, 0, 0, 0, 31, 32];
        byte[] previous = channel.ToArray();

        Assert.False(NativeChocoboWorldAnimationState.StartChannel(channel, clips, 0));
        Assert.Equal(previous, channel);
        Assert.False(NativeChocoboWorldAnimationState.AdvanceChannel(channel, clips));
        Assert.Equal(previous, channel);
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
