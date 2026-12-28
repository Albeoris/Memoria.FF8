using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Rendering;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9BattleReturnCameraTests
{
    [Fact]
    public void ReloadingTheBackgroundDropsTheSuspendedPanAndUsesTheAuthoredCameraBounds()
    {
        Memoria.FF9.Formats.FieldCamera camera = new(400, 300, 100, 0, 0, 170, 230, 114, 166, 0, Matrix4x4.Identity);
        FieldAnimation animation = new(0, 0, 0, 0, 0, [new FieldAnimationFrame(0, 4)]);
        FieldBackground background = new(0, 0, 0, 2, [camera], [], [animation], []);
        FieldState state = new()
        {
            Camera = 1,
            CameraActive = false,
            CameraUnlocked = true,
            AimHeight = 32,
            PausedCamera = new CameraPause(1, Vector2.One),
            Scroll = new CameraScroll(1, 150, 100, 20, 8, false)
        };
        state.Viewports[0] = new CameraBounds(160, 180, 112, 120);
        state.OverlayVisibility[0] = false;
        state.OverlayPositions[0] = new OverlayPosition(10, 20, 30);
        FieldActor actor = new() { Model = 1, Position = new Vector3(80, 324, 100) };

        state.ResetBackground(background);

        Assert.Equal(0, state.Camera);
        Assert.True(state.CameraActive);
        Assert.False(state.CameraUnlocked);
        Assert.Null(state.PausedCamera);
        Assert.Null(state.Scroll);
        Assert.Empty(state.OverlayVisibility);
        Assert.Empty(state.OverlayPositions);
        Assert.Equal(4, Assert.Single(Assert.Single(state.Animations).Wait));
        FieldCameraView view = FieldCameraView.Resolve(camera, state, actor);
        Assert.Equal(new Vector2(200, 140), view.Center);
        Assert.Equal(new Vector2(230, 150), view.FollowTarget);
    }

    [Fact]
    public void CargoHoldVictoryPansTheWideCameraBeforeTheFirstDialog()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.ChangeField(50);
        Ff9AutoPlayController controller = new(session);
        for (int tick = 0; tick < 1200 && session.Battle == null; tick++)
        {
            session.Tick(controller.NextInput());
        }
        Assert.Equal(336, session.Battle?.Resources.Id);
        Assert.Equal(1, session.State.Camera);
        int frame = session.State.Frame;

        // Supply the result before any battle actions. The normal session tick owns the handoff.
        JsonNode save = JsonNode.Parse(session.Capture())!;
        save["Battle"]!["PendingResult"] = 1;
        session = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(save), retainEffectGraphics: false);
        for (int tick = 0; tick < 32 && session.Battle != null; tick++)
        {
            session.Tick();
        }
        Assert.Null(session.Battle);
        Assert.Equal(1, session.Progress.BattleResult);
        Assert.Equal(frame, session.State.Frame);
        Assert.True(session.State.ReturningFromBattle);
        Assert.Equal(0, session.State.Camera);
        Assert.Equal(new Vector2(240, 160), session.CameraCenter());

        session = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        session.Tick();
        Assert.Equal(new Vector2(255, 179), session.CameraCenter());
        for (int tick = 0; tick < 60 && session.State.Dialogs.Count == 0; tick++)
        {
            session.Tick();
        }
        Assert.Contains(session.State.Dialogs.Values, dialog => dialog.TextId == 46);
        Assert.Equal(new Vector2(255, 179), session.CameraCenter());
        Ff9FieldRenderer renderer = new(resources);
        Vector2 baku = Assert.IsType<Vector2>(renderer.ActorAnchor(session, 15, 320, 224));
        Vector2 zidane = Assert.IsType<Vector2>(renderer.ActorAnchor(session, 17, 320, 224));
        Assert.InRange(Vector2.Distance(baku, new Vector2(111.4f, 91.8f)), 0, 0.1f);
        Assert.InRange(Vector2.Distance(zidane, new Vector2(181.9f, 95.6f)), 0, 0.1f);
    }
}
