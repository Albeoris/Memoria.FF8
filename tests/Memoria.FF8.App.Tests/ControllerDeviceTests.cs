using System.Runtime.InteropServices;
using System.Text;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;
using SDL3;

namespace Memoria.FF8.App.Tests;

[CollectionDefinition("SDL virtual controllers", DisableParallelization = true)]
public sealed class SdlControllerCollection;

[Collection("SDL virtual controllers")]
public sealed partial class ControllerDeviceTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Failed_gamepad_startup_keeps_keyboard_and_mouse_and_retries_only_on_focused_polls()
    {
        using SdlSession session = new();
        using VirtualGamepad pad = new("XboxOne");
        pad.Button(SDL.GamepadButton.South, true);
        long now = 0;
        int attempts = 0;
        bool focused = true;
        using ControllerDevice device = new(() =>
        {
            attempts++;
            return attempts >= 3 && SDL.InitSubSystem(SDL.InitFlags.Gamepad);
        }, () => now);
        HostPhysicalInput input = new(true, () => focused, () => new KeyboardState(Keys.Enter), device.Read, () => new MouseState(42, 17, 0, default, default, default, default, default));

        Assert.False(input.ReadController().IsConnected);
        Assert.True(input.ReadKeyboard().IsKeyDown(Keys.Enter));
        Assert.Equal(42, input.ReadMouse().X);
        Assert.Equal(ControllerPresentation.Generic, device.Presentation);
        Assert.Equal(0, device.Generation);
        Assert.Equal(1, attempts);

        now = 5000;
        focused = false;
        input.BeginFrame();
        Assert.False(input.ReadController().IsConnected);
        Assert.Equal(1, attempts);
        focused = true;
        input.BeginFrame();
        Assert.False(input.ReadController().IsConnected);
        now = 9999;
        input.BeginFrame();
        Assert.False(input.ReadController().IsConnected);
        Assert.Equal(2, attempts);

        now = 10000;
        input.BeginFrame();
        Assert.True(input.ReadController().IsButtonDown(Buttons.A));
        Assert.Equal(ControllerPresentation.Xbox, device.Presentation);
        Assert.Equal(1, device.Generation);
        Assert.False(SDL.GamepadEventsEnabled());
        Assert.False(SDL.JoystickEventsEnabled());
        Assert.True(device.SetVibration(100, 200));
        Assert.Equal(((ushort)100, (ushort)200), pad.LastRumble);
        now += 5000;
        Assert.True(device.Read().IsConnected);
        Assert.Equal(3, attempts);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Failed_gamepad_startup_neither_rumbles_nor_releases_another_owners_subsystem()
    {
        using SdlSession session = new();
        using VirtualGamepad joystick = new("Generic", joystickType: SDL.JoystickType.Unknown);
        using ControllerDevice device = new(() => false, () => 0);
        Assert.False(device.SetVibration(100, 200));
        Assert.Equal(((ushort)0, (ushort)0), joystick.LastRumble);
        device.Dispose();
        Assert.Equal(SDL.InitFlags.Gamepad, SDL.WasInit(SDL.InitFlags.Gamepad));
        Assert.Throws<ObjectDisposedException>(() => device.Read());
    }

    [Theory]
    [InlineData(SDL.GamepadAxis.LeftTrigger, Buttons.LeftTrigger, ControlAction.CameraLeft)]
    [InlineData(SDL.GamepadAxis.RightTrigger, Buttons.RightTrigger, ControlAction.CameraRight)]
    public void Virtual_trigger_press_release_threshold_and_binding_capture(SDL.GamepadAxis axis, Buttons button, ControlAction action)
    {
        using SdlSession session = new();
        using VirtualGamepad pad = new("XboxOne");
        using ControllerDevice device = new();
        InputChord chord = new([], [button]);
        // SDL maps the virtual joystick's signed range to the trigger's 0..32767 range.
        // These nearby samples bracket the normalized 30/255 button threshold.
        foreach ((short value, bool pressed) in new (short, bool)[] { (short.MinValue, false), (-25060, false), (-25054, true), (short.MaxValue, true), (-25060, false), (short.MinValue, false) })
        {
            pad.Axis(axis, value);
            GamePadState state = device.Read();
            Assert.Equal(pressed, state.IsButtonDown(button));
            Assert.Equal(pressed, chord.Matches(default, state));
            Buttons other = button == Buttons.LeftTrigger ? Buttons.RightTrigger : Buttons.LeftTrigger;
            Assert.False(state.IsButtonDown(other));
        }

        ControlsProfile profile = ControlsProfile.CreateDefault().WithoutBinding(action, ControlDevice.Controller);
        MenuController menus = new();
        menus.ConnectControls(() => profile, next => profile = next);
        menus.Open("config-controller");
        menus.SelectEntry("config-controller", action.ToString());
        menus.Navigate(MenuInput.Confirm);
        Assert.True(menus.IsCapturingControls);
        menus.UpdateControlsCapture(default, device.Read(), true);
        pad.Axis(axis, short.MaxValue);
        menus.UpdateControlsCapture(default, device.Read(), true);
        pad.Axis(axis, short.MinValue);
        menus.UpdateControlsCapture(default, device.Read(), true);
        Assert.False(menus.IsCapturingControls);
        Assert.Equal("config-controller", menus.ScreenId);
        Assert.Equal(button, Assert.Single(Assert.Single(profile.GetBindings(action, ControlDevice.Controller)).Buttons));
    }

    [Fact]
    public void Virtual_triggers_can_be_held_together_and_released_independently()
    {
        using SdlSession session = new();
        using VirtualGamepad pad = new("XboxOne");
        using ControllerDevice device = new();
        Assert.True(device.Read().IsConnected);
        pad.Axis(SDL.GamepadAxis.LeftTrigger, short.MaxValue);
        pad.Axis(SDL.GamepadAxis.RightTrigger, short.MaxValue);
        GamePadState state = device.Read();
        Assert.Equal(1f, state.Triggers.Left);
        Assert.Equal(1f, state.Triggers.Right);
        Assert.True(new InputChord([], [Buttons.LeftTrigger, Buttons.RightTrigger]).Matches(default, state));
        pad.Axis(SDL.GamepadAxis.LeftTrigger, short.MinValue);
        state = device.Read();
        Assert.False(state.IsButtonDown(Buttons.LeftTrigger));
        Assert.True(state.IsButtonDown(Buttons.RightTrigger));
        pad.Axis(SDL.GamepadAxis.RightTrigger, short.MinValue);
        state = device.Read();
        Assert.False(state.IsButtonDown(Buttons.LeftTrigger));
        Assert.False(state.IsButtonDown(Buttons.RightTrigger));
    }

    [Fact]
    public void Virtual_controller_preserves_raw_analog_values_and_all_standard_buttons()
    {
        using SdlSession session = new();
        using VirtualGamepad pad = new("XboxOne");
        using ControllerDevice device = new();
        Assert.True(device.Read().IsConnected);
        Assert.False(SDL.GamepadEventsEnabled());
        Assert.False(SDL.JoystickEventsEnabled());
        Assert.Equal(SDL.InitFlags.Gamepad | SDL.InitFlags.Joystick | SDL.InitFlags.Events, SDL.WasInit(0));

        pad.Axis(SDL.GamepadAxis.LeftX, 1024);
        pad.Axis(SDL.GamepadAxis.LeftY, short.MinValue);
        pad.Axis(SDL.GamepadAxis.RightX, short.MaxValue);
        pad.Axis(SDL.GamepadAxis.RightY, 8192);
        pad.Axis(SDL.GamepadAxis.LeftTrigger, 0);
        pad.Axis(SDL.GamepadAxis.RightTrigger, short.MaxValue);
        GamePadState state = device.Read();
        Assert.Equal(1024f / 32767f, state.ThumbSticks.Left.X);
        Assert.Equal(1f, state.ThumbSticks.Left.Y);
        Assert.Equal(1f, state.ThumbSticks.Right.X);
        Assert.Equal(-8192f / 32767f, state.ThumbSticks.Right.Y);
        Assert.InRange(state.Triggers.Left, 0.49f, 0.51f);
        Assert.Equal(1f, state.Triggers.Right);

        (SDL.GamepadButton Source, Buttons Target)[] buttons =
        [
            (SDL.GamepadButton.South, Buttons.A),
            (SDL.GamepadButton.East, Buttons.B),
            (SDL.GamepadButton.West, Buttons.X),
            (SDL.GamepadButton.North, Buttons.Y),
            (SDL.GamepadButton.Back, Buttons.Back),
            (SDL.GamepadButton.Guide, Buttons.BigButton),
            (SDL.GamepadButton.Start, Buttons.Start),
            (SDL.GamepadButton.LeftStick, Buttons.LeftStick),
            (SDL.GamepadButton.RightStick, Buttons.RightStick),
            (SDL.GamepadButton.LeftShoulder, Buttons.LeftShoulder),
            (SDL.GamepadButton.RightShoulder, Buttons.RightShoulder),
            (SDL.GamepadButton.DPadUp, Buttons.DPadUp),
            (SDL.GamepadButton.DPadDown, Buttons.DPadDown),
            (SDL.GamepadButton.DPadLeft, Buttons.DPadLeft),
            (SDL.GamepadButton.DPadRight, Buttons.DPadRight)
        ];
        foreach ((SDL.GamepadButton source, Buttons target) in buttons)
        {
            pad.Button(source, true);
            Assert.True(device.Read().IsButtonDown(target));
            pad.Button(source, false);
            Assert.False(device.Read().IsButtonDown(target));
        }

        pad.Axis(SDL.GamepadAxis.LeftX, short.MinValue);
        pad.Axis(SDL.GamepadAxis.LeftTrigger, short.MinValue);
        state = device.Read();
        Assert.Equal(-1f, state.ThumbSticks.Left.X);
        Assert.Equal(0f, state.Triggers.Left);
    }

    [Fact]
    public void Selection_survives_other_hotplugs_and_reselects_after_disconnect_and_reconnect()
    {
        using SdlSession session = new();
        using ControllerDevice device = new();
        Assert.False(device.Read().IsConnected);
        Assert.Equal(0, device.Generation);
        using VirtualGamepad first = new("XboxOne");
        first.Button(SDL.GamepadButton.South, true);
        Assert.True(device.Read().IsButtonDown(Buttons.A));
        int firstGeneration = device.Generation;
        using VirtualGamepad second = new("PS5");
        second.Button(SDL.GamepadButton.East, true);
        Assert.True(device.Read().IsButtonDown(Buttons.A));
        Assert.Equal(ControllerPresentation.Xbox, device.Presentation);
        Assert.Equal(firstGeneration, device.Generation);
        first.Dispose();
        Assert.True(device.Read().IsButtonDown(Buttons.B));
        Assert.Equal(ControllerPresentation.PlayStation, device.Presentation);
        Assert.Equal(firstGeneration + 1, device.Generation);
        second.Dispose();
        Assert.False(device.Read().IsConnected);
        Assert.Equal(ControllerPresentation.Generic, device.Presentation);
        int disconnectedGeneration = device.Generation;
        using VirtualGamepad reconnected = new("XboxOne");
        Assert.True(device.Read().IsConnected);
        Assert.Equal(disconnectedGeneration + 1, device.Generation);
    }

    [Theory]
    [InlineData("Standard", ControllerPresentation.Generic)]
    [InlineData("GameCube", ControllerPresentation.Generic)]
    [InlineData("Xbox360", ControllerPresentation.Xbox)]
    [InlineData("PS5", ControllerPresentation.PlayStation)]
    [InlineData("NintendoSwitchPro", ControllerPresentation.Nintendo)]
    public void Identity_uses_SDL_type_and_face_buttons_keep_physical_positions(string type, ControllerPresentation presentation)
    {
        using SdlSession session = new();
        using VirtualGamepad pad = new(type);
        using ControllerDevice device = new();
        pad.Button(SDL.GamepadButton.South, true);
        GamePadState state = device.Read();
        Assert.Equal(presentation, device.Presentation);
        Assert.True(state.IsButtonDown(Buttons.A));
        Assert.False(state.IsButtonDown(Buttons.B));
        if (presentation == ControllerPresentation.Nintendo)
        {
            Assert.Equal("[B]", InputChord.ButtonName(Buttons.A, device.Presentation));
        }
    }

    [Theory]
    [InlineData("XboxOne")]
    [InlineData("PS5")]
    public void Native_feedback_reaches_virtual_rumble_and_focus_settings_and_disposal_stop_motors(string type)
    {
        using SdlSession session = new();
        using VirtualGamepad pad = new(type);
        using ControllerDevice device = new();
        Assert.True(device.Read().IsConnected);
        NativeVibrationProcessState cold = NativeVibrationProcessState.FromColdProcess();
        NativeVibrationProcessState process = cold with { Ports = cold.Ports.SetItem(0, new NativeVibrationPort(64, 192, true)) };
        ControllerFeedback feedback = new(device.SetVibration);
        Assert.True(feedback.Update(process, new(VibrationIntensityPercent: 50)));
        Assert.Equal(((ushort)8224, (ushort)32768), pad.LastRumble);
        Assert.True(feedback.Stop());
        Assert.Equal(((ushort)0, (ushort)0), pad.LastRumble);
        Assert.True(feedback.Update(process, new()));
        Assert.True(feedback.Update(process, new(VibrationEnabled: false)));
        Assert.Equal(((ushort)0, (ushort)0), pad.LastRumble);
        Assert.True(feedback.Update(process, new()));
        Assert.True(feedback.Update(process, new(VibrationIntensityPercent: 0)));
        Assert.Equal(((ushort)0, (ushort)0), pad.LastRumble);
        Assert.True(feedback.Update(process, new()));
        device.Dispose();
        Assert.Equal(((ushort)0, (ushort)0), pad.LastRumble);
        Assert.False(device.SetVibration(1, 1));
        Assert.Equal((byte)64, process.Ports[0].RequestedA);
        Assert.Equal((byte)192, process.Ports[0].RequestedB);
    }

    [Fact]
    public void Equal_rumble_values_renew_the_SDL_timeout()
    {
        using SdlSession session = new();
        using VirtualGamepad pad = new("XboxOne");
        using ControllerDevice device = new();
        Assert.True(device.Read().IsConnected);
        (ushort Low, ushort High) strengths = (16384, 32768);
        Assert.True(device.SetVibration(strengths.Low, strengths.High));
        ulong start = SDL.GetTicks();
        do
        {
            SDL.Delay(20);
            device.Read();
            Assert.Equal(strengths, pad.LastRumble);
            Assert.True(device.SetVibration(strengths.Low, strengths.High));
        }
        while (SDL.GetTicks() - start <= ControllerDevice.VibrationDurationMilliseconds);

        SDL.Delay(ControllerDevice.VibrationDurationMilliseconds + 10);
        device.Read();
        Assert.Equal(((ushort)0, (ushort)0), pad.LastRumble);
    }

    [Fact]
    public void Hotplug_rumble_targets_only_the_selected_controller()
    {
        using SdlSession session = new();
        using ControllerDevice device = new();
        using VirtualGamepad first = new("XboxOne");
        Assert.True(device.Read().IsConnected);
        using VirtualGamepad second = new("PS5");
        Assert.True(device.Read().IsConnected);

        Assert.True(device.SetVibration(16384, 32768));
        Assert.Equal(((ushort)16384, (ushort)32768), first.LastRumble);
        Assert.Equal(((ushort)0, (ushort)0), second.LastRumble);
        first.Dispose();
        Assert.False(device.SetVibration(16384, 32768));
        Assert.True(device.Read().IsConnected);
        Assert.Equal(((ushort)0, (ushort)0), second.LastRumble);

        Assert.True(device.SetVibration(16384, 32768));
        Assert.Equal(((ushort)16384, (ushort)32768), second.LastRumble);
        Assert.True(device.SetVibration(0, 0));
        Assert.Equal(((ushort)0, (ushort)0), second.LastRumble);
    }

    [Fact]
    public void Controller_without_rumble_keeps_reporting_input()
    {
        using SdlSession session = new();
        using VirtualGamepad pad = new("Standard", supportsRumble: false);
        using ControllerDevice device = new();
        Assert.True(device.Read().IsConnected);
        Assert.False(device.SetVibration(16384, 32768));
        pad.Button(SDL.GamepadButton.South, true);
        Assert.True(device.Read().IsButtonDown(Buttons.A));
    }

    [Fact]
    public void Unmapped_controller_rumbles_until_a_mapped_gamepad_is_selected()
    {
        using SdlSession session = new();
        using VirtualGamepad wheel = new("Wheel", joystickType: SDL.JoystickType.Wheel);
        using VirtualGamepad joystick = new("Generic", joystickType: SDL.JoystickType.Unknown);
        using ControllerDevice device = new();
        Assert.False(device.Read().IsConnected);

        (ushort Low, ushort High) strengths = (16384, ushort.MaxValue);
        Assert.True(device.SetVibration(strengths.Low, strengths.High));
        Assert.Equal(strengths, joystick.LastRumble);
        Assert.Equal(((ushort)0, (ushort)0), wheel.LastRumble);

        using VirtualGamepad pad = new("PS5");
        Assert.True(device.Read().IsConnected);
        Assert.Equal(((ushort)0, (ushort)0), joystick.LastRumble);
        Assert.True(device.SetVibration(strengths.Low, strengths.High));
        Assert.Equal(strengths, pad.LastRumble);

        pad.Dispose();
        Assert.False(device.Read().IsConnected);
        Assert.True(device.SetVibration(strengths.Low, strengths.High));
        Assert.Equal(strengths, joystick.LastRumble);
        device.Dispose();
        Assert.Equal(((ushort)0, (ushort)0), joystick.LastRumble);
    }

    private sealed class SdlSession : IDisposable
    {
        public SdlSession()
        {
            // Isolate these virtual-device tests from any real controllers attached to the test machine.
            SDL.SetHint("SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT", "0x1209/0xf801,0x1209/0xf802,0x1209/0xf803,0x1209/0xf804,0x1209/0xf805");
            Assert.True(SDL.InitSubSystem(SDL.InitFlags.Gamepad), SDL.GetError());
        }

        public void Dispose()
        {
            SDL.QuitSubSystem(SDL.InitFlags.Gamepad);
            SDL.ResetHint("SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT");
        }
    }

    private sealed class VirtualGamepad : IDisposable
    {
        private readonly uint id;
        private readonly nint joystick;
        private readonly nint name;
        private readonly SDL.VirtualJoystickRumbleCallback rumble;
        private bool disposed;

        public VirtualGamepad(string type, bool supportsRumble = true, SDL.JoystickType joystickType = SDL.JoystickType.Gamepad)
        {
            rumble = (_, left, right) =>
            {
                LastRumble = (left, right);
                return true;
            };
            name = Marshal.StringToCoTaskMemUTF8($"FF8 virtual {type}");
            SDL.VirtualJoystickDesc descriptor = new();
            SDL.InitInterface(ref descriptor);
            descriptor.Type = joystickType;
            descriptor.VendorID = 0x1209;
            descriptor.ProductID = type switch
            {
                "XboxOne" => 0xf801,
                "PS5" => 0xf802,
                "NintendoSwitchPro" => 0xf803,
                "Xbox360" => 0xf804,
                _ => 0xf805
            };
            descriptor.Name = name;
            descriptor.NAxes = 6;
            descriptor.NButtons = 15;
            descriptor.AxisMask = (1u << 6) - 1;
            descriptor.ButtonMask = (1u << 15) - 1;
            if (supportsRumble)
            {
                descriptor.Ramble = rumble;
            }
            id = SDL.AttachVirtualJoystick(in descriptor);
            Assert.NotEqual(0u, id);
            if (joystickType == SDL.JoystickType.Gamepad)
            {
                byte[] guidText = new byte[33];
                SDL.GUIDToString(SDL.GetGamepadGUIDForID(id), guidText, guidText.Length);
                string guid = Encoding.UTF8.GetString(guidText, 0, 32);
                string mappingType = SDL.GetGamepadStringForType(Enum.Parse<SDL.GamepadType>(type)) ?? throw new InvalidOperationException($"Unknown SDL gamepad type {type}.");
                Assert.True(SDL.AddGamepadMapping($"{guid},FF8 virtual {type},a:b0,b:b1,x:b2,y:b3,back:b4,guide:b5,start:b6,leftstick:b7,rightstick:b8,leftshoulder:b9,rightshoulder:b10,dpup:b11,dpdown:b12,dpleft:b13,dpright:b14,leftx:a0,lefty:a1,rightx:a2,righty:a3,lefttrigger:a4,righttrigger:a5,type:{mappingType},") >= 0, SDL.GetError());
            }
            else
            {
                Assert.False(SDL.IsGamepad(id));
            }

            joystick = SDL.OpenJoystick(id);
            Assert.NotEqual(0, joystick);
            Axis(SDL.GamepadAxis.LeftTrigger, short.MinValue);
            Axis(SDL.GamepadAxis.RightTrigger, short.MinValue);
        }

        public (ushort Left, ushort Right) LastRumble { get; private set; }

        public void Axis(SDL.GamepadAxis axis, short value)
        {
            Assert.True(SDL.SetJoystickVirtualAxis(joystick, (int)axis, value), SDL.GetError());
        }

        public void Button(SDL.GamepadButton button, bool value)
        {
            Assert.True(SDL.SetJoystickVirtualButton(joystick, (int)button, value), SDL.GetError());
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            SDL.CloseJoystick(joystick);
            Assert.True(SDL.DetachVirtualJoystick(id), SDL.GetError());
            Marshal.FreeCoTaskMem(name);
            GC.KeepAlive(rumble);
            disposed = true;
        }
    }
}
