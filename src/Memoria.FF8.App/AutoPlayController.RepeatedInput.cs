using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    internal bool TryDriveNativeRepeatedPress(ScriptedInputMetadata input, bool allowControlled)
    {
        GameWorld world = getWorld();
        int field = session.State.FieldId;
        if (input.Queries is not [var query] || input.Masks is not [int mask] || !HasScriptedInputOwner(world, field, allowControlled) || world.CurrentDialogue is { CanConfirm: true } || world.Events.ReadNativeRepeatedPressLoop(query) is not { } first)
        {
            return false;
        }

        NativeRepeatedPressLoop current = first;
        try
        {
            for (int callback = first.Ticks; callback <= first.Limit && HasScriptedInputOwner(world, field, allowControlled) && world.CurrentDialogue is not { CanConfirm: true }; callback++)
            {
                int held = session.State.FieldButtonInput?.RawHeld ?? 0;
                Apply(new(PlayerActionKind.FieldButtons, (held & mask) == 0 ? mask : 0));
                AdvanceInputFrame(world);
                if (world.Events.ReadNativeRepeatedPressLoop(query) is not { } next || next.Fiber != first.Fiber)
                {
                    break;
                }
                if (next.Presses > current.Presses)
                {
                    run.LastProgressStep = run.Steps;
                    ResetIdleDeadline();
                }
                current = next;
            }
        }
        finally
        {
            if (session.State.FieldButtonInput is { } sampler)
            {
                session.SetFieldButtonInput(sampler with { PhysicalHeld = 0 });
            }
        }
        run.SettleFrames = 0;
        run.SceneFrames = 0;
        return true;
    }
}
