using System.Text.Json.Serialization;

namespace Memoria.FF8;

public sealed partial class ControlsProfile
{
    private sealed record DuelBinding([property: JsonRequired] ControlDevice Device, [property: JsonRequired] ControlAction Button, [property: JsonRequired] ControlAction Source);
    private readonly DuelBinding[] duelBindings;

    internal bool HasDuelOverrides => duelBindings.Length != 0;

    internal static IReadOnlyList<ControlAction> DuelButtons { get; } =
    [
        ControlAction.Confirm, ControlAction.Cancel, ControlAction.Menu, ControlAction.Card,
        ControlAction.CameraLeft, ControlAction.CameraRight, ControlAction.RotateLeft, ControlAction.RotateRight,
        ControlAction.MoveUp, ControlAction.MoveDown, ControlAction.MoveLeft, ControlAction.MoveRight
    ];

    // Store links to actions so a later key or gamepad rebind also changes the linked Duel input.
    internal ControlAction DuelSource(ControlAction button, ControlDevice device)
    {
        foreach (DuelBinding binding in duelBindings)
        {
            if (binding.Device == device && binding.Button == button)
            {
                return binding.Source;
            }
        }
        return button;
    }

    internal (ControlAction Action, ControlDevice Device) DuelPromptSource(ControlAction button, ControlDevice device)
    {
        ControlAction source = DuelSource(button, device);
        if (device == ControlDevice.Controller && GetBindings(source, device).Count == 0)
        {
            return (DuelSource(button, ControlDevice.Keyboard), ControlDevice.Keyboard);
        }
        return (source, device);
    }

    internal ControlAction DuelButton(ControlAction source, ControlDevice device)
    {
        foreach (DuelBinding binding in duelBindings)
        {
            if (binding.Device == device && binding.Source == source)
            {
                return binding.Button;
            }
        }
        return source;
    }

    internal ControlsProfile SwapDuelButtons(ControlDevice device, ControlAction first, ControlAction second)
    {
        if (!Enum.IsDefined(device) || !DuelButtons.Contains(first) || !DuelButtons.Contains(second))
        {
            throw new ArgumentException("Duel requires two input actions on the selected device.");
        }
        var changed = new List<DuelBinding>(OtherDuelBindings(device));
        foreach (ControlAction button in DuelButtons)
        {
            ControlAction source = DuelSource(button == first ? second : button == second ? first : button, device);
            if (source != button)
            {
                changed.Add(new(device, button, source));
            }
        }
        return new(bindings, Controller, WorldCamera, changed.ToArray());
    }

    internal ControlsProfile ResetDuelButtons(ControlDevice device) => new(bindings, Controller, WorldCamera, OtherDuelBindings(device));

    private DuelBinding[] OtherDuelBindings(ControlDevice device) => duelBindings.Where(binding => binding.Device != device).ToArray();

    private void ValidateDuelBindings()
    {
        if (duelBindings.Length > 2 * DuelButtons.Count || duelBindings.Any(binding => binding is null || !Enum.IsDefined(binding.Device) ||
            !DuelButtons.Contains(binding.Button) || !DuelButtons.Contains(binding.Source)) ||
            duelBindings.DistinctBy(binding => (binding.Device, binding.Button)).Count() != duelBindings.Length ||
            Enum.GetValues<ControlDevice>().Any(device => DuelButtons.Select(button => DuelSource(button, device)).Distinct().Count() != DuelButtons.Count))
        {
            throw new InvalidDataException("Duel controls must assign each action once on each device.");
        }
    }
}
