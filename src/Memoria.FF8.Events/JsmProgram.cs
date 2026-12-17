using System.Buffers.Binary;
using System.Collections.Frozen;
using Albeoris.Games.FF8.Jsm;

namespace Memoria.FF8.Events;

public sealed record EventScript(int Id, int Start, int End, FrozenSet<int> ReachableOperations, FrozenSet<int> TerminalSuccessors)
{
    public bool ContainsOperation(int operation) => ReachableOperations.Contains(operation);

    public bool ContainsPosition(int position, bool complete) => ContainsOperation(position) || complete && TerminalSuccessors.Contains(position);
}
public sealed record NativeScriptPointer(int Index, int ObjectId, ushort RawPointer, EventScript Script);
public sealed record EventObject(int Index, int Label, IReadOnlyList<EventScript> Scripts, int? BackgroundModuleIndex = null, bool IsArea = false, bool IsDoor = false);

/// <summary>Validated bytecode ranges correlated with Albeoris's source-backed operations.</summary>
public sealed class JsmProgram
{
    private readonly Lazy<bool[]> inputQueryReachability;
    private readonly Lazy<bool[]> startQueryReachability;

    private JsmProgram(IReadOnlyList<EventObject> objects, IReadOnlyList<JsmOperation> operations, IReadOnlyList<int> nativeObjects, IReadOnlyList<int> nativeActorObjects, IReadOnlyList<NativeScriptPointer> nativeScriptPointers, int authoredActorCount)
    {
        Objects = objects;
        Operations = operations;
        NativeObjects = nativeObjects;
        NativeActorObjects = nativeActorObjects;
        AuthoredActorCount = authoredActorCount;
        NativeScriptPointers = nativeScriptPointers;
        inputQueryReachability = new(() => BuildInputQueryReachability(index => IsInputQuery(Operations[index].Opcode)));
        startQueryReachability = new(() => BuildInputQueryReachability(index => index > 0 && IsInputQuery(Operations[index].Opcode) && Operations[index - 1] is { Opcode: Jsm.Opcode.PSHN_L, Parameter: EventEngine.StartButton }));
    }

    public IReadOnlyList<EventObject> Objects { get; }
    public IReadOnlyList<JsmOperation> Operations { get; }
    public IReadOnlyList<int> NativeObjects { get; }
    public int NativeActorCount => NativeActorObjects.Count;
    public IReadOnlyList<int> NativeActorObjects { get; }
    public int AuthoredActorCount { get; }
    public IReadOnlyList<NativeScriptPointer> NativeScriptPointers { get; }

    internal static bool IsInputQuery(Jsm.Opcode opcode) => opcode is Jsm.Opcode.KEYSCAN or Jsm.Opcode.KEYSCAN2 or Jsm.Opcode.KEYON or Jsm.Opcode.KEYON2;

    internal bool CanReachInputQuery(int position) => (uint)position < Operations.Count && inputQueryReachability.Value[position];

    internal bool CanReachStartQuery(int position) => (uint)position < Operations.Count && startQueryReachability.Value[position];

    private bool[] BuildInputQueryReachability(Func<int, bool> isQuery)
    {
        List<int>?[] predecessors = new List<int>?[Operations.Count];
        bool[] reachable = new bool[Operations.Count];
        Queue<int> pending = new();
        for (int index = 0; index < Operations.Count; index++)
        {
            JsmOperation operation = Operations[index];
            if (isQuery(index))
            {
                reachable[index] = true;
                pending.Enqueue(index);
            }
            if (operation.Opcode is Jsm.Opcode.RET or Jsm.Opcode.HALT)
            {
                continue;
            }
            if (operation.Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF)
            {
                AddPredecessor(JumpTarget(index, operation.Parameter), index);
            }
            if (operation.Opcode == Jsm.Opcode.GJMP && (uint)operation.Parameter < NativeScriptPointers.Count)
            {
                AddPredecessor(NativeScriptPointers[operation.Parameter].Script.Start, index);
            }
            // A global call can poll in its target or after returning to the next instruction.
            if (operation.Opcode != Jsm.Opcode.JMP)
            {
                AddPredecessor(index + 1, index);
            }
        }
        while (pending.TryDequeue(out int position))
        {
            if (predecessors[position] is not { } incoming)
            {
                continue;
            }
            foreach (int predecessor in incoming)
            {
                if (!reachable[predecessor])
                {
                    reachable[predecessor] = true;
                    pending.Enqueue(predecessor);
                }
            }
        }
        return reachable;

        void AddPredecessor(int target, int source)
        {
            if ((uint)target < predecessors.Length)
            {
                (predecessors[target] ??= []).Add(source);
            }
        }
    }

    public NativeScriptPointer ResolveNativeRequestPointer(int objectId, int localSelector, IReadOnlyCollection<int> retainedActors)
    {
        return FindNativeRequestPointer(objectId, localSelector, retainedActors, out string? rejection) ?? throw new NotSupportedException(rejection);
    }

