using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed record NativePersistentPredicateRead(string Opcode, int Address, int Width);
public sealed record NativePlayerAbsenceReceipt(int Version, int FieldId, string ProgramHash, ImmutableArray<NativePersistentPredicateRead> Reads, string Fingerprint);

public sealed partial class EventEngine
{

    /// <summary>Certifies an initialized allocation whose remaining native scripts cannot publish a playable body or another scene owner.</summary>
    public NativePlayerAbsenceReceipt? InspectNativePlayerAbsence()
    {
        if (program is null || NativeRuntimeProfile is not { IsVerified: true } || Scene.NativeFieldInitialization is not { Stage: NativeFieldInitializationStage.Completed } initialization || !initialization.IsFrom(NativeRuntimeProfile, FieldId, programHash) || !defaultsStarted || !userControlEnabled || userControlSequenceDisabled || transitionRequested || pendingArrival is not null || pendingNativePlayerInput is not null || LastFault is not null || dialogues.Count != 0 || services.IsMoviePlaying || HasPendingBattle || PendingTripleTriad is not null || partyMenu is not null || partyJoin is not null || partySplit is not null || Scene.NativeTutorial is not null || Scene.NativeMenuTutorial is not null || Scene.WorldTransitionRequest is not null)
        {
            return null;
        }
        if (Scene.NativeActorLayoutVersion != 1 || Scene.NativeFieldLoadVersion != 1 || Scene.NativePartyTraceVersion != 0 || Scene.PartyTrace is not null || Scene.NativePlayerPosition is not null || Scene.PartyBindingMemory is not { Version: 1, First: 255, Second: 255, Third: 255 } || Scene.FieldPartyNativeActorIds.Count != 3 || Scene.FieldPartyNativeActorIds.Any(binding => binding != 255) || Scene.NativeActorObjectIds.Count == 0 || Scene.NativeActorObjectIds.Distinct().Count() != Scene.NativeActorObjectIds.Count || Scene.NativeActorObjectIds.Any(id => (uint)id >= actors.Count || !actors[id].Active || unchecked((byte)actors[id].CharacterId) != 254))
        {
            return null;
        }
        if (program.Objects.Any(obj => !fibers.Any(fiber => fiber.ObjectId == obj.Index && fiber.Initialization && fiber.Script.Id == obj.Scripts[0].Id && fiber.Complete)) || fibers.Any(fiber => fiber.Initialization && !fiber.Complete))
        {
            return null;
        }
        if (services.WorldControls is not NativeWorldControlState controls || (controls.EventFlags104 & 0x40) != 0 || actors.Any(actor => actor.NativePushContactPending || actor.DoorLineEntryPending || actor.NativeLineCrossingPending || actor.LineContact || actor.DoorLineContact || actor.NativeLineFacingContact == true) || Scene.NativeDoorPendingEvents?.Values.Any(events => events != 0) == true)
        {
            return null;
        }
        if (services.SeeD is NativeSeeDState seeD && ((controls.EventFlags104 & 8) == 0 && services.CharacterVitals is not { DreamEnabled: true } || unchecked((short)seeD.SalaryDisplayCountdown184) >= 0 || services.SalaryPresentation is not { Phase: 9 } || Scene.NativeSalaryMovementUnits != 0))
        {
            return null;
        }
        List<(int ObjectId, EventScript Script, int Position)> roots = [];
        foreach (Fiber fiber in fibers.Where(fiber => !fiber.Complete))
        {
            if (!fiber.Started || !AbsenceWaitHasNativeOwner(fiber))
            {
                return null;
            }
            if (fiber.WaitReason != WaitReason.NativeHalt)
            {
                roots.Add((fiber.ObjectId, fiber.Script, fiber.Position));
            }
        }
        if (!AbsenceClosureIsPassive(roots))
        {
            return null;
        }
        ImmutableArray<NativePersistentPredicateRead>? reads = ReadAbsenceInitializationGuards();
        if (reads is null)
        {
            return null;
        }
        string? fingerprint = ReadPersistentPredicateFingerprint(reads.Value);
        return fingerprint is null ? null : new NativePlayerAbsenceReceipt(1, FieldId, programHash, reads.Value, fingerprint);
    }

