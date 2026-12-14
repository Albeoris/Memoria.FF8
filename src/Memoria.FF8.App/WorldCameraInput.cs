using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

/// <summary>Bridges display-rate input to the independent world simulation clock.</summary>
internal sealed class WorldCameraInput
{
    private MouseState? previous;
    private Point? restorePosition;
    private Point anchor;
    private Vector2 motion;
    private float wheel;
    private bool center;
    private bool toggleHeld;
    private bool toggleSent;
    private int toggleTransitions;

    public bool Captured => restorePosition.HasValue;

    public Point? SampleMouse(MouseState mouse, Point windowCenter)
    {
        MouseState? prior = previous;
        previous = mouse;
        if (prior is not MouseState last)
        {
            // Require a fresh press after focus, menus and other input owners.
            return null;
        }
        wheel += unchecked(mouse.ScrollWheelValue - last.ScrollWheelValue) / 120f;
        center |= mouse.MiddleButton == ButtonState.Pressed && last.MiddleButton == ButtonState.Released;
        if (Captured)
        {
            motion += (mouse.Position - anchor).ToVector2();
            if (mouse.RightButton == ButtonState.Released)
            {
                return Release();
            }
        }
        else if (mouse.RightButton == ButtonState.Pressed && last.RightButton == ButtonState.Released)
        {
            restorePosition = mouse.Position;
        }
        else
        {
            return null;
        }
        anchor = windowCenter;
        return mouse.Position == anchor ? null : anchor;
    }

    public void SampleButtons(bool centerPressed, ushort buttons)
    {
        center |= centerPressed;
        // The native mode switch compares adjacent button levels. Keep short taps between callbacks.
        bool held = (buttons & 2) != 0;
        if (held != toggleHeld)
        {
            toggleTransitions++;
            toggleHeld = held;
        }
    }

    public InputFrame Consume(InputFrame input, ref ushort buttons)
    {
        if (toggleTransitions > 0)
        {
            toggleSent = !toggleSent;
            toggleTransitions--;
        }
        buttons = (ushort)((buttons & ~2) | (toggleSent ? 2 : 0));
        InputFrame step = input with { CameraMouseX = motion.X, CameraMouseY = motion.Y, CameraWheel = wheel, CameraCenter = center };
        motion = default;
        wheel = 0;
        center = false;
        return step;
    }

    public Point? Reset()
    {
        previous = null;
        motion = default;
        wheel = 0;
        center = false;
        toggleHeld = false;
        toggleSent = false;
        toggleTransitions = 0;
        return Release();
    }

    private Point? Release()
    {
        Point? target = restorePosition;
        restorePosition = null;
        return target;
    }
}
