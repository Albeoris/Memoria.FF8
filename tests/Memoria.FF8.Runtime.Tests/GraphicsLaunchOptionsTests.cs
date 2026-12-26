using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Tests;

public sealed class GraphicsLaunchOptionsTests
{
    [Fact]
    public void StandalonePresentationAndGameLaunchReadTheSameCaptureOptions()
    {
        string[] args = ["--settings-dir", "local", "--capture-frame", "frame.png", "--capture-after", "1.25", "--exit-after", "2.75", "--frames", "30", "--resolution", "960x660", "--mute-audio", "--graphics-backend", "Vulkan"];
        LaunchOptions full = LaunchOptions.Parse(args);
        LaunchOptions standalone = new();
        for (int i = 0; i < args.Length; i++)
        {
            standalone = Assert.IsType<LaunchOptions>(standalone.WithPresentationArgument(args[i], () => args[++i]));
        }

        Assert.Equal(Path.GetFullPath("frame.png"), standalone.CaptureFramePath);
        Assert.Equal(full.CaptureFramePath, standalone.CaptureFramePath);
        Assert.Equal(1.25, standalone.CaptureAfterSeconds);
        Assert.Equal(2.75, standalone.ExitAfterSeconds);
        Assert.Equal(full.ExitAfterFrames, standalone.ExitAfterFrames);
        Assert.Equal((full.Width, full.Height), (standalone.Width, standalone.Height));
        Assert.True(standalone.ResolutionSpecified && standalone.MuteAudio);
        Assert.Equal(full.SettingsDirectory, standalone.SettingsDirectory);
        Assert.Equal(GraphicsBackend.Vulkan, standalone.RequestedGraphicsBackend);
        Assert.Equal(full.RequestedGraphicsBackend, standalone.RequestedGraphicsBackend);
        Assert.Null(standalone.WithPresentationArgument("--state", () => throw new InvalidOperationException()));
        Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--capture-frame"]));
    }

    [Fact]
    public void BackendOverrideIsExplicitAndDoesNotReplaceOtherArguments()
    {
        LaunchOptions options = LaunchOptions.Parse(["--graphics-backend", "Vulkan", "--resolution", "1280x720", "--mute-audio"]);
        Assert.Equal(GraphicsBackend.Vulkan, options.RequestedGraphicsBackend);
        Assert.Equal(1280, options.Width);
        Assert.Equal(720, options.Height);
        Assert.True(options.MuteAudio);
        Assert.Null(LaunchOptions.Parse([]).RequestedGraphicsBackend);
    }

    [Fact]
    public void InvalidOrMissingBackendOverrideIsRejected()
    {
        Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--graphics-backend", "OpenGL"]));
        Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--graphics-backend"]));
    }
}