    /// <summary>Reads portable persistent inputs without executing bytecode, creating an owner, or including field-local binding identity.</summary>
    public string? ReadPersistentPredicateFingerprint(IReadOnlyList<NativePersistentPredicateRead> reads)
    {
        return ReadPersistentPredicateFingerprint(reads, trackUnrepresented: false);
    }

    public string? ReadPersistentSurveyFingerprint(IReadOnlyList<NativePersistentPredicateRead> reads)
    {
        return ReadPersistentPredicateFingerprint(reads, trackUnrepresented: true);
    }

    /// <summary>Reuses survey reads only during the synchronous callback. Each later pass samples native state again.</summary>
    public T ReadPersistentSurveyPass<T>(Func<Func<IReadOnlyList<NativePersistentPredicateRead>, string?>, T> inspect)
    {
        ArgumentNullException.ThrowIfNull(inspect);
        using PersistentSurveyPass pass = new(this);
        return inspect(pass.Read);
    }

    private sealed class PersistentSurveyPass : IDisposable
    {
        private EventEngine? engine;
        private GameState? state;
        private object? scene;
        private object? locals;
        private long frame;
        private int generation;
        private NativeEventSceneMemoryOwners sceneOwners;
        private int[] party = [];
        private readonly Dictionary<NativePersistentPredicateRead, (int? Value, bool Accepted)> samples = [];
        private readonly Dictionary<IReadOnlyList<NativePersistentPredicateRead>, string?> fingerprints = new(PersistentPredicateReadSetComparer.Instance);

        internal PersistentSurveyPass(EventEngine engine)
        {
            this.engine = engine;
        }

        internal string? Read(IReadOnlyList<NativePersistentPredicateRead> reads)
        {
            EventEngine current = engine ?? throw new ObjectDisposedException(nameof(PersistentSurveyPass));
            ArgumentNullException.ThrowIfNull(reads);
            if (current.services is not GameSession session)
            {
                return current.ReadPersistentSurveyFingerprint(reads);
            }
            NativeEventSceneMemoryOwners currentOwners = SceneMemoryOwners(current.Scene);
            bool sameParty = party.Length == current.Scene.Party.Count;
            for (int index = 0; sameParty && index < party.Length; index++)
            {
                sameParty = party[index] == current.Scene.Party[index];
            }
            if (!ReferenceEquals(state, session.State) || !ReferenceEquals(scene, current.Scene) || !ReferenceEquals(locals, current.fieldScriptLocals) || frame != current.Frame || generation != current.generation || sceneOwners != currentOwners || !sameParty)
            {
                samples.Clear();
                fingerprints.Clear();
                state = session.State;
                scene = current.Scene;
                locals = current.fieldScriptLocals;
                frame = current.Frame;
                generation = current.generation;
                sceneOwners = currentOwners;
                party = current.Scene.Party.ToArray();
            }
            if (!fingerprints.TryGetValue(reads, out string? fingerprint))
            {
                fingerprint = current.ReadPersistentPredicateFingerprint(reads, trackUnrepresented: true, samples);
                fingerprints.Add(reads.ToArray(), fingerprint);
            }
            return fingerprint;
        }

        public void Dispose()
        {
            engine = null;
            state = null;
            scene = null;
            locals = null;
            party = [];
            samples.Clear();
            fingerprints.Clear();
        }
    }

    private sealed class PersistentPredicateReadSetComparer : IEqualityComparer<IReadOnlyList<NativePersistentPredicateRead>>
    {
        internal static readonly PersistentPredicateReadSetComparer Instance = new();

        public bool Equals(IReadOnlyList<NativePersistentPredicateRead>? first, IReadOnlyList<NativePersistentPredicateRead>? second)
        {
            return ReferenceEquals(first, second) || first is not null && second is not null && first.SequenceEqual(second);
        }

        public int GetHashCode(IReadOnlyList<NativePersistentPredicateRead> reads)
        {
            HashCode hash = new();
            foreach (NativePersistentPredicateRead read in reads)
            {
                hash.Add(read);
            }
            return hash.ToHashCode();
        }
    }

