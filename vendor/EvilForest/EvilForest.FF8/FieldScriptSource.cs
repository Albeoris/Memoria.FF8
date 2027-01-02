using System.Globalization;
using System.Text;
using EvilForest.FieldScripts;
using Microsoft.CodeAnalysis.CSharp;

namespace EvilForest.FF8;

public readonly record struct FieldSourceLocation(int Start, int End, int FirstOperation, int EndOperation);

/// <summary>Converts Classic PC field JSM into editable C# and rebuilds the native script from that source.</summary>
public static class FieldScriptSource
{
    public static string Export(ReadOnlySpan<byte> jsm, string fieldName, FieldHints? hints = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        return new SourceWriter(JsmFile.Read(jsm), fieldName, hints).Write();
    }

    public static byte[] Compile(string source)
    {
        return CSharpFieldReader.Compile(source);
    }

    public static IReadOnlyList<FieldSourceLocation> ReadLocations(string source)
    {
        List<FieldSourceLocation> locations = [];
        CSharpFieldReader.Compile(source, locations);
        return locations;
    }

    public static IReadOnlyList<CutsceneCandidate> Discover(ReadOnlySpan<byte> jsm, string fieldName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        return CutsceneDiscovery.Discover(JsmFile.Read(jsm), fieldName);
    }

    public static IReadOnlyDictionary<Opcode, int> GetCommandUsage(ReadOnlySpan<byte> jsm)
    {
        return JsmFile.Read(jsm).Code.GroupBy(word => word.Opcode).ToDictionary(group => group.Key, group => group.Count());
    }

    public static bool HasClassicOpcodeProfile(ReadOnlySpan<byte> jsm)
    {
        return JsmFile.Read(jsm).HasClassicOpcodeProfile;
    }

    public static IReadOnlyDictionary<ArchiveOpcode, int> GetArchiveCommandUsage(ReadOnlySpan<byte> jsm)
    {
        JsmFile file = JsmFile.Read(jsm);
        if (file.HasClassicOpcodeProfile)
        {
            throw new InvalidDataException("The selected JSM uses the Classic opcode profile.");
        }
        return file.Code.GroupBy(word => (ArchiveOpcode)word.Opcode).ToDictionary(group => group.Key, group => group.Count());
    }

    /// <summary>Returns the fixed following-command operand count, or -1 for a CAL whose arity depends on its calculation selector.</summary>
    public static int GetArgumentCount(Opcode opcode)
    {
        return opcode switch
        {
            Opcode.CAL => -1,
            Opcode.JPF => 1,
            _ => Operations.ArgumentCount(opcode),
        };
    }

    private sealed record SourceValue(string Source, int? Constant = null);

    private sealed class SourceWriter
    {
        private readonly JsmFile _file;
        private readonly string _name;
        private readonly FieldHints? _hints;
        private StringBuilder _source = new();
        private readonly List<(string Scene, bool Role, string Source)> _helpers = [];
        private readonly List<SourceValue> _pending = [];
        private readonly Dictionary<int, string> _targets = [];
        private readonly string[] _groupVariables;
        private readonly string[] _groupNames;
        private readonly string[] _scriptNames;
        private readonly int[] _nativeGroups;
        private readonly Dictionary<(int Group, int Label), int> _requestTargets;
        private readonly (int Group, int Local)[] _owners;
        private SortedSet<int>? _sceneGroups;
        private int _indent;
        private int? _model;

