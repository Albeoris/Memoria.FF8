using System.Text.Json;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class VibrationTests
{
    internal static void Run()
    {
        byte[] source =
        [
            0xad, 0xbe, 30, 0, 2, 0, 8, 0,
            0, 0, 0, 0, 3, 0, 2, 0, 32, 0, 35, 0,
            0, 0, 0, 0, 2, 0, 0, 0, 37, 0, 39, 0,
            9, 150, 7, 127, 128, 1, 200
        ];
        VibrationClip clip = VibrationClip.Read(source);
        VibrationPlayback player = VibrationPlayback.Create(clip);
        player.Select(1, 0, true, exclusive: false);
        player.Play(0);
        Check(player.Advance(clip) == new ControllerVibration(127, 10), "mix");
        Check(player.Advance(clip) == new ControllerVibration(1, 255), "channel saturation");
        player = JsonSerializer.Deserialize<VibrationPlayback>(JsonSerializer.Serialize(player))!;
        Check(player.Advance(clip) == new ControllerVibration(0, 7) && !player.Active, "short channel and saved cursor");
        Check(player.Advance(clip) == default, "release");
        player.Select(1, 0, true, exclusive: true);
        player.Loop = true;
        player.ReverseAtEnd = true;
        player.End = 1;
        player.Rate = 128;
        player.Play(0);
        byte[] expected = [1, 1, 200, 200, 200, 1, 1];
        foreach (byte value in expected)
        {
            Check(player.Advance(clip).Right == value, "exclusive channel, fractional rate and reversal");
        }
        player.Activate(false);
        Check(player.Output == default && player.Advance(clip) == default, "immediate stop");

        foreach (int length in new[] { 0, 7, 19, 30, 38 })
        {
            try
            {
                VibrationClip.Read(source.AsMemory(0, length));
            }
            catch (InvalidDataException)
            {
                continue;
            }
            throw new InvalidDataException($"Accepted a truncated vibration clip at {length}.");
        }
    }

    internal static void CheckFields(Ff9Resources resources, byte[] snapshot)
    {
        VibrationClip[] clips = resources.Catalog.Locations.Keys.Where(resources.Catalog.Events.ContainsKey).Select(resources.ReadVibration).OfType<VibrationClip>().ToArray();
        Check(clips.Length == 87 && clips.Sum(clip => clip.Tracks.Length) == 143, "field bank inventory");
        Check(clips.All(clip => clip.FrameRate == Ff9Session.FieldTicksPerSecond && clip.FrameCount > 0) && clips.Max(clip => clip.FrameCount) == 1170, "field clip timing");
        Ff9Session session = Ff9Session.Restore(resources, snapshot);
        VibrationClip source = session.Field.Vibration ?? throw new InvalidDataException("Missing opening vibration track.");
        VibrationPlayback playback = VibrationPlayback.Create(source);
        session.State.Vibration = playback;
        playback.Play(0);
        session = Ff9Session.Restore(resources, session.Capture());
        session.Tick();
        Check(session.State.Vibration?.Position == 256 && session.State.Vibration.Output == playback.Advance(source), "restored playback continues on the first field tick");
    }

    private static void Check(bool success, string operation)
    {
        if (!success)
        {
            throw new InvalidDataException("Failed vibration check for " + operation);
        }
    }
}
