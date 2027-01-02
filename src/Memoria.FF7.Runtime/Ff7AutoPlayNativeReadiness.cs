using System.Text.Json;
using Memoria.FF7.Events;

namespace Memoria.FF7.Runtime;

/// <summary>Bounds neutral continuation of already admitted native work when no physical frontier is currently available.</summary>
internal sealed class Ff7AutoPlayNativeReadiness
{
    internal bool ShouldWaitForAutonomousFadeCompletion(long generation, string navigationKey, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script, Func<int, int, FieldScriptAnalysis> analyze)
    {
        if (process.FadeState is not { } fade || !fade.Completed && !(fade.Type is 1 or 2 or 5 or 6 or 7 or 8 or 9 or 10 && fade.Speed > 0))
        {
            return false;
        }
        HashSet<int> work = [];
        foreach (FieldHostRequest request in vm.PendingRequests ?? [])
        {
            if (request.Command is not FieldFadeCommand { Wait: true } || (uint)request.Entity >= vm.Entities.Length)
            {
                continue;
            }
            FieldEntitySnapshot owner = vm.Entities[request.Entity];
            if (!HasAdmittedContinuation(owner, script) || owner.Priority != request.Priority || owner.ProgramCounter != request.ProgramCounter || script[owner.ProgramCounter] != 0x6C)
            {
                continue;
            }
            if (IsAutonomousSynchronousContinuation(analyze(request.Entity, owner.ProgramCounter), vm.Entities.Length, script, request.Entity, owner.ProgramCounter))
            {
                work.Add(request.Entity);
            }
        }
        return work.Count != 0 && ObserveWork(generation, $"{navigationKey}:autonomous-fade", vm, process, work, includeCamera: true);
    }

    internal bool ShouldWaitForDialogueClose(long generation, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script)
    {
        foreach (FieldHostRequest request in vm.PendingRequests ?? [])
        {
            if (ReadOwnedDialogue(vm, process, request) is not { } dialogue)
            {
                continue;
            }

            // A standing display can coexist with unrelated workers. A running WAIT
            // followed by WCLSW or WCLSE for this window proves a timed release.
            for (int entity = 0; entity < vm.Entities.Length; entity++)
            {
                FieldEntitySnapshot worker = vm.Entities[entity];
                int pc = worker.ProgramCounter;
                if (IsCountingDown(worker, script) && script[(pc + 3)..] is [0x2E or 0x54, var window, ..] && window == dialogue.Window)
                {
                    return ObserveWork(generation, $"dialogue:{request.Id}:{entity}:{pc}", vm, process, [entity]);
                }
            }
        }
        return false;
    }

    internal static bool HasAdvancingDialoguePresentation(FieldVmSnapshot vm, Ff7FieldProcess process)
    {
        foreach (FieldHostRequest request in vm.PendingRequests ?? [])
        {
            if (ReadOwnedDialogue(vm, process, request) is not { Presentation: { } presentation } dialogue)
            {
                continue;
            }
            bool confirmedInput = dialogue.AwaitingInput && presentation.ConfirmPending && (presentation.NativeState is 4 or 6 or 13 or 14) && process.Windows.Any(window => window.Id == dialogue.Window && (window.Flags & 1) == 0);
            if (confirmedInput || !dialogue.AwaitingInput && (presentation.NativeState is 0 or 1 or 2 or 5 or 7 or 8 || presentation.NativeState == 3 && dialogue.WaitTicks > 0))
            {
                return true;
            }
        }
        return false;
    }

    private static Ff7Dialogue? ReadOwnedDialogue(FieldVmSnapshot vm, Ff7FieldProcess process, FieldHostRequest request)
    {
        if (request.Command is not FieldDialogueCommand command || (uint)request.Entity >= vm.Entities.Length)
        {
            return null;
        }
        FieldEntitySnapshot owner = vm.Entities[request.Entity];
        if (owner.Priority != request.Priority || owner.ProgramCounter != request.ProgramCounter)
        {
            return null;
        }
        Ff7Dialogue? dialogue = process.Dialogues.SingleOrDefault(dialogue => dialogue.RequestId == request.Id);
        return dialogue is { Completed: false } && dialogue.Window == command.Window && dialogue.Text == command.Text && dialogue.FirstChoice == command.FirstChoice && dialogue.LastChoice == command.LastChoice && process.Windows.Any(window => window.Id == dialogue.Window) ? dialogue : null;
    }

