namespace EvilForest.FF8;

public readonly record struct Group(int Index);

public enum RequestMode
{
    Try,
    WaitForStart,
    WaitForReturn,
}

public readonly struct Value
{
    internal Value(Word word, Value[]? arguments = null)
    {
        Word = word;
        Arguments = arguments;
    }

    internal Word Word { get; }
    internal Value[]? Arguments { get; }

    public static implicit operator Value(int constant)
    {
        return new Value(new Word(Opcode.PSHN_L, constant));
    }

    internal void Emit(List<Word> words)
    {
        if (Word.Parameter is null)
        {
            throw new InvalidDataException("A JSM operand must have an explicit value.");
        }
        if (Arguments is not null)
        {
            foreach (Value argument in Arguments)
            {
                argument.Emit(words);
            }
        }
        words.Add(Word);
    }
}

public static class Values
{
    public static Value Read(Storage storage, int address)
    {
        return new Value(new Word(Operations.Read(storage), address));
    }

    public static Value ReadActor(int actor)
    {
        return new Value(new Word(Opcode.PSHAC, actor));
    }

    public static Value Add(Value left, Value right)
    {
        return Binary(0, left, right);
    }

    public static Value Subtract(Value left, Value right)
    {
        return Binary(1, left, right);
    }

    public static Value Multiply(Value left, Value right)
    {
        return Binary(2, left, right);
    }

    public static Value Divide(Value left, Value right)
    {
        return Binary(3, left, right);
    }

    public static Value Modulo(Value left, Value right)
    {
        return Binary(4, left, right);
    }

    public static Value Negate(Value value)
    {
        return Unary(5, value);
    }

    public static Value Equal(Value left, Value right)
    {
        return Binary(6, left, right);
    }

    public static Value GreaterThan(Value left, Value right)
    {
        return Binary(7, left, right);
    }

    public static Value GreaterOrEqual(Value left, Value right)
    {
        return Binary(8, left, right);
    }

    public static Value LessThan(Value left, Value right)
    {
        return Binary(9, left, right);
    }

    public static Value LessOrEqual(Value left, Value right)
    {
        return Binary(10, left, right);
    }

    public static Value NotEqual(Value left, Value right)
    {
        return Binary(11, left, right);
    }

    public static Value BitAnd(Value left, Value right)
    {
        return Binary(12, left, right);
    }

    public static Value BitOr(Value left, Value right)
    {
        return Binary(13, left, right);
    }

    public static Value BitXor(Value left, Value right)
    {
        return Binary(14, left, right);
    }

    public static Value BitNot(Value value)
    {
        return Unary(15, value);
    }

    public static Value ShiftRight(Value left, Value right)
    {
        return Binary(16, left, right);
    }

    public static Value ShiftLeft(Value left, Value right)
    {
        return Binary(17, left, right);
    }


    internal static Value Calculate(int operation, Value[] operands)
    {
        if (Operations.CalculationArity(operation) != operands.Length)
        {
            throw new InvalidDataException($"Invalid number of operands for JSM calculation {operation}.");
        }
        return new Value(new Word(Opcode.CAL, operation), operands);
    }

    private static Value Unary(int operation, Value value)
    {
        return Calculate(operation, [value]);
    }

    private static Value Binary(int operation, Value left, Value right)
    {
        return Calculate(operation, [left, right]);
    }
}

/// <summary>Collects source declarations and resolves native addresses after their final layout is known.</summary>
public sealed partial class FieldWriter
{
    private readonly List<(GroupKind Kind, int? NativeBase)> _groups = [];
    private readonly List<Word> _code = [];
    internal int OperationCount => _code.Count;
    private readonly List<(Group Group, ScriptPointer Pointer, int? EntryId)> _scripts = [];
    private readonly Dictionary<string, int> _labels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _scriptNames = new(StringComparer.Ordinal);
    private readonly List<(int Position, string Target, int? BranchHighByte)> _fixups = [];
    private readonly List<(int Position, Group Group, string Script)> _requestFixups = [];
    private GroupEncoding _encoding;
    private int? _rawAreas;
    private int? _rawDoors;
    private bool _hasLayout;
    private ScriptPointer? _end;
    private bool _insideScript;

