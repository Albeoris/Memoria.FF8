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

    private static int LegacySlot(FiberCheckpoint fiber) => fiber.NativeDoorSlot ?? fiber.NativeActorSlot ?? (fiber.NativeDoorDefaultFrame ? 0 : fiber.Priority);

    private static FiberCheckpoint RestoreLegacyWait(long frame, FiberCheckpoint fiber, EventScript script, JsmProgram selected, JsonElement sourceActor)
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
        if (!fiber.Started || fiber.WaitUntil < 0 || remaining >= int.MaxValue)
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