    internal const int RepeatedObservationLimit = 64;
    internal const int ObservationLimit = 4096;
    private string? context;
    private readonly HashSet<string> observations = new(StringComparer.Ordinal);
    private int repeatedObservations;
    private int totalObservations;
    private string? continuationProgram;
    private readonly Dictionary<(int Entity, int Pc), bool> autonomousContinuations = [];

    internal static bool HasLiveChoiceOwner(long generation, Ff7AutoPlayChoiceNativeOwner owner, FieldVmSnapshot vm)
    {
        if (owner.Generation != generation || owner.ProgramIdentity != vm.ProgramIdentity || (uint)owner.Entity >= vm.Entities.Length || owner.Priority is < 0 or >= 7)
        {
            return false;
        }
        FieldEntitySnapshot current = vm.Entities[owner.Entity];
        return current.Priority == owner.Priority && current.SavedProgramCounters.SequenceEqual(owner.SavedProgramCounters) || current.Priority < owner.Priority && current.SavedProgramCounters.Length > owner.Priority && current.SavedProgramCounters[owner.Priority] != 0 && current.SavedProgramCounters.Skip(owner.Priority + 1).SequenceEqual(owner.SavedProgramCounters.Skip(owner.Priority + 1));
    }

    internal bool ShouldWaitForChoiceOwner(long generation, Ff7AutoPlayChoiceNativeOwner owner, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script)
    {
        if (!HasLiveChoiceOwner(generation, owner, vm))
        {
            return false;
        }
        HashSet<int> work = ReadSynchronousWork(vm, script, [owner.Entity]);
        if (!ObserveWork(generation, $"choice:{owner.ProgramIdentity}:{owner.RequestId}:{owner.Entity}:{owner.Priority}", vm, process, work))
        {
            throw new NotSupportedException("The admitted native choice continuation did not establish a control-return boundary within its progress bounds.");
        }
        return true;
    }

    internal bool ShouldWaitForExcavationBombContinuation(long generation, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script)
    {
        if (!Ff7AutoPlayScriptedInput.IsExcavationBombContinuation(vm, process) || script.Length <= 0x06CF || script[0x06CD] != 0x03 || script[0x06CE] != 2 || script[0x06CF] != 0xC3)
        {
            Reset();
            return false;
        }
        HashSet<int> work = ReadSynchronousWork(vm, script, [0, 2]);
        if (!ObserveWork(generation, $"excavation-bomb:{vm.ProgramIdentity}", vm, process, work, includeCamera: true))
        {
            throw new NotSupportedException("The admitted native excavation bomb continuation did not return within its progress bounds.");
        }
        return true;
    }

    private static HashSet<int> ReadSynchronousWork(FieldVmSnapshot vm, ReadOnlySpan<byte> script, HashSet<int> roots)
    {
        HashSet<int> work = roots;
        bool added;
        do
        {
            added = false;
            for (int entity = 0; entity < vm.Entities.Length; entity++)
            {
                FieldEntitySnapshot child = vm.Entities[entity];
                int priority = child.Priority;
                if (priority is < 0 or >= 7 || priority >= child.SyncStates.Length || priority >= child.SyncOwners.Length || child.SyncStates[priority] != FieldSyncState.Waiting || !work.Contains(child.SyncOwners[priority]))
                {
                    continue;
                }
                FieldEntitySnapshot parent = vm.Entities[child.SyncOwners[priority]];
                int pc = parent.ProgramCounter;
                if (pc >= 0 && pc + 2 < script.Length && script[pc] == 0x03 && script[pc + 1] == entity && script[pc + 2] >> 5 == priority)
                {
                    added |= work.Add(entity);
                }
            }
        }
        while (added);
        return work;
    }

    internal bool ShouldWaitForSynchronousTriangleSetup(long generation, string source, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script, Func<int, int, int> readScriptEntry)
    {
        HashSet<int> work = [];
        for (int childId = 0; childId < vm.Entities.Length; childId++)
        {
            FieldEntitySnapshot child = vm.Entities[childId];
            int priority = child.Priority;
            if (!HasAdmittedContinuation(child, script, allowReturn: true) || priority >= child.SyncStates.Length || priority >= child.SyncOwners.Length || child.SyncStates[priority] != FieldSyncState.Waiting)
            {
                continue;
            }
            int parentId = child.SyncOwners[priority];
            if ((uint)parentId >= vm.Entities.Length)
            {
                continue;
            }
            FieldEntitySnapshot parent = vm.Entities[parentId];
            int pc = parent.ProgramCounter;
            if (!HasAdmittedContinuation(parent, script) || pc + 2 >= script.Length || script[pc] != 0x03 || script[pc + 1] != childId || script[pc + 2] >> 5 != priority)
            {
                continue;
            }
            int entry = readScriptEntry(childId, script[pc + 2] & 31);
            bool current = false;
            bool triangles = false;
            bool complete = false;
            for (int cursor = entry; (uint)cursor < script.Length; cursor += 4)
            {
                current |= cursor == child.ProgramCounter;
                if (script[cursor] == 0)
                {
                    complete = true;
                    break;
                }
                if (script[cursor] != 0x6D || cursor + 3 >= script.Length || script[cursor + 3] > 1 || (script[cursor + 1] | script[cursor + 2] << 8) / 8 >= process.BlockedTriangles.Length)
                {
                    break;
                }
                triangles = true;
            }
            if (current && triangles && complete)
            {
                work.Add(childId);
                work.Add(parentId);
            }
        }
        return work.Count != 0 && ObserveWork(generation, $"{source}:synchronous-triangle-setup", vm, process, work);
    }

