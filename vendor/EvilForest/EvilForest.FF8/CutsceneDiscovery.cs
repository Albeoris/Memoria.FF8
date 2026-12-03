namespace EvilForest.FF8;

public sealed record CutsceneCandidate(string Field, string Id, int EntryScript, int EntryOperation, IReadOnlyList<int> ExitOperations, IReadOnlyList<int> ParticipantScripts, IReadOnlyList<string> Evidence)
{
    public bool Authored => InlineEnd.HasValue;
    public IReadOnlyList<int> AuthoredRoleScripts { get; init; } = [];

    // An editable inline range requires unique, contiguous ownership in the native operation table.
    internal int? InlineEnd { get; init; }
}

internal sealed class CutsceneDiscovery
{
    private readonly JsmFile _file;
    private readonly string _name;
    private readonly List<int>?[] _incoming;
    private readonly int[] _nativeGroups;
    private readonly Dictionary<(int Group, int Label), int> _requestTargets;
    private readonly int[] _operationScripts;
    private readonly bool[] _reachable;

    private CutsceneDiscovery(JsmFile file, string name)
    {
        _file = file;
        _name = name;
        _nativeGroups = file.NativeGroups();
        _requestTargets = file.RequestTargets();
        _operationScripts = Enumerable.Repeat(-1, file.Code.Length).ToArray();
        for (int script = 0; script < file.Scripts.Length; script++)
        {
            int end = script + 1 == file.Scripts.Length ? file.End.Position : file.Scripts[script + 1].Position;
            Array.Fill(_operationScripts, script, file.Scripts[script].Position, end - file.Scripts[script].Position);
        }
        _incoming = new List<int>?[file.Code.Length];
        for (int index = 0; index < file.Code.Length; index++)
        {
            foreach (int target in Successors(index))
            {
                (_incoming[target] ??= []).Add(index);
            }
        }
        _reachable = new bool[file.Code.Length];
        var pending = new Queue<int>(file.Scripts.Select(script => script.Position));
        while (pending.TryDequeue(out int index))
        {
            if ((uint)index >= _reachable.Length || _reachable[index])
            {
                continue;
            }
            _reachable[index] = true;
            foreach (int target in Successors(index))
            {
                pending.Enqueue(target);
            }
        }
    }

    public static IReadOnlyList<CutsceneCandidate> Discover(JsmFile file, string name)
    {
        return file.HasClassicOpcodeProfile ? new CutsceneDiscovery(file, name).Discover() : [];
    }

    private IReadOnlyList<CutsceneCandidate> Discover()
    {
        var candidates = new List<CutsceneCandidate>();
        int inlineEnd = -1;
        for (int index = 0; index < _file.Code.Length; index++)
        {
            if (!_reachable[index] || _operationScripts[index] < 0 || index < inlineEnd)
            {
                continue;
            }
            Opcode opcode = _file.Code[index].Opcode;
            CutsceneCandidate? candidate = opcode switch
            {
                Opcode.UCOFF => Inspect(index, index, "Control", null),
                Opcode.MOVIEREADY => Inspect(OperandStart(index, 2), index, "Movie", null),
                Opcode.JPF when PhaseGuard(index) is string phase => Inspect(index - 3, index + 1, "PhaseTransfer", phase),
                _ => null,
            };
            if (candidate is not null)
            {
                candidates.Add(candidate);
                inlineEnd = candidate.InlineEnd ?? inlineEnd;
            }
        }
        return AssignExclusiveRoles(candidates.OrderBy(candidate => candidate.EntryOperation).ToArray());
    }

