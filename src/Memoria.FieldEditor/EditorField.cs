using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Albeoris.Games.FF8.Jsm;
using EvilForest.FF8;
using EvilForest.FieldScripts;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal enum EditorSiteKind
{
    Move,
    Follow,
    Place,
    Direction,
    Turn,
    Model,
    Animation,
    Dialogue
}

internal sealed record EditorLiteral(int Operation, int Value, bool Negate);

internal sealed record EditorSite(int ScriptPointer, int ObjectId, int Operation, EditorSiteKind Kind, IReadOnlyList<EditorLiteral> Arguments, int? Parameter)
{
    public int Start => Arguments.Count == 0 ? Operation : Arguments[0].Operation;
}

internal sealed record EditorHandler(int ObjectId, string ObjectName, int Slot, NativeScriptPointer Pointer, string? Symbol, bool Door, bool Area)
{
    public EventScript Script => Pointer.Script;
}

internal sealed record EditorDependency(string Source, int Address, int Width, bool Conditional = false);

internal sealed partial class EditorField
{
    private readonly JsmProgram program;
    private readonly IReadOnlyDictionary<int, string> objectNames;

    public EditorField(GameAssets assets, int fieldId)
    {
        FieldScriptInputs input = assets.ReadFieldScriptInputs(fieldId);
        Id = input.Id;
        Name = input.Name;
        Language = input.Language;
        Program = input.Program;
        Messages = input.Messages;
        BankText = assets.ReadFieldLogicResources(Name).Messages;
        Hash = Convert.ToHexString(SHA256.HashData(Program));
        program = JsmProgram.Read(Program);
        (objectNames, IReadOnlyDictionary<int, string> scriptNames) = ReadSymbols(assets.Resources);
        Handlers = BuildHandlers(scriptNames);
        Sites = BuildSites();
        Cutscenes = FieldScriptSource.Discover(Program, Name);
        Hints = new()
        {
            Id = Id,
            Name = Name,
            Entities = program.NativeObjects.Select(id => new FieldEntity(objectNames.GetValueOrDefault(id)) { NativeGroupId = id, ScriptLabel = program.Objects[id].Label }).ToArray(),
            ScriptNames = program.NativeScriptPointers.Select(pointer => scriptNames.GetValueOrDefault(pointer.Index)).ToArray(),
            Texts = BankText.ToArray()
        };
    }

    public int Id { get; }
    public string Name { get; }
    public string Language { get; }
    public string Hash { get; }
    public byte[] Program { get; }
    public byte[] Messages { get; }
    public IReadOnlyList<string> BankText { get; }
    public IReadOnlyList<EditorHandler> Handlers { get; }
    public IReadOnlyList<EditorSite> Sites { get; }
    public IReadOnlyList<CutsceneCandidate> Cutscenes { get; }
    public FieldHints Hints { get; }

    public string ObjectName(int id, EditorText text) => objectNames.GetValueOrDefault(id) ?? $"{text.Get("Object", "Объект")} {id}";

    public bool IsFacingPlayer(EditorSite site) => program.Operations[site.Operation].Opcode == Jsm.Opcode.PCTURN;

    public EditorSite? DirectionSite(EditorSite placement)
    {
        return placement.Kind == EditorSiteKind.Place ? Sites.FirstOrDefault(candidate => candidate.ScriptPointer == placement.ScriptPointer && candidate.Kind == EditorSiteKind.Direction && candidate.Start == placement.Operation + 1) : null;
    }

    public uint Word(int operation) => BinaryPrimitives.ReadUInt32LittleEndian(Program.AsSpan(program.Operations[operation].Offset, 4));

    public FieldScriptEdit Replace(int scriptPointer, int start, int count, IReadOnlyList<FieldScriptAction> actions) => new()
    {
        ScriptPointer = scriptPointer,
        Operation = start,
        Expect = Enumerable.Range(start, count).Select(Word).ToArray(),
        Actions = actions
    };

    public FieldScriptEdit Insert(int scriptPointer, int operation, IReadOnlyList<FieldScriptAction> actions) => new()
    {
        ScriptPointer = scriptPointer,
        Operation = operation,
        Anchor = Word(operation),
        Actions = actions
    };