    internal bool ShouldWaitForSynchronousHostCompletion(long generation, string navigationKey, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script, Func<int, int, FieldScriptAnalysis>? analyzeContinuation = null)
    {
        HashSet<int> work = [];
        for (int childId = 0; childId < vm.Entities.Length; childId++)
        {
            FieldEntitySnapshot child = vm.Entities[childId];
            int priority = child.Priority;
            if (!HasAdmittedContinuation(child, script) || priority >= child.SyncStates.Length || priority >= child.SyncOwners.Length || child.SyncStates[priority] != FieldSyncState.Waiting || (uint)child.SyncOwners[priority] >= vm.Entities.Length)
            {
                continue;
            }
            int parentId = child.SyncOwners[priority];
            FieldEntitySnapshot parent = vm.Entities[parentId];
            int pc = parent.ProgramCounter;
            if (!HasAdmittedContinuation(parent, script) || pc + 2 >= script.Length || script[pc] != 3 || script[pc + 1] != childId || script[pc + 2] >> 5 != priority)
            {
                continue;
            }
            int childPc = child.ProgramCounter;
            bool finite = IsCountingDown(child, script);
            FieldHostRequest? request = (vm.PendingRequests ?? []).FirstOrDefault(request => request.Entity == childId && request.Priority == priority && request.ProgramCounter == childPc);
            if (request is not null && child.ModelBound && process.Actors.SingleOrDefault(actor => actor.EntityBound && actor.Entity == childId) is { } actor)
            {
                finite |= request.Command switch
                {
                    FieldActorTurn { Mode: 1 or 2, Steps: > 0 } turn => childPc + 5 < script.Length && script[childPc] is 0xB4 or 0xB5 && script[childPc + 4] == turn.Steps && script[childPc + 5] == turn.Mode && (script[childPc] == 0xB5) == turn.SignedTarget && turn.DirectionPolicy == (script[childPc] == 0xB5 ? 2 : script[childPc + 3]) && actor.TurnSteps == turn.Steps && actor.TurnStep >= 0 && actor.TurnStep <= actor.TurnSteps && (actor.TurnMode == 3 || actor.TurnMode == turn.Mode),
                    FieldActorMove { TargetEntity: null } => script[childPc] is 0xA8 or 0xA9 or 0xAD && HasFiniteHostWork(vm, process, childId),
                    FieldAnimation { Blocking: true } => script[childPc] is 0xA3 or 0xBA or 0xBB or 0xBC && HasFiniteHostWork(vm, process, childId),
                    FieldActorJump => script[childPc] == 0xC0 && HasFiniteHostWork(vm, process, childId),
                    _ => false
                };
            }
            if (!finite && analyzeContinuation is not null)
            {
                if (continuationProgram != vm.ProgramIdentity)
                {
                    autonomousContinuations.Clear();
                    continuationProgram = vm.ProgramIdentity;
                }
                var key = (childId, childPc);
                if (!autonomousContinuations.TryGetValue(key, out finite))
                {
                    finite = IsAutonomousSynchronousContinuation(analyzeContinuation(childId, childPc), vm.Entities.Length, script, childId, childPc);
                    if (finite)
                    {
                        autonomousContinuations.Add(key, true);
                    }
                }
            }
            if (finite)
            {
                work.Add(parentId);
                work.Add(childId);
            }
        }
        return work.Count != 0 && ObserveWork(generation, $"{navigationKey}:synchronous-host", vm, process, work);
    }

