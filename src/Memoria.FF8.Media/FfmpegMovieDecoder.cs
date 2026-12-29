using System.Diagnostics;
using System.Globalization;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading.Channels;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Memoria.FF8.App.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Memoria.FF8")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Memoria.Launcher")]

namespace Memoria.FF8.Media;

/// <summary>Movie geometry and timing. A zero frame count denotes presentation metadata with an unknown decoded frame count.</summary>
public sealed record MovieInformation(int Width, int Height, double FramesPerSecond, double DurationSeconds, int FrameCount)
{
    public MovieFileVersion? SourceVersion { get; internal init; }
    internal string? VideoCodec { get; init; }
}
public sealed record MovieFrame(long Index, byte[] Rgba);
internal sealed record MovieAudioOverlay(string Path, double Gain);

/// <summary>Read-only decoding of installed AVI files. FFmpeg is a separate cached tool, not a runtime recompiler dependency.</summary>
public sealed partial class FfmpegMovieDecoder : IDisposable
{
    private readonly Process video;
    private readonly Process audio;
    private readonly CancellationTokenSource cancellation = new();
    private const int QueuedFrames = 3;
    private readonly Channel<DecodedMovieFrame> frames = Channel.CreateBounded<DecodedMovieFrame>(QueuedFrames);
    private readonly MovieFrameBuffer frameBuffers;
    private readonly Channel<byte[]> samples = Channel.CreateBounded<byte[]>(8);
    private readonly Task videoTask;
    private readonly Task audioTask;
    private readonly double framePhase;
    private int disposed;
    private FileStream? selectedRead;
    private int pendingInputOpens = 2;

    public FfmpegMovieDecoder(string toolsDirectory, string moviePath, double startSeconds = 0, MovieInformation? information = null)
        : this(toolsDirectory, moviePath, startSeconds, information, null)
    {
    }

    internal FfmpegMovieDecoder(string toolsDirectory, string moviePath, double startSeconds, MovieInformation? information, MovieFileRead? selected, string? externalAudioPath = null, int? timelineStartFrame = null, MovieAudioOverlay? audioOverlay = null)
    {
        Information = information ?? Probe(toolsDirectory, moviePath);
        using MovieFileRead? temporarySelection = OperatingSystem.IsWindows() && selected is null && Information.SourceVersion?.IsVerified == true ? new(moviePath) : null;
        selected ??= temporarySelection;
        if (selected is not null)
        {
            if (Information.SourceVersion is not { IsVerified: true } version)
            {
                throw new InvalidOperationException("A selected movie requires its verified presentation revision.");
            }
            selected.Validate(moviePath, version);
        }
        else
        {
            Information.SourceVersion?.Validate();
        }
        StartSeconds = startSeconds;
        // The channel, producer, and current presentation can each own buffers.
        frameBuffers = new(checked(Information.Width * Information.Height * 4), QueuedFrames + 2);
        string offset = startSeconds.ToString(CultureInfo.InvariantCulture);
        string executable = Memoria.FF8.Platform.MediaToolPaths.ResolveExecutable(toolsDirectory, "ffmpeg");
        string[] input = InputArguments(moviePath, Information.VideoCodec);
        TimelineStartFrame = timelineStartFrame;
        if (timelineStartFrame is int first)
        {
            double frame = startSeconds * Information.FramesPerSecond;
            if (!double.IsFinite(frame) || Information.FramesPerSecond <= 0 || first < 0 || first >= Information.FrameCount || Math.Floor(frame + 1e-9) != first)
            {
                throw new InvalidDataException("Movie seek and presentation frame do not agree.");
            }

            // Ogg input seeks can restart at the beginning. Expand timestamp gaps before
            // trimming, including a final held image up to the declared end granule.
            framePhase = frame - first;
            string filter = FormattableString.Invariant($"fps={Information.FramesPerSecond:R}:start_time=0,tpad=stop_mode=clone:stop=-1,trim=start_frame={first}:end_frame={Information.FrameCount},setpts=PTS-STARTPTS");
            video = Start(executable, ["-v", "error", .. input, "-an", "-vf", filter, "-f", "rawvideo", "-pix_fmt", "rgba", "pipe:1"]);
        }
        else
        {
            video = Start(executable, ["-v", "error", "-ss", offset, .. input, "-an", "-f", "rawvideo", "-pix_fmt", "rgba", "pipe:1"]);
        }
        try
        {
            string[] inputs = AudioInputs(toolsDirectory, moviePath, externalAudioPath, audioOverlay, offset);
            // External sound follows the movie seek and stops at the end of the video, even for a longer track.
            string[] audioLimit = externalAudioPath is null && audioOverlay is null ? [] : ["-t", Math.Max(0, Information.DurationSeconds - startSeconds).ToString("0.#########", CultureInfo.InvariantCulture)];
            audio = Start(executable, ["-v", "error", .. inputs, .. audioLimit, "-vn", "-f", "s16le", "-acodec", "pcm_s16le", "-ar", "44100", "-ac", "2", "pipe:1"]);
        }
        catch
        {
            Stop(video);
            video.Dispose();
            cancellation.Dispose();
            throw;
        }
        selectedRead = selected?.MoveHandleToDecoder();
        try
        {
            videoTask = Task.Run(ReadVideo);
            audioTask = Task.Run(() => ReadAudio(externalAudioPath is not null || audioOverlay is not null));
        }
        catch
        {
            ReleaseSelectedRead();
            cancellation.Cancel();
            Stop(video);
            Stop(audio);
            video.Dispose();
            audio.Dispose();
            cancellation.Dispose();
            throw;
        }
    }