    public void Layout(GroupEncoding encoding, int? rawAreas = null, int? rawDoors = null)
    {
        if (_hasLayout || _groups.Count != 0 || _code.Count != 0 || !Enum.IsDefined(encoding) || rawAreas is < 0 or > 255 || rawDoors is < 0 or > 255)
        {
            throw new InvalidDataException("A JSM layout must be declared once, before the groups, and use valid category bytes.");
        }
        _hasLayout = true;
        _encoding = encoding;
        _rawAreas = rawAreas;
        _rawDoors = rawDoors;
    }

    public Group Group(GroupKind kind, string name, int? nativeBase = null)
    {
        if (_code.Count != 0 || !Enum.IsDefined(kind) || (_groups.Count > 0 && _groups[^1].Kind > kind))
        {
            throw new InvalidDataException("JSM groups must be declared in door, area, module, actor order before encoding any operation.");
        }
        var group = new Group(_groups.Count);
        _groups.Add((kind, nativeBase));
        return group;
    }

    public void Script(Group group, string name, bool callable, Action body, int? entryId = null)
    {
        BeginScript(group, name, callable, body, entryId ?? _scripts.Count);
    }

    public void RawScript(Group group, string name, bool callable, Action body)
    {
        BeginScript(group, name, callable, body, null);
    }

    private void BeginScript(Group group, string name, bool callable, Action body, int? entryId)
    {
        if (_insideScript || _end is not null || (uint)group.Index >= _groups.Count || !_scriptNames.TryAdd(name, _scripts.Count))
        {
            throw new InvalidDataException($"Invalid JSM script declaration '{name}'.");
        }
        Label(name);
        _scripts.Add((group, new ScriptPointer(_code.Count, callable), entryId));
        _insideScript = true;
        if (entryId is int nativeId)
        {
            Parameterized(Opcode.LBL, nativeId);
        }
        body();
        _insideScript = false;
    }

    public void End(bool callable = false)
    {
        if (_insideScript || _end is not null)
        {
            throw new InvalidDataException("The terminal JSM pointer must appear once outside all scripts.");
        }
        _end = new ScriptPointer(_code.Count, callable);
    }

    public void Cutscene(string name, Action score)
    {
        if (!_insideScript || string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidDataException("An inline cutscene must belong to a native script and have a name.");
        }
        score();
    }

    public void CutsceneRole(string name, Action score)
    {
        Cutscene(name, score);
    }

    public void Label(string name)
    {
        if (!_labels.TryAdd(name, _code.Count))
        {
            throw new InvalidDataException($"Duplicate JSM code label '{name}'.");
        }
    }

    public void Jump(string target, int? highByte = null)
    {
        AddFixup(Opcode.JMP, target, highByte);
    }

    public void IfFalse(Value condition, string target, int? highByte = null)
    {
        Push(condition);
        AddFixup(Opcode.JPF, target, highByte);
    }

    public void JumpIfStackFalse(string target, int? highByte = null)
    {
        AddFixup(Opcode.JPF, target, highByte);
    }

    public void CallScript(string target)
    {
        AddFixup(Opcode.GJMP, target, null);
    }

    private void AddFixup(Opcode opcode, string target, int? highByte)
    {
        if (highByte is < 0 or > 255)
        {
            throw new InvalidDataException("The branch extension must fit in one byte.");
        }
        _fixups.Add((_code.Count, target, highByte));
        _code.Add(new Word(opcode, 0));
    }

    public void Push(Value value)
    {
        value.Emit(_code);
    }

    public void Command(Opcode opcode, params Value[] operands)
    {
        Emit(new Word(opcode), operands);
    }

    public void Parameterized(Opcode opcode, int parameter, params Value[] operands)
    {
        Emit(new Word(opcode, parameter), operands);
    }

