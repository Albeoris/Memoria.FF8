using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SDL3;

namespace Memoria.FF8;

internal sealed class ControllerDevice : IDisposable
{
    private const float TriggerButtonThreshold = 30f / 255f;
    private const int RetryIntervalMilliseconds = 5000;
    internal const uint VibrationDurationMilliseconds = 250;

    private static readonly (SDL.GamepadButton Source, Buttons Target)[] ButtonMap =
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

    private readonly Func<bool> initializeGamepad;
    private readonly Func<long> milliseconds;
    private long retryAt;
    private bool initialized;
    private nint gamepad;
    private nint unmappedRumbleJoystick;
    private uint[] unmappedCandidatesWithoutRumble = [];
    private uint instanceId;
    private bool disposed;

    public ControllerDevice()
        : this(() => SDL.InitSubSystem(SDL.InitFlags.Gamepad), () => Environment.TickCount64)
    {
    }

    internal ControllerDevice(Func<bool> initializeGamepad, Func<long> milliseconds)
    {
        this.initializeGamepad = initializeGamepad;
        this.milliseconds = milliseconds;
        // SDL has no window in this host. The game window gates polling and vibration.
        SDL.SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
        TryInitialize();
    }

    private bool TryInitialize()
    {
        if (!initializeGamepad())
        {
            if (retryAt == 0)
            {
                Console.Error.WriteLine($"SDL gamepad input unavailable, continuing with keyboard and mouse and retrying: {SDL.GetError()}");
            }
            retryAt = milliseconds() + RetryIntervalMilliseconds;
            return false;
        }

        initialized = true;
        // There is no SDL event loop: update state explicitly without building an unused event queue.
        SDL.SetGamepadEventsEnabled(false);
        SDL.SetJoystickEventsEnabled(false);
        if (retryAt != 0)
        {
            Console.Error.WriteLine("SDL gamepad input restored.");
        }
        return true;
    }

    public ControllerPresentation Presentation { get; private set; } = ControllerPresentation.Generic;

    public int Generation { get; private set; }

    public GamePadState Read()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        // Retry on the input thread only while the host is polling physical input.
        if (!initialized && (milliseconds() < retryAt || !TryInitialize()))
        {
            return default;
        }

        SDL.UpdateGamepads();
        uint previousId = instanceId;
        if (gamepad != 0 && !SDL.GamepadConnected(gamepad))
        {
            CloseSelectedDevice();
        }

        if (unmappedRumbleJoystick != 0 && !SDL.JoystickConnected(unmappedRumbleJoystick))
        {
            CloseUnmappedRumbleJoystick();
        }

        if (gamepad == 0)
        {
            uint[] candidates = SDL.GetGamepads(out _) ?? throw new InvalidOperationException($"Cannot enumerate SDL gamepads: {SDL.GetError()}");
            foreach (uint candidateId in candidates)
            {
                nint candidate = SDL.OpenGamepad(candidateId);
                if (candidate == 0)
                {
                    continue;
                }

                CloseUnmappedRumbleJoystick();
                gamepad = candidate;
                instanceId = candidateId;
                break;
            }
        }

        if (previousId != instanceId)
        {
            Generation++;
        }

        if (gamepad == 0)
        {
            return default;
        }

        Presentation = Classify(SDL.GetGamepadType(gamepad));
        Buttons buttons = 0;
        foreach ((SDL.GamepadButton source, Buttons target) in ButtonMap)
        {
            if (SDL.GetGamepadButton(gamepad, source))
            {
                buttons |= target;
            }
        }

        Vector2 left = new(Normalize(SDL.GetGamepadAxis(gamepad, SDL.GamepadAxis.LeftX)), -Normalize(SDL.GetGamepadAxis(gamepad, SDL.GamepadAxis.LeftY)));
        Vector2 right = new(Normalize(SDL.GetGamepadAxis(gamepad, SDL.GamepadAxis.RightX)), -Normalize(SDL.GetGamepadAxis(gamepad, SDL.GamepadAxis.RightY)));
        float leftTrigger = Math.Max(0f, SDL.GetGamepadAxis(gamepad, SDL.GamepadAxis.LeftTrigger) / (float)short.MaxValue);
        float rightTrigger = Math.Max(0f, SDL.GetGamepadAxis(gamepad, SDL.GamepadAxis.RightTrigger) / (float)short.MaxValue);
        // GamePadState preserves the supplied button mask; analog triggers need explicit button flags.
        if (leftTrigger >= TriggerButtonThreshold)
        {
            buttons |= Buttons.LeftTrigger;
        }

