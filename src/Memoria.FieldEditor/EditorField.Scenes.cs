using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;

namespace Memoria.FieldEditor;

internal enum EditorSceneStepKind
{
    Condition, Jump, Request, Return, Hold, Wait, Dialogue, Choice, Move, Place, Turn, Animation, Appearance, Hide, Show, LockInput, RestoreInput, Write, Battle, Card, Transfer, Native
}

internal enum EditorRequestWait
{
    Continue, Started, Returned, SharedCall
}

internal sealed record EditorScene(string Key, EditorHandler Entry, int Start, IReadOnlyList<int> Exits, IReadOnlyList<EditorHandler> Participants, bool Discovered);

internal sealed record EditorSceneStep(EditorHandler Owner, int Start, int Operation, EditorSceneStepKind Kind, EditorSite? Site = null, int? Message = null, IReadOnlyList<int>? Choice = null, int? Number = null, string? Expression = null, int? BranchTo = null, EditorRequestWait? Request = null, EditorHandler? Recipient = null, string? Native = null);

internal sealed partial class EditorField
{
    public bool IsAuthoringSpan(EditorHandler owner, int operation, int replacedWords)
    {
        return replacedWords >= 0 && operation > owner.Script.Start && OwnsPosition(owner, operation) && owner.Script.ContainsOperation(operation)
            && (replacedWords == 0 || replacedWords <= program.Operations.Count - operation && OwnsPosition(owner, operation + replacedWords - 1));
    }

    public IEnumerable<EditorScene> ReadScenes()
    {
        foreach (var scene in Cutscenes)
        {
            EditorHandler owner = Handlers[scene.EntryScript];
            yield return new(scene.Id, owner, scene.EntryOperation, scene.ExitOperations, scene.ParticipantScripts.Where(index => index != scene.EntryScript).Select(index => Handlers[index]).ToArray(), true);
        }
        foreach (EditorHandler handler in Handlers.Where(handler => handler.Slot <= 3 && handler.Script.ReachableOperations.Any(pc => OwnsPosition(handler, pc) && program.Operations[pc].Opcode is not (Jsm.Opcode.LBL or Jsm.Opcode.HALT or Jsm.Opcode.RET or Jsm.Opcode.NOP))))
        {
            yield return new($"handler-{handler.Pointer.Index}", handler, handler.Script.Start, [], [], false);
        }
    }

    public IEnumerable<EditorSceneStep> ReadSceneConditions(EditorScene scene)
    {
        if (!scene.Discovered)
        {
            yield break;
        }
        foreach (int pc in scene.Entry.Script.ReachableOperations.Order().Where(pc => pc < scene.Start && OwnsPosition(scene.Entry, pc) && program.Operations[pc].Opcode == Jsm.Opcode.JPF))
        {
            int target = JsmProgram.JumpTarget(pc, program.Operations[pc].Parameter);
            if (target >= scene.Start)
            {
                yield return Step(scene.Entry, pc);
            }
        }
    }

    public IReadOnlyList<EditorSceneStep> ReadSceneSteps(EditorScene scene, EditorHandler owner)
    {
        int first = owner == scene.Entry ? scene.Start : owner.Script.Start;
        int? last = owner == scene.Entry && scene.Exits.Count > 0 ? scene.Exits.Max() : null;
        return ReadSceneSteps(owner, first, last);
    }

    public IReadOnlySet<int>? ReadChoiceOutcome(EditorScene scene, EditorSceneStep choice, int selection)
    {
        int compare = choice.Operation + 4;
        if (choice.Choice is not { Count: 4 } choices || selection < choices[0] || selection > choices[1] || compare >= program.Operations.Count || !OwnsPosition(scene.Entry, compare)
            || program.Operations[compare - 3] is not { Opcode: Jsm.Opcode.PSHI_L, Parameter: 0 }
            || program.Operations[compare - 2] is not { Opcode: Jsm.Opcode.PSHN_L } value
            || program.Operations[compare - 1] is not { Opcode: Jsm.Opcode.CAL, Parameter: 6 }
            || program.Operations[compare] is not { Opcode: Jsm.Opcode.JPF } branch)
        {
            return null;
        }
        HashSet<int> visited = [];
        Queue<int> queue = new([scene.Start]);
        while (queue.TryDequeue(out int pc))
        {
            if (pc < scene.Start || !OwnsPosition(scene.Entry, pc) || !scene.Entry.Script.ContainsOperation(pc) || !visited.Add(pc) || scene.Exits.Contains(pc))
            {
                continue;
            }
            JsmOperation operation = program.Operations[pc];
            if (pc == compare)
            {
                queue.Enqueue(selection - choices[0] == value.Parameter ? pc + 1 : JsmProgram.JumpTarget(pc, branch.Parameter));
                continue;
            }
            if (operation.Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF)
            {
                queue.Enqueue(JsmProgram.JumpTarget(pc, operation.Parameter));
            }
            if (operation.Opcode is not (Jsm.Opcode.JMP or Jsm.Opcode.RET or Jsm.Opcode.HALT))
            {
                queue.Enqueue(pc + 1);
            }
        }
        return visited;
    }