    public void ArchiveCommand(ArchiveOpcode opcode)
    {
        RequireArchiveLayout();
        _code.Add(new Word((Opcode)opcode));
    }

    public void ArchiveParameterized(ArchiveOpcode opcode, int parameter)
    {
        RequireArchiveLayout();
        _code.Add(new Word((Opcode)opcode, parameter));
    }

    public void ArchiveBranch(ArchiveOpcode opcode, string target, int? highByte = null)
    {
        RequireArchiveLayout();
        if (opcode is not (ArchiveOpcode.JMP or ArchiveOpcode.JPF))
        {
            throw new InvalidDataException($"Archival opcode {opcode} has no verified branch operand.");
        }
        AddFixup((Opcode)opcode, target, highByte);
    }

    private void RequireArchiveLayout()
    {
        if (_encoding == GroupEncoding.Packed && _rawAreas is null && _rawDoors is null)
        {
            throw new InvalidDataException("Archival opcodes require an archival JSM directory layout.");
        }
    }

    private void Emit(Word command, Value[] operands)
    {
        if (operands.Length != 0 && operands.Length != Operations.ArgumentCount(command.Opcode))
        {
            throw new InvalidDataException($"Invalid number of operands for JSM command {command.Opcode}.");
        }
        foreach (Value operand in operands)
        {
            Push(operand);
        }
        _code.Add(command);
    }

    public void Write(Storage storage, int address, Value value)
    {
        Parameterized(Operations.Write(storage), address, value);
    }

    public void Wait(Value frames)
    {
        Command(Opcode.WAIT, frames);
    }

    public void Return(int argument = 8)
    {
        Parameterized(Opcode.RET, argument);
    }

    public void SetPlayerControl(bool enabled)
    {
        Command(enabled ? Opcode.UCON : Opcode.UCOFF);
    }

    public void ShowMessage(Opcode mode, Value window, Value messageId, params Value[] position)
    {
        if (mode is not (Opcode.MES or Opcode.MESW or Opcode.AMES or Opcode.AMESW or Opcode.RAMESW))
        {
            throw new InvalidDataException($"{mode} does not open a JSM message.");
        }
        Command(mode, [window, messageId, .. position]);
    }

    public void Ask(Opcode mode, Value window, Value messageId, Value first, Value last, Value initial, Value cancel, params Value[] position)
    {
        if (mode is not (Opcode.ASK or Opcode.AASK))
        {
            throw new InvalidDataException($"{mode} does not open a JSM choice.");
        }
        Command(mode, [window, messageId, first, last, initial, cancel, .. position]);
    }

    public void SetModel(int modelId)
    {
        Parameterized(Opcode.SETMODEL, modelId);
    }

    public void SetPosition(int triangle, Value x, Value y, Value z)
    {
        Parameterized(Opcode.SET3, triangle, x, y, z);
    }

    public void SetBaseAnimation(int idle, Value run, Value walk)
    {
        Parameterized(Opcode.BASEANIME, idle, run, walk);
    }

    public void PlayAnimation(Opcode mode, int animationId, params Value[] range)
    {
        if (mode is not (Opcode.ANIME or Opcode.ANIMEKEEP or Opcode.CANIME or Opcode.CANIMEKEEP or Opcode.RANIME or Opcode.RANIMEKEEP or Opcode.RANIMELOOP or Opcode.RCANIME or Opcode.RCANIMEKEEP or Opcode.RCANIMELOOP))
        {
            throw new InvalidDataException($"{mode} does not play a JSM animation.");
        }
        Parameterized(mode, animationId, range);
    }

    public void LoadMusic(Value musicId)
    {
        Command(Opcode.MUSICLOAD, musicId);
    }

    public void PrepareMovie(Value movieId, Value mode)
    {
        Command(Opcode.MOVIEREADY, movieId, mode);
    }

    public void PlayMovie()
    {
        Command(Opcode.MOVIE);
    }