    internal static bool IsAutonomousSynchronousContinuation(FieldScriptAnalysis analysis, int entityCount, ReadOnlySpan<byte> script, int rootEntity, int entry)
    {
        if (!analysis.Complete || analysis.InstructionSites.Length == 0 || !analysis.InstructionSites.Contains(new(rootEntity, entry)))
        {
            return false;
        }
        Dictionary<int, HashSet<int>> calls = [];
        foreach (FieldScriptInstructionSite site in analysis.InstructionSites)
        {
            int pc = site.ProgramCounter;
            if ((uint)site.Entity >= entityCount || (uint)pc >= script.Length)
            {
                return false;
            }
            byte opcode = script[pc];
            if (opcode is 0x07 or 0x0E or 0x12 or 0x13 or 0x20 or >= 0x30 and <= 0x32 or 0x48 or 0x49 or 0x70 or 0xC2 or 0xF9 || opcode is >= 1 and <= 6 and not 3)
            {
                return false;
            }
            if (opcode == 3)
            {
                if (pc + 2 >= script.Length || script[pc + 1] >= entityCount)
                {
                    return false;
                }
                int recipient = script[pc + 1];
                if (!analysis.InstructionSites.Any(target => target.Entity == recipient))
                {
                    return false;
                }
                if (!calls.TryGetValue(site.Entity, out HashSet<int>? targets))
                {
                    targets = [];
                    calls.Add(site.Entity, targets);
                }
                targets.Add(script[pc + 1]);
            }
            if (opcode is 0x10 or 0x11)
            {
                int width = opcode == 0x11 ? 2 : 1;
                if (pc + width >= script.Length)
                {
                    return false;
                }
                int distance = width == 2 ? script[pc + 1] | script[pc + 2] << 8 : script[pc + 1];
                int target = unchecked((ushort)(pc + 1 + distance));
                if (target <= pc || target >= script.Length)
                {
                    return false;
                }
            }
            if (opcode is >= 0x14 and <= 0x19)
            {
                int offset = opcode >= 0x16 ? 7 : 5;
                bool wide = (opcode & 1) != 0;
                if (pc + offset + (wide ? 1 : 0) >= script.Length)
                {
                    return false;
                }
                int distance = wide ? unchecked((short)(script[pc + offset] | script[pc + offset + 1] << 8)) : script[pc + offset];
                int target = unchecked((ushort)(pc + offset + distance));
                if (target <= pc || target >= script.Length)
                {
                    return false;
                }
            }
        }
        HashSet<int> visiting = [];
        HashSet<int> visited = [];
        bool Acyclic(int entity)
        {
            if (visiting.Contains(entity))
            {
                return false;
            }
            if (!visited.Add(entity))
            {
                return true;
            }
            visiting.Add(entity);
            if (calls.TryGetValue(entity, out HashSet<int>? targets) && targets.Any(target => !Acyclic(target)))
            {
                return false;
            }
            visiting.Remove(entity);
            return true;
        }
        return calls.Keys.All(Acyclic);
    }

    internal static bool HasFiniteCameraCompletion(Ff7FieldProcess process)
    {
        if (process.GlobalCommand != Ff7GlobalCommand.None || process.Transition is not null || process.Join is not null || process.Movie is { Playing: true })
        {
            return false;
        }
        if (process.CameraTracking is { Completed: false } tracking)
        {
            return tracking.Mode is 2 or 3 && tracking.Steps > 0 && tracking.Step >= 0 && tracking.Step <= tracking.Steps && process.CameraFocusOffset is not null && process.Actors.Count(actor => actor.Slot == tracking.Slot) == 1 && process.CameraScroll is not { Completed: false };
        }
        return process.CameraScroll is { Completed: false, Mode: 5 or 6, Steps: > 0, Step: >= 0 } scroll && scroll.Step <= scroll.Steps;
    }

    internal bool ShouldWaitForCameraCompletion(long generation, string source, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script)
    {
        if (!HasFiniteCameraCompletion(process) && !HasReadyCameraCompletion(process))
        {
            return false;
        }
        for (int entity = 0; entity < vm.Entities.Length; entity++)
        {
            FieldEntitySnapshot owner = vm.Entities[entity];
            if (!HasAdmittedContinuation(owner, script) || script[owner.ProgramCounter] != 0x67)
            {
                continue;
            }
            bool conflict = (vm.PendingRequests ?? []).Any(request => request.Entity == entity && (request.Priority != owner.Priority || request.ProgramCounter != owner.ProgramCounter || request.Command is not FieldCameraCommand { Operation: FieldCameraOperation.Wait }));
            if (!conflict)
            {
                return ObserveWork(generation, $"{source}:camera-wait:{entity}:{owner.Priority}:{owner.ProgramCounter}", vm, process, [entity], includeCamera: true);
            }
        }
        return false;
    }