    public IReadOnlyList<EditorSceneStep> ReadSceneSteps(EditorHandler owner, int first, int? last = null)
    {
        int[] positions = owner.Script.ReachableOperations.Where(pc => pc >= first && (last is null || pc <= last) && OwnsPosition(owner, pc)).Order().ToArray();
        EditorSceneStep[] recognized = positions.Select(pc => Step(owner, pc)).Where(step => step.Kind != EditorSceneStepKind.Native).ToArray();
        Dictionary<int, EditorSceneStep> known = recognized.ToDictionary(step => step.Operation);
        HashSet<int> operands = recognized.SelectMany(step => Enumerable.Range(Math.Max(first, step.Start), step.Operation - Math.Max(first, step.Start))).ToHashSet();
        List<EditorSceneStep> result = [];
        List<int> native = [];
        foreach (int pc in positions)
        {
            if (operands.Contains(pc))
            {
                continue;
            }
            if (known.TryGetValue(pc, out EditorSceneStep? step))
            {
                FlushNative();
                result.Add(step);
                continue;
            }
            if (native.Count > 0 && native[^1] + 1 != pc)
            {
                FlushNative();
            }
            if (program.Operations[pc].Opcode == Jsm.Opcode.LBL)
            {
                FlushNative();
            }
            else
            {
                native.Add(pc);
            }
        }
        FlushNative();
        return result;

        void FlushNative()
        {
            if (native.Count > 0)
            {
                result.Add(new(owner, native[0], native[^1], EditorSceneStepKind.Native, Native: string.Join(", ", native.Select(pc => program.Operations[pc].Opcode.ToString()).Distinct().Take(5))));
                native.Clear();
            }
        }
    }

    public IReadOnlyList<EditorSceneStep> Callers(EditorHandler recipient)
    {
        return Handlers.SelectMany(owner => owner.Script.ReachableOperations.Where(pc => OwnsPosition(owner, pc) && program.Operations[pc].Opcode is Jsm.Opcode.REQ or Jsm.Opcode.REQSW or Jsm.Opcode.REQEW or Jsm.Opcode.GJMP).Select(pc => Step(owner, pc))).Where(step => step.Recipient == recipient).ToArray();
    }