        public SourceWriter(JsmFile file, string name, FieldHints? hints)
        {
            _file = file;
            _name = name;
            _hints = hints;
            _nativeGroups = file.NativeGroups();
            _requestTargets = file.RequestTargets();
            _owners = file.ScriptOwners();
            _groupNames = new string[file.Groups.Length];
            _groupVariables = new string[file.Groups.Length];
            int symbol = 0;
            foreach (int group in Enumerable.Range(0, file.Groups.Length).OrderBy(index => file.Groups[index].FirstScript))
            {
                string? nameHint = At(hints?.Entities, symbol++)?.Name;
                string kind = file.Groups[group].Kind.ToString();
                _groupNames[group] = nameHint ?? $"{kind} {group}";
                _groupVariables[group] = $"{kind.ToLowerInvariant()}{group}" + (string.IsNullOrWhiteSpace(nameHint) ? "" : "_" + Identifier(nameHint));
            }
            _scriptNames = _owners.Select((owner, index) => _groupVariables[owner.Group] + "_" + LocalScriptName(owner.Local, At(hints?.ScriptNames, index))).ToArray();
            for (int position = 0; position < file.Code.Length; position++)
            {
                Word word = file.Code[position];
                if (word.Opcode is Opcode.JMP or Opcode.JPF && word.Parameter is int relative)
                {
                    int target = Word.BranchTarget(position, relative);
                    if ((uint)target < file.Code.Length)
                    {
                        _targets.TryAdd(target, "L" + Number(target));
                    }
                }
            }
            for (int script = 0; script < file.Scripts.Length; script++)
            {
                int position = file.Scripts[script].Position;
                if (_targets.ContainsKey(position))
                {
                    _targets[position] = _scriptNames[script];
                }
            }
        }

        public string Write()
        {
            Line("using EvilForest.FF8;");
            Line("using static EvilForest.FF8.Values;");
            Line("");
            Comment(_hints?.DisplayName ?? _hints?.Name);
            Line($"public static class Field_{Identifier(_name)}");
            Open();
            Line("public static void Define(FieldWriter field)");
            Open();
            if (_file.Encoding != GroupEncoding.Packed || _file.RawAreas is not null || _file.RawDoors is not null)
            {
                Line(Call(nameof(FieldWriter.Layout), $"GroupEncoding.{_file.Encoding}", $"rawAreas: {OptionalNumber(_file.RawAreas)}", $"rawDoors: {OptionalNumber(_file.RawDoors)}"));
                Comment("Archival opcodes retain their own numbers and operands. Only corroborated meanings are named.");
            }
            var groupOrdinals = new Dictionary<int, int>();
            for (int script = 0; script < _owners.Length; script++)
            {
                groupOrdinals.TryAdd(_owners[script].Group, script);
            }
            for (int group = 0; group < _file.Groups.Length; group++)
            {
                FieldGroup descriptor = _file.Groups[group];
                string nativeBase = descriptor.FirstScript != groupOrdinals[group] ? $", nativeBase: {Number(descriptor.FirstScript)}" : "";
                Line($"var {_groupVariables[group]} = field.Group(GroupKind.{descriptor.Kind}, {Quote(_groupNames[group])}{nativeBase});");
            }
            int prefixEnd = _file.Scripts.Length == 0 ? _file.End.Position : _file.Scripts[0].Position;
            WriteRange(0, prefixEnd, []);

            CutsceneCandidate[] authored = CutsceneDiscovery.Discover(_file, _name).Where(candidate => candidate.Authored).ToArray();
            Dictionary<int, CutsceneCandidate[]> segments = authored
                .GroupBy(candidate => candidate.EntryScript)
                .ToDictionary(group => group.Key, group => group.OrderBy(candidate => candidate.EntryOperation).ToArray());
            Dictionary<int, CutsceneCandidate> roles = authored
                .SelectMany(candidate => candidate.AuthoredRoleScripts.Select(script => (script, candidate)))
                .ToDictionary(role => role.script, role => role.candidate);
            for (int script = 0; script < _file.Scripts.Length; script++)
            {
                ScriptPointer pointer = _file.Scripts[script];
                int start = pointer.Position;
                int end = script + 1 == _file.Scripts.Length ? _file.End.Position : _file.Scripts[script + 1].Position;
                bool standardEntry = start < end && _file.Code[start] is { Opcode: Opcode.LBL, Parameter: not null };
                string method = standardEntry ? nameof(FieldWriter.Script) : nameof(FieldWriter.RawScript);
                string entry = standardEntry && _file.Code[start].Parameter != script ? $", entryId: {Number(_file.Code[start].Parameter!.Value)}" : "";
                Line("");
                Line($"field.{method}({_groupVariables[_owners[script].Group]}, {Quote(_scriptNames[script])}, callable: {Boolean(pointer.Callable)}, () =>");
                Open();
                _model = null;
                if (roles.TryGetValue(script, out CutsceneCandidate? role))
                {
                    WriteScore(role.Id, start + 1, end, _scriptNames[script]);
                }
                else
                {
                    WriteRange(standardEntry ? start + 1 : start, end, segments.GetValueOrDefault(script) ?? []);
                }
                Close($"}}{entry});");
            }
            if (_file.End.Position != _file.Code.Length || _file.End.Callable)
            {
                Line(Call(nameof(FieldWriter.End), $"callable: {Boolean(_file.End.Callable)}"));
            }
            WriteRange(_file.End.Position, _file.Code.Length, []);
            Close("}");
            foreach (CutsceneCandidate candidate in authored)
            {
                foreach (var helper in _helpers.Where(helper => helper.Scene == candidate.Id).OrderBy(helper => helper.Role))
                {
                    _source.Append('\n').Append(helper.Source);
                }
            }
            Close("}");
            return _source.ToString();
        }

