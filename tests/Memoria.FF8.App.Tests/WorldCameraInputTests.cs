using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class WorldCameraInputTests
{
    [Fact]
    public void MixedDevicesKeepMovementAndCameraAxesIndependent()
    {
        KeyboardInput keyboard = new();
        GamePadState neutral = new(default, default, 0, 0, Buttons.None);
        keyboard.Read(default, neutral, true, worldCamera: true);
        KeyboardState walking = new(Keys.Up);
        keyboard.Read(walking, neutral, true, worldCamera: true);
        GamePadState looking = new(default, Vector2.UnitX, 0, 0, Buttons.None);
        InputFrame input = keyboard.Read(walking, looking, true, worldCamera: true);
        Assert.Equal(-1, input.Vertical);
        Assert.Equal(1, input.CameraHorizontal);
        input = keyboard.Read(walking, looking, true, mouse: Pointer(93, 10), worldCamera: true);
        Assert.Equal(-1, input.Vertical);
        Assert.Equal(1, input.CameraHorizontal);

        GamePadState steering = new(Vector2.UnitX, default, 0, 0, Buttons.None);
        keyboard.Read(default, steering, true, worldCamera: true);
        input = keyboard.Read(new KeyboardState(Keys.I, Keys.H, Keys.Home), steering, true, worldCamera: true);
        Assert.Equal(1, input.Horizontal);
        Assert.Equal(-1, input.CameraVertical);
        Assert.Equal(-1, input.CameraHorizontal);
        Assert.True(input.CameraCenter);
        Assert.False(keyboard.Read(new KeyboardState(Keys.Home), steering, true, worldCamera: true).CameraCenter);
    }

    [Theory]
    [InlineData(Keys.I, -1f)]
    [InlineData(Keys.K, 1f)]
    public void ZoomModifierRedirectsKeyboardPitch(Keys pitchKey, float expected)
    {
        KeyboardInput keyboard = new();
        InputFrame input = keyboard.Read(new KeyboardState(pitchKey), default, true, worldCamera: true);
        Assert.Equal(expected, input.CameraVertical);
        input = keyboard.Read(new KeyboardState(Keys.D, pitchKey), default, true, worldCamera: true);
        Assert.Equal(0, input.CameraVertical);
        Assert.Equal(expected, input.CameraZoom);
    }

    [Fact]
    public void RightStickPitchesOrZoomsAndClickCentersOnlyOnPress()
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, new GamePadState(default, default, 0, 0, Buttons.None), true, worldCamera: true);
        InputFrame input = keyboard.Read(default, new GamePadState(default, Vector2.UnitY, 0, 0, Buttons.RightStick), true, worldCamera: true);
        Assert.Equal(-1, input.CameraVertical);
        Assert.Equal(0, input.CameraZoom);
        Assert.True(input.CameraCenter);
        GamePadState zoom = new(default, Vector2.UnitY, 1, 0, Buttons.LeftTrigger | Buttons.RightStick);
        input = keyboard.Read(default, zoom, true, worldCamera: true);
        Assert.Equal(0, input.CameraVertical);
        Assert.Equal(-1, input.CameraZoom);
        Assert.False(input.CameraCenter);
        keyboard.Read(default, default, false);
        input = keyboard.Read(default, zoom, true, worldCamera: true);
        Assert.Equal(0, input.CameraZoom);
        Assert.False(input.CameraCenter);
    }

    [Fact]
    public void OriginalOrNonWorldInputKeepsSecondaryAxesAndOmitsOrbit()
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, new GamePadState(default, default, 0, 0, Buttons.None), true);
        GamePadState pitch = new(default, Vector2.UnitY, 0, 0, Buttons.RightStick);
        InputFrame input = keyboard.Read(default, pitch, true);
        Assert.Equal(-1, input.SecondaryVertical);
        Assert.Equal(0, input.CameraVertical);
        Assert.False(input.CameraCenter);
        keyboard.Profile = keyboard.Profile.WithWorldCameraSettings(new WorldCameraSettings(Modern: false));
        input = keyboard.Read(new KeyboardState(Keys.K, Keys.Home), default, true, worldCamera: true);
        Assert.Equal(0, input.CameraVertical);
        Assert.False(input.CameraCenter);
        PlayerAction action = ControllerGameplayInput.CreateWorldAction(input, new GameState { Scene = SceneKind.WorldMap }, 2, keyboard.Profile.WorldCamera);
        Assert.Equal(new PlayerAction(PlayerActionKind.Wait, WorldButtons: 2), action);
    }

    [Fact]
    public void RelativeMouseAndShortPressesSurviveZeroStepsAndConsumeOnce()
    {
        WorldCameraInput camera = new();
        Point anchor = new(400, 300);
        Assert.Null(camera.SampleMouse(Pointer(6, 9, 120), anchor));
        Assert.Equal(anchor, camera.SampleMouse(Pointer(12, 21, 240, right: true), anchor));
        Assert.Equal(anchor, camera.SampleMouse(Pointer(407, 298, 300, right: true, middle: true), anchor));
        camera.SampleButtons(false, 2);
        Assert.Equal(anchor, camera.SampleMouse(Pointer(397, 301, 300, right: true), anchor));
        camera.SampleButtons(false, 0);
        Assert.Equal(new Point(12, 21), camera.SampleMouse(Pointer(400, 300, 300), anchor));
        Assert.False(camera.Captured);

        ushort buttons = 0x40;
        InputFrame held = new(1, 0, false, false, false, false, CameraVertical: 0.25f);
        InputFrame first = camera.Consume(held, ref buttons);
        WorldCameraSettings settings = new();
        PlayerAction action = ControllerGameplayInput.CreateWorldAction(first, new GameState { Scene = SceneKind.WorldMap }, buttons, settings);
        Assert.Equal(PlayerActionKind.Move, action.Kind);
        Assert.Same(settings, action.CameraSettings);
        Assert.Equal(4, action.CameraMouseX);
        Assert.Equal(-1, action.CameraMouseY);
        Assert.Equal(1.5f, action.CameraWheel);
        Assert.Equal(0.25f, action.CameraVertical);
        Assert.True(action.CameraCenter);
        Assert.Equal(2, action.WorldButtons);
        Assert.Equal(0x42, buttons);
        Assert.Equal(held, camera.Consume(held, ref buttons));
        Assert.Equal(0x40, buttons);
    }

    [Fact]
    public void LosingInputOwnershipDiscardsPendingMotionAndRequiresFreshMousePresses()
    {
        WorldCameraInput camera = new();
        Point anchor = new(100, 100);
        camera.SampleMouse(default, anchor);
        camera.SampleMouse(Pointer(25, 30, right: true), anchor);
        camera.SampleMouse(Pointer(102, 110, 120, right: true), anchor);
        camera.SampleButtons(true, 2);
        Assert.Equal(new Point(25, 30), camera.Reset());
        Assert.Null(camera.SampleMouse(Pointer(90, 50, 360, right: true, middle: true), anchor));
        Assert.Null(camera.SampleMouse(Pointer(95, 55, 360, right: true, middle: true), anchor));
        Assert.False(camera.Captured);
        ushort buttons = 0;
        Assert.Equal(default(InputFrame), camera.Consume(default, ref buttons));
        Assert.Equal(0, buttons);
    }

    private static MouseState Pointer(int x, int y, int wheel = 0, bool right = false, bool middle = false)
    {
        return new MouseState(x, y, wheel, ButtonState.Released, middle ? ButtonState.Pressed : ButtonState.Released, right ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released);
    }
}