    internal static bool HasReadyCameraCompletion(Ff7FieldProcess process)
    {
        return process.GlobalCommand == Ff7GlobalCommand.None && process.Transition is null && process.Join is null && process.Movie is not { Playing: true } && process.CameraScroll is not { Completed: false } && process.CameraTracking is not { Completed: false };
    }

    public bool ShouldWaitForNavigationPreparation(long generation, string navigationKey, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script, Func<int, int, FieldScriptAnalysis> analyze)
    {
        HashSet<int> work = [];
        for (int entity = 0; entity < vm.Entities.Length; entity++)
        {
            FieldEntitySnapshot owner = vm.Entities[entity];
            if (!HasAdmittedContinuation(owner, script))
            {
                continue;
            }
            FieldScriptAnalysis analysis = analyze(entity, owner.ProgramCounter);
            if (IsAutonomousNavigationPreparation(analysis, vm.Entities.Length, process.BlockedTriangles, script, vm, process.FadeState, entity))
            {
                work.Add(entity);
                work.UnionWith(analysis.InstructionSites.Select(site => site.Entity));
            }
        }
        if (work.Count == 0)
        {
            return false;
        }
        return ObserveWork(generation, navigationKey, vm, process, work, includeCamera: true);
    }

    internal static bool IsAutonomousNavigationPreparation(FieldScriptAnalysis analysis, int entityCount, byte[] blockedTriangles, ReadOnlySpan<byte> script, FieldVmSnapshot? vm = null, Ff7FadeProcess? fade = null, int? rootEntity = null)
    {
        if (!analysis.Complete || analysis.Reads.Length != 0 || analysis.HostReads.Length != 0 || !analysis.UnblockedTriangles.Any(triangle => triangle >= 0 && triangle / 8 < blockedTriangles.Length && (blockedTriangles[triangle / 8] & 1 << (triangle % 8)) != 0) || analysis.InstructionSites.Length == 0)
        {
            return false;
        }
        if (rootEntity is null && analysis.InstructionSites.All(site => site.Entity == analysis.InstructionSites[0].Entity))
        {
            rootEntity = analysis.InstructionSites[0].Entity;
        }
        Dictionary<int, HashSet<int>> calls = [];
        foreach (FieldScriptInstructionSite site in analysis.InstructionSites)
        {
            int pc = site.ProgramCounter;
            if ((uint)site.Entity >= entityCount || (uint)pc >= script.Length)
            {
                return false;
            }
            switch (script[pc])
            {
                case 0x02:
                case 0x03:
                    if (pc + 2 >= script.Length || script[pc + 1] >= entityCount)
                    {
                        return false;
                    }
                    if (!calls.TryGetValue(site.Entity, out HashSet<int>? targets))
                    {
                        targets = [];
                        calls.Add(site.Entity, targets);
                    }
                    targets.Add(script[pc + 1]);
                    break;
                case 0x64:
                    if (pc + 5 >= script.Length || script[pc + 1] != 0)
                    {
                        return false;
                    }
                    break;
                case 0x6B:
                    if (!IsFiniteLiteralFade(script, pc))
                    {
                        return false;
                    }
                    break;
                case 0x6C:
                    bool paired = false;
                    foreach (FieldScriptInstructionSite preceding in analysis.InstructionSites)
                    {
                        if (site.Entity == rootEntity && preceding.Entity == site.Entity && preceding.ProgramCounter + 9 == pc && IsFiniteLiteralFade(script, preceding.ProgramCounter))
                        {
                            paired = true;
                            break;
                        }
                    }
                    bool currentWait = vm is not null && (uint)site.Entity < vm.Entities.Length && vm.Entities[site.Entity].ProgramCounter == pc && HasAdmittedContinuation(vm.Entities[site.Entity], script) && (fade is { Type: 0 } or { Type: 1 or 2, Speed: > 0 });
                    if (!paired && !currentWait)
                    {
                        return false;
                    }
                    break;
                case 0x00:
                case 0x24:
                case 0x5E:
                case 0x66:
                case 0x67:
                case 0x68:
                case 0x6D:
                case 0x80:
                case 0x81:
                case 0xE0:
                case 0xE1:
                case 0xE4:
                case 0xF2:
                    break;
                default:
                    return false;
            }
        }
        HashSet<int> completed = [];
        HashSet<int> visiting = [];
        bool IsAcyclic(int entity)
        {
            if (completed.Contains(entity))
            {
                return true;
            }
            if (!visiting.Add(entity))
            {
                return false;
            }
            if (calls.TryGetValue(entity, out HashSet<int>? targets) && targets.Any(target => !IsAcyclic(target)))
            {
                return false;
            }
            visiting.Remove(entity);
            completed.Add(entity);
            return true;
        }
        return calls.Keys.All(IsAcyclic);
    }

