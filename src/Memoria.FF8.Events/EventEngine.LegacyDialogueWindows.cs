using System.Text.Json;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    private void RestoreLegacyOpenDialogueWindows(Checkpoint saved, JsonElement snapshot)
    {
        if (!snapshot.TryGetProperty("LegacyOpenDialogueWindows", out JsonElement marker))
        {
            return;
        }
        if (marker.ValueKind != JsonValueKind.True)
        {
            throw new InvalidDataException("Invalid legacy open dialogue marker.");
        }
        if (NativeRuntimeProfile is not { IsVerified: true } || program is not { } selected)
        {
            return;
        }

        JsonElement sourceDialogues = snapshot.GetProperty(nameof(Checkpoint.Dialogues));
        for (int index = 0; index < saved.Dialogues.Length; index++)
        {
            DialogueState window = saved.Dialogues[index];
            if (window.NativeWindow is not null || !window.CanConfirm || window.IsNamePrompt || sourceDialogues[index].TryGetProperty(nameof(DialogueState.NativeWindow), out _))
            {
                continue;
            }
            if ((uint)window.Channel >= 8 || (uint)window.Operation >= (uint)selected.Operations.Count || (uint)window.ObjectId >= (uint)saved.Actors.Length || (uint)window.MessageId >= (uint)messages.Count ||
                !selected.Objects[window.ObjectId].Scripts.Any(script => script.Id == window.ScriptId && script.ContainsOperation(window.Operation)))
            {
                throw new InvalidDataException("Legacy open dialogue lost its installed script or message owner.");
            }

            // Legacy captures kept the text and confirmation state without opening or reveal timing.
            saved.Dialogues[index] = window with { NativeWindow = new(1, 4096, 0) };
            saved.Scene.NativeDialogueFocus ??= saved.CurrentDialogueChannel is int channel && (uint)channel < 8 ? (byte)channel : byte.MaxValue;
            Jsm.Opcode opcode = selected.Operations[window.Operation].Opcode;
            if (opcode is Jsm.Opcode.ASK or Jsm.Opcode.AASK)
            {
                RestoreLegacyOpenChoice(saved, snapshot, window, opcode);
            }
        }
    }

    private void RestoreLegacyOpenChoice(Checkpoint saved, JsonElement snapshot, DialogueState window, Jsm.Opcode opcode)
    {
        if (window.FirstChoice is not int first || window.LastChoice is not int last || last < first || window.InitialChoice is not int initial || window.CancelChoice is not int cancel ||
            opcode == Jsm.Opcode.ASK && (window.X != 0 || window.Y != 0))
        {
            throw new InvalidDataException("Legacy open choice lacks its recorded original operands.");
        }
        int[] matching = Enumerable.Range(0, saved.Fibers.Length).Where(index =>
        {
            FiberCheckpoint fiber = saved.Fibers[index];
            return !fiber.Complete && fiber.Started && fiber.ObjectId == window.ObjectId && fiber.ScriptId == window.ScriptId && fiber.WaitReason == WaitReason.Dialogue && fiber.DialogueChannel == window.Channel &&
                (fiber.NativeDialogueConsumer?.Operation ?? fiber.Position - 1) == window.Operation;
        }).ToArray();
        if (matching.Length != 1)
        {
            throw new InvalidDataException("Legacy open choice lacks exactly one waiting script.");
        }
        int ownerIndex = matching[0];
        FiberCheckpoint owner = saved.Fibers[ownerIndex];
        // A missing previous focus uses the native field-entry marker for no focused window.
        if (opcode == Jsm.Opcode.ASK)
        {
            saved.Scene.NativeAskPreviousFocus ??= byte.MaxValue;
        }
        else
        {
            saved.Scene.NativeAaskPreviousFocus ??= byte.MaxValue;
        }
        if (owner.NativeDialogueConsumer is not null)
        {
            return;
        }

        int[] args = opcode == Jsm.Opcode.AASK ? [window.Channel, window.MessageId, first, last, initial, cancel, window.X, window.Y] :
            [window.Channel, window.MessageId, first, last, initial, cancel];
        int[] actorFrames = Enumerable.Range(0, saved.Fibers.Length).Where(index => !saved.Fibers[index].Complete && !saved.Fibers[index].Initialization && saved.Fibers[index].ObjectId == window.ObjectId).OrderBy(index => LegacySlot(saved.Fibers[index])).ToArray();
        if (actorFrames.Length == 0 || actorFrames[^1] != ownerIndex || actorFrames.Count(index => LegacySlot(saved.Fibers[index]) == LegacySlot(owner)) != 1)
        {
            throw new InvalidDataException("Legacy choice is not the selected frame of its original object.");
        }

        NativeScalarValue[] held = args.Reverse().Select(value => NativeScalarValue.Exact(value)).ToArray();
        saved.Fibers[ownerIndex] = owner with
        {
            Position = window.Operation,
            Stack = [.. held, .. owner.Stack],
            StackExpressions = [.. held.Select(value => value.RequireExact().ToString(System.Globalization.CultureInfo.InvariantCulture)), .. owner.StackExpressions],
            NativeDialogueConsumer = new(1, window.Operation, args.Length, window.Channel)
        };
        if (HasNativeOperandRecord(window.ObjectId))
        {
            ActorState actor = saved.Actors[window.ObjectId];
            JsonElement sourceActor = snapshot.GetProperty(nameof(Checkpoint.Actors))[window.ObjectId];
            if (sourceActor.TryGetProperty(nameof(ActorState.NativeOperandMemory), out _))
            {
                NativeActorOperandMemory memory = actor.NativeOperandMemory ?? throw new InvalidDataException("Legacy open choice has an explicit unknown physical operand owner.");
                memory.Validate();
                if (memory.LiveDepth is not int depth)
                {
                    throw new InvalidDataException("Legacy open choice mismatches its retained physical operands.");
                }
                ValidateLegacyOperandSpan(owner, memory, depth, args.Length);
                for (int index = 0; index < args.Length; index++)
                {
                    if (memory.Words[depth + 1 + index] is not { IsExact: true } physical || physical.RequireExact() != args[index])
                    {
                        throw new InvalidDataException("Legacy open choice mismatches its retained physical operands.");
                    }
                }
                foreach (NativeScalarValue operand in held.Reverse())
                {
                    memory = memory.Push(operand);
                }
                actor.NativeOperandMemory = memory;
            }
            else
            {
                RestoreLegacyOperandFrames(saved, sourceActor, snapshot.GetProperty(nameof(Checkpoint.Fibers)), actor, actorFrames, nativeActor: true);
            }
        }
    }
}