    public EditorSite? FindSite(FieldScriptEdit edit)
    {
        if (edit.Expect.Count == 0 && edit.Actions.Any(action => action.Opcode == "AASK") && Sites.FirstOrDefault(site => site.ScriptPointer == edit.ScriptPointer && site.Operation + 1 == edit.Operation) is { } preceding)
        {
            return preceding;
        }
        return Sites.FirstOrDefault(site => site.ScriptPointer == edit.ScriptPointer && site.Start <= edit.Operation && edit.Operation <= site.Operation);
    }

    public bool CanInsertAfter(EditorSite site)
    {
        int next = site.Operation + 1;
        return Handlers.First(handler => handler.Pointer.Index == site.ScriptPointer).Script.ContainsOperation(next)
            && !program.NativeScriptPointers.Any(pointer => pointer.Script.Start == next)
            && !program.Operations.Any(operation => operation.Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF && JsmProgram.JumpTarget(operation.Index, operation.Parameter) == next);
    }

    public IReadOnlyList<EditorDependency> Dependencies(EditorHandler handler)
    {
        return Dependencies(program, [(handler.Pointer, false)]);
    }

    public IReadOnlyList<EditorDependency> ExecutionDependencies(FieldScriptCompilation? compilation, IReadOnlySet<int> editedPointers)
    {
        JsmProgram effective = compilation is null ? program : JsmProgram.Read(compilation.Program, compilation.Actors.Count);
        HashSet<int> authored = compilation?.Actors.SelectMany(actor => actor.Handlers).Select(handler => handler.ScriptPointer).ToHashSet() ?? [];
        return Dependencies(effective, effective.NativeScriptPointers.Select(pointer =>
        {
            EventObject owner = effective.Objects[pointer.ObjectId];
            int slot = pointer.Script.Id - owner.Label;
            return (Pointer: pointer, Conditional: slot > 0);
        }).Where(entry => entry.Pointer.Script.Id - effective.Objects[entry.Pointer.ObjectId].Label <= 1 || editedPointers.Contains(entry.Pointer.Index) || authored.Contains(entry.Pointer.Index)));
    }

    private static IReadOnlyList<EditorDependency> Dependencies(JsmProgram effective, IEnumerable<(NativeScriptPointer Pointer, bool Conditional)> handlers)
    {
        HashSet<EditorDependency> dependencies = [];
        HashSet<(int Script, bool Conditional)> visited = [];
        Queue<(NativeScriptPointer Pointer, bool Conditional)> queue = new(handlers);
        while (queue.TryDequeue(out (NativeScriptPointer Pointer, bool Conditional) work))
        {
            if (!visited.Add((work.Pointer.Index, work.Conditional)))
            {
                continue;
            }
            AnalyzeDependencies(effective, work.Pointer, work.Conditional, dependencies, queue);
        }
        return dependencies.GroupBy(dependency => (dependency.Source, dependency.Address, dependency.Width)).Select(group => group.FirstOrDefault(dependency => !dependency.Conditional) ?? group.First()).OrderBy(dependency => dependency.Source, StringComparer.Ordinal).ThenBy(dependency => dependency.Address).ToArray();
    }

