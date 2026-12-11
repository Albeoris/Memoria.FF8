using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using GameTime = Microsoft.Xna.Framework.GameTime;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7FreshCampaignAppearanceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Title_new_game_rewrites_the_native_save_and_draws_without_retired_mapping_appearance(bool mapped)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root) && Directory.Exists(root), "Select original FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        CombinedSessionSave envelope = new()
        {
            ActiveGame = SessionGame.Ff7,
            Mappings = mapped ? CharacterMappingAssociations.Assign([], 0, 0) : [],
            CharacterNameOverrides = mapped ? new() { [0] = "Squall" } : null
        };
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(320, 240);
        FieldAppearanceProbe appearance = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, envelope, appearance, audioEnabled: false);
        Assert.True(scene.IsTitle);
        scene.Update(new GameTime(), default);
        scene.Update(new GameTime(), new KeyboardState(Keys.X));
        Ff7Session session = Assert.IsType<Ff7Session>(scene.Session);
        Assert.Null(scene.Error);
        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, scene.Capture());
        stream.Position = 0;
        CombinedSessionSave saved = CombinedSessionCodec.Read(stream);
        Assert.Empty(saved.Mappings);
        Assert.Null(saved.CharacterNameOverrides);
        Assert.Null(saved.Ff8Payload);
        Ff7SessionSave host = Assert.IsType<Ff7SessionSave>(saved.Ff7);
        Assert.Equal("Cloud", host.Progress.Characters[0].Name);

        // Show an original model in this field independently of the opening movie and actor fade.
        PcFieldCamera camera = session.Field.Cameras[0];
        Vector3 position = (camera.AxisZ * (1024 - camera.Translation.Z) - camera.AxisX * camera.Translation.X - camera.AxisY * camera.Translation.Y) / 4096;
        Ff7Actor actor = new()
        {
            Slot = 0,
            Entity = 0,
            EntityBound = false,
            Model = 0,
            Visible = true,
            X4096 = checked((int)(position.X * 4096)),
            Y4096 = checked((int)(position.Y * 4096)),
            Z4096 = checked((int)(position.Z * 4096))
        };
        Ff7FieldProcess presented = host.Process with { Tick = 1, Actors = [actor], CameraFollowPlayer = false, CameraTracking = null, Movie = null, FadeState = null };
        scene.Continue(saved with { Ff7 = host with { Process = presented } });
        device.Device.SetRenderTarget(target);
        scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
        device.Device.SetRenderTarget(null);
        Assert.Null(scene.Error);
        Assert.Equal(mapped ? 0 : 1, appearance.RenderedActors);
    }

    private sealed class FieldAppearanceProbe : IFf7ActorAppearance
    {
        public int RenderedActors { get; private set; }

        public bool TryCreate(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out IReadOnlyList<Ff7AppearanceTriangle> triangles)
        {
            RenderedActors++;
            triangles = [];
            return false;
        }
    }
}