    private EditorSceneStep Step(EditorHandler owner, int pc)
    {
        JsmOperation operation = program.Operations[pc];
        EditorSite? site = Sites.FirstOrDefault(site => site.ScriptPointer == owner.Pointer.Index && site.Operation == pc);
        return operation.Opcode switch
        {
            Jsm.Opcode.JPF => Condition(owner, pc, JsmProgram.JumpTarget(pc, operation.Parameter)),
            Jsm.Opcode.JMP => new(owner, pc, pc, EditorSceneStepKind.Jump, BranchTo: JsmProgram.JumpTarget(pc, operation.Parameter)),
            Jsm.Opcode.REQ or Jsm.Opcode.REQSW or Jsm.Opcode.REQEW or Jsm.Opcode.PREQ or Jsm.Opcode.PREQSW or Jsm.Opcode.PREQEW or Jsm.Opcode.GJMP => Request(owner, operation),
            Jsm.Opcode.AMES or Jsm.Opcode.AMESW or Jsm.Opcode.RAMESW => MessageStep(owner, pc, 4, 1, false, site),
            Jsm.Opcode.MES or Jsm.Opcode.MESW => MessageStep(owner, pc, 2, 1, false, site),
            Jsm.Opcode.ASK => MessageStep(owner, pc, 6, 1, true, site),
            Jsm.Opcode.AASK => MessageStep(owner, pc, 8, 1, true, site),
            Jsm.Opcode.MOVE or Jsm.Opcode.FMOVE or Jsm.Opcode.RMOVE or Jsm.Opcode.RFMOVE or Jsm.Opcode.PMOVEA or Jsm.Opcode.FMOVEP or Jsm.Opcode.RPMOVEA => Basic(owner, pc, EditorSceneStepKind.Move, site),
            Jsm.Opcode.SET3 => Basic(owner, pc, EditorSceneStepKind.Place, site),
            Jsm.Opcode.DIR or Jsm.Opcode.CTURNL or Jsm.Opcode.CTURNR or Jsm.Opcode.PCTURN => Basic(owner, pc, EditorSceneStepKind.Turn, site),
            Jsm.Opcode.ANIME or Jsm.Opcode.ANIMEKEEP or Jsm.Opcode.RANIME or Jsm.Opcode.RANIMEKEEP or Jsm.Opcode.RANIMELOOP or Jsm.Opcode.CANIMEKEEP or Jsm.Opcode.RCANIMEKEEP => Basic(owner, pc, EditorSceneStepKind.Animation, site),
            Jsm.Opcode.SETMODEL or Jsm.Opcode.BASEANIME => Basic(owner, pc, EditorSceneStepKind.Appearance, site),
            Jsm.Opcode.SHOW => Basic(owner, pc, EditorSceneStepKind.Show, site),
            Jsm.Opcode.HIDE or Jsm.Opcode.UNUSE => Basic(owner, pc, EditorSceneStepKind.Hide, site),
            Jsm.Opcode.RET => Basic(owner, pc, EditorSceneStepKind.Return, site),
            Jsm.Opcode.HALT => Basic(owner, pc, EditorSceneStepKind.Hold, site),
            Jsm.Opcode.UCOFF => Basic(owner, pc, EditorSceneStepKind.LockInput, site),
            Jsm.Opcode.UCON => Basic(owner, pc, EditorSceneStepKind.RestoreInput, site),
            Jsm.Opcode.WAIT => WithLiteral(owner, pc, EditorSceneStepKind.Wait, 1, 0),
            Jsm.Opcode.MESSYNC or Jsm.Opcode.ANIMESYNC or Jsm.Opcode.MOVESYNC or Jsm.Opcode.FADESYNC or Jsm.Opcode.COLSYNC => Basic(owner, pc, EditorSceneStepKind.Wait, site),
            Jsm.Opcode.POPM_B or Jsm.Opcode.POPM_W or Jsm.Opcode.POPM_L => new(owner, pc, pc, EditorSceneStepKind.Write, Number: operation.Parameter, Native: operation.Opcode.ToString()),
            Jsm.Opcode.BATTLE => WithLiteral(owner, pc, EditorSceneStepKind.Battle, 2, 0),
            Jsm.Opcode.CARDGAME => Basic(owner, pc, EditorSceneStepKind.Card, site),
            Jsm.Opcode.GETCARD => WithLiteral(owner, pc, EditorSceneStepKind.Card, 1, 0),
            Jsm.Opcode.MAPJUMP or Jsm.Opcode.MAPJUMP3 => WithLiteral(owner, pc, EditorSceneStepKind.Transfer, operation.Opcode == Jsm.Opcode.MAPJUMP3 ? 5 : 3, 0),
            Jsm.Opcode.WORLDMAPJUMP => Basic(owner, pc, EditorSceneStepKind.Transfer, site),
            _ => Basic(owner, pc, EditorSceneStepKind.Native, site)
        };
    }

    private EditorSceneStep WithLiteral(EditorHandler owner, int pc, EditorSceneStepKind kind, int count, int index)
    {
        IReadOnlyList<EditorLiteral>? values = Literals(program, pc, count);
        return new(owner, values?.First().Operation ?? pc, pc, kind, Number: values?[index].Value, Native: program.Operations[pc].Opcode.ToString());
    }