    private static void AnalyzeDependencies(JsmProgram effective, NativeScriptPointer pointer, bool conditionalEntry, HashSet<EditorDependency> dependencies, Queue<(NativeScriptPointer Pointer, bool Conditional)> calls)
    {
        HashSet<int> prefix = [];
        for (int pc = pointer.Script.Start; pointer.Script.ContainsOperation(pc) && prefix.Add(pc);)
        {
            JsmOperation operation = effective.Operations[pc];
            if (operation.Opcode is Jsm.Opcode.JPF or Jsm.Opcode.RET or Jsm.Opcode.HALT)
            {
                break;
            }
            pc = operation.Opcode == Jsm.Opcode.JMP ? JsmProgram.JumpTarget(pc, operation.Parameter) : pc + 1;
        }
        Dictionary<int, HashSet<int>> incoming = new() { [pointer.Script.Start] = [] };
        Queue<int> queue = new();
        queue.Enqueue(pointer.Script.Start);
        while (queue.TryDequeue(out int pc))
        {
            JsmOperation operation = effective.Operations[pc];
            bool conditional = conditionalEntry || !prefix.Contains(pc);
            HashSet<int> written = new(incoming[pc]);
            switch (operation.Opcode)
            {
                case Jsm.Opcode.PSHM_B:
                case Jsm.Opcode.PSHSM_B:
                case Jsm.Opcode.PSHM_W:
                case Jsm.Opcode.PSHSM_W:
                case Jsm.Opcode.PSHM_L:
                case Jsm.Opcode.PSHSM_L:
                    int width = MemoryWidth(operation.Opcode);
                    if (operation.Parameter >= 0 && operation.Parameter <= NativeEventMemory.MaximumAddress - width + 1 && !Enumerable.Range(operation.Parameter, width).All(written.Contains))
                    {
                        dependencies.Add(new("memory", operation.Parameter, width, conditional || operation.Parameter >= 1024));
                    }
                    break;
                case Jsm.Opcode.POPM_B:
                case Jsm.Opcode.POPM_W:
                case Jsm.Opcode.POPM_L:
                    if (operation.Parameter >= 0)
                    {
                        written.UnionWith(Enumerable.Range(operation.Parameter, MemoryWidth(operation.Opcode)));
                    }
                    break;
                case Jsm.Opcode.ISPARTY:
                case Jsm.Opcode.ISMEMBER:
                case Jsm.Opcode.GETPARTY:
                    dependencies.Add(new("party", Literals(effective, pc, 1)?.First().Value ?? -1, 0, conditional));
                    break;
                case Jsm.Opcode.PREQ:
                case Jsm.Opcode.PREQSW:
                case Jsm.Opcode.PREQEW:
                    dependencies.Add(new("dynamic-party", operation.Parameter, 0, true));
                    break;
                case Jsm.Opcode.REQ:
                case Jsm.Opcode.REQSW:
                case Jsm.Opcode.REQEW:
                    if (Literals(effective, pc, 2) is { } arguments && (uint)operation.Parameter < effective.NativeObjects.Count)
                    {
                        EventObject target = effective.Objects[effective.NativeObjects[operation.Parameter]];
                        NativeScriptPointer? called = effective.NativeScriptPointers.FirstOrDefault(candidate => candidate.ObjectId == target.Index && candidate.Script.Id == arguments[1].Value);
                        if (called is not null)
                        {
                            calls.Enqueue((called, conditional || operation.Opcode == Jsm.Opcode.REQ));
                            break;
                        }
                    }
                    dependencies.Add(new("dynamic-request", -1, 0, true));
                    break;
                case Jsm.Opcode.GJMP:
                    if ((uint)operation.Parameter < effective.NativeScriptPointers.Count)
                    {
                        calls.Enqueue((effective.NativeScriptPointers[operation.Parameter], conditional));
                    }
                    break;
            }
            if (operation.Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF)
            {
                Propagate(JsmProgram.JumpTarget(pc, operation.Parameter));
            }
            if (operation.Opcode is not (Jsm.Opcode.JMP or Jsm.Opcode.RET or Jsm.Opcode.HALT))
            {
                Propagate(pc + 1);
            }

            void Propagate(int next)
            {
                if (!pointer.Script.ContainsOperation(next))
                {
                    return;
                }
                if (incoming.TryGetValue(next, out HashSet<int>? previous))
                {
                    if (previous.IsSubsetOf(written))
                    {
                        return;
                    }
                    previous.IntersectWith(written);
                }
                else
                {
                    incoming.Add(next, new(written));
                }
                queue.Enqueue(next);
            }
        }
    }

    private static int MemoryWidth(Jsm.Opcode opcode) => opcode switch
    {
        Jsm.Opcode.PSHM_B or Jsm.Opcode.PSHSM_B or Jsm.Opcode.POPM_B => 1,
        Jsm.Opcode.PSHM_W or Jsm.Opcode.PSHSM_W or Jsm.Opcode.POPM_W => 2,
        _ => 4
    };

    private IReadOnlyList<EditorHandler> BuildHandlers(IReadOnlyDictionary<int, string> scriptNames)
    {
        return program.NativeScriptPointers.Select(pointer =>
        {
            EventObject owner = program.Objects[pointer.ObjectId];
            return new EditorHandler(pointer.ObjectId, objectNames.GetValueOrDefault(pointer.ObjectId) ?? $"#{pointer.ObjectId}", pointer.Script.Id - owner.Label, pointer, scriptNames.GetValueOrDefault(pointer.Index), owner.IsDoor, owner.IsArea);
        }).ToArray();
    }