    private static bool IsFiniteLiteralFade(ReadOnlySpan<byte> script, int pc)
    {
        return pc >= 0 && pc + 8 < script.Length && script[pc] == 0x6B && script[pc + 1] == 0 && script[pc + 2] == 0 && script[pc + 6] > 0 && script[pc + 7] is 1 or 2;
    }

    internal static bool HasPendingPlayerControlAcquisition(FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script)
    {
        Ff7Actor? player = process.Actors.SingleOrDefault(actor => actor.PlayerControlled);
        if (process.PlayerLocked || player is not { EntityBound: true } || (uint)player.Entity >= vm.Entities.Length)
        {
            return false;
        }
        FieldEntitySnapshot owner = vm.Entities[player.Entity];
        int pc = owner.ProgramCounter;
        return owner.ModelBound && HasAdmittedContinuation(owner, script) && pc + 1 < script.Length && script[pc] == 0x33 && script[pc + 1] == 1;
    }

    internal static bool HasReadyMoviePreparation(FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script)
    {
        if (process.GlobalCommand != Ff7GlobalCommand.None)
        {
            return false;
        }
        foreach (FieldHostRequest request in vm.PendingRequests ?? [])
        {
            if (request.Command is not FieldMovieCommand { Operation: FieldMovieOperation.Prepare } movie || process.Movie is not { Playing: false } prepared || prepared.PreparedId != movie.MovieId || (uint)request.Entity >= vm.Entities.Length)
            {
                continue;
            }
            FieldEntitySnapshot owner = vm.Entities[request.Entity];
            int pc = owner.ProgramCounter;
            if (owner.Priority == request.Priority && pc == request.ProgramCounter && pc >= 0 && pc + 1 < script.Length && script[pc] == 0xF8 && script[pc + 1] == movie.MovieId)
            {
                return true;
            }
        }
        return false;
    }

    internal static bool HasCompletedSynchronousReturn(FieldVmSnapshot vm, ReadOnlySpan<byte> script)
    {
        for (int ownerId = 0; ownerId < vm.Entities.Length; ownerId++)
        {
            if (ReadCompletedSynchronousReturn(vm, script, ownerId) is not null)
            {
                return true;
            }
        }
        return false;
    }

    internal static (int Entity, int Priority, int Script)? ReadCompletedSynchronousReturn(FieldVmSnapshot vm, ReadOnlySpan<byte> script, int ownerId)
    {
        if ((uint)ownerId >= vm.Entities.Length)
        {
            return null;
        }
        FieldEntitySnapshot owner = vm.Entities[ownerId];
        int pc = owner.ProgramCounter;
        if (owner.Priority is < 0 or > 7 || pc < 0 || pc + 2 >= script.Length || script[pc] is not (0x03 or 0x06))
        {
            return null;
        }
        int targetId = script[pc + 1];
        if (script[pc] == 0x06)
        {
            if (targetId >= 3)
            {
                return null;
            }
            FieldVariables variables = new(vm.PersistentVariables, vm.MapVariables);
            int character = variables.ReadByte(FieldBank.Persistent1Byte, (byte)(9 + targetId));
            targetId = character == 255 ? -1 : Array.FindIndex(vm.Entities, entity => entity.PartyCharacter == character);
        }
        if ((uint)targetId >= vm.Entities.Length)
        {
            return null;
        }
        int priority = script[pc + 2] >> 5;
        FieldEntitySnapshot target = vm.Entities[targetId];
        return priority < target.SyncStates.Length && priority < target.SyncOwners.Length && target.SyncStates[priority] == FieldSyncState.Done && target.SyncOwners[priority] == ownerId ? (targetId, priority, script[pc + 2] & 31) : null;
    }

    public void Reset()
    {
        context = null;
        observations.Clear();
        repeatedObservations = 0;
        totalObservations = 0;
    }

    public bool ShouldWait(long generation, string navigationKey, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script, IReadOnlyList<FieldScriptInputDemand> inputDemands)
    {
        return ShouldWait(generation, navigationKey, vm, process, script, inputDemands, admittedSetupOnly: false);
    }

    internal bool ShouldWaitForDestinationSetup(long generation, string navigationKey, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script, IReadOnlyList<FieldScriptInputDemand> inputDemands, Func<int, int, FieldScriptAnalysis>? analyzeContinuation = null, Func<int, int, FieldScriptAnalysis>? analyzeTransfer = null)
    {
        return ShouldWait(generation, navigationKey, vm, process, script, inputDemands, admittedSetupOnly: true, analyzeContinuation, analyzeTransfer);
    }