    public void WaitForMovie()
    {
        Command(Opcode.MOVIESYNC);
    }

    public void Transfer(Value fieldId, Value triangle)
    {
        Command(Opcode.MAPJUMPO, fieldId, triangle);
    }

    public void Request(RequestMode mode, Group group, Value priority, Value script)
    {
        Parameterized(Operations.Request(mode, false), NativeGroupIndex(group), priority, script);
    }

    public void RequestScript(RequestMode mode, Group group, Value priority, string script)
    {
        int ordinal = NativeGroupIndex(group);
        Push(priority);
        _requestFixups.Add((_code.Count, group, script));
        Push(0);
        Parameterized(Operations.Request(mode, false), ordinal);
    }

    public void RequestParty(RequestMode mode, int slot, Value priority, Value script)
    {
        Parameterized(Operations.Request(mode, true), slot, priority, script);
    }

    public byte[] Build()
    {
        var groups = new FieldGroup[_groups.Count];
        int cursor = 0;
        foreach (var group in _scripts.GroupBy(script => script.Group))
        {
            int scriptCount = group.Count();
            if (groups[group.Key.Index] is not null || !_scripts.Skip(cursor).Take(scriptCount).All(script => script.Group == group.Key))
            {
                throw new InvalidDataException($"Scripts for group {group.Key.Index} must be declared consecutively.");
            }
            (GroupKind kind, int? nativeBase) = _groups[group.Key.Index];
            groups[group.Key.Index] = new FieldGroup(kind, nativeBase ?? cursor, scriptCount);
            cursor += scriptCount;
        }
        if (groups.Any(group => group is null))
        {
            throw new InvalidDataException("Every JSM group must declare at least one script.");
        }
        if (!groups.OrderBy(group => group.FirstScript).SequenceEqual(_scripts.Select(script => script.Group).Distinct().Select(group => groups[group.Index])))
        {
            throw new InvalidDataException("Native group bases must follow the order of the script declarations.");
        }
        Word[] code = _code.ToArray();
        foreach ((int position, Group group, string script) in _requestFixups)
        {
            if (!_scriptNames.TryGetValue(script, out int index) || _scripts[index].Group != group || _scripts[index].EntryId is not int entryId)
            {
                throw new InvalidDataException($"Unknown or mismatched JSM request script '{script}'.");
            }
            code[position] = code[position] with { Parameter = entryId };
        }
        foreach ((int position, string target, int? highByte) in _fixups)
        {
            if (code[position].Opcode == Opcode.GJMP)
            {
                if (!_scriptNames.TryGetValue(target, out int script))
                {
                    throw new InvalidDataException($"Unknown global script '{target}'.");
                }
                code[position] = code[position] with { Parameter = script };
                continue;
            }
            if (!_labels.TryGetValue(target, out int address) || address >= code.Length)
            {
                throw new InvalidDataException($"Unknown JSM branch target '{target}'.");
            }
            int displacement = unchecked((short)(address - position));
            if (highByte is int extension)
            {
                displacement = (((extension << 16) | (ushort)displacement) << 8) >> 8;
            }
            code[position] = code[position] with { Parameter = displacement };
        }
        return new JsmFile(groups, _scripts.Select(script => script.Pointer).ToArray(), _end ?? new ScriptPointer(code.Length, false), code, _encoding, _rawAreas, _rawDoors).Write();
    }

    private int NativeGroupIndex(Group group)
    {
        if ((uint)group.Index >= _groups.Count)
        {
            throw new InvalidDataException("The request target is an undefined JSM group.");
        }
        return Enumerable.Range(0, _groups.Count)
            .OrderBy(index => _groups[index].Kind switch
            {
                GroupKind.Actor => 0,
                GroupKind.Door => 1,
                GroupKind.Module => 2,
                GroupKind.Area => 3,
                _ => throw new InvalidDataException("Unknown JSM group kind."),
            })
            .ToList()
            .IndexOf(group.Index);
    }
}