        if (rightTrigger >= TriggerButtonThreshold)
        {
            buttons |= Buttons.RightTrigger;
        }

        return new GamePadState(left, right, leftTrigger, rightTrigger, buttons);
    }

    public bool SetVibration(ushort low, ushort high)
    {
        if (disposed || !initialized)
        {
            return false;
        }

        bool silent = low == 0 && high == 0;
        // SDL renews the timeout for equal strengths and services it in UpdateGamepads.
        uint duration = silent ? 0 : VibrationDurationMilliseconds;
        if (gamepad != 0)
        {
            return (silent || SDL.GamepadConnected(gamepad)) && SDL.RumbleGamepad(gamepad, low, high, duration);
        }

        if (!silent && unmappedRumbleJoystick == 0)
        {
            OpenUnmappedRumbleJoystick();
        }

        // The binding declares signed shorts for SDL_RumbleJoystick's Uint16 amplitudes.
        return unmappedRumbleJoystick != 0 && (silent || SDL.JoystickConnected(unmappedRumbleJoystick))
            && SDL.RumbleJoystick(unmappedRumbleJoystick, unchecked((short)low), unchecked((short)high), (int)duration);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        if (initialized)
        {
            CloseSelectedDevice();
            CloseUnmappedRumbleJoystick();
            SDL.QuitSubSystem(SDL.InitFlags.Gamepad);
        }
        disposed = true;
    }

    private void CloseSelectedDevice()
    {
        if (gamepad == 0)
        {
            return;
        }

        SDL.RumbleGamepad(gamepad, 0, 0, 0);
        SDL.CloseGamepad(gamepad);
        gamepad = 0;
        instanceId = 0;
        Presentation = ControllerPresentation.Generic;
    }

    private void OpenUnmappedRumbleJoystick()
    {
        uint[]? candidates = SDL.GetJoysticks(out _);
        if (candidates is null || candidates.AsSpan().SequenceEqual(unmappedCandidatesWithoutRumble))
        {
            return;
        }

        foreach (uint id in candidates)
        {
            if (SDL.IsGamepad(id) || SDL.GetJoystickTypeForID(id) is not (SDL.JoystickType.Gamepad or SDL.JoystickType.Unknown))
            {
                continue;
            }

            nint joystick = SDL.OpenJoystick(id);
            if (joystick == 0)
            {
                continue;
            }

            if (SDL.GetBooleanProperty(SDL.GetJoystickProperties(joystick), SDL.Props.JoystickCapRumbleBoolean, false))
            {
                unmappedRumbleJoystick = joystick;
                unmappedCandidatesWithoutRumble = [];
                return;
            }

            SDL.CloseJoystick(joystick);
        }

        // Avoid reopening the same unsupported devices each time an envelope is sampled.
        unmappedCandidatesWithoutRumble = candidates;
    }

    private void CloseUnmappedRumbleJoystick()
    {
        if (unmappedRumbleJoystick == 0)
        {
            return;
        }

        SDL.RumbleJoystick(unmappedRumbleJoystick, 0, 0, 0);
        SDL.CloseJoystick(unmappedRumbleJoystick);
        unmappedRumbleJoystick = 0;
    }

    private static float Normalize(short value) => value < 0 ? value / 32768f : value / 32767f;

    private static ControllerPresentation Classify(SDL.GamepadType type) => type switch
    {
        SDL.GamepadType.Xbox360 or SDL.GamepadType.XboxOne => ControllerPresentation.Xbox,
        SDL.GamepadType.PS3 or SDL.GamepadType.PS4 or SDL.GamepadType.PS5 => ControllerPresentation.PlayStation,
        SDL.GamepadType.NintendoSwitchPro or SDL.GamepadType.NintendoSwitchJoyconLeft or SDL.GamepadType.NintendoSwitchJoyconRight or SDL.GamepadType.NintendoSwitchJoyconPair => ControllerPresentation.Nintendo,
        _ => ControllerPresentation.Generic
    };
}