    private IReadOnlyList<EditorSite> BuildSites()
    {
        HashSet<int> entries = program.NativeScriptPointers.Select(pointer => pointer.Script.Start).ToHashSet();
        foreach (JsmOperation jump in program.Operations.Where(operation => operation.Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF))
        {
            entries.Add(JsmProgram.JumpTarget(jump.Index, jump.Parameter));
        }
        List<EditorSite> sites = [];
        foreach (EditorHandler handler in Handlers)
        {
            foreach (int pc in handler.Script.ReachableOperations.Order())
            {
                JsmOperation operation = program.Operations[pc];
                (EditorSiteKind Kind, int Arity)? classification = operation.Opcode switch
                {
                    Jsm.Opcode.MOVE or Jsm.Opcode.RMOVE or Jsm.Opcode.FMOVE or Jsm.Opcode.RFMOVE => (EditorSiteKind.Move, 4),
                    Jsm.Opcode.PMOVEA or Jsm.Opcode.RPMOVEA or Jsm.Opcode.FMOVEP => (EditorSiteKind.Follow, 2),
                    Jsm.Opcode.SET3 => (EditorSiteKind.Place, 3),
                    Jsm.Opcode.DIR => (EditorSiteKind.Direction, 1),
                    Jsm.Opcode.CTURNL or Jsm.Opcode.CTURNR or Jsm.Opcode.PCTURN => (EditorSiteKind.Turn, 2),
                    Jsm.Opcode.SETMODEL => (EditorSiteKind.Model, 0),
                    Jsm.Opcode.ANIME or Jsm.Opcode.ANIMEKEEP or Jsm.Opcode.RANIME or Jsm.Opcode.RANIMEKEEP or Jsm.Opcode.RANIMELOOP => (EditorSiteKind.Animation, 0),
                    Jsm.Opcode.AMESW or Jsm.Opcode.AMES or Jsm.Opcode.RAMESW => (EditorSiteKind.Dialogue, 4),
                    _ => null
                };
                if (classification is not { } kind || !OwnsPosition(handler, pc) || Literals(program, pc, kind.Arity) is not { } arguments)
                {
                    continue;
                }
                int start = arguments.Count == 0 ? pc : arguments[0].Operation;
                if (Enumerable.Range(start + 1, pc - start).Any(entries.Contains))
                {
                    continue;
                }
                sites.Add(new(handler.Pointer.Index, handler.ObjectId, pc, kind.Kind, arguments, operation.HasParameter ? operation.Parameter : null));
            }
        }
        return sites;
    }

    private bool OwnsPosition(EditorHandler handler, int position)
    {
        return position >= handler.Script.Start && (handler.Pointer.Index + 1 == program.NativeScriptPointers.Count || program.NativeScriptPointers[handler.Pointer.Index + 1].Script.Start > position);
    }

    private static IReadOnlyList<EditorLiteral>? Literals(JsmProgram program, int operation, int count)
    {
        EditorLiteral[] arguments = new EditorLiteral[count];
        int pc = operation - 1;
        for (int index = arguments.Length - 1; index >= 0; index--)
        {
            if (pc < 0)
            {
                return null;
            }
            bool negate = program.Operations[pc] is { Opcode: Jsm.Opcode.CAL, Parameter: 5 };
            if (negate)
            {
                pc--;
            }
            if (pc < 0 || program.Operations[pc] is not { Opcode: Jsm.Opcode.PSHN_L } literal)
            {
                return null;
            }
            arguments[index] = new(pc, negate ? -literal.Parameter : literal.Parameter, negate);
            pc--;
        }
        return arguments;
    }

    private (IReadOnlyDictionary<int, string> Objects, IReadOnlyDictionary<int, string> Scripts) ReadSymbols(ResourceService resources)
    {
        try
        {
            string[] lines = Encoding.Latin1.GetString(resources.Read(new ResourceKey($"field/{Name}/{Name}.sym"))).Split('\n').Select(line => line.Trim()).ToArray();
            if (lines.Length < program.NativeObjects.Count)
            {
                return (new Dictionary<int, string>(), new Dictionary<int, string>());
            }
            Dictionary<int, string> objects = program.NativeObjects.Select((id, index) => (id, index)).Where(pair => lines[pair.index].Length > 0).ToDictionary(pair => pair.id, pair => lines[pair.index]);
            Dictionary<int, string> scripts = program.NativeScriptPointers.Where(pointer => pointer.Index + program.NativeObjects.Count < lines.Length).ToDictionary(pointer => pointer.Index, pointer => lines[pointer.Index + program.NativeObjects.Count]);
            return (objects, scripts);
        }
        catch (FileNotFoundException)
        {
            return (new Dictionary<int, string>(), new Dictionary<int, string>());
        }
    }
}