    public NativeScriptPointer? FindNativeRequestPointer(int objectId, int localSelector, IReadOnlyCollection<int> retainedActors)
    {
        return FindNativeRequestPointer(objectId, localSelector, retainedActors, out _);
    }

    private NativeScriptPointer? FindNativeRequestPointer(int objectId, int localSelector, IReadOnlyCollection<int> retainedActors, out string? rejection)
    {
        if (retainedActors.Distinct().Count() != retainedActors.Count || retainedActors.Any(id => !NativeActorObjects.Contains(id)) || (uint)objectId >= Objects.Count || !retainedActors.Contains(objectId) || !NativeActorObjects.Contains(objectId))
        {
            rejection = "Native request pointer requires its actually retained physical actor.";
            return null;
        }
        ushort pointer = unchecked((ushort)(Objects[objectId].Label + localSelector));
        if (pointer >= NativeScriptPointers.Count)
        {
            rejection = "Native request pointer lies outside the validated original script table.";
            return null;
        }
        NativeScriptPointer entry = NativeScriptPointers[pointer];
        bool admitted = (entry.RawPointer & 0x8000) != 0 || retainedActors.Any(id => (uint)id < Objects.Count && pointer >= Objects[id].Label && pointer <= Objects[id].Label + Objects[id].Scripts.Count);
        if (!admitted)
        {
            rejection = "Native request pointer has no executed instruction-copy allocation; an omitted table entry cannot select its original code.";
            return null;
        }
        rejection = null;
        return entry;
    }