    internal static string[] InputArguments(string path, string? videoCodec, string? defaultThreads = null)
    {
        // Frame-parallel Theora decoding can corrupt reference rows and flash green bands.
        // The thread limit must precede the input to apply to the decoder.
        if (videoCodec == "theora")
        {
            return ["-threads:v", "1", "-i", path];
        }
        return defaultThreads is null ? ["-i", path] : ["-threads", defaultThreads, "-i", path];
    }

    private static string[] AudioInputs(string toolsDirectory, string moviePath, string? externalAudioPath, MovieAudioOverlay? overlay, string offset)
    {
        if (overlay is null)
        {
            return ["-ss", offset, "-i", externalAudioPath ?? moviePath];
        }
        string gain = overlay.Gain.ToString(CultureInfo.InvariantCulture);
        // Resample explicitly after the input seek. An implicit rate conversion can
        // run before trimming, changing the sample phase between layers on resume.
        const string format = "aresample=44100,aformat=channel_layouts=stereo";
        if (externalAudioPath is null && !HasEmbeddedAudio(toolsDirectory, moviePath))
        {
            return ["-ss", offset, "-i", overlay.Path, "-af", $"{format},volume={gain}"];
        }
        // Mix before queueing PCM so both layers share one playback clock and pause together.
        string mix = $"[0:a:0]{format}[main];[1:a:0]{format}[extra];[main][extra]amix=inputs=2:duration=longest:normalize=0:weights='1 {gain}'";
        return ["-ss", offset, "-i", externalAudioPath ?? moviePath, "-ss", offset, "-i", overlay.Path, "-filter_complex", mix];
    }

    private static bool HasEmbeddedAudio(string toolsDirectory, string moviePath)
    {
        using Process probe = Start(Memoria.FF8.Platform.MediaToolPaths.ResolveExecutable(toolsDirectory, "ffprobe"), "-v", "error", "-select_streams", "a:0", "-show_entries", "stream=index", "-of", "csv=p=0", moviePath);
        Task<string> errors = probe.StandardError.ReadToEndAsync();
        string index = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        if (probe.ExitCode != 0)
        {
            throw new InvalidDataException(errors.GetAwaiter().GetResult());
        }
        return !string.IsNullOrWhiteSpace(index);
    }

    public MovieInformation Information { get; }
    public double StartSeconds { get; }
    internal int? TimelineStartFrame { get; }
    public bool VideoFinished => videoTask.IsCompleted && !frames.Reader.TryPeek(out _);
    public bool AudioFinished => audioTask.IsCompleted && !samples.Reader.TryPeek(out _);
    public string? Error { get; private set; }

    public bool TryGetFrame(double seconds, [NotNullWhen(true)] out MovieFrame? frame)
    {
        DecodedMovieFrame? latest = null;
        try
        {
            while (TryTakeNextFrame(seconds, out DecodedMovieFrame? next))
            {
                latest?.Dispose();
                latest = next;
            }
            frame = latest?.Detach();
            return frame is not null;
        }
        finally
        {
            latest?.Dispose();
        }
    }

    public bool TryGetNextFrame(double seconds, [NotNullWhen(true)] out MovieFrame? frame)
    {
        frame = null;
        if (!TryTakeNextFrame(seconds, out DecodedMovieFrame? decoded))
        {
            return false;
        }
        using (decoded)
        {
            frame = decoded.Detach();
            return true;
        }
    }

