using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using SDL3;

namespace Memoria.FF8.App.Tests;

public sealed partial class ControllerDeviceTests
{
    [Theory]
    [InlineData(.4f, 2696)]
    [InlineData(1f, 7929)]
    public void SdlFullCircleReachesNativeFieldHeadingsAndWalkRunWithoutDigitalization(float radius, int speed)
    {
        using SdlSession sdl = new();
        using VirtualGamepad pad = new("PS5");
        using ControllerDevice device = new();
        KeyboardInput keyboard = new();
        keyboard.Read(default, device.Read(), true);
        var field = NativeAnalogFieldMovementTests.CreateComponent();
        HashSet<int> directions = [];
        for (int angle = 0; angle < 360; angle += 5)
        {
            double radians = angle * Math.PI / 180;
            pad.Axis(SDL.GamepadAxis.LeftX, (short)(Math.Cos(radians) * radius * short.MaxValue));
            pad.Axis(SDL.GamepadAxis.LeftY, (short)(Math.Sin(radians) * radius * short.MaxValue));
            InputFrame input = keyboard.Read(default, device.Read(), true);
            Assert.True(input.Horizontal != 0 || input.Vertical != 0);
            Assert.False(keyboard.UiCancelRequested);
            Assert.False(keyboard.HasHeldUiButtons);
            field.Engine.Apply(new(PlayerActionKind.FieldButtons, Value: keyboard.HeldFieldButtons));
            Assert.True(field.Engine.Apply(new(PlayerActionKind.Move, Horizontal: -input.Horizontal, Vertical: input.Vertical)).Accepted);
            Assert.Equal(speed, field.Speeds[^1]);
            directions.Add(field.Directions[^1]);
        }
        Assert.Equal(72, directions.Count);
        Assert.Contains(directions, direction => direction % 32 != 0);
    }

    [Theory]
    [InlineData(.4f, 32, 72)]
    [InlineData(1f, 64, 72)]
    public void SdlFullCircleReachesWorldSignedComponentsWithoutSnapping(float radius, int minimumDistinct, int maximumDistinct)
    {
        using SdlSession sdl = new();
        using VirtualGamepad pad = new("PS5");
        using ControllerDevice device = new();
        KeyboardInput keyboard = new();
        keyboard.Read(default, device.Read(), true);
        GameSession session = NativeControllerMovementTests.FootSession();
        using WorldMapScene scene = new(session, TestResources.GameDirectory);
        WorldState origin = scene.State;
        HashSet<(int X, int Z)> displacements = [];
        for (int angle = 0; angle < 360; angle += 5)
        {
            double radians = angle * Math.PI / 180;
            pad.Axis(SDL.GamepadAxis.LeftX, (short)(Math.Cos(radians) * radius * short.MaxValue));
            pad.Axis(SDL.GamepadAxis.LeftY, (short)(Math.Sin(radians) * radius * short.MaxValue));
            InputFrame input = keyboard.Read(default, device.Read(), true);
            session.SetWorldState(scene.State with { X = origin.X, Z = origin.Z, NativeHeight = origin.NativeHeight, CameraYaw = 0, BodyYaw = 1024, NativeFootRuntime = origin.NativeFootRuntime });
            PlayerAction action = ControllerGameplayInput.CreateWorldAction(input, session.State, keyboard.HeldControlButtons);
            Assert.True(scene.Apply(action).Accepted);
            (int x, int z) = (scene.State.X - origin.X, scene.State.Z - origin.Z);
            displacements.Add((x, z));
            Assert.InRange(Math.Abs(x - input.Horizontal * 32), 0, 1.1);
            Assert.InRange(Math.Abs(z - input.Vertical * 32), 0, 1.1);
        }
        Assert.InRange(displacements.Count, minimumDistinct, maximumDistinct);
    }
}
