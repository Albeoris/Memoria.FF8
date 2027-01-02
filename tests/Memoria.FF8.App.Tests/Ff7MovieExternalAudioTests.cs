using System.Diagnostics;
using Memoria.FF8.Media;
using Memoria.FF8.Platform;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7MovieExternalAudioTests
{
    [Fact]
    public async Task ReplacementPcmSeeksWithTheVideoAndCannotExtendTheMovie()
    {
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(tools), "Select FFmpeg and FFprobe for the movie audio check.");
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string movie = Path.Combine(directory.FullName, "clip.avi");
            string audio = Path.Combine(directory.FullName, "sound.wav");
            ProcessStartInfo start = new(MediaToolPaths.ResolveExecutable(tools, "ffmpeg"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                ArgumentList =
                {
                    "-v", "error", "-f", "lavfi", "-i", "color=black:s=16x16:r=10:d=0.4",
                    "-f", "lavfi", "-i", "aevalsrc=0.25|-0.25:s=44100:d=0.4",
                    "-f", "lavfi", "-i", "aevalsrc='if(lt(t,0.2),-0.5,0.5)|0.125':s=44100:d=1",
                    "-map", "0:v", "-map", "1:a", "-c:v", "ffv1", "-c:a", "pcm_s16le", movie,
                    "-map", "2:a", "-c:a", "pcm_s16le", audio
                }
            };
            using Process process = Process.Start(start)!;
            string diagnostic = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(process.ExitCode == 0, diagnostic);

            MovieInformation information = FfmpegMovieDecoder.Probe(tools, movie);
            Assert.Equal(0.4, information.DurationSeconds, 6);
            await CheckPlayback(null, 0, 8192, -8192, 17640);
            await CheckPlayback(audio, 0, -16384, 4096, 17640);
            await CheckPlayback(audio, 0.2, 16384, 4096, 8820);

            File.WriteAllBytes(audio, [1, 2, 3]);
            using FfmpegMovieDecoder invalid = new(tools, movie, 0, information, selected: null, externalAudioPath: audio);
            await Drain(invalid);
            Assert.Contains("external movie audio", invalid.Error);

            async Task CheckPlayback(string? replacement, double startSeconds, double left, double right, int frames)
            {
                using FfmpegMovieDecoder decoder = new(tools, movie, startSeconds, information, selected: null, externalAudioPath: replacement);
                Queue<byte[]> pcm = await Drain(decoder);
                Assert.Null(decoder.Error);
                Assert.Equal(frames * 4, pcm.Sum(buffer => buffer.Length));
                MoviePcmPlayback sound = new(() => pcm.TryDequeue(out byte[]? buffer) ? buffer : null);
                sound.RenderFrame(out double actualLeft, out double actualRight);
                Assert.Equal(left, actualLeft);
                Assert.Equal(right, actualRight);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task<Queue<byte[]>> Drain(FfmpegMovieDecoder decoder)
    {
        Queue<byte[]> pcm = new();
        Stopwatch timeout = Stopwatch.StartNew();
        while (!decoder.VideoFinished || !decoder.AudioFinished)
        {
            Assert.True(timeout.Elapsed < TimeSpan.FromSeconds(15), "Movie decoder timed out.");
            decoder.TryGetFrame(double.MaxValue, out _);
            while (decoder.TryGetAudio(out byte[]? buffer))
            {
                pcm.Enqueue(buffer!);
            }
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
        return pcm;
    }
}