    internal bool TryTakeNextFrame(double seconds, [NotNullWhen(true)] out DecodedMovieFrame? frame)
    {
        frame = null;
        if (Volatile.Read(ref disposed) != 0 || !frames.Reader.TryPeek(out DecodedMovieFrame? next))
        {
            return false;
        }
        // An exact seek may resume partway through the first displayed image.
        bool due = TimelineStartFrame.HasValue
            ? next.Index <= seconds * Information.FramesPerSecond + framePhase + 1e-9
            : next.Index / Information.FramesPerSecond <= seconds;
        return due && frames.Reader.TryRead(out frame);
    }

    internal int CreatedVideoBuffers => frameBuffers.Created;

    public bool TryGetAudio(out byte[]? buffer)
    {
        return samples.Reader.TryRead(out buffer);
    }

    public static MovieInformation Probe(string toolsDirectory, string moviePath)
    {
        using Process probe = Start(Memoria.FF8.Platform.MediaToolPaths.ResolveExecutable(toolsDirectory, "ffprobe"), "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name,width,height,avg_frame_rate:format=duration", "-of", "json", moviePath);
        Task<string> errors = probe.StandardError.ReadToEndAsync();
        string json = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        if (probe.ExitCode != 0)
        {
            throw new InvalidDataException(errors.GetAwaiter().GetResult());
        }
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement stream = document.RootElement.GetProperty("streams")[0];
        string[] rate = stream.GetProperty("avg_frame_rate").GetString()!.Split('/');
        double fps = double.Parse(rate[0], CultureInfo.InvariantCulture) / double.Parse(rate[1], CultureInfo.InvariantCulture);
        double duration = double.Parse(document.RootElement.GetProperty("format").GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
        string? codec = stream.GetProperty("codec_name").GetString();
        int frameCount = codec == "vp8" ? CountVp8DisplayFrames(toolsDirectory, moviePath, stream.GetProperty("width").GetInt32(), stream.GetProperty("height").GetInt32()) : CountDecodedFrames(toolsDirectory, moviePath);
        if (frameCount <= 0)
        {
            throw new InvalidDataException("FFprobe could not determine the movie's decoded frame count.");
        }
        return new MovieInformation(stream.GetProperty("width").GetInt32(), stream.GetProperty("height").GetInt32(), fps, duration, frameCount) { VideoCodec = codec };
    }

    /// <summary>Reads presentation metadata without counting packets or decoding the complete movie.</summary>
    public static MovieInformation ProbePresentation(string toolsDirectory, string moviePath)
    {
        MovieFileVersion? version = MovieFileVersion.Capture(moviePath);
        using Process probe = Start(Memoria.FF8.Platform.MediaToolPaths.ResolveExecutable(toolsDirectory, "ffprobe"), "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name,width,height,avg_frame_rate,duration:format=duration", "-of", "json", moviePath);
        Task<string> errors = probe.StandardError.ReadToEndAsync();
        string json = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        if (probe.ExitCode != 0)
        {
            throw new InvalidDataException(errors.GetAwaiter().GetResult());
        }
        version?.Validate();
        return ParsePresentationInformation(json) with { SourceVersion = version };
    }

    internal static MovieInformation ParsePresentationInformation(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("streams", out JsonElement streams) || streams.ValueKind != JsonValueKind.Array || streams.GetArrayLength() == 0)
        {
            throw new InvalidDataException("FFprobe found no movie video stream.");
        }
        JsonElement stream = streams[0];
        if (!stream.TryGetProperty("width", out JsonElement widthValue) || !widthValue.TryGetInt32(out int width) || width <= 0 || !stream.TryGetProperty("height", out JsonElement heightValue) || !heightValue.TryGetInt32(out int height) || height <= 0)
        {
            throw new InvalidDataException("Movie presentation requires positive video dimensions.");
        }
        string[] rate = stream.TryGetProperty("avg_frame_rate", out JsonElement rateValue) && rateValue.ValueKind == JsonValueKind.String ? rateValue.GetString()!.Split('/') : [];
        if (rate.Length != 2 || !double.TryParse(rate[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double numerator) || !double.TryParse(rate[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double denominator) || !double.IsFinite(numerator) || !double.IsFinite(denominator) || numerator <= 0 || denominator <= 0)
        {
            throw new InvalidDataException("Movie presentation requires a finite positive video frame rate.");
        }
        double fps = numerator / denominator;
        if (!double.IsFinite(fps) || fps <= 0)
        {
            throw new InvalidDataException("Movie presentation requires a finite positive video frame rate.");
        }
        if (!TryReadDuration(stream, out double duration) && (!root.TryGetProperty("format", out JsonElement format) || !TryReadDuration(format, out duration)))
        {
            throw new InvalidDataException("Movie presentation requires a finite positive duration.");
        }
        return new MovieInformation(width, height, fps, duration, 0) { VideoCodec = stream.TryGetProperty("codec_name", out JsonElement codec) ? codec.GetString() : null };
    }

    private static bool TryReadDuration(JsonElement owner, out double duration)
    {
        duration = 0;
        return owner.TryGetProperty("duration", out JsonElement value) && value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration) && double.IsFinite(duration) && duration > 0;
    }

    private async Task ReadVideo()
    {
        bool confirmingInput = Volatile.Read(ref selectedRead) is not null;
        try
        {
            long index = 0;
            while (!cancellation.IsCancellationRequested)
            {
                byte[] pixels = await frameBuffers.RentAsync(cancellation.Token).ConfigureAwait(false);
                DecodedMovieFrame? frame = new(index, pixels, frameBuffers);
                try
                {
                    if (!await ReadFull(video.StandardOutput.BaseStream, pixels, cancellation.Token).ConfigureAwait(false))
                    {
                        break;
                    }
                    ConfirmInputOpen(ref confirmingInput);
                    await frames.Writer.WriteAsync(frame, cancellation.Token).ConfigureAwait(false);
                    frame = null;
                    index++;
                }
                finally
                {
                    frame?.Dispose();
                }
            }
            if (!cancellation.IsCancellationRequested)
            {
                await video.WaitForExitAsync(cancellation.Token);
                if (video.ExitCode != 0)
                {
                    Error = await video.StandardError.ReadToEndAsync(cancellation.Token);
                }
                else if (TimelineStartFrame is int first && index != Information.FrameCount - first)
                {
                    Error = $"Movie decoder returned {index} images for a {Information.FrameCount - first} frame timeline.";
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            ConfirmInputOpen(ref confirmingInput);
            frames.Writer.TryComplete();
        }
    }

    private async Task ReadAudio(bool external)
    {
        bool confirmingInput = Volatile.Read(ref selectedRead) is not null;
        try
        {
            Task<string> errors = audio.StandardError.ReadToEndAsync(cancellation.Token);
            while (!cancellation.IsCancellationRequested)
            {
                byte[] buffer = new byte[17640];
                int count = 0;
                while (count < buffer.Length)
                {
                    int read = await audio.StandardOutput.BaseStream.ReadAsync(buffer.AsMemory(count), cancellation.Token);
                    if (read == 0)
                    {
                        break;
                    }
                    ConfirmInputOpen(ref confirmingInput);
                    count += read;
                }
                if (count == 0)
                {
                    break;
                }
                if (count != buffer.Length)
                {
                    Array.Resize(ref buffer, count - count % 4);
                }
                await samples.Writer.WriteAsync(buffer, cancellation.Token);
            }
            if (!cancellation.IsCancellationRequested)
            {
                await audio.WaitForExitAsync(cancellation.Token);
                string diagnostic = await errors;
                // A video-only container is valid. An explicitly selected soundtrack must decode.
                if (external && audio.ExitCode != 0)
                {
                    Error = $"Cannot decode external movie audio: {diagnostic.Trim()}";
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            ConfirmInputOpen(ref confirmingInput);
            samples.Writer.TryComplete();
        }
    }

    private void ConfirmInputOpen(ref bool pending)
    {
        if (pending)
        {
            pending = false;
            if (Interlocked.Decrement(ref pendingInputOpens) == 0)
            {
                ReleaseSelectedRead();
            }
        }
    }

    private void ReleaseSelectedRead() => Interlocked.Exchange(ref selectedRead, null)?.Dispose();

    private static async Task<bool> ReadFull(Stream stream, byte[] buffer, CancellationToken token)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int count = await stream.ReadAsync(buffer.AsMemory(offset), token);
            if (count == 0)
            {
                return false;
            }
            offset += count;
        }
        return true;
    }

    private static Process Start(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        return Process.Start(info) ?? throw new InvalidOperationException($"Cannot start {executable}.");
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }
        cancellation.Cancel();
        ReleaseSelectedRead();
        Stop(video);
        Stop(audio);
        Task workers = Task.WhenAll(videoTask, audioTask);
        try
        {
            workers.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        video.Dispose();
        audio.Dispose();
        // If a pipe was still stopping, only its worker may publish a final queued frame.
        // Finish the drain after that publisher exits; outstanding external leases can still return safely.
        _ = workers.ContinueWith(_ => ReleaseBuffers(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void ReleaseBuffers()
    {
        while (frames.Reader.TryRead(out DecodedMovieFrame? frame))
        {
            frame.Dispose();
        }
        while (samples.Reader.TryRead(out _))
        {
        }
        frameBuffers.ReleaseRetainedBuffers();
        cancellation.Dispose();
    }
}
