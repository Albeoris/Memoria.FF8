using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;

namespace Memoria.FieldEditor;

internal sealed record EditorDecorationAction(EditorHandler Handler, int Operation, Jsm.Opcode Opcode, EditorSite? LiteralSite);

internal sealed partial class EditorField
{
    public string DecorationName(int moduleId, EditorText text)
    {
        return program.Objects.FirstOrDefault(obj => obj.BackgroundModuleIndex == moduleId) is { } module
            ? objectNames.GetValueOrDefault(module.Index) ?? $"{text.Get("Module", "Модуль")} {moduleId}"
            : moduleId == 255 ? text.Get("Static background", "Статический фон") : $"{text.Get("Module", "Модуль")} {moduleId}";
    }

    public IReadOnlyList<EditorDecorationAction> DecorationActions(int moduleId)
    {
        int? objectId = program.Objects.FirstOrDefault(obj => obj.BackgroundModuleIndex == moduleId)?.Index;
        if (objectId is null)
        {
            return [];
        }
        HashSet<int> entries = program.NativeScriptPointers.Select(pointer => pointer.Script.Start).Concat(
            program.Operations.Where(operation => operation.Opcode is Jsm.Opcode.JMP or Jsm.Opcode.JPF).Select(operation => JsmProgram.JumpTarget(operation.Index, operation.Parameter))).ToHashSet();
        List<EditorDecorationAction> result = [];
        foreach (EditorHandler owner in Handlers.Where(handler => handler.ObjectId == objectId))
        {
            foreach (int pc in owner.Script.ReachableOperations.Where(pc => OwnsPosition(owner, pc)).Order())
            {
                Jsm.Opcode opcode = program.Operations[pc].Opcode;
                int arity = opcode switch
                {
                    Jsm.Opcode.BGANIMESPEED or Jsm.Opcode.BGANIMEFLAG => 1,
                    Jsm.Opcode.BGANIME or Jsm.Opcode.RBGANIME or Jsm.Opcode.RBGANIMELOOP => 2,
                    Jsm.Opcode.BGANIMESYNC or Jsm.Opcode.BGSHADE or Jsm.Opcode.BGSHADEOFF or Jsm.Opcode.BGSHADESTOP or Jsm.Opcode.RBGSHADELOOP => 0,
                    _ => -1
                };
                if (arity < 0)
                {
                    continue;
                }
                EditorSite? literal = null;
                if (arity > 0 && Literals(program, pc, arity) is { } arguments && OwnsPosition(owner, arguments[0].Operation)
                    && !Enumerable.Range(arguments[0].Operation + 1, pc - arguments[0].Operation).Any(entries.Contains))
                {
                    literal = new(owner.Pointer.Index, objectId.Value, pc, EditorSiteKind.Animation, arguments, null);
                }
                result.Add(new(owner, pc, opcode, literal));
            }
        }
        return result;
    }
}
