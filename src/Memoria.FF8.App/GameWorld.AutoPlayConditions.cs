using System.Collections.Immutable;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;

namespace Memoria.FF8;

internal sealed record AutoPlayVisitGuard(int Version, int FieldId, string ProgramHash, ImmutableArray<NativePersistentPredicateRead> Reads, string Fingerprint)
{
    internal const int CurrentVersion = 4;
}

internal sealed partial class GameWorld
{
    private byte[]? autoPlayConditionSource;
    private JsmProgram? autoPlayConditionProgram;
    private string? autoPlayConditionProgramHash;
    private int[] autoPlayInitializationConditionReads = [];
    private int[] autoPlayNavigationConditionReads = [];
    private readonly Dictionary<(string Event, int Object), int[]> autoPlayConditionReads = [];

    internal EventPredicateState ReadAutoPlayConditions(string eventId, int objectId)
    {
        if (Field is null || !HasCurrentFieldAllocation)
        {
            return Events.ReadPredicateState([]);
        }
        EnsureAutoPlayConditionSource();
        return Events.ReadPredicateState(ReadAutoPlayConditionOperations(eventId, objectId));
    }

    internal EventPredicateState? ProjectAutoPlayPersistentByteWrite(string eventId, int objectId, NativePersistentPredicateRead predicate, int value)
    {
        if (Field is null || !HasCurrentFieldAllocation)
        {
            return null;
        }
        EnsureAutoPlayConditionSource();
        return Events.ProjectPersistentByteWrite(ReadAutoPlayConditionOperations(eventId, objectId), predicate, value);
    }

    internal AutoPlayVisitGuard? CaptureAutoPlayVisitGuard(IReadOnlyList<AutoPlayTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (Field is null || !HasCurrentFieldAllocation)
        {
            return null;
        }
        EnsureAutoPlayConditionSource();
        IEnumerable<int> reads = autoPlayInitializationConditionReads.Concat(targets.SelectMany(target => ReadAutoPlayConditionOperations(target.CoverageId, target.ObjectId)));
        return CaptureAutoPlayVisitGuard(Events, autoPlayConditionProgramHash!, reads);
    }

    private string? CaptureAutoPlayNavigationStateFingerprint()
    {
        EnsureAutoPlayConditionSource();
        EventPredicateState represented = Events.ReadPredicateState(autoPlayNavigationConditionReads, includeParty: false);
        var reads = represented.Values.Select(value => new NativePersistentPredicateRead(value.Opcode, value.Address, value.Width)).Distinct().Where(read => Events.ReadPersistentPredicateValue(read).HasValue).ToArray();
        if (Events.ReadPersistentPredicateFingerprint(reads) is not string fingerprint)
        {
            return null;
        }
        var bindings = Events.Scene.PartyBindingMemory;
        string identity = $"{fingerprint}|player:{Events.PlayerActor?.ObjectId}|bindings:{bindings?.At(0)},{bindings?.At(1)},{bindings?.At(2)}";
        return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
    }

    internal static AutoPlayVisitGuard? CaptureAutoPlayVisitGuard(EventEngine events, byte[] originalJsm, IReadOnlyList<AutoPlayTarget> targets)
    {
        JsmProgram program = JsmProgram.Read(originalJsm);
        IEnumerable<int> reads = DiscoverAutoPlayInitializationConditionReads(program).Concat(targets.SelectMany(target => DiscoverAutoPlayConditionReads(program, target.CoverageId, target.ObjectId)));
        return CaptureAutoPlayVisitGuard(events, Convert.ToHexString(SHA256.HashData(originalJsm)), reads);
    }

    private static AutoPlayVisitGuard? CaptureAutoPlayVisitGuard(EventEngine events, string programHash, IEnumerable<int> operations)
    {
        ImmutableArray<NativePersistentPredicateRead> reads = events.ReadPersistentSurveyPredicates(operations.Distinct().ToArray()).OrderBy(read => read.Address).ThenBy(read => read.Width).ThenBy(read => read.Opcode, StringComparer.Ordinal).ToImmutableArray();
        string? fingerprint = events.ReadPersistentSurveyFingerprint(reads);
        return fingerprint is null ? null : new AutoPlayVisitGuard(AutoPlayVisitGuard.CurrentVersion, events.FieldId, programHash, reads, fingerprint);
    }

    private void EnsureAutoPlayConditionSource()
    {
        if (ReferenceEquals(autoPlayConditionSource, Field!.Jsm))
        {
            return;
        }
        autoPlayConditionSource = Field.Jsm;
        autoPlayConditionProgram = JsmProgram.Read(Field.Jsm, Field.ScriptActors.Count);
        autoPlayConditionProgramHash = Convert.ToHexString(SHA256.HashData(Field.Jsm));
        autoPlayInitializationConditionReads = DiscoverAutoPlayInitializationConditionReads(autoPlayConditionProgram);
        autoPlayNavigationConditionReads = DiscoverAutoPlayConditionReads(autoPlayConditionProgram, autoPlayConditionProgram.Objects.SelectMany(obj => obj.Scripts));
        autoPlayConditionReads.Clear();
    }