    private string? ReadPersistentPredicateFingerprint(IReadOnlyList<NativePersistentPredicateRead> reads, bool trackUnrepresented, Dictionary<NativePersistentPredicateRead, (int? Value, bool Accepted)>? samples = null)
    {
        ArgumentNullException.ThrowIfNull(reads);
        StringBuilder identity = new("native-persistent-predicate-v2|party:");
        identity.AppendJoin(',', Scene.Party);
        identity.Append("|dream:").Append(services.CharacterVitals is { } vitals ? vitals.DreamEnabled ? "1" : "0" : "?");
        foreach (NativePersistentPredicateRead descriptor in reads.Distinct().OrderBy(read => read.Address).ThenBy(read => read.Width).ThenBy(read => read.Opcode, StringComparer.Ordinal))
        {
            if (samples is null || !samples.TryGetValue(descriptor, out var sample))
            {
                int? current = ReadPersistentPredicateValue(descriptor);
                sample = (current, current is not null || trackUnrepresented && IsUnrepresentedPersistentSurveyRead(descriptor));
                samples?.Add(descriptor, sample);
            }
            if (!sample.Accepted)
            {
                return null;
            }
            int? value = sample.Value;
            identity.Append('|').Append(descriptor.Opcode).Append(':').Append(descriptor.Address).Append('/').Append(descriptor.Width).Append('=');
            if (value is int present)
            {
                identity.Append(present);
            }
            else
            {
                identity.Append('?');
            }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString())));
    }

    private bool IsUnrepresentedPersistentSurveyRead(NativePersistentPredicateRead descriptor)
    {
        if (descriptor.Address < 256)
        {
            return false;
        }
        try
        {
            return TryPersistentPredicateOperation(descriptor, out _, requireRepresentation: false) &&
                ResolveMemoryOwner(descriptor.Address, descriptor.Width) == NativeEventMemoryOwner.Generic &&
                !EventMemory.HasRepresentedExactBytes(descriptor.Address, descriptor.Width);
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    public int? ReadPersistentPredicateValue(NativePersistentPredicateRead descriptor)
    {
        if (!TryPersistentPredicateOperation(descriptor, out JsmOperation? operation, includeEconomy: true))
        {
            return null;
        }
        NativeScalarValue value = ReadEventMemory(operation!);
        return value.IsExact ? value.RequireExact() : null;
    }

    private bool TryPersistentPredicateOperation(NativePersistentPredicateRead descriptor, out JsmOperation? operation, bool requireRepresentation = true, bool includeEconomy = false)
    {
        operation = null;
        if (descriptor is null || !Enum.TryParse(descriptor.Opcode, out Jsm.Opcode opcode) || !IsAbsenceMemoryRead(opcode) || descriptor.Width != NativeMemoryWidth(opcode) || descriptor.Address < 0 || descriptor.Address > NativeEventMemory.MaximumAddress || (long)descriptor.Address + descriptor.Width > ushort.MaxValue + 1L || descriptor.Address < 1280 && descriptor.Address + descriptor.Width > 1024)
        {
            return false;
        }
        NativeEventMemoryOwner owner = ResolveMemoryOwner(descriptor.Address, descriptor.Width);
        bool canonical = owner == NativeEventMemoryOwner.WorldEntry || owner == NativeEventMemoryOwner.WorldControls && descriptor.Address == 104 && descriptor.Width == 4 || owner == NativeEventMemoryOwner.SeeD && descriptor.Address == 184 && descriptor.Width == 2
            || includeEconomy && owner == NativeEventMemoryOwner.Economy && descriptor.Address >= 72 && descriptor.Address + descriptor.Width <= 80 && services.Economy is not null && UnsupportedEconomyAliases() is null;
        if (!canonical && (owner != NativeEventMemoryOwner.Generic || descriptor.Address < 256 || requireRepresentation && !EventMemory.HasRepresentedExactBytes(descriptor.Address, descriptor.Width)))
        {
            return false;
        }
        // Decode a typed read through the existing bytecode decoder; this never enters the VM or changes its program.
        byte[] bytes = new byte[12];
        bytes[6] = 8;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), (int)opcode << 24 | descriptor.Address);
        operation = JsmDocument.ReadOperations(bytes)[0];
        return true;
    }

    private bool AbsenceWaitHasNativeOwner(Fiber fiber)
    {
        ActorState actor = actors[fiber.ObjectId];
        return fiber.WaitReason switch
        {
            WaitReason.None => true,
            WaitReason.Frames => fiber.WaitUntil >= 0,
            WaitReason.NativeHalt => fiber.Script.ContainsOperation(fiber.Position) && program!.Operations[fiber.Position].Opcode == Jsm.Opcode.HALT,
            WaitReason.NativeAnimationBlocking or WaitReason.NativeAnimationSync => actor.NativeAnimationHeader is { Version: 1, Flags: not null } && AnimationFrameCount?.Invoke(actor.RenderModelId, actor.AnimationId) is > 0,
            WaitReason.NativeScriptMovement => actor.NativeScriptMovement is { Active: true } movement && movement.FiberSequence == fiber.Sequence && movement.ScriptId == fiber.Script.Id && movement.Operation == fiber.Position && fiber.NativeMoveOperation == movement.Operation && actor.NativeMovementCompletion542 is 0 or 1,
            WaitReason.RequestStart or WaitReason.RequestEnd => fiber.Request is not null && fibers.Contains(fiber.Request),
            _ => false
        };
    }

    private bool AbsenceClosureIsPassive(IEnumerable<(int ObjectId, EventScript Script, int Position)> roots)
    {
        (int ObjectId, EventScript Script, int Position)[] entries = roots.ToArray();
        Queue<(int ObjectId, EventScript Script, int Position)> pending = new(entries);
        HashSet<(int ObjectId, int ScriptId, int Position)> seen = [];
        while (pending.TryDequeue(out var current))
        {
            if (!seen.Add((current.ObjectId, current.Script.Id, current.Position)))
            {
                continue;
            }
            if (!current.Script.ContainsOperation(current.Position))
            {
                return false;
            }
            JsmOperation operation = program!.Operations[current.Position];
            if (operation.Opcode == Jsm.Opcode.HALT)
            {
                continue;
            }
            if (operation.Opcode == Jsm.Opcode.RET)
            {
                // A native return can resume another physical slot or expose sticky/default-frame aliases.
                return false;
            }
            if (IsAbsenceRequest(operation.Opcode))
            {
                if (entries.Any(entry => entry.ObjectId == current.ObjectId && entry.Script.Id == current.Script.Id && entry.Position >= current.Position - 1 && entry.Position <= current.Position) || !TryAbsenceRequestTargets(current.Script, current.Position, out EventObject[] targets, out int selector, out bool partyRequest))
                {
                    return false;
                }
                foreach (EventObject target in targets)
                {
                    EventScript? requested;
                    if (partyRequest)
                    {
                        try
                        {
                            requested = ReadNativePartyRequestPointer(target.Index, selector, Scene).Script;
                        }
                        catch (NotSupportedException)
                        {
                            return false;
                        }
                    }
                    else
                    {
                        requested = target.Scripts.SingleOrDefault(script => script.Id == unchecked((ushort)selector));
                    }
                    if (requested is null)
                    {
                        return false;
                    }
                    pending.Enqueue((target.Index, requested, requested.Start));
                }
            }
            else if (!IsAbsencePassiveOperation(operation))
            {
                return false;
            }
            if (operation.Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF)
            {
                pending.Enqueue((current.ObjectId, current.Script, JsmProgram.JumpTarget(current.Position, operation.Parameter)));
            }
            if (operation.Opcode != Jsm.Opcode.JMP)
            {
                pending.Enqueue((current.ObjectId, current.Script, current.Position + 1));
            }
        }
        return true;
    }

    private bool IsAbsencePassiveOperation(JsmOperation operation)
    {
        if (IsAbsenceMemoryRead(operation.Opcode))
        {
            int width = NativeMemoryWidth(operation.Opcode);
            NativeEventMemoryOwner owner = ResolveMemoryOwner(operation.Parameter, width);
            // Completed native field initialization proves the1024..1279 reset bank, including its implicit zero bytes.
            bool resetLocal = operation.Parameter >= 1024 && operation.Parameter + width <= 1280;
            return owner == NativeEventMemoryOwner.Generic && (resetLocal || EventMemory.HasRepresentedExactBytes(operation.Parameter, width));
        }
        if (operation.Opcode is Jsm.Opcode.POPM_B or Jsm.Opcode.POPM_W or Jsm.Opcode.POPM_L)
        {
            int width = NativeMemoryWidth(operation.Opcode);
            return operation.Parameter >= 1024 && operation.Parameter + width <= 1280 && ResolveMemoryOwner(operation.Parameter, width) == NativeEventMemoryOwner.Generic;
        }
        if (operation.Opcode == Jsm.Opcode.CAL)
        {
            return operation.Parameter is 0 or 1 or 2 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 16 or 17;
        }
        return operation.Opcode is Jsm.Opcode.LBL or Jsm.Opcode.NOP or Jsm.Opcode.PSHN_L or Jsm.Opcode.PSHI_L or Jsm.Opcode.POPI_L or Jsm.Opcode.JMP or Jsm.Opcode.JPF or Jsm.Opcode.WAIT or Jsm.Opcode.MSPEED or Jsm.Opcode.MOVE or Jsm.Opcode.ANIMEKEEP or Jsm.Opcode.RCANIMEKEEP or Jsm.Opcode.CANIMEKEEP or Jsm.Opcode.ANIMESYNC;
    }

    private bool TryAbsenceRequestTargets(EventScript script, int index, out EventObject[] targets, out int selector, out bool partyRequest)
    {
        targets = [];
        selector = 0;
        JsmOperation operation = program!.Operations[index];
        partyRequest = operation.Opcode is Jsm.Opcode.PREQ or Jsm.Opcode.PREQSW or Jsm.Opcode.PREQEW;
        if (index < script.Start + 2 || program.Operations[index - 1].Opcode != Jsm.Opcode.PSHN_L || program.Operations[index - 2].Opcode != Jsm.Opcode.PSHN_L || script.ReachableOperations.Any(position => program.Operations[position].Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF && JsmProgram.JumpTarget(position, program.Operations[position].Parameter) >= index - 1 && JsmProgram.JumpTarget(position, program.Operations[position].Parameter) <= index))
        {
            return false;
        }
        selector = program.Operations[index - 1].Parameter;
        if (partyRequest)
        {
            if ((uint)operation.Parameter >= 3)
            {
                return false;
            }
            targets = program.NativeActorObjects.Select(id => program.Objects[id]).ToArray();
        }
        else
        {
            if ((uint)operation.Parameter >= program.NativeObjects.Count)
            {
                return false;
            }
            targets = [program.Objects[program.NativeObjects[operation.Parameter]]];
        }
        int priority = program.Operations[index - 2].Parameter;
        return targets.Length != 0 && targets.All(target => UnsupportedRequestSlot(target.Index, priority, operation.Opcode, out _, out _) is null);
    }

    private ImmutableArray<NativePersistentPredicateRead>? ReadAbsenceInitializationGuards()
    {
        List<NativePersistentPredicateRead> reads = [new("PSHM_L", 104, 4)];
        if (services.SeeD is not null)
        {
            reads.Add(new("PSHSM_W", 184, 2));
        }
        List<NativePersistentPredicateRead> protectedReads = [.. reads];
        HashSet<int> nativeActors = program!.NativeActorObjects.ToHashSet();
        HashSet<int> excluded = program.Objects.Where(obj => nativeActors.Contains(obj.Index) && obj.Scripts[0].ReachableOperations.Any(index => program.Operations[index].Opcode == Jsm.Opcode.SETPC) && !InitializationNeedsAvailabilityGuards(obj.Scripts[0])).Select(obj => obj.Index).ToHashSet();
        foreach (EventObject obj in program!.Objects)
        {
            EventScript init = obj.Scripts[0];
            if (!init.ReachableOperations.Any(index => program.Operations[index].Opcode == Jsm.Opcode.SETPC))
            {
                continue;
            }
            foreach (int index in init.ReachableOperations)
            {
                JsmOperation operation = program.Operations[index];
                if (IsAbsenceMemoryRead(operation.Opcode))
                {
                    if (IsAbsenceLocalCounterUpdate(init, index))
                    {
                        continue;
                    }
                    NativePersistentPredicateRead descriptor = new(operation.Opcode.ToString(), operation.Parameter, NativeMemoryWidth(operation.Opcode));
                    protectedReads.Add(descriptor);
                    bool omitted = excluded.Contains(obj.Index) && !IsSharedActorRead(descriptor, excluded);
                    if (!TryPersistentPredicateOperation(descriptor, out _, requireRepresentation: !omitted))
                    {
                        return null;
                    }
                    if (omitted)
                    {
                        continue;
                    }
                    reads.Add(descriptor);
                }
                else if (operation.Opcode is Jsm.Opcode.POPM_B or Jsm.Opcode.POPM_W or Jsm.Opcode.POPM_L)
                {
                    if (!IsAbsenceLocalCounterUpdate(init, index - 3))
                    {
                        return null;
                    }
                }
                else if (!IsAbsenceBindingInitializationOperation(operation))
                {
                    return null;
                }
            }
        }
        ImmutableArray<NativePersistentPredicateRead> result = reads.Distinct().OrderBy(read => read.Address).ThenBy(read => read.Width).ThenBy(read => read.Opcode, StringComparer.Ordinal).ToImmutableArray();
        return AbsenceInitializationPreservesGuards(protectedReads.Distinct().ToImmutableArray()) ? result : null;
    }

    private bool IsSharedActorRead(NativePersistentPredicateRead read, HashSet<int> excluded)
    {
        foreach (EventObject obj in program!.Objects.Where(obj => !excluded.Contains(obj.Index)))
        {
            foreach (int index in obj.Scripts.SelectMany(script => script.ReachableOperations).Distinct())
            {
                JsmOperation operation = program.Operations[index];
                if (IsAbsenceMemoryRead(operation.Opcode) || operation.Opcode is Jsm.Opcode.POPM_B or Jsm.Opcode.POPM_W or Jsm.Opcode.POPM_L)
                {
                    int width = NativeMemoryWidth(operation.Opcode);
                    if (operation.Parameter < read.Address + read.Width && read.Address < operation.Parameter + width)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private bool InitializationNeedsAvailabilityGuards(EventScript script)
    {
        if (!script.ReachableOperations.Any(index => program!.Operations[index].Opcode == Jsm.Opcode.SETPC))
        {
            return false;
        }
        // A bypassed nonparty SETPC can leave an active NPC. Exclude guards only after every path proves inactivity.
        Stack<(int Position, bool Inactive, bool Leaving)> pending = new();
        Dictionary<(int Position, bool Inactive), byte> visited = [];
        pending.Push((script.Start, false, false));
        bool returned = false;
        while (pending.TryPop(out var current))
        {
            var key = (current.Position, current.Inactive);
            if (current.Leaving)
            {
                visited[key] = 2;
                continue;
            }
            if (visited.TryGetValue(key, out byte status))
            {
                if (status == 1)
                {
                    return true;
                }
                continue;
            }
            if (!script.ContainsOperation(current.Position))
            {
                return true;
            }
            JsmOperation operation = program!.Operations[current.Position];
            if (operation.Opcode == Jsm.Opcode.RET)
            {
                if (!current.Inactive)
                {
                    return true;
                }
                returned = true;
                visited[key] = 2;
                continue;
            }
            bool inactive = current.Inactive;
            if (operation.Opcode == Jsm.Opcode.SETPC)
            {
                int index = current.Position;
                if (!script.ContainsOperation(index - 1) || program.Operations[index - 1].Opcode != Jsm.Opcode.PSHN_L || script.ReachableOperations.Any(position => program.Operations[position].Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF && JsmProgram.JumpTarget(position, program.Operations[position].Parameter) == index) || Scene.Party.Contains(unchecked((byte)program.Operations[index - 1].Parameter)))
                {
                    return true;
                }
                inactive = true;
            }
            else if (operation.Opcode == Jsm.Opcode.UNUSE)
            {
                inactive = true;
            }
            else if (!IsAbsenceBindingInitializationOperation(operation))
            {
                return true;
            }
            visited[key] = 1;
            pending.Push((current.Position, current.Inactive, true));
            bool? partyCondition = operation.Opcode == Jsm.Opcode.JPF ? ReadInitializationPartyCondition(script, current.Position) : null;
            if (operation.Opcode == Jsm.Opcode.JMP || operation.Opcode == Jsm.Opcode.JPF && partyCondition is not true)
            {
                pending.Push((JsmProgram.JumpTarget(current.Position, operation.Parameter), inactive, false));
            }
            if (operation.Opcode != Jsm.Opcode.JMP && (operation.Opcode != Jsm.Opcode.JPF || partyCondition is not false))
            {
                pending.Push((current.Position + 1, inactive, false));
            }
        }
        return !returned;
    }

    private bool? ReadInitializationPartyCondition(EventScript script, int index)
    {
        int first = index - 5;
        if (first < 0 || Enumerable.Range(first, 6).Any(position => !script.ContainsOperation(position)) || program!.Operations[first].Opcode != Jsm.Opcode.PSHN_L || program.Operations[first + 1].Opcode != Jsm.Opcode.ISPARTY || program.Operations[first + 2].Opcode != Jsm.Opcode.PSHI_L || program.Operations[first + 2].Parameter != 0 || program.Operations[first + 3].Opcode != Jsm.Opcode.PSHN_L || program.Operations[first + 3].Parameter != 0 || program.Operations[first + 4].Opcode != Jsm.Opcode.CAL || program.Operations[first + 4].Parameter != 8 || script.ReachableOperations.Any(position => program.Operations[position].Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF && JsmProgram.JumpTarget(position, program.Operations[position].Parameter) > first && JsmProgram.JumpTarget(position, program.Operations[position].Parameter) <= index))
        {
            return null;
        }
        return Scene.Party.IndexOf(unchecked((byte)program.Operations[first].Parameter)) >= 0;
    }

    private static bool IsAbsenceBindingInitializationOperation(JsmOperation operation)
    {
        return IsAbsenceMemoryRead(operation.Opcode) || operation.Opcode is Jsm.Opcode.LBL or Jsm.Opcode.NOP or Jsm.Opcode.RET or Jsm.Opcode.PSHN_L or Jsm.Opcode.PSHI_L or Jsm.Opcode.CAL or Jsm.Opcode.JMP or Jsm.Opcode.JPF or Jsm.Opcode.SETMODEL or Jsm.Opcode.BASEANIME or Jsm.Opcode.LADDERANIME or Jsm.Opcode.SETPC or Jsm.Opcode.ISPARTY or Jsm.Opcode.UNUSE;
    }

    private bool AbsenceInitializationPreservesGuards(ImmutableArray<NativePersistentPredicateRead> reads)
    {
        foreach (EventObject obj in program!.Objects)
        {
            foreach (int index in obj.Scripts[0].ReachableOperations)
            {
                JsmOperation operation = program.Operations[index];
                if (operation.Opcode is Jsm.Opcode.POPM_B or Jsm.Opcode.POPM_W or Jsm.Opcode.POPM_L or Jsm.Opcode.SETDRAWPOINT or Jsm.Opcode.Unknown16)
                {
                    // 523030 publishes bytes240/241; 5230A0 publishes byte242.
                    int address = operation.Opcode == Jsm.Opcode.SETDRAWPOINT ? 240 : operation.Opcode == Jsm.Opcode.Unknown16 ? 242 : operation.Parameter;
                    int width = operation.Opcode == Jsm.Opcode.SETDRAWPOINT ? 2 : operation.Opcode == Jsm.Opcode.Unknown16 ? 1 : NativeMemoryWidth(operation.Opcode);
                    if (reads.Any(read => address < read.Address + read.Width && read.Address < address + width))
                    {
                        return false;
                    }
                }
                else if (!IsAbsenceInitializationOperation(operation))
                {
                    // Requests, indirect publishers and unknown native effects cannot be omitted from an entry guard proof.
                    return false;
                }
            }
        }
        return true;
    }

    private static bool IsAbsenceInitializationOperation(JsmOperation operation)
    {
        return IsAbsenceMemoryRead(operation.Opcode) || operation.Opcode is Jsm.Opcode.POPM_B or Jsm.Opcode.POPM_W or Jsm.Opcode.POPM_L or Jsm.Opcode.SETDRAWPOINT or Jsm.Opcode.Unknown16 or Jsm.Opcode.LBL or Jsm.Opcode.NOP or Jsm.Opcode.RET or Jsm.Opcode.PSHN_L or Jsm.Opcode.PSHI_L or Jsm.Opcode.CAL or Jsm.Opcode.JMP or Jsm.Opcode.JPF or Jsm.Opcode.SETMODEL or Jsm.Opcode.BASEANIME or Jsm.Opcode.LADDERANIME or Jsm.Opcode.SETPC or Jsm.Opcode.ISPARTY or Jsm.Opcode.UNUSE or Jsm.Opcode.POLYCOLORALL or Jsm.Opcode.FADEIN or Jsm.Opcode.MUSICVOLTRANS or Jsm.Opcode.EFFECTLOAD or Jsm.Opcode.EFFECTPLAY or Jsm.Opcode.SET3 or Jsm.Opcode.SETLINE or Jsm.Opcode.LINEON or Jsm.Opcode.LINEOFF or Jsm.Opcode.PREMAPJUMP or Jsm.Opcode.RND or Jsm.Opcode.HIDE or Jsm.Opcode.DIR or Jsm.Opcode.SHADELEVEL or Jsm.Opcode.THROUGHOFF or Jsm.Opcode.TALKON or Jsm.Opcode.TALKOFF or Jsm.Opcode.PUSHON or Jsm.Opcode.PUSHOFF or Jsm.Opcode.PUSHRADIUS or Jsm.Opcode.SESTOP or Jsm.Opcode.SETPLACE or Jsm.Opcode.THROUGHON;
    }

    private bool IsAbsenceLocalCounterUpdate(EventScript script, int index)
    {
        if (index < script.Start || index + 3 >= program!.Operations.Count || Enumerable.Range(index, 4).Any(position => !script.ContainsOperation(position)))
        {
            return false;
        }
        JsmOperation read = program.Operations[index];
        JsmOperation literal = program.Operations[index + 1];
        JsmOperation calculation = program.Operations[index + 2];
        JsmOperation store = program.Operations[index + 3];
        Jsm.Opcode? matchingStore = read.Opcode switch
        {
            Jsm.Opcode.PSHM_B or Jsm.Opcode.PSHSM_B => Jsm.Opcode.POPM_B,
            Jsm.Opcode.PSHM_W or Jsm.Opcode.PSHSM_W => Jsm.Opcode.POPM_W,
            Jsm.Opcode.PSHM_L or Jsm.Opcode.PSHSM_L => Jsm.Opcode.POPM_L,
            _ => null
        };
        return matchingStore is not null && read.Parameter >= 1024 && read.Parameter + NativeMemoryWidth(read.Opcode) <= 1280 && literal.Opcode == Jsm.Opcode.PSHN_L && calculation.Opcode == Jsm.Opcode.CAL && calculation.Parameter == 0 && store.Opcode == matchingStore && store.Parameter == read.Parameter && !script.ReachableOperations.Any(position => program.Operations[position].Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF && JsmProgram.JumpTarget(position, program.Operations[position].Parameter) > index && JsmProgram.JumpTarget(position, program.Operations[position].Parameter) <= index + 3);
    }

    private static bool IsAbsenceMemoryRead(Jsm.Opcode opcode) => opcode is Jsm.Opcode.PSHM_B or Jsm.Opcode.PSHSM_B or Jsm.Opcode.PSHM_W or Jsm.Opcode.PSHSM_W or Jsm.Opcode.PSHM_L or Jsm.Opcode.PSHSM_L;
    private static bool IsAbsenceRequest(Jsm.Opcode opcode) => opcode is Jsm.Opcode.REQ or Jsm.Opcode.REQSW or Jsm.Opcode.REQEW or Jsm.Opcode.PREQ or Jsm.Opcode.PREQSW or Jsm.Opcode.PREQEW;
}
