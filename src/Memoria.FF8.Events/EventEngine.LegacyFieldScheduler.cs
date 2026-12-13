using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    private const string LegacyFieldScheduler = "LegacyFieldScheduler";

    private static Checkpoint DecodeFieldCheckpoint(JsonElement snapshot)
    {
        if (!snapshot.TryGetProperty(LegacyFieldScheduler, out JsonElement marker))
        {
            return snapshot.Deserialize<Checkpoint>(CheckpointOptions) ?? throw new InvalidDataException("Empty event checkpoint.");
        }
        if (marker.ValueKind != JsonValueKind.True)
        {
            throw new InvalidDataException("Invalid legacy field scheduler marker.");
        }
        JsonObject decoded = JsonObject.Create(snapshot)!;
        foreach (JsonObject actor in decoded[nameof(Checkpoint.Actors)]!.AsArray().Select(node => node!.AsObject()))
        {
            actor.TryAdd(nameof(ActorState.NativeSavedCollisionDisabled16), null);
            actor.TryAdd(nameof(ActorState.NativeActorWord398), null);
            actor.TryAdd(nameof(ActorState.NativeDoorScheduler), null);
            actor.TryAdd(nameof(ActorState.NativeMovementGroundContact600), null);
            actor.TryAdd(nameof(ActorState.NativePartyFlags), null);
        }
        foreach (JsonObject fiber in decoded[nameof(Checkpoint.Fibers)]!.AsArray().Select(node => node!.AsObject()))
        {
            fiber.TryAdd(nameof(FiberCheckpoint.NativeResultFrameEntered), false);
            fiber.TryAdd(nameof(FiberCheckpoint.NativeDoorDefaultFrame), false);
        }
        return decoded.Deserialize<Checkpoint>(CheckpointOptions) ?? throw new InvalidDataException("Empty legacy event checkpoint.");
    }

    private void RestoreLegacyFieldScheduler(Checkpoint saved, JsonElement snapshot)
    {
        if (!snapshot.TryGetProperty(LegacyFieldScheduler, out _) || NativeRuntimeProfile is not { IsVerified: true } || program is not { } selected || saved.Scene.NativeFieldInitialization?.IsFrom(NativeRuntimeProfile, saved.FieldId, saved.ProgramHash) != true)
        {
            return;
        }
        JsonElement sourceFibers = snapshot.GetProperty(nameof(Checkpoint.Fibers));
        JsonElement sourceActors = snapshot.GetProperty(nameof(Checkpoint.Actors));
        var fibersByObject = Enumerable.Range(0, saved.Fibers.Length).ToLookup(index => saved.Fibers[index].ObjectId);
        foreach (int i in Enumerable.Range(0, saved.Fibers.Length))
        {
            FiberCheckpoint fiber = saved.Fibers[i];
            JsonElement sourceFiber = sourceFibers[i];
            EventScript script = ReadSavedFiberScript(fiber, saved.Scene);
            EventObject owner = selected.Objects[fiber.ObjectId];
            bool entered = fiber.Started && fiber.Position != script.Start;
            bool defaultFrame = !fiber.Initialization && saved.DefaultsStarted && fiber.Priority == 7 && fiber.NativeActorSlot is null && fiber.NativeDoorSlot is null && owner.Scripts.Count > 1 && owner.Scripts[1].Id == script.Id && entered;
            if (!sourceFiber.TryGetProperty(nameof(FiberCheckpoint.NativeDoorDefaultFrame), out _))
            {
                fiber = fiber with { NativeDoorDefaultFrame = defaultFrame };
            }
            if (!sourceFiber.TryGetProperty(nameof(FiberCheckpoint.NativeResultFrameEntered), out _))
            {
                fiber = fiber with { NativeResultFrameEntered = entered && !fiber.NativeDoorDefaultFrame };
            }
            saved.Fibers[i] = RestoreLegacyWait(saved.Frame, fiber, script, selected, sourceActors[fiber.ObjectId]);
        }
        foreach (int id in selected.NativeObjects.Take(selected.NativeActorCount))
        {
            ActorState actor = saved.Actors[id];
            JsonElement sourceActor = sourceActors[id];
            if (!sourceActor.TryGetProperty(nameof(ActorState.NativeSavedCollisionDisabled16), out _))
            {
                // The old visibility commands changed Visible only. The recorded collision byte still owns this bit.
                actor.NativeSavedCollisionDisabled16 = !actor.CollisionEnabled;
            }
            if (!sourceActor.TryGetProperty(nameof(ActorState.NativeActorWord398), out _))
            {
                actor.NativeActorWord398 = 0;
            }
            if (!sourceActor.TryGetProperty(nameof(ActorState.NativeMovementGroundContact600), out _))
            {
                if (actor.NativeLadder is { Active: true } || actor.NativeLadderMode3 is { Active: true } || saved.PartyJoin is not null)
                {
                    throw new InvalidDataException("Legacy actor ground contact has an unfinished ladder or party position owner.");
                }
                actor.NativeMovementGroundContact600 = saved.DefaultsStarted && saved.Scene.NativeActorObjectIds.Contains(id) ? (byte)1 : (byte)0;
            }
            if (!sourceActor.TryGetProperty(nameof(ActorState.NativePartyFlags), out _))
            {
                int nativeId = saved.Scene.NativeActorObjectIds.IndexOf(id);
                bool attached = nativeId >= 0 && saved.Scene.FieldPartyNativeActorIds.Contains((byte)nativeId);
                bool detached = actor.NativeFollowOff is not null && !attached;
                actor.NativePartyFlags = new(attached && saved.UserControlEnabled, detached);
            }
        }
        foreach (EventObject owner in selected.Objects)
        {
            int[] current = fibersByObject[owner.Index].Where(index => !saved.Fibers[index].Complete && !saved.Fibers[index].Initialization).OrderBy(index => LegacySlot(saved.Fibers[index])).ToArray();
            ActorState actor = saved.Actors[owner.Index];
            if (owner.IsDoor && saved.Scene.NativeDoorDriverVersion == 2 && !sourceActors[owner.Index].TryGetProperty(nameof(ActorState.NativeDoorScheduler), out _))
            {
                FiberCheckpoint initial = saved.Fibers[fibersByObject[owner.Index].Single(index => saved.Fibers[index].Initialization && saved.Fibers[index].Complete)];
                FiberCheckpoint root = saved.Fibers[current.Single(index => saved.Fibers[index].NativeDoorDefaultFrame)];
                FiberCheckpoint top = saved.Fibers[current[^1]];
                actor.NativeDoorScheduler = new(1, checked((byte)LegacySlot(top)), top.Sequence, root.Sequence, initial.Sequence, null);
            }
            bool nativeActor = selected.NativeObjects.Take(selected.NativeActorCount).Contains(owner.Index);
            bool nativeContext = owner.IsDoor || saved.Scene.NativeActorLayoutVersion == 1 && selected.NativeObjects.Contains(owner.Index) && (saved.Scene.NativeActorObjectIds.Contains(owner.Index) || owner.IsArea || owner.BackgroundModuleIndex is not null);
            if (nativeContext)
            {
                RestoreLegacyOperandFrames(saved, sourceActors[owner.Index], sourceFibers, actor, current, nativeActor);
            }
        }
    }

    private void RestoreLegacyFieldConsumers(Checkpoint saved, JsonElement snapshot, NativeEventMemory sourceEventMemory)
    {
        if (!snapshot.TryGetProperty("LegacyFieldConsumers", out JsonElement marker))
        {
            return;
        }
        if (marker.ValueKind != JsonValueKind.True || saved.NativeDialogueMaskVersion is not null)
        {
            throw new InvalidDataException("Invalid legacy field consumer marker.");
        }
        if (NativeRuntimeProfile is not { IsVerified: true } || program is not { } selected || saved.Scene.NativeFieldInitialization?.IsFrom(NativeRuntimeProfile, saved.FieldId, saved.ProgramHash) != true)
        {
            return;
        }
        for (int i = 0; i < saved.Fibers.Length; i++)
        {
            FiberCheckpoint fiber = saved.Fibers[i];
            if (fiber.Complete || !fiber.Started || fiber.WaitReason is not (WaitReason.Frames or WaitReason.Dialogue))
            {
                continue;
            }
            int operation = fiber.Position - 1;
            EventScript script = ReadSavedFiberScript(fiber, saved.Scene);
            if (!script.ContainsOperation(operation))
            {
                continue;
            }
            Jsm.Opcode opcode = selected.Operations[operation].Opcode;
            bool wait = opcode == Jsm.Opcode.WAIT && fiber.WaitReason == WaitReason.Frames;
            bool message = opcode is Jsm.Opcode.MESW or Jsm.Opcode.AMESW && fiber.WaitReason == WaitReason.Dialogue && fiber.NativeDialogueConsumer is null && (uint)fiber.DialogueChannel < 8;
            bool hasNativeOperandRecord = HasNativeOperandRecord(fiber.ObjectId);
            if (wait && !hasNativeOperandRecord && script.Start != operation && script.ContainsOperation(operation - 1) &&
                selected.Operations[operation - 1] is { Opcode: Jsm.Opcode.PSHN_L, Parameter: > 0 } countLiteral &&
                !script.ReachableOperations.Any(index => selected.Operations[index] is { Opcode: Jsm.Opcode.JMP or Jsm.Opcode.JPF } branch && JsmProgram.JumpTarget(index, branch.Parameter) == operation))
            {
                // Script objects outside the native actor table retain only the logical operand frame.
                saved.Fibers[i] = RestoreLegacyWait(saved.Frame, fiber, script, selected, snapshot.GetProperty(nameof(Checkpoint.Actors))[fiber.ObjectId], countLiteral.Parameter - 1);
                continue;
            }
            if (!wait && !message || !hasNativeOperandRecord || saved.Actors[fiber.ObjectId].NativeOperandMemory is not { LiveDepth: int depth } memory || saved.Fibers.Any(other => !other.Complete && other.ObjectId == fiber.ObjectId && other.Sequence != fiber.Sequence && LegacySlot(other) >= LegacySlot(fiber)))
            {
                continue;
            }
            memory.Validate();
            int count = wait ? 1 : NativeBlockingDialogueOperandCount(opcode);
            ValidateLegacyOperandSpan(fiber, memory, depth, count);
            NativeScalarValue?[] operands = memory.Words.AsSpan(depth + 1, count).ToArray();
            if (operands.Any(value => value?.IsExact != true))
            {
                throw new InvalidDataException("Legacy field consumer has no exact physical operand span in its selected actor.");
            }
            if (wait)
            {
                // The old successor became eligible on the deadline itself.
                long remaining = fiber.WaitUntil > saved.Frame ? fiber.WaitUntil - saved.Frame - 1 : 0;
                if (fiber.WaitUntil < 0 || remaining >= int.MaxValue || remaining > operands[0]!.RequireExact())
                {
                    throw new InvalidDataException("Legacy WAIT deadline differs from its retained original count.");
                }
                if (remaining == 0)
                {
                    saved.Fibers[i] = fiber with { WaitReason = WaitReason.None, WaitUntil = 0 };
                    continue;
                }
                operands[0] = NativeScalarValue.Exact((int)remaining);
                fiber = fiber with { WaitReason = WaitReason.None, WaitUntil = 0 };
            }
            else
            {
                NativeDialogueConsumer consumer = RestoreLegacyMessage(saved, sourceEventMemory, fiber, operation, opcode, operands);
                fiber = fiber with { NativeDialogueConsumer = consumer };
            }
            foreach (NativeScalarValue? operand in operands)
            {
                memory = memory.Push(operand!);
            }
            saved.Actors[fiber.ObjectId].NativeOperandMemory = memory;
            NativeScalarValue[] held = operands.Reverse().Select(value => value!).ToArray();
            string[] expressions = wait ? ["WAIT countdown"] : held.Select(value => value.RequireExact().ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            saved.Fibers[i] = fiber with { Position = operation, Stack = [.. held, .. fiber.Stack], StackExpressions = [.. expressions, .. fiber.StackExpressions] };
        }
    }

    private NativeDialogueConsumer RestoreLegacyMessage(Checkpoint saved, NativeEventMemory sourceEventMemory, FiberCheckpoint fiber, int operation, Jsm.Opcode opcode, NativeScalarValue?[] operands)
    {
        int channel = fiber.DialogueChannel;
        int messageId = operands[1]!.RequireExact();
        if (operands[0]!.RequireExact() != channel || (uint)messageId >= (uint)messages.Count)
        {
            throw new InvalidDataException("Legacy message operands differ from its saved channel or field message table.");
        }
        DialogueState[] owners = saved.Dialogues.Where(dialogue => dialogue.Channel == channel).ToArray();
        if (sourceEventMemory.Cells.Any(pair => pair.Key <= 211 && pair.Key + pair.Value.Width > 211))
        {
            NativeScalarValue mask = sourceEventMemory.Read(211, 1);
            if (!mask.IsExact || ((mask.RequireExact() & (1 << channel)) != 0) != (owners.Length != 0))
            {
                throw new InvalidDataException("Legacy message window contradicts its saved occupied-channel mask.");
            }
        }
        if (owners.Length == 0)
        {
            return new(1, operation, operands.Length, channel, ConfirmationReceived: true, Closing: true);
        }
        DialogueState owner = owners[0];
        int x = opcode == Jsm.Opcode.AMESW ? operands[2]!.RequireExact() : 0;
        int y = opcode == Jsm.Opcode.AMESW ? operands[3]!.RequireExact() : 0;
        if (owners.Length != 1 || owner.ObjectId != fiber.ObjectId || owner.ScriptId != fiber.ScriptId || owner.Operation != operation || owner.MessageId != messageId || owner.X != x || owner.Y != y || owner.IsNamePrompt || owner.FirstChoice is not null || owner.LastChoice is not null || owner.InitialChoice is not null || owner.CancelChoice is not null || owner.NativeWindow is not { } window || owner.CanConfirm != (window.Delta >= 0))
        {
            throw new InvalidDataException("Legacy message does not match its saved ordinary window or confirmation phase.");
        }
        bool closing = window.Delta < 0;
        return new(1, operation, operands.Length, channel, ConfirmationReceived: closing, Closing: closing);
    }

    private static int LegacySlot(FiberCheckpoint fiber) => fiber.NativeDoorSlot ?? fiber.NativeActorSlot ?? (fiber.NativeDoorDefaultFrame ? 0 : fiber.Priority);

    private static FiberCheckpoint RestoreLegacyWait(long frame, FiberCheckpoint fiber, EventScript script, JsmProgram selected, JsonElement sourceActor, int? maximumRemaining = null)
    {
        int operation = fiber.Position - 1;
        if (fiber.Complete || fiber.WaitReason != WaitReason.Frames || !script.ContainsOperation(operation) || selected.Operations[operation].Opcode != Jsm.Opcode.WAIT)
        {
            return fiber;
        }
        // The old WAIT popped the evaluated DWORD and retained an elapsed deadline.
        // Its successor was eligible on the deadline itself. Retain the remaining
        // delay, then let the native scheduler count only selected callbacks.
        long remaining = fiber.WaitUntil > frame ? fiber.WaitUntil - frame - 1 : 0;
        if (!fiber.Started || fiber.WaitUntil < 0 || remaining >= int.MaxValue || maximumRemaining is int maximum && remaining > maximum)
        {
            throw new InvalidDataException("Legacy WAIT has an invalid elapsed deadline or no issued instruction.");
        }
        if (remaining == 0)
        {
            return fiber with { WaitReason = WaitReason.None, WaitUntil = 0 };
        }
        if (selected.NativeObjects.Take(selected.NativeActorCount).Contains(fiber.ObjectId) && sourceActor.TryGetProperty(nameof(ActorState.NativeOperandMemory), out _))
        {
            throw new InvalidDataException("Legacy WAIT cannot insert its consumed operand into an already recorded physical stack.");
        }
        return fiber with { Position = operation, WaitReason = WaitReason.None, WaitUntil = 0, Stack = [NativeScalarValue.Exact((int)remaining), .. fiber.Stack], StackExpressions = ["WAIT countdown", .. fiber.StackExpressions] };
    }

    private static void ValidateLegacyOperandSpan(FiberCheckpoint fiber, NativeActorOperandMemory memory, int depth, int count)
    {
        // The old pop lowered the live depth without clearing the physical DWORDs.
        if (depth < fiber.Stack.Length - 1 || depth + count >= memory.Words.Length)
        {
            throw new InvalidDataException("Legacy field consumer has no physical operand span in its selected actor.");
        }
        for (int stackIndex = 0; stackIndex < fiber.Stack.Length; stackIndex++)
        {
            if (fiber.Stack[stackIndex] is not { IsExact: true } logical || memory.Words[depth - stackIndex] is not { IsExact: true } physical || logical.RequireExact() != physical.RequireExact())
            {
                throw new InvalidDataException("Legacy field consumer does not match the selected actor's physical stack.");
            }
        }
    }

    private static void RestoreLegacyOperandFrames(Checkpoint saved, JsonElement sourceActor, JsonElement sourceFibers, ActorState actor, int[] current, bool nativeActor)
    {
        bool fillPhysical = nativeActor && !sourceActor.TryGetProperty(nameof(ActorState.NativeOperandMemory), out _);
        NativeActorOperandMemory memory = NativeActorOperandMemory.Unknown();
        FiberCheckpoint? lower = null;
        foreach (int index in current)
        {
            FiberCheckpoint fiber = saved.Fibers[index];
            if (!fiber.NativeDoorDefaultFrame && !fiber.NativeResultFrameEntered)
            {
                continue;
            }
            if (fiber.NativeResultFrameEntered && !sourceFibers[index].TryGetProperty(nameof(FiberCheckpoint.NativeDoorSavedResults), out _))
            {
                if (lower is null)
                {
                    throw new InvalidDataException("Legacy requested frame has no saved lower result-bank owner.");
                }
                fiber = fiber with { NativeDoorSavedResults = Enumerable.Range(0, 8).Select(register => lower.Results.GetValueOrDefault(register) ?? NativeScalarValue.Exact(0)).ToArray() };
                saved.Fibers[index] = fiber;
            }
            if (fillPhysical)
            {
                memory = PushLegacyFrame(memory, fiber);
            }
            lower = fiber;
        }
        if (fillPhysical)
        {
            actor.NativeOperandMemory = memory with { LiveDepth = memory.LiveDepth ?? -1 };
        }
    }

    private static NativeActorOperandMemory PushLegacyFrame(NativeActorOperandMemory memory, FiberCheckpoint fiber)
    {
        memory = memory with { LiveDepth = memory.LiveDepth ?? -1 };
        foreach (NativeScalarValue value in (fiber.NativeDoorSavedResults ?? []).Concat(fiber.Stack.Reverse()))
        {
            memory = memory.Push(value);
        }
        memory.SavedDepths[LegacySlot(fiber)] = unchecked((byte)memory.LiveDepth!.Value);
        return memory;
    }
}