    internal static bool HasCompletedConstantFade(Ff7FieldProcess process, FieldFadeCommand fade)
    {
        return fade is { Type: 8, Speed: 255, Adjustment: 0, NewFade: false, Wait: false } && process.FadeState is { Type: 8, Completed: true, Speed: 255, EntryCurve: false } current && current.HasConstantFieldColor && !current.HidesField && current.Red == fade.Red && current.Green == fade.Green && current.Blue == fade.Blue;
    }

    private bool ShouldWait(long generation, string navigationKey, FieldVmSnapshot vm, Ff7FieldProcess process, ReadOnlySpan<byte> script, IReadOnlyList<FieldScriptInputDemand> inputDemands, bool admittedSetupOnly, Func<int, int, FieldScriptAnalysis>? analyzeContinuation = null, Func<int, int, FieldScriptAnalysis>? analyzeTransfer = null)
    {
        HashSet<int> work = [];
        List<(int Owner, int Target)> links = [];
        for (int targetId = 0; targetId < vm.Entities.Length; targetId++)
        {
            FieldEntitySnapshot target = vm.Entities[targetId];
            int currentPc = target.ProgramCounter;
            bool finiteWait = IsCountingDown(target, script);
            bool admitted = HasAdmittedContinuation(target, script);
            if (!admitted && admittedSetupOnly && finiteWait && target.Priority == 7 && process.Movie is { Playing: false, Completed: true } && analyzeTransfer?.Invoke(targetId, currentPc) is { DestinationFields.Length: 1 } transfer)
            {
                admitted = IsAutonomousSynchronousContinuation(transfer, vm.Entities.Length, script, targetId, currentPc);
            }
            if (admittedSetupOnly && admitted && analyzeContinuation is not null && target.SyncStates.Length > target.Priority && target.SyncOwners.Length > target.Priority && target.SyncStates[target.Priority] == FieldSyncState.None && target.SyncOwners[target.Priority] == -1 && analyzeContinuation(targetId, currentPc) is { Complete: true } continuation && (continuation.IndependentActorMotionLoop && process.Actors.Any(actor => actor.EntityBound && actor.Entity == targetId && !actor.PlayerControlled) && !process.Actors.Any(actor => actor.Entity == targetId && actor.PlayerControlled) || continuation.RepeatingConstantFade is { } fade && HasCompletedConstantFade(process, fade) || Ff7AutoPlayPolicy.HasIndependentNpcAnimationLoop(vm, process, targetId, script, continuation) || Ff7AutoPlayPolicy.HasIndependentNpcFacingPoll(vm, process, targetId, script, continuation) || Ff7AutoPlayPolicy.HasIndependentNpcIdleYield(vm, process, targetId, script)))
            {
                admitted = false;
            }
            if (admitted || !admittedSetupOnly && HasFiniteHostWork(vm, process, targetId))
            {
                work.Add(targetId);
            }
            if ((!admittedSetupOnly || admitted) && finiteWait)
            {
                // The executing WAIT owns a finite countdown, regardless of the following opcode.
                work.Add(targetId);
            }
            for (int priority = 0; priority < target.SyncStates.Length; priority++)
            {
                int ownerId = target.SyncOwners[priority];
                if (target.SyncStates[priority] == FieldSyncState.None || (uint)ownerId >= vm.Entities.Length)
                {
                    continue;
                }
                FieldEntitySnapshot owner = vm.Entities[ownerId];
                int pc = owner.ProgramCounter;
                if (pc < 0 || pc + 2 >= script.Length || script[pc] != 0x03 || script[pc + 1] != targetId || script[pc + 2] >> 5 != priority)
                {
                    continue;
                }
                if (admittedSetupOnly && priority >= 7 && !HasAdmittedContinuation(owner, script))
                {
                    continue;
                }
                if (target.SyncStates[priority] == FieldSyncState.Waiting && target.Priority != priority && !(target.Priority < priority && HasFiniteHostWork(vm, process, targetId)))
                {
                    continue;
                }
                work.Add(ownerId);
                work.Add(targetId);
                links.Add((ownerId, targetId));
            }
        }
        HashSet<int> inputBlocked = inputDemands.Where(demand => demand.AwaitingInput && work.Contains(demand.Entity) && vm.Entities[demand.Entity].Priority == demand.Priority).Select(demand => demand.Entity).ToHashSet();
        bool expanded;
        do
        {
            expanded = false;
            foreach (var link in links)
            {
                if (inputBlocked.Contains(link.Owner) || inputBlocked.Contains(link.Target))
                {
                    expanded |= inputBlocked.Add(link.Owner);
                    expanded |= inputBlocked.Add(link.Target);
                }
            }
        }
        while (expanded);
        work.ExceptWith(inputBlocked);
        if (work.Count == 0)
        {
            return false;
        }
        return ObserveWork(generation, navigationKey, vm, process, work);
    }