    public static JsmProgram Read(byte[] content, int authoredActorCount = 0)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length < 8)
        {
            throw new InvalidDataException("JSM header is incomplete.");
        }
        int groupCount = content[0] + content[1] + content[2] + content[3];
        if ((uint)authoredActorCount > content[3])
        {
            throw new InvalidDataException("Authored actors do not fit the JSM actor directory.");
        }
        int scriptsOffset = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(4));
        int operationsOffset = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(6));
        if (8 + groupCount * 2 > scriptsOffset || scriptsOffset > operationsOffset || operationsOffset > content.Length || (content.Length - operationsOffset) % 4 != 0)
        {
            throw new InvalidDataException("JSM group, script or operation boundaries are invalid.");
        }
        int operationCount = (content.Length - operationsOffset) / 4;
        if (operationCount > ushort.MaxValue + 1)
        {
            throw new InvalidDataException("JSM operations exceed the original unsigned WORD instruction-pointer domain.");
        }
        IReadOnlyList<JsmOperation> operations = JsmDocument.ReadOperations(content);
        if (operations.Count != operationCount)
        {
            throw new InvalidDataException("Albeoris JSM operation count does not match the validated source.");
        }
        ushort[] groups = new ushort[groupCount];
        for (int index = 0; index < groupCount; index++)
        {
            groups[index] = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(8 + index * 2));
        }
        // Native 0x52BC00 consumes raw door groups before areas, then modules and objects.
        // Its pointer table puts objects first, followed by doors, modules and areas.
        ushort[] nativeGroups = groups.Skip(content[0] + content[1] + content[2]).Concat(groups.Take(content[1])).Concat(groups.Skip(content[0] + content[1]).Take(content[2])).Concat(groups.Skip(content[1]).Take(content[0])).ToArray();
        HashSet<ushort> areaGroups = groups.Skip(content[1]).Take(content[0]).ToHashSet();
        HashSet<ushort> doorGroups = groups.Take(content[1]).ToHashSet();
        Array.Sort(groups, (left, right) => (left >> 7).CompareTo(right >> 7));
        int scriptCount = groups.Sum(group => (group & 127) + 1);
        if (scriptsOffset + (scriptCount + 1) * 2 > operationsOffset)
        {
            throw new InvalidDataException("JSM script position table is incomplete.");
        }
        ushort[] rawScriptPointers = Enumerable.Range(0, scriptCount).Select(index => BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(scriptsOffset + index * 2))).ToArray();
        // A directory entry selects the first operation. Editors can relocate a body
        // while keeping the logical pointer index used by existing REQ and GJMP.
        int lastEnd = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(scriptsOffset + scriptCount * 2)) & 0x7FFF;
        int[] physicalStarts = rawScriptPointers.Select(pointer => pointer & 0x7FFF).Order().ToArray();
        Dictionary<int, int> physicalEnds = new(scriptCount);
        for (int index = 0; index < physicalStarts.Length; index++)
        {
            int start = physicalStarts[index];
            int end = index + 1 < physicalStarts.Length ? physicalStarts[index + 1] : lastEnd;
            if (start >= end || end > operationCount)
            {
                throw new InvalidDataException($"Invalid or overlapping JSM physical script range {start}..{end}.");
            }
            physicalEnds.Add(start, end);
        }
        List<EventObject> objects = [];
        List<NativeScriptPointer> nativeScriptPointers = [];
        HashSet<int> labels = [];
        int positionIndex = 0;
        foreach (ushort group in groups)
        {
            int label = group >> 7;
            List<EventScript> scripts = [];
            for (int index = 0; index <= (group & 127); index++)
            {
                int start = rawScriptPointers[positionIndex] & 0x7FFF;
                int end = physicalEnds[start];
                if (!labels.Add(label + index))
                {
                    throw new InvalidDataException($"Invalid or overlapping JSM script label/range {label + index}: {start}..{end}.");
                }
                ValidateScript(content, operationsOffset, label + index, start, end, operationCount);
                EventScript script = CreateScript(label + index, start, end, operations, rawScriptPointers);
                scripts.Add(script);
                nativeScriptPointers.Add(new NativeScriptPointer(positionIndex, objects.Count, BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(scriptsOffset + positionIndex * 2)), script));
                positionIndex++;
            }
            int moduleIndex = -1;
            for (int index = 0; index < content[2]; index++)
            {
                ushort rawModule = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(8 + (content[0] + content[1] + index) * 2));
                if ((rawModule >> 7) == label)
                {
                    moduleIndex = index;
                    break;
                }
            }
            objects.Add(new EventObject(objects.Count, label, scripts, moduleIndex < 0 ? null : moduleIndex, areaGroups.Contains(group), doorGroups.Contains(group)));
        }
        int[] nativeObjects = nativeGroups.Select(group => objects.Single(obj => obj.Label == group >> 7).Index).ToArray();
        int[] nativeActors = nativeObjects[..content[3]];
        if (authoredActorCount > 0)
        {
            int authoredStart = nativeActors.Length - authoredActorCount;
            int[] authored = nativeActors[authoredStart..];
            if (!authored.SequenceEqual(Enumerable.Range(objects.Count - authoredActorCount, authoredActorCount)))
            {
                throw new InvalidDataException("Authored actor groups must append to the stock logical object directory.");
            }
            // Stock numeric object references include actors, doors, modules and areas.
            // Keep every stock raw index and give authored groups a separate suffix.
            nativeObjects = nativeActors[..authoredStart].Concat(nativeObjects.Skip(nativeActors.Length)).Concat(authored).ToArray();
        }
        return new JsmProgram(objects, operations, nativeObjects, nativeActors, nativeScriptPointers, authoredActorCount);
    }

    public static int JumpTarget(int operation, int parameter) => unchecked((ushort)(operation + unchecked((short)parameter)));

    private static EventScript CreateScript(int label, int start, int end, IReadOnlyList<JsmOperation> operations, IReadOnlyList<ushort> rawScriptPointers)
    {
        HashSet<int> reachable = [];
        HashSet<int> terminalSuccessors = [];
        Stack<int> pending = new([start]);
        while (pending.TryPop(out int index))
        {
            if ((uint)index >= operations.Count)
            {
                throw new InvalidDataException($"JSM script {label} reaches operation {index} outside the original global code.");
            }
            if (!reachable.Add(index))
            {
                continue;
            }
            JsmOperation operation = operations[index];
            if (operation.Opcode is Jsm.Opcode.RET or Jsm.Opcode.HALT)
            {
                terminalSuccessors.Add(index + 1);
                continue;
            }
            if (operation.Opcode == Jsm.Opcode.GJMP)
            {
                if ((uint)operation.Parameter >= rawScriptPointers.Count || (rawScriptPointers[operation.Parameter] & 0x7FFF) >= operations.Count)
                {
                    throw new InvalidDataException($"JSM script {label} GJMP at {index} selects an invalid original global pointer.");
                }
                pending.Push(rawScriptPointers[operation.Parameter] & 0x7FFF);
            }
            if (operation.Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF)
            {
                pending.Push(JumpTarget(index, operation.Parameter));
            }
            if (operation.Opcode != Jsm.Opcode.JMP)
            {
                pending.Push(index + 1);
            }
        }
        return new EventScript(label, start, end, reachable.ToFrozenSet(), terminalSuccessors.ToFrozenSet());
    }

    private static void ValidateScript(byte[] content, int operationsOffset, int label, int start, int end, int operationCount)
    {
        for (int index = start; index < end; index++)
        {
            int encoded = BinaryPrimitives.ReadInt32LittleEndian(content.AsSpan(operationsOffset + index * 4));
            Jsm.Opcode opcode = (encoded & unchecked((int)0xFF000000)) == 0 ? (Jsm.Opcode)encoded : (Jsm.Opcode)((uint)encoded >> 24);
            int parameter = (encoded << 8) >> 8;
            if (index == start && opcode != Jsm.Opcode.LBL || index == end - 1 && opcode is not (Jsm.Opcode.RET or Jsm.Opcode.JMP or Jsm.Opcode.HALT))
            {
                throw new InvalidDataException($"JSM script {label} must begin with LBL and finish with a return, jump or halt.");
            }
            if (opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF)
            {
                int target = JumpTarget(index, parameter);
                if ((uint)target >= operationCount)
                {
                    throw new InvalidDataException($"JSM script {label} jump at {index} targets {target} outside the original global code.");
                }
            }
        }
    }
}