    private CutsceneCandidate[] AssignExclusiveRoles(CutsceneCandidate[] candidates)
    {
        if (!candidates.Any(candidate => candidate.Authored && candidate.ParticipantScripts.Count > 1))
        {
            return candidates;
        }
        var owners = _file.ScriptOwners();
        var blocked = new bool[_file.Scripts.Length];
        var callers = new List<int>?[_file.Scripts.Length];
        for (int position = 0; position < _file.Code.Length; position++)
        {
            Word operation = _file.Code[position];
            if (operation is { Opcode: Opcode.GJMP, Parameter: int global } && (uint)global < _file.Scripts.Length)
            {
                (callers[global] ??= []).Add(position);
            }
            if (Operations.Request(operation.Opcode) is not { } request)
            {
                continue;
            }
            int? selector = LiteralSelector(position);
            if (request.Party)
            {
                foreach (FieldGroup actor in _file.Groups.Where(group => group.Kind == GroupKind.Actor))
                {
                    if (selector is int local)
                    {
                        int target = unchecked((ushort)(actor.FirstScript + local));
                        if ((uint)target < _file.Scripts.Length)
                        {
                            blocked[target] = true;
                        }
                    }
                    else
                    {
                        return candidates;
                    }
                }
            }
            else if (operation.Parameter is int groupId && (uint)groupId < _nativeGroups.Length)
            {
                int group = _nativeGroups[groupId];
                if (selector is int label && _requestTargets.TryGetValue((group, label), out int target))
                {
                    (callers[target] ??= []).Add(position);
                }
                else if (selector is null)
                {
                    for (int script = 0; script < owners.Length; script++)
                    {
                        blocked[script] |= owners[script].Group == group;
                    }
                }
            }
        }
        var authoredEntries = candidates.Where(candidate => candidate.Authored).Select(candidate => candidate.EntryScript).ToHashSet();
        var assigned = new HashSet<int>();
        for (int index = 0; index < candidates.Length; index++)
        {
            CutsceneCandidate candidate = candidates[index];
            if (candidate.InlineEnd is not int end)
            {
                continue;
            }
            var roles = candidate.ParticipantScripts.Where(script =>
                owners[script].Local >= 4
                && _file.Groups[owners[script].Group].Kind == GroupKind.Actor
                && !authoredEntries.Contains(script)
                && !assigned.Contains(script)
                && !blocked[script]
                && callers[script] is { Count: > 0 }
                && HasPrivateBody(script)).ToHashSet();
            bool pruned;
            do
            {
                // A role is owned only if every use belongs to this scene or another retained role.
                pruned = roles.RemoveWhere(script => callers[script]!.Any(position => (position < candidate.EntryOperation || position >= end) && !roles.Contains(_operationScripts[position]))) != 0;
            }
            while (pruned);
            assigned.UnionWith(roles);
            candidates[index] = candidate with { AuthoredRoleScripts = roles.Order().ToArray() };
        }
        return candidates;
    }

    private bool HasPrivateBody(int script)
    {
        int start = _file.Scripts[script].Position;
        int end = script + 1 == _file.Scripts.Length ? _file.End.Position : _file.Scripts[script + 1].Position;
        if (end - start < 2 || _file.Code[start].Opcode != Opcode.LBL)
        {
            return false;
        }
        for (int position = start; position < end; position++)
        {
            if (_incoming[position]?.Any(source => _operationScripts[source] != script) == true)
            {
                return false;
            }
        }
        return true;
    }