        private void WriteRange(int start, int end, CutsceneCandidate[] segments)
        {
            int next = 0;
            for (int position = start; position < end; position++)
            {
                if (next < segments.Length && segments[next].EntryOperation == position)
                {
                    CutsceneCandidate candidate = segments[next++];
                    WriteScore(candidate.Id, candidate.EntryOperation, candidate.InlineEnd!.Value, null);
                    position = candidate.InlineEnd!.Value - 1;
                    continue;
                }
                if (_targets.TryGetValue(position, out string? label))
                {
                    Flush();
                    _model = null;
                    if (!_scriptNames.Contains(label))
                    {
                        Line(Call(nameof(FieldWriter.Label), Quote(label)));
                    }
                }
                WriteOperation(position);
            }
            Flush();
        }

        private void WriteScore(string id, int start, int end, string? role)
        {
            Flush();
            int previousIndent = _indent;
            StringBuilder fieldSource = _source;
            _source = new StringBuilder();
            _indent = 2;
            _sceneGroups = [];
            WriteRange(start, end, []);
            string[] groups = _sceneGroups.Select(index => _groupVariables[index]).ToArray();
            string name = "Cutscene_" + id + (role is null ? "" : "__Role_" + role);
            string parameters = groups.Length == 0 ? "" : ", " + string.Join(", ", groups.Select(group => "Group " + group));
            string arguments = groups.Length == 0 ? "" : ", " + string.Join(", ", groups);
            string helper = $"    private static void {name}(FieldWriter field{parameters})\n    {{\n{_source}    }}\n";
            _helpers.Add((id, role is not null, helper));
            _source = fieldSource;
            _indent = previousIndent;
            _sceneGroups = null;
            string method = role is null ? nameof(FieldWriter.Cutscene) : nameof(FieldWriter.CutsceneRole);
            Line(Call(method, Quote(id), $"() => {name}(field{arguments})"));
        }