    private int[] ReadAutoPlayConditionOperations(string eventId, int objectId)
    {
        if (!autoPlayConditionReads.TryGetValue((eventId, objectId), out int[]? operations))
        {
            operations = DiscoverAutoPlayConditionReads(autoPlayConditionProgram!, eventId, objectId);
            autoPlayConditionReads[(eventId, objectId)] = operations;
        }
        return operations;
    }

    internal static int[] DiscoverAutoPlayConditionReads(JsmProgram program, string eventId, int objectId)
    {
        // NG-126: The drifter's initial placement determines whether the pub exit is reachable.
        if (eventId == "912:gateway:0" && program.Objects.Count > 11 && program.Objects[11].Scripts.FirstOrDefault() is { Id: 74 } drifter &&
            FindAutoPlayPlacementRead(program, drifter, 528) is int placement)
        {
            return [placement];
        }
        List<EventScript> roots = [];
        if ((uint)objectId < program.Objects.Count)
        {
            EventObject obj = program.Objects[objectId];
            string kind = eventId.Split(':').ElementAtOrDefault(1) ?? string.Empty;
            if (kind == "line")
            {
                roots.AddRange(obj.Scripts.Skip(3).Take(5));
            }
            else
            {
                int root = kind == "push" ? 3 : 2;
                if (root < obj.Scripts.Count)
                {
                    roots.Add(obj.Scripts[root]);
                }
            }
        }
        return DiscoverAutoPlayConditionReads(program, roots);
    }

    private static int? FindAutoPlayPlacementRead(JsmProgram program, EventScript initializer, int address)
    {
        int[] matches = initializer.ReachableOperations.Where(IsPlacementRead).Take(2).ToArray();
        return matches is [int read] ? read : null;

        bool IsPlacementRead(int index)
        {
            if (!Enumerable.Range(index, 4).All(initializer.ContainsOperation) ||
                program.Operations[index] is not { Opcode: Jsm.Opcode.PSHM_W } operand || operand.Parameter != address ||
                program.Operations[index + 1].Opcode != Jsm.Opcode.PSHN_L ||
                program.Operations[index + 2] is not { Opcode: Jsm.Opcode.CAL, Parameter: 9 } ||
                program.Operations[index + 3] is not { Opcode: Jsm.Opcode.JPF } branch)
            {
                return false;
            }
            int inactive = JsmProgram.JumpTarget(index + 3, branch.Parameter);
            int first = index + 4;
            return inactive > first && initializer.ContainsOperation(inactive) && program.Operations[inactive].Opcode == Jsm.Opcode.UNUSE &&
                Enumerable.Range(first, inactive - first).Any(operation => initializer.ContainsOperation(operation) && program.Operations[operation].Opcode == Jsm.Opcode.SET3);
        }
    }

    private static int[] DiscoverAutoPlayInitializationConditionReads(JsmProgram program)
    {
        return DiscoverAutoPlayConditionReads(program, program.Objects.Where(obj => obj.Scripts.Count != 0).Select(obj => obj.Scripts[0]));
    }

    private static int[] DiscoverAutoPlayConditionReads(JsmProgram program, IEnumerable<EventScript> roots)
    {
        return roots.SelectMany(root => AutoPlayScriptClosure(program, root)).Distinct().Where(index => program.Operations[index].Opcode is Jsm.Opcode.PSHM_B or Jsm.Opcode.PSHSM_B or Jsm.Opcode.PSHM_W or Jsm.Opcode.PSHSM_W or Jsm.Opcode.PSHM_L or Jsm.Opcode.PSHSM_L).Where(index => !IsAutoPlaySelfUpdateRead(program, index)).Order().ToArray();
    }

    private static bool IsAutoPlaySelfUpdateRead(JsmProgram program, int index)
    {
        if (index + 3 >= program.Operations.Count)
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
        if (literal.Opcode != Jsm.Opcode.PSHN_L || calculation.Opcode != Jsm.Opcode.CAL || calculation.Parameter != 0 || store.Opcode != matchingStore || store.Parameter != read.Parameter)
        {
            return false;
        }

        // This exact stack-balanced addition sends the read only to its own typed store.
        // Other reads of the same bytes remain dependencies, including in requested scripts.
        return program.Objects.Any(obj => obj.Scripts.Any(script => script.ContainsOperation(index) && script.ContainsOperation(index + 1) && script.ContainsOperation(index + 2) && script.ContainsOperation(index + 3)));
    }
}