    private CutsceneCandidate? Inspect(int start, int seed, string kind, string? phase)
    {
        int rootScript = _operationScripts[start];
        if (rootScript < 0)
        {
            return null;
        }
        var pending = new Stack<int>([seed]);
        var region = new HashSet<int>(Enumerable.Range(start, seed - start));
        var exits = new SortedSet<int>();
        var participants = new SortedSet<int> { rootScript };
        var evidence = new SortedSet<string>(StringComparer.Ordinal);
        var unresolved = new SortedSet<string>(StringComparer.Ordinal);
        bool presentation = false;
        bool requests = false;
        bool movie = false;
        bool movieWait = false;
        bool transfer = false;
        bool unlock = false;
        bool openExit = false;
        bool nestedControl = false;
        if (phase is not null)
        {
            evidence.Add(phase);
        }
        while (pending.TryPop(out int index))
        {
            if (!region.Add(index))
            {
                continue;
            }
            if (index != seed && _file.Code[index].Opcode == Opcode.LBL && _operationScripts[index] != rootScript)
            {
                // A shared callable body can be followed by the report, but cannot move into the root score.
                openExit = true;
            }
            Opcode opcode = _file.Code[index].Opcode;
            switch (opcode)
            {
                case Opcode.UCOFF:
                    evidence.Add("Locks player control");
                    nestedControl |= index != seed;
                    break;
                case Opcode.UCON:
                    unlock = true;
                    evidence.Add("Restores player control");
                    break;
                case Opcode.AMES:
                case Opcode.AMESW:
                case Opcode.MES:
                case Opcode.MESW:
                case Opcode.RAMESW:
                    presentation = true;
                    evidence.Add("Dialogue");
                    break;
                case Opcode.ASK:
                case Opcode.AASK:
                    presentation = true;
                    evidence.Add("Choice");
                    break;
                case Opcode.MOVIEREADY:
                    if (TryLiteralOperands(index, 2) is int[] movieOperands)
                    {
                        evidence.Add(FormattableString.Invariant($"Prepares movie {movieOperands[0]}"));
                    }
                    break;
                case Opcode.MOVIE:
                    movie = true;
                    evidence.Add("Starts movie");
                    break;
                case Opcode.MOVIESYNC:
                    movieWait = true;
                    evidence.Add("Waits for the movie");
                    break;
                case Opcode.ANIMESYNC:
                case Opcode.MOVESYNC:
                case Opcode.FADESYNC:
                case Opcode.SCROLLSYNC:
                case Opcode.COLSYNC:
                case Opcode.WAIT:
                    presentation = true;
                    evidence.Add($"Waits at {opcode}");
                    break;
            }
            if (Operations.Request(opcode) is { } request)
            {
                requests = true;
                if (!TryAddRequest(index, request, participants))
                {
                    unresolved.Add(request.Party ? "Party-selected request target" : "Unresolved request target");
                }
                evidence.Add($"Request {request.Mode}");
            }
            if (opcode == Opcode.GJMP && _file.Code[index].Parameter is int call && (uint)call < _file.Scripts.Length)
            {
                participants.Add(call);
            }
            if (Operations.Write(opcode) is Storage storage && _file.Code[index].Parameter is int address && TryLiteralOperands(index, 1) is int[] write)
            {
                evidence.Add(FormattableString.Invariant($"Writes {storage} {address} = {write[0]}"));
            }
            if (IsTransfer(opcode))
            {
                transfer = true;
                evidence.Add(TransferEvidence(index));
            }
            if (IsTransfer(opcode) || opcode == Opcode.UCON && kind == "Control" || opcode is Opcode.RET or Opcode.HALT)
            {
                exits.Add(index);
                continue;
            }
            foreach (int target in Successors(index))
            {
                pending.Push(target);
            }
        }
        if (exits.Count == 0 || kind == "Movie" && !(movie && movieWait)
            || kind == "Control" && (!(unlock || transfer) || !(movie || requests || presentation))
            || kind == "PhaseTransfer" && !(transfer && requests && (presentation || movie)))
        {
            return null;
        }
        if (openExit)
        {
            evidence.Add("Reaches another native script entry");
        }
        evidence.UnionWith(unresolved);
        FindRoleRequests(participants, rootScript);
        int end = region.Max() + 1;
        bool contiguous = region.Count == end - start && region.All(index => _operationScripts[index] == rootScript);
        bool closed = contiguous && !nestedControl && _file.Scripts[rootScript].Position < start
            && region.Where(index => index != start).All(index => _incoming[index]?.All(region.Contains) != false);
        string id = FormattableString.Invariant($"{kind}_{rootScript}_{start}");
        return new CutsceneCandidate(_name, id, rootScript, start, exits.ToArray(), participants.ToArray(), evidence.ToArray())
        {
            InlineEnd = closed ? end : null,
        };
    }

    private void FindRoleRequests(SortedSet<int> participants, int rootScript)
    {
        var pending = new Queue<int>(participants.Where(script => script != rootScript));
        while (pending.TryDequeue(out int script))
        {
            int start = _file.Scripts[script].Position;
            int end = script + 1 == _file.Scripts.Length ? _file.End.Position : _file.Scripts[script + 1].Position;
            var visited = new HashSet<int>();
            var work = new Stack<int>([start]);
            while (work.TryPop(out int index))
            {
                if (index < start || index >= end || !visited.Add(index))
                {
                    continue;
                }
                if (Operations.Request(_file.Code[index].Opcode) is { } request)
                {
                    var target = new SortedSet<int>();
                    if (TryAddRequest(index, request, target) && participants.Add(target.Min))
                    {
                        pending.Enqueue(target.Min);
                    }
                }
                if (_file.Code[index] is { Opcode: Opcode.GJMP, Parameter: int call } && (uint)call < _file.Scripts.Length && participants.Add(call))
                {
                    pending.Enqueue(call);
                }
                foreach (int target in Successors(index))
                {
                    work.Push(target);
                }
            }
        }
    }