        private void WriteOperation(int position)
        {
            Word word = _file.Code[position];
            if (!_file.HasClassicOpcodeProfile)
            {
                ArchiveOpcode opcodeId = (ArchiveOpcode)word.Opcode;
                string archivalOpcode = Enum.IsDefined(opcodeId) ? $"ArchiveOpcode.{opcodeId}" : $"(ArchiveOpcode){Number((int)opcodeId)}";
                if (opcodeId is ArchiveOpcode.JMP or ArchiveOpcode.JPF && word.Parameter is int relative && _targets.TryGetValue(Word.BranchTarget(position, relative), out string? archiveTarget))
                {
                    string[] extension = (short)relative == relative ? [] : [$"highByte: {Number((relative >> 16) & 255)}"];
                    Line(Call(nameof(FieldWriter.ArchiveBranch), [archivalOpcode, Quote(archiveTarget), .. extension]));
                    return;
                }
                Line(word.Parameter is int archivalOperand
                    ? Call(nameof(FieldWriter.ArchiveParameterized), archivalOpcode, Number(archivalOperand))
                    : Call(nameof(FieldWriter.ArchiveCommand), archivalOpcode));
                return;
            }
            if (word.Parameter is int parameter)
            {
                if (word.Opcode == Opcode.PSHN_L)
                {
                    _pending.Add(new SourceValue(Number(parameter), parameter));
                    return;
                }
                if (word.Opcode == Opcode.PSHAC)
                {
                    _pending.Add(new SourceValue($"ReadActor({Number(parameter)})"));
                    return;
                }
                if (Operations.Read(word.Opcode) is Storage storage)
                {
                    _pending.Add(new SourceValue($"Read(Storage.{storage}, {Number(parameter)})"));
                    return;
                }
                if (word.Opcode == Opcode.CAL && Operations.CalculationArity(parameter) is int arity && arity > 0 && _pending.Count >= arity)
                {
                    _pending.Add(new SourceValue($"{Operations.CalculationName(parameter)}({string.Join(", ", Take(arity).Select(argument => argument.Source))})"));
                    return;
                }
                if (word.Opcode is Opcode.JMP or Opcode.JPF && _targets.TryGetValue(Word.BranchTarget(position, parameter), out string? target))
                {
                    string[] extension = (short)parameter == parameter ? [] : [$"highByte: {Number((parameter >> 16) & 255)}"];
                    if (word.Opcode == Opcode.JPF && _pending.Count > 0)
                    {
                        SourceValue condition = Take(1)[0];
                        Flush();
                        Line(Call(nameof(FieldWriter.IfFalse), [condition.Source, Quote(target), .. extension]));
                    }
                    else
                    {
                        Flush();
                        string jump = word.Opcode == Opcode.JPF ? nameof(FieldWriter.JumpIfStackFalse) : nameof(FieldWriter.Jump);
                        Line(Call(jump, [Quote(target), .. extension]));
                    }
                    _model = null;
                    return;
                }
                if (word.Opcode == Opcode.GJMP && (uint)parameter < _scriptNames.Length)
                {
                    Flush();
                    Line(Call(nameof(FieldWriter.CallScript), Quote(_scriptNames[parameter])));
                    _model = null;
                    return;
                }
            }

            int count = Operations.ArgumentCount(word.Opcode);
            SourceValue[] operands = count > 0 && _pending.Count >= count ? Take(count) : [];
            Flush();
            if (WriteNamed(word, operands))
            {
                return;
            }
            CommandHint(word.Opcode, operands);
            string opcode = OpcodeName(word.Opcode);
            string[] arguments = operands.Select(operand => operand.Source).ToArray();
            Line(word.Parameter is int raw
                ? Call(nameof(FieldWriter.Parameterized), [opcode, Number(raw), .. arguments])
                : Call(nameof(FieldWriter.Command), [opcode, .. arguments]));
        }