    private bool ObserveWork(long generation, string navigationKey, FieldVmSnapshot vm, Ff7FieldProcess process, HashSet<int> work, bool includeCamera = false)
    {
        string nextContext = $"{generation}:{navigationKey}";
        if (context != nextContext)
        {
            Reset();
            context = nextContext;
        }
        string fingerprint = JsonSerializer.Serialize(new
        {
            Camera = includeCamera ? new { process.CameraScroll, process.CameraTracking, process.CameraX, process.CameraY } : null,
            Fade = includeCamera ? process.FadeState : null,
            Entities = work.Order().Select(entity => new { Entity = entity, State = vm.Entities[entity] }),
            Actors = process.Actors.Where(actor => work.Contains(actor.Entity)).Select(actor => new { actor.Entity, actor.X4096, actor.Y4096, actor.Z4096, actor.Triangle, actor.Direction, actor.Animation, actor.AnimationFrame16, actor.AnimationFinished, actor.TurnStep, actor.Offset, actor.Ladder, actor.Jump }),
            Motions = process.Motions.Where(motion => work.Contains(motion.Entity)).Select(motion => new { motion.Entity, motion.TargetX, motion.TargetY, motion.Completed }),
            Requests = (vm.PendingRequests ?? []).Where(request => work.Contains(request.Entity)).Select(request => new { request.Entity, request.Priority, request.ProgramCounter, request.Command }),
            Dialogues = process.Dialogues.Where(dialogue => (vm.PendingRequests ?? []).Any(request => request.Id == dialogue.RequestId && work.Contains(request.Entity)))
        });
        totalObservations++;
        if (!observations.Add(fingerprint))
        {
            repeatedObservations++;
        }
        return repeatedObservations < RepeatedObservationLimit && totalObservations < ObservationLimit;
    }

    private static bool IsCountingDown(FieldEntitySnapshot worker, ReadOnlySpan<byte> script)
    {
        int pc = worker.ProgramCounter;
        return worker.WaitCounter > 0 && pc >= 0 && pc <= script.Length - 3 && script[pc] == 0x24;
    }

    private static bool HasAdmittedContinuation(FieldEntitySnapshot owner, ReadOnlySpan<byte> script, bool allowReturn = false)
    {
        if (owner.Priority is < 0 or >= 7 || (uint)owner.ProgramCounter >= script.Length || !allowReturn && script[owner.ProgramCounter] == 0 || owner.SavedProgramCounters.Length != 8)
        {
            return false;
        }
        bool suspended = false;
        for (int priority = owner.Priority + 1; priority < owner.SavedProgramCounters.Length; priority++)
        {
            int pc = owner.SavedProgramCounters[priority];
            if (pc == 0)
            {
                continue;
            }
            if ((uint)pc >= script.Length)
            {
                return false;
            }
            suspended = true;
        }
        return suspended;
    }

    private static bool HasFiniteHostWork(FieldVmSnapshot vm, Ff7FieldProcess process, int entity)
    {
        FieldEntitySnapshot active = vm.Entities[entity];
        FieldHostRequest? request = (vm.PendingRequests ?? []).FirstOrDefault(request => request.Entity == entity && request.Priority == active.Priority && request.ProgramCounter == active.ProgramCounter);
        Ff7Actor? actor = process.Actors.LastOrDefault(actor => actor.EntityBound && actor.Entity == entity) ?? process.Actors.LastOrDefault(actor => actor.Entity == entity);
        if (request is null || actor is null)
        {
            return false;
        }
        return request.Command switch
        {
            FieldActorMove move => process.Motions.Any(motion => motion.RequestId == request.Id && motion.Entity == entity) || move.TargetEntity is null && actor.X4096 == move.X << 12 && actor.Y4096 == move.Y << 12,
            FieldActorJump => actor.Jump?.RequestId == request.Id,
            FieldActorLadder => actor.Ladder?.RequestId == request.Id,
            FieldAnimation { Blocking: true } => (!actor.PlayerControlled || process.PlayerLocked || process.Join is not null) && (actor.AnimationSpeed > 0 || actor.LastAnimationFrame >= 0 && actor.AnimationFrame16 >= actor.LastAnimationFrame << 4),
            _ => false
        };
    }
}
