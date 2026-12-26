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
        pending |= down & ~held.Buttons;
        if (input.Confirm)
        {
            pending |= Ff9Session.ConfirmButton;
        }
        if (input.Cancel)
        {
            pending |= Ff9Session.CancelButton;
        }

        // FFIX direction bits are ordered up, right, down, left. On the field,
        // positive world Z points away from the camera.
        down |= z > 0 ? 0x10 : z < 0 ? 0x40 : 0;
        down |= x > 0 ? 0x20 : x < 0 ? 0x80 : 0;
        pending |= input.MenuVertical < 0 ? 0x10 : input.MenuVertical > 0 ? 0x40 : 0;
        pending |= input.MenuHorizontal > 0 ? 0x20 : input.MenuHorizontal < 0 ? 0x80 : 0;
        if (x != 0 || z != 0)
        {
            motion = (x, z);
        }
        held = new FieldInput(down, x, z);
    }

    public FieldInput Take()
    {
        (int x, int z) = motion ?? (held.X, held.Z);
        FieldInput input = new(held.Buttons | pending, x, z);
        motion = null;
        pending = 0;
        return input;
    }

    public void Clear()
    {
        motion = null;
        held = default;
        pending = 0;
    }
}