    private bool TryAddRequest(int index, (RequestMode Mode, bool Party) request, ISet<int> participants)
    {
        if (request.Party || _file.Code[index].Parameter is not int group || (uint)group >= _nativeGroups.Length || LiteralSelector(index) is not int label)
        {
            return false;
        }
        if (!_requestTargets.TryGetValue((_nativeGroups[group], label), out int pointer))
        {
            return false;
        }
        participants.Add(pointer);
        return true;
    }

    private int? LiteralSelector(int position)
    {
        return TryLiteralOperands(position, 1)?[0];
    }

    private int OperandStart(int index, int count)
    {
        return TryLiteralOperands(index, count) is null ? index : index - count;
    }

    private int[]? TryLiteralOperands(int index, int count)
    {
        int start = index - count;
        if (start < 0 || _operationScripts[start] != _operationScripts[index])
        {
            return null;
        }
        var arguments = new int[count];
        for (int current = start; current <= index; current++)
        {
            if (current != start && _incoming[current]?.Any(source => source != current - 1) == true)
            {
                return null;
            }
            if (current != index)
            {
                if (_file.Code[current] is not { Opcode: Opcode.PSHN_L, Parameter: int value })
                {
                    return null;
                }
                arguments[current - start] = value;
            }
        }
        return arguments;
    }

    private string? PhaseGuard(int index)
    {
        if (index < 3 || _operationScripts[index - 3] != _operationScripts[index]
            || _file.Code[index - 3].Parameter is not int address || Operations.Read(_file.Code[index - 3].Opcode) is not Storage storage || storage == Storage.Result
            || _file.Code[index - 2] is not { Opcode: Opcode.PSHN_L, Parameter: int phase }
            || _file.Code[index - 1] is not { Opcode: Opcode.CAL, Parameter: >= 6 and <= 11 } condition
            || _file.Code[index].Parameter is not int displacement || (uint)Word.BranchTarget(index, displacement) >= _file.Code.Length
            || Word.BranchTarget(index, displacement) <= index)
        {
            return null;
        }
        for (int current = index - 2; current <= index; current++)
        {
            if (_incoming[current]?.Any(source => source != current - 1) == true)
            {
                return null;
            }
        }
        return FormattableString.Invariant($"Phase guard {Operations.CalculationName(condition.Parameter!.Value)}({storage} {address}, {phase})");
    }

    private string TransferEvidence(int index)
    {
        Opcode opcode = _file.Code[index].Opcode;
        int operands = Operations.ArgumentCount(opcode);
        if (operands > 0 && opcode is Opcode.MAPJUMP or Opcode.MAPJUMP3 or Opcode.MAPJUMPO && TryLiteralOperands(index, operands) is int[] transition)
        {
            return FormattableString.Invariant($"Transfers to field {transition[0]}");
        }
        return $"Exits through {opcode}";
    }

    private IEnumerable<int> Successors(int index)
    {
        Word instruction = _file.Code[index];
        if (instruction.Opcode is Opcode.RET or Opcode.HALT || IsTransfer(instruction.Opcode))
        {
            yield break;
        }
        if (instruction.Opcode is Opcode.JMP or Opcode.JPF && instruction.Parameter is int relative)
        {
            int target = Word.BranchTarget(index, relative);
            if ((uint)target < _file.Code.Length)
            {
                yield return target;
            }
        }
        if (instruction.Opcode != Opcode.JMP && index + 1 < _file.Code.Length)
        {
            yield return index + 1;
        }
    }

    private static bool IsTransfer(Opcode opcode)
    {
        return opcode is Opcode.MAPJUMP or Opcode.MAPJUMP3 or Opcode.MAPJUMPO or Opcode.WORLDMAPJUMP or Opcode.DISCJUMP or Opcode.ENDING or Opcode.GAMEOVER;
    }
}