    private EditorSceneStep Basic(EditorHandler owner, int pc, EditorSceneStepKind kind, EditorSite? site)
    {
        return new(owner, site?.Start ?? pc, pc, kind, site, Native: program.Operations[pc].Opcode.ToString());
    }

    private EditorSceneStep MessageStep(EditorHandler owner, int pc, int arity, int message, bool choice, EditorSite? site)
    {
        IReadOnlyList<EditorLiteral>? values = Literals(program, pc, arity);
        return new(owner, values?.First().Operation ?? pc, pc, choice ? EditorSceneStepKind.Choice : EditorSceneStepKind.Dialogue, site, values?[message].Value, choice ? values?.Skip(message + 1).Take(4).Select(value => value.Value).ToArray() : null);
    }

    private EditorSceneStep Request(EditorHandler owner, JsmOperation operation)
    {
        int pc = operation.Index;
        EditorRequestWait wait = operation.Opcode switch
        {
            Jsm.Opcode.REQSW or Jsm.Opcode.PREQSW => EditorRequestWait.Started,
            Jsm.Opcode.REQEW or Jsm.Opcode.PREQEW => EditorRequestWait.Returned,
            Jsm.Opcode.GJMP => EditorRequestWait.SharedCall,
            _ => EditorRequestWait.Continue
        };
        int destination = operation.Parameter;
        if (wait == EditorRequestWait.SharedCall)
        {
            return new(owner, pc, pc, EditorSceneStepKind.Request, Request: wait, Recipient: Handlers.ElementAtOrDefault(destination), Native: operation.Opcode.ToString());
        }
        IReadOnlyList<EditorLiteral>? args = Literals(program, pc, 2);
        EditorHandler? target = null;
        if (operation.Opcode is Jsm.Opcode.REQ or Jsm.Opcode.REQSW or Jsm.Opcode.REQEW && args is not null && (uint)destination < program.NativeObjects.Count)
        {
            int id = program.NativeObjects[destination];
            EditorHandler[] matches = Handlers.Where(handler => handler.ObjectId == id && handler.Script.Id == args[1].Value).ToArray();
            target = matches.Length == 1 ? matches[0] : null;
        }
        return new(owner, args?.First().Operation ?? pc, pc, EditorSceneStepKind.Request, Number: args?[0].Value, Request: wait, Recipient: target, Native: operation.Opcode.ToString());
    }

    private EditorSceneStep Condition(EditorHandler owner, int pc, int target)
    {
        int cursor = pc - 1;
        string? expression = ReadExpression(owner.Script.Start, ref cursor, 0);
        return new(owner, expression is null ? pc : cursor + 1, pc, EditorSceneStepKind.Condition, Expression: expression, BranchTo: target);
    }

    private string? ReadExpression(int first, ref int cursor, int depth)
    {
        if (cursor < first || depth == 8)
        {
            return null;
        }
        JsmOperation operation = program.Operations[cursor--];
        if (operation.Opcode == Jsm.Opcode.CAL)
        {
            if (operation.Parameter == 5)
            {
                return ReadExpression(first, ref cursor, depth + 1) is { } value ? $"−{value}" : null;
            }
            string? symbol = operation.Parameter switch { 0 => "+", 1 => "−", 6 => "=", 7 => "≠", 8 => ">", 9 => "<", 10 => "≤", 11 => "≥", 12 => "&", 13 => "|", _ => null };
            if (symbol is not null && ReadExpression(first, ref cursor, depth + 1) is { } right && ReadExpression(first, ref cursor, depth + 1) is { } left)
            {
                return $"({left} {symbol} {right})";
            }
            return null;
        }
        return operation.Opcode switch
        {
            Jsm.Opcode.PSHN_L => operation.Parameter.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Jsm.Opcode.PSHM_B => $"B{operation.Parameter}",
            Jsm.Opcode.PSHM_W => $"W{operation.Parameter}",
            Jsm.Opcode.PSHM_L => $"L{operation.Parameter}",
            Jsm.Opcode.PSHSM_B => $"SavedB{operation.Parameter}",
            Jsm.Opcode.PSHSM_W => $"SavedW{operation.Parameter}",
            Jsm.Opcode.PSHSM_L => $"SavedL{operation.Parameter}",
            Jsm.Opcode.PSHI_L => $"Result[{operation.Parameter}]",
            _ => null
        };
    }
}
