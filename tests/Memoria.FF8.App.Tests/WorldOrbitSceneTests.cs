using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class WorldOrbitSceneTests
{
    private static readonly WorldCameraSettings Modern = new();
    private static readonly PlayerAction Look = new(PlayerActionKind.Wait, CameraMouseX: 450, CameraMouseY: 72, CameraWheel: 2, WorldButtons: 2, CameraSettings: Modern);

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(48)]
    [InlineData(49)]
    [InlineData(50)]
    public void OrbitRendersAndRestoresBeforeTheNextMovement(byte entity)
    {
        GameSession session = entity switch
        {
            0 => new GameSession(NativeFootWorldReloadTests.FirstEntry()),
            48 => WorldGardenCameraSceneTests.Fixture(),
            50 => NativeRagnarokFootTests.Fixture(),
            _ => Vehicle(entity)
        };
        using WorldMapScene scene = new(session, TestResources.GameDirectory);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
        if (entity == 49)
        {
            Assert.True(scene.Apply(new(PlayerActionKind.Confirm)).Accepted);
        }
        Assert.True(WorldMapScene.CanControlOrbit(scene.State));
        int yaw = scene.State.CameraYaw;
        byte[] before = scene.Render(320, 224).ToArray();
        Assert.True(scene.Apply(Look).Accepted);
        Assert.Equal((yaw + 1024) & 4095, scene.State.CameraYaw);
        Assert.True(scene.State.OrbitCamera!.Free);
        Assert.Equal(0.8f, scene.State.OrbitCamera.Zoom);
        byte[] halfway = scene.Render(320, 224, interpolation: 0.5f).ToArray();
        byte[] after = scene.Render(320, 224).ToArray();
        Assert.False(before.AsSpan().SequenceEqual(halfway), "The intermediate view still shows the old camera.");
        Assert.False(before.AsSpan().SequenceEqual(after), "The orbit did not change the rendered view.");
        Assert.False(halfway.AsSpan().SequenceEqual(after), "The view snapped to its final angle.");

        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene replay = new(restored, TestResources.GameDirectory);
        Assert.Equal(scene.State.OrbitCamera, replay.State.OrbitCamera);
        Assert.Equal(scene.Render(320, 224), replay.Render(320, 224));
        PlayerAction move = entity is 0 or 49
            ? new(PlayerActionKind.Move, Vertical: -1, CameraHorizontal: 0.3f, CameraVertical: -0.5f, CameraSettings: Modern)
            : new(PlayerActionKind.WorldButtons, 0x80, CameraHorizontal: 0.3f, CameraVertical: -0.5f, CameraSettings: Modern);
        Assert.True(scene.Apply(move).Accepted);
        Assert.True(replay.Apply(move).Accepted);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(restored.State)));
        Assert.NotEqual((yaw + 1024) & 4095, scene.State.CameraYaw);
        Assert.NotEmpty(replay.Render(320, 224));
        foreach (int direction in new[] { -1, 1 })
        {
            Assert.True(replay.Apply(new(PlayerActionKind.Wait, CameraMouseY: 500 * direction, CameraWheel: -12 * direction, CameraSettings: Modern)).Accepted);
            Assert.Equal(direction < 0 ? 0 : -512, replay.State.OrbitCamera!.Pitch);
            byte[] extreme = replay.Render(320, 224);
            Assert.False(after.AsSpan().SequenceEqual(extreme));
        }
    }

    [Fact]
    public void PhysicalRoutesCenterAndToggleTheSameFootCameraWithoutChangingTheNativePreset()
    {
        GameSession session = new(NativeFootWorldReloadTests.FirstEntry());
        using WorldMapScene scene = new(session, TestResources.GameDirectory);
        scene.Apply(new(PlayerActionKind.Wait, Frames: 24));
        KeyboardInput keyboard = new();
        GamePadState neutral = new(default, default, 0, 0, Buttons.None);
        WorldCameraInput samples = new();
        void Sample(KeyboardState keys, GamePadState pad, MouseState mouse = default)
        {
            InputFrame frame = keyboard.Read(keys, pad, true, mouse: mouse, worldCamera: true);
            ushort buttons = keyboard.HeldControlButtons;
            samples.SampleMouse(mouse, new Point(160, 112));
            samples.SampleButtons(frame.CameraCenter, buttons);
            frame = samples.Consume(frame, ref buttons);
            Assert.True(scene.Apply(ControllerGameplayInput.CreateWorldAction(frame, session.State, buttons, Modern)).Accepted);
        }

        Sample(default, neutral);
        int yaw = scene.State.CameraYaw;
        int pitch = scene.State.OrbitCamera!.Pitch;
        byte preset = scene.State.NativeFootRuntime!.AnimationVariant;
        Sample(new KeyboardState(Keys.F, Keys.G, Keys.K), neutral);
        int turned = scene.State.CameraYaw;
        Assert.NotEqual(yaw, turned);
        Assert.True(scene.State.OrbitCamera!.Free);
        Assert.True(scene.State.OrbitCamera.Pitch < pitch);
        Sample(default, neutral);
        Sample(default, new GamePadState(default, Vector2.UnitX, 0, 1, Buttons.RightTrigger));
        Assert.False(scene.State.OrbitCamera!.Free);
        Assert.InRange(Math.Abs(((scene.State.CameraYaw - turned) & 4095) - ((turned - yaw) & 4095)), 0, 1);
        Assert.Equal(preset, scene.State.NativeFootRuntime!.AnimationVariant);
        foreach (int route in new[] { 0, 1, 2 })
        {
            Sample(default, neutral);
            Sample(default, neutral, new MouseState(100, 100, 0, ButtonState.Released, ButtonState.Released, ButtonState.Pressed, ButtonState.Released, ButtonState.Released));
            Sample(default, neutral, new MouseState(240, 150, 120, ButtonState.Released, ButtonState.Released, ButtonState.Pressed, ButtonState.Released, ButtonState.Released));
            Assert.NotEqual(scene.State.BodyYaw, scene.State.CameraYaw);
            Assert.True(scene.State.OrbitCamera!.Pitch < pitch);
            Sample(route == 0 ? new KeyboardState(Keys.Home) : default, route == 1 ? new GamePadState(default, default, 0, 0, Buttons.RightStick) : neutral,
                new MouseState(160, 112, 120, ButtonState.Released, route == 2 ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
            Assert.NotNull(scene.State.OrbitCamera!.CenterYaw);
            scene.Apply(new(PlayerActionKind.Wait, Frames: 60, CameraSettings: Modern));
            Assert.Equal(scene.State.BodyYaw, scene.State.CameraYaw);
            Assert.Equal(pitch, scene.State.OrbitCamera!.Pitch);
        }
    }

    [Fact]
    public void FootBattleReloadKeepsTheOrbitWhileEntryInputIsDisabled()
    {
        GameSession source = new(NativeFootWorldReloadTests.FirstEntry() with { FieldId = 159 });
        using WorldMapScene scene = new(source, TestResources.GameDirectory);
        scene.Apply(new(PlayerActionKind.Wait, Frames: 24));
        scene.Apply(Look);
        WorldState departure = scene.State;
        NativeSavedWorldFootReturn receipt = NativeSavedWorldFootReturn.RecordBattleDeparture(departure, 159, 17, scene.PlaceId);
        GameSession after = new(source.State with { World = null, DepartingWorldState = departure, SavedWorld = source.State.SavedWorld!.WithFootReturn(receipt) });
        using WorldMapScene reload = new(after, TestResources.GameDirectory, battleReload: receipt);
        Assert.NotNull(departure.OrbitCamera);
        Assert.Equal(departure.OrbitCamera, reload.State.OrbitCamera);
        Assert.True(reload.Apply(new(PlayerActionKind.Wait, Frames: 24, CameraSettings: Modern)).Accepted);
        Assert.Equal(departure.OrbitCamera, reload.State.OrbitCamera);
        Assert.Equal(departure.CameraYaw, reload.State.CameraYaw);
        Assert.NotEmpty(reload.Render(320, 224));
    }

    private static GameSession Vehicle(byte entity)
    {
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        using GameWorld initialization = new(session, TestResources.GameDirectory);
        bool mounted = entity == 49;
        session.SetWorldEntryMemory(session.WorldEntryMemory!.WriteBytes(256, 2, mounted ? 750 : 455).WriteBytes(264, 1, mounted ? 0 : 8).WriteBytes(265, 1, 1));
        if (mounted)
        {
            session.SetSavedWorldState(session.State.SavedWorld! with { RagnarokPose2 = new(10414, -62296, -496, 3577) });
            NativePocketStationState pocket = session.State.PocketStation!;
            session.SetPocketStation(pocket with { Raw = pocket.Raw.SetItem(0, 1) });
        }
        else
        {
            session.Restore(session.State with { SavedWorld = session.State.SavedWorld! with { WorldEventFlags116 = NativeWorldEventFlags.CreateNewGame().WithOperand(256).WithOperand(261) } });
        }
        WorldTransition packet = mounted ? new(33, 49, 33) : new(61, 32, -1);
        using PreparedWorldEntry ticket = WorldEntryPreflight.Prepare(session.State, TestResources.GameDirectory, packet);
        session.CommitPreparedWorldEntry(packet, ticket.InitialState, session.WorldControls!, ticket.ValidateAdoption, ticket.InitialSavedWorld);
        return session;
    }
}
