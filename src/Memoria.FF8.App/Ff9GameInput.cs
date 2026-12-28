using Memoria.FF9.Runtime;
using InputFrame = Memoria.FF8.Runtime.InputFrame;

namespace Memoria.FF8;

/// <summary>Retain short button edges until a field tick consumes them, independently of display rate.</summary>
internal sealed class Ff9GameInput
{
    private FieldInput held;
    private int pending;
    private (int X, int Z)? motion;

    public void Sample(InputFrame input, ushort buttons)
    {
        int x = (int)MathF.Round(input.Horizontal * 1024);
        int z = (int)MathF.Round(-input.Vertical * 1024);
        // The shared profile stores L2, R2, L1 and R1 in its low nibble.
        // FFIX consumes them in the same order in the next byte.
        int down = (buttons & 0x0F) << 8;
        if ((buttons & 0x100) != 0)
        {
            down |= Ff9Session.SelectButton;
        }
        if ((buttons & 0x40) != 0)
        {
            down |= Ff9Session.ConfirmButton;
        }
        if ((buttons & 0x10) != 0)
        {
            down |= Ff9Session.CancelButton;
        }
        if ((buttons & 0x20) != 0)
        {
            down |= Ff9Session.MenuButton;
        }
        if ((buttons & 0x80) != 0)
        {
            down |= Ff9Session.SpecialButton;
        }
        if (input.Confirm)
        {
            pending |= Ff9Session.ConfirmButton;
        }
        if (input.Cancel)
        {
            pending |= Ff9Session.CancelButton;
        }

        // Keep script and menu direction buttons in up, right, down, left order.
        down |= z > 0 ? 0x10 : z < 0 ? 0x40 : 0;
        down |= x > 0 ? 0x20 : x < 0 ? 0x80 : 0;
        pending |= down & ~held.Buttons;
        pending |= input.MenuVertical < 0 ? 0x10 : input.MenuVertical > 0 ? 0x40 : 0;
        pending |= input.MenuHorizontal > 0 ? 0x20 : input.MenuHorizontal < 0 ? 0x80 : 0;
        if (x != 0 || z != 0)
        {
            motion = (x, z);
        }
        held = new FieldInput(down, x, z);
    }

    public FieldInput Take(FieldState? field = null)
    {
        (int x, int z) = motion ?? (held.X, held.Z);
        if (field != null && (x != 0 || z != 0))
        {
            // Desktop keys and gamepads use the second TWIST byte. Only the
            // walk vector rotates. Scripts still poll the original buttons.
            float angle = (field.AnalogTwist + 1) * (MathF.Tau / 256);
            (float sin, float cos) = MathF.SinCos(angle);
            (x, z) = ((int)MathF.Round(x * cos + z * sin), (int)MathF.Round(z * cos - x * sin));
        }
        FieldInput input = new(held.Buttons | pending, x, z);
        motion = null;
        pending = 0;
        return input;
    }

    public FieldInput TakeBattle()
    {
        return Take() with { BattleMenu = true };
    }

    public void Clear()
    {
        motion = null;
        held = default;
        pending = 0;
    }
}