        private bool WriteNamed(Word word, SourceValue[] operands)
        {
            string[] args = operands.Select(operand => operand.Source).ToArray();
            if (word.Parameter is int parameter)
            {
                if (Operations.Write(word.Opcode) is Storage storage && args.Length == 1)
                {
                    Line(Call(nameof(FieldWriter.Write), $"Storage.{storage}", Number(parameter), args[0]));
                    return true;
                }
                if (Operations.Request(word.Opcode) is { } request && args.Length == 2 && (request.Party || (uint)parameter < _nativeGroups.Length))
                {
                    string method = request.Party ? nameof(FieldWriter.RequestParty) : nameof(FieldWriter.Request);
                    string target = request.Party ? Number(parameter) : _groupVariables[_nativeGroups[parameter]];
                    string called = args[1];
                    if (!request.Party)
                    {
                        int group = _nativeGroups[parameter];
                        _sceneGroups?.Add(group);
                        if (operands[1].Constant is int label && _requestTargets.TryGetValue((group, label), out int calledScript))
                        {
                            method = nameof(FieldWriter.RequestScript);
                            called = Quote(_scriptNames[calledScript]);
                        }
                    }
                    Line(Call(method, $"RequestMode.{request.Mode}", target, $"priority: {args[0]}", $"script: {called}"));
                    return true;
                }
                if (word.Opcode == Opcode.RET)
                {
                    Line(parameter == 8 ? Call(nameof(FieldWriter.Return)) : Call(nameof(FieldWriter.Return), Number(parameter)));
                    return true;
                }
                if (word.Opcode == Opcode.SETMODEL)
                {
                    _model = parameter;
                    Comment(At(_hints?.Models, parameter)?.Name);
                    Line(Call(nameof(FieldWriter.SetModel), Number(parameter)));
                    return true;
                }
                if (word.Opcode == Opcode.SET3 && args.Length == 3)
                {
                    Line(Call(nameof(FieldWriter.SetPosition), $"triangle: {Number(parameter)}", $"x: {args[0]}", $"y: {args[1]}", $"z: {args[2]}"));
                    return true;
                }
                if (word.Opcode == Opcode.BASEANIME && args.Length == 2)
                {
                    Line(Call(nameof(FieldWriter.SetBaseAnimation), $"idle: {Number(parameter)}", $"run: {args[0]}", $"walk: {args[1]}"));
                    return true;
                }
                if (word.Opcode is Opcode.ANIME or Opcode.ANIMEKEEP or Opcode.CANIME or Opcode.CANIMEKEEP or Opcode.RANIME or Opcode.RANIMEKEEP or Opcode.RANIMELOOP or Opcode.RCANIME or Opcode.RCANIMEKEEP or Opcode.RCANIMELOOP
                    && args.Length == Operations.ArgumentCount(word.Opcode))
                {
                    if (_model is int model)
                    {
                        FieldModel? metadata = At(_hints?.Models, model);
                        string? name = At(metadata?.Animations, parameter);
                        int? frames = At(metadata?.AnimationFrameCounts, parameter);
                        Comment(name ?? (frames is int frameCount ? $"Model {Number(model)} animation {Number(parameter)} ({Number(frameCount)} frames)" : null));
                    }
                    Line(Call(nameof(FieldWriter.PlayAnimation), [OpcodeName(word.Opcode), Number(parameter), .. args]));
                    return true;
                }
                return WriteRegisteredAction(word, args, operands);
            }
            switch (word.Opcode)
            {
                case Opcode.WAIT when args.Length == 1:
                    Line(Call(nameof(FieldWriter.Wait), $"frames: {args[0]}"));
                    return true;
                case Opcode.UCOFF:
                case Opcode.UCON:
                    Line(Call(nameof(FieldWriter.SetPlayerControl), $"enabled: {Boolean(word.Opcode == Opcode.UCON)}"));
                    return true;
                case Opcode.MES:
                case Opcode.MESW:
                case Opcode.AMES:
                case Opcode.AMESW:
                case Opcode.RAMESW:
                    if (args.Length < 2)
                    {
                        return false;
                    }
                    MessageHint(operands[1]);
                    Line(Call(nameof(FieldWriter.ShowMessage), [OpcodeName(word.Opcode), $"window: {args[0]}", $"messageId: {args[1]}", .. args.Skip(2)]));
                    return true;
                case Opcode.ASK:
                case Opcode.AASK:
                    if (args.Length < 6)
                    {
                        return false;
                    }
                    MessageHint(operands[1]);
                    Line(Call(nameof(FieldWriter.Ask), [OpcodeName(word.Opcode), $"window: {args[0]}", $"messageId: {args[1]}", $"first: {args[2]}", $"last: {args[3]}", $"initial: {args[4]}", $"cancel: {args[5]}", .. args.Skip(6)]));
                    return true;
                case Opcode.MUSICLOAD when args.Length == 1:
                    ResourceHint("music", operands[0]);
                    Line(Call(nameof(FieldWriter.LoadMusic), $"musicId: {args[0]}"));
                    return true;
                case Opcode.MOVIEREADY when args.Length == 2:
                    ResourceHint("movies", operands[0]);
                    Line(Call(nameof(FieldWriter.PrepareMovie), $"movieId: {args[0]}", $"mode: {args[1]}"));
                    return true;
                case Opcode.MOVIE:
                    Line(Call(nameof(FieldWriter.PlayMovie)));
                    return true;
                case Opcode.MOVIESYNC:
                    Line(Call(nameof(FieldWriter.WaitForMovie)));
                    return true;
                case Opcode.MAPJUMPO when args.Length == 2:
                    ResourceHint("fields", operands[0]);
                    Line(Call(nameof(FieldWriter.Transfer), $"fieldId: {args[0]}", $"triangle: {args[1]}"));
                    return true;
                default:
                    return WriteRegisteredAction(word, args, operands);
            }
        }

