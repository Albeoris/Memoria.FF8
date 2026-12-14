using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class WorldOrbitCameraTests
{
    private static readonly WorldCameraSettings Settings = new();
    private static readonly PlayerAction Wait = new(PlayerActionKind.Wait, CameraSettings: Settings);
    private static WorldState Foot() => new() { Frame = 25, NativeFootRuntime = NativeFootWorldRuntimeState.CreateFirstNormalLoad(NativeSavedWorldState.CreateNewGame()) };

    [Fact]
    public void AnalogSpeedAndMouseDisplacementsUseDifferentClocks()
    {
        WorldState start = Foot();
        WorldState slow = Step(start, Wait with { CameraHorizontal = 0.25f, CameraVertical = 0.25f }, 20);
        WorldState fast = Step(start, Wait with { CameraHorizontal = 1, CameraVertical = 1 }, 5);
        Assert.Equal(fast.CameraYaw, slow.CameraYaw);
        Assert.Equal(fast.OrbitCamera!.Pitch, slow.OrbitCamera!.Pitch);
        PlayerAction mouse = Wait with { CameraMouseX = 450, CameraMouseY = 90, CameraWheel = 2 };
        WorldState held = Step(start, mouse, 10);
        Assert.Equal(1024, held.CameraYaw);
        Assert.Equal(-317, held.OrbitCamera!.Pitch);
        Assert.Equal(0.8f, held.OrbitCamera.Zoom);
        WorldState inverted = Step(start, mouse with { CameraSettings = Settings with { InvertX = true, InvertY = true, MouseSensitivityPercent = 50 } });
        Assert.Equal(3584, inverted.CameraYaw);
        Assert.Equal(-10, inverted.OrbitCamera!.Pitch);
        Assert.Equal(0.6f, Step(held, Wait with { CameraZoom = -1 }, 30).OrbitCamera!.Zoom);
        Assert.Equal(1.5f, Step(held, Wait with { CameraZoom = 1 }, 30).OrbitCamera!.Zoom);
        Assert.Equal(-512, Step(start, Wait with { CameraVertical = 1 }, 30).OrbitCamera!.Pitch);
        Assert.Equal(0, Step(start, Wait with { CameraVertical = -1 }, 30).OrbitCamera!.Pitch);
    }

    [Fact]
    public void FollowWaitsForMovementThenReturnsOverTheShortestArc()
    {
        WorldState looking = Step(Foot(), Wait with { CameraMouseX = -225, CameraVertical = 1 });
        Assert.Equal(3584, looking.CameraYaw);
        WorldState idle = Step(looking, Wait, 130);
        Assert.Equal(looking, idle);
        PlayerAction move = Wait with { Kind = PlayerActionKind.Move, Vertical = -1 };
        WorldState delay = Step(idle, move, 61);
        Assert.Equal(idle.CameraYaw, delay.CameraYaw);
        WorldState returning = Step(delay, move);
        Assert.InRange(returning.CameraYaw, 3585, 4095);
        Assert.Equal(0, Step(returning, move, 60).CameraYaw);
        Assert.Equal(delay.CameraYaw, Step(delay, move with { CameraSettings = Settings with { Free = true } }, 90).CameraYaw);
    }

    [Fact]
    public void CameraRelativeStrafingDoesNotChaseItsOwnHeading()
    {
        PlayerAction strafe = Wait with { Kind = PlayerActionKind.Move, Horizontal = 1, CameraSettings = Settings with { ReturnDelayMilliseconds = 0 } };
        WorldState state = Foot() with { BodyYaw = 1024 };
        for (int i = 0; i < 120; i++)
        {
            state = Step(state, strafe);
            state = state with { BodyYaw = (state.CameraYaw + 1024) & 4095 };
        }
        Assert.Equal(1024, state.CameraYaw);
        Assert.Equal(state.CameraYaw, Step(state, Wait).CameraYaw);
    }

    [Fact]
    public void ToggleIsAnEdgeAndCenteringSurvivesSnapshotWithoutChangingMode()
    {
        WorldState initial = Step(Foot(), Wait with { CameraMouseX = 600, CameraVertical = 1 });
        WorldState free = WorldMapScene.AdvanceOrbit(initial, Wait, new(2, 0, 3), 0, true);
        Assert.True(free.OrbitCamera!.Free);
        Assert.Equal(free, WorldMapScene.AdvanceOrbit(free, Wait, new(2, 2, 4), 0, true));
        WorldState centering = Step(free, Wait with { CameraCenter = true });
        Assert.InRange(centering.CameraYaw, 1, free.CameraYaw - 1);
        WorldState restored = JsonSerializer.Deserialize<WorldState>(JsonSerializer.Serialize(centering))!;
        WorldState centered = Step(restored, Wait, 80);
        Assert.Equal(0, centered.CameraYaw);
        Assert.True(centered.OrbitCamera!.Free);
        Assert.Null(centered.OrbitCamera.CenterYaw);
        Assert.Equal(-112, centered.OrbitCamera.Pitch);
        Assert.Null(Step(centered, new(PlayerActionKind.Wait)).OrbitCamera);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(14)]
    public void ScriptedAndFullMapInputCannotChangeTheView(byte mode)
    {
        WorldState before = Foot() with { EventUi = NativeWorldEventUi.Create().WithScriptMode(mode) };
        Assert.Equal(before, Step(before, Wait with { CameraHorizontal = 1, CameraVertical = 1, CameraWheel = 2 }));
    }

    private static WorldState Step(WorldState state, PlayerAction action, int frames = 1)
    {
        for (int index = 0; index < frames; index++)
        {
            state = WorldMapScene.AdvanceOrbit(state, action, null, index, true);
        }
        return state;
    }
}
