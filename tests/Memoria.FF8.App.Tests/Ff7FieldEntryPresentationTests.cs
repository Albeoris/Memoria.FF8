using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Media;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7FieldEntryPresentationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldPresentationReleasesTheDepartedWorldEvenBeforeTheNextUpdate(bool commitFirst)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF7_WORLD_MODEL_SAVE");
        Assert.SkipUnless(Directory.Exists(root) && File.Exists(source), "Select original FFVII resources and a world continuation.");
        using FileStream stream = File.OpenRead(source!);
        CombinedSessionSave saved = CombinedSessionCodec.Read(stream);
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(320, 240);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") is { Length: > 0 } ff8)
        {
            Ff7ProfileTestResources.Configure(scene, ff8);
            scene.ConfigureCharacterIdentity(ff8);
        }
        scene.Continue(saved);
        Assert.Null(scene.Error);
        Ff7Session session = scene.Session!;
        using Ff7WorldRuntime world = Assert.IsType<Ff7WorldRuntime>(session.World);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Read(string field) => typeof(Ff7Scene).GetField(field, flags)!.GetValue(scene);
        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
            Assert.Null(scene.Error);
        }
        Draw();
        Assert.Same(world, Read("worldPresentationOwner"));
        Assert.NotNull(Read("worldPresentation"));
        Assert.NotNull(Read("worldModelResources"));

        // Isolate the presentation handoff from travel and destination scripts.
        typeof(Ff7Session).GetProperty(nameof(Ff7Session.World))!.SetValue(session, null);
        if (commitFirst)
        {
            typeof(Ff7Scene).GetMethod("CommitScenePresentation", flags)!.Invoke(scene, null);
        }
        else
        {
            Draw();
        }
        Assert.Null(Read("worldPresentationOwner"));
        Assert.Null(Read("worldPresentation"));
        Assert.Null(Read("worldModelResources"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpeningFieldStaysBlackBeforeItsFirstCallbackAndAfterColdRestore(bool restore)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(320, 240);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), MovieSource, audioEnabled: false);
        scene.StartNewGame();
        Assert.Null(scene.Error);
        if (restore)
        {
            using MemoryStream stream = new();
            CombinedSessionCodec.Write(stream, scene.Capture());
            stream.Position = 0;
            scene.Continue(CombinedSessionCodec.Read(stream));
            Assert.Null(scene.Error);
        }
        Ff7Session session = scene.Session!;
        Assert.Equal(0, session.Host.Process.Tick);
        Assert.Equal(4, session.Host.Process.FadeState!.Type);
        Assert.False(session.Host.Process.FadeState.HidesField);
        string before = JsonSerializer.Serialize(session.Capture());

        Draw();
        Assert.Equal(before, JsonSerializer.Serialize(session.Capture()));
        session.AdvanceTick();
        Assert.True(session.Host.Process.FadeState!.HidesField);
        Draw();
        session.AdvanceTick();
        Assert.True(session.Host.Process.Movie!.Playing);
        Draw();

        // Supply the movie clock without a decoder; the original scripts also wait on movie-frame queries.
        for (int callback = 0; callback < 4000 && (session.Host.Process.Movie is { Playing: true } || session.Host.Process.FadeState!.HidesField || !session.Host.Process.FadeState.Completed); callback++)
        {
            if (session.Host.Process.Movie is { Playing: true } movie)
            {
                session.Host.PublishMovieFrame(Math.Min(movie.Frame + callback % 2, 1799), movie.Frame >= 1799);
            }
            session.AdvanceTick();
        }
        Assert.True(session.Host.Process.Movie!.Completed);
        Assert.False(session.Host.Process.FadeState!.HidesField);
        Assert.True(session.Host.Process.FadeState.Completed);
        device.Device.SetRenderTarget(target);
        scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
        Assert.Null(scene.Error);
        Assert.Contains(GpuTestDevice.Read(target), pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);

        Ff7MovieSource MovieSource(int id)
        {
            Ff7MovieResources resource = Ff7MovieResources.Load(installation, id);
            Ff7MovieCameraTrack track = new(resource.Cameras ?? []);
            return new(resource.Path, new MovieInformation(320, 224, 15, 120, 1800), 1800, 15)
            {
                CameraRecordCount = resource.Cameras?.Count ?? 0,
                SnapshotCameraFrame = track.SnapshotAt
            };
        }

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
            Assert.Null(scene.Error);
            Assert.Equal(0, GpuTestDevice.Read(target).Count(pixel => pixel != Color.Black));
        }
    }
}