        private bool WriteRegisteredAction(Word word, string[] arguments, SourceValue[] operands)
        {
            if (!NamedFieldActions.TryFormat(word, arguments, out string action))
            {
                return false;
            }
            CommandHint(word.Opcode, operands);
            Line(action);
            return true;
        }

        private void CommandHint(Opcode opcode, SourceValue[] operands)
        {
            (string? category, int index) = opcode switch
            {
                Opcode.SETBATTLEMUSIC => ("music", 0),
                Opcode.SETPLACE => ("places", 0),
                Opcode.ADDITEM => ("items", 1),
                Opcode.Unknown5 => ("items", 0),
                Opcode.ADDMAGIC => ("magic", 1),
                Opcode.SETCARD => ("cards", 1),
                Opcode.GETCARD or Opcode.HOWMANYCARD or Opcode.WHERECARD => ("cards", 0),
                Opcode.SETPC or Opcode.ISPARTY or Opcode.ADDPARTY or Opcode.SUBPARTY or Opcode.ADDMEMBER or Opcode.SUBMEMBER => ("characters", 0),
                Opcode.PREMAPJUMP2 or Opcode.MAPJUMP or Opcode.MAPJUMP3 or Opcode.DISCJUMP => ("fields", 0),
                Opcode.BATTLE => ("battles", 0),
                _ => (null, 0),
            };
            if (category is not null && index < operands.Length)
            {
                ResourceHint(category, operands[index]);
            }
        }

        private void MessageHint(SourceValue value)
        {
            if (value.Constant is int id)
            {
                Comment(At(_hints?.Texts, id));
            }
        }

        private void ResourceHint(string category, SourceValue value)
        {
            if (value.Constant is int id)
            {
                string? hint = _hints?.Lookup(category, id);
                Comment(hint ?? (category == "music" ? At(_hints?.Music, id) : null));
            }
        }

        private SourceValue[] Take(int count)
        {
            int start = _pending.Count - count;
            SourceValue[] result = _pending.GetRange(start, count).ToArray();
            _pending.RemoveRange(start, count);
            return result;
        }

        private void Flush()
        {
            foreach (SourceValue value in _pending)
            {
                Line(Call(nameof(FieldWriter.Push), value.Source));
            }
            _pending.Clear();
        }

        private static string LocalScriptName(int local, string? hint)
        {
            if (!string.IsNullOrWhiteSpace(hint))
            {
                return Identifier(hint) + "_" + Number(local);
            }
            return local switch
            {
                0 => "Initialize",
                1 => "Default",
                _ => $"Script{Number(local)}",
            };
        }

        private static string Identifier(string text)
        {
            return string.Concat(text.Select(character => SyntaxFacts.IsIdentifierPartCharacter(character) ? character : '_'));
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string OptionalNumber(int? value)
        {
            return value is int number ? Number(number) : "null";
        }

        private static string Boolean(bool value)
        {
            return value ? "true" : "false";
        }

        private static string Quote(string text)
        {
            return SymbolDisplay.FormatLiteral(text, true);
        }

        private static string OpcodeName(Opcode opcode)
        {
            return Enum.IsDefined(opcode) ? $"Opcode.{opcode}" : $"(Opcode){Number((int)opcode)}";
        }

        private static string Call(string method, params string[] arguments)
        {
            return $"field.{method}({string.Join(", ", arguments)});";
        }

        private static T? At<T>(IReadOnlyList<T>? list, int index)
        {
            return list is not null && (uint)index < list.Count ? list[index] : default;
        }

        private void Comment(string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                Line("// " + SymbolDisplay.FormatLiteral(text, false));
            }
        }

        private void Line(string text)
        {
            if (text.Length != 0)
            {
                _source.Append(' ', _indent * 4).Append(text);
            }
            _source.Append('\n');
        }

        private void Open()
        {
            Line("{");
            _indent++;
        }

        private void Close(string text)
        {
            _indent--;
            Line(text);
        }
    }
}
