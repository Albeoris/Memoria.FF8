using EvilForest.FF8;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public static partial class FieldScriptCompiler
{
    private sealed record ActorAddition(OwnedFieldScriptPatch Owner, string Package, FieldScriptActor Actor, int? ModelId, FieldGroup Group, FieldScriptActorHandler?[] Slots, FieldScriptActorBinding Binding);
    private sealed record CallTarget(int RawObject, int Label, int Pointer, bool Subroutine);
    private sealed record ActorPlan(ActorAddition[] Additions, IReadOnlyList<FieldScriptActorBinding> Bindings, IReadOnlyDictionary<(string Package, string Actor, string Handler), CallTarget> Calls, IReadOnlyDictionary<(int Object, int Slot), CallTarget> OriginalCalls);

    private static ActorPlan PlanActors(JsmFile file, IReadOnlyList<(OwnedFieldScriptPatch Owner, string Package, FieldScriptActor Actor)> actors, Func<FieldScriptActorModel, int>? resolveActorModel)
    {
        int nextLabel = file.Groups.Select(group => group.FirstScript + group.ScriptCount).DefaultIfEmpty().Max();
        int nextPointer = file.Scripts.Length;
        List<ActorAddition> additions = [];
        Dictionary<(string Package, string Actor, string Handler), CallTarget> calls = [];
        var originalTargets = BaselineCallTargets(file);
        foreach (var (owner, package, actor) in actors)
        {
            int objectId = file.Groups.Length + additions.Count;
            FieldScriptActorHandler?[] handlers = new FieldScriptActorHandler?[4 + actor.Handlers.Count(handler => handler.Event is null)];
            foreach (FieldScriptActorHandler handler in actor.Handlers.Where(handler => handler.Event.HasValue))
            {
                handlers[(int)handler.Event!.Value] = handler;
            }
            int slot = 4;
            foreach (FieldScriptActorHandler handler in actor.Handlers.Where(handler => handler.Event is null).OrderBy(handler => handler.Name, StringComparer.Ordinal))
            {
                handlers[slot++] = handler;
            }
            List<FieldScriptHandlerBinding> bindings = [];
            for (slot = 0; slot < handlers.Length; slot++)
            {
                if (handlers[slot] is not { } handler)
                {
                    continue;
                }
                if (handler.Subroutine && handler.Event.HasValue)
                {
                    throw Problem(owner, $"Actor '{actor.Name}' handler '{handler.Name}' cannot be both an event and a subroutine.");
                }
                if (!calls.TryAdd((package, actor.Name, handler.Name), new(objectId, nextLabel + slot, nextPointer + slot, handler.Subroutine)))
                {
                    throw Problem(owner, $"Actor '{actor.Name}' has a duplicate package handler '{handler.Name}'.");
                }
                bindings.Add(new(handler.Name, slot, nextPointer + slot));
            }
            if (nextLabel > 511 || objectId >= 255 || additions.Any(addition => addition.Package == package && addition.Actor.Name == actor.Name))
            {
                throw Problem(owner, $"Actor '{actor.Name}' exceeds the native group directory or duplicates a package actor.");
            }
            int? model = actor.Model is { } sourceModel ? resolveActorModel?.Invoke(sourceModel) ?? sourceModel.ModelId : null;
            if (model is < 0 or >= ushort.MaxValue)
            {
                throw Problem(owner, $"Actor '{actor.Name}' has no resolved native model.");
            }
            string? visualAsset = actor.Model?.VisualAsset;
            if (visualAsset is not null && !FieldActorVisualAsset.IsModelPath(visualAsset))
            {
                throw Problem(owner, $"Actor '{actor.Name}' requires a package-relative GLB or VRM under visuals/.");
            }
            FieldScriptActorBinding binding = new(package, actor.Name, actor.DisplayName, objectId, bindings.AsReadOnly()) { ModelFieldId = actor.Model?.FieldId, ModelId = actor.Model?.ModelId, VisualSourceSlot = visualAsset is null ? null : model, VisualAsset = visualAsset };
            additions.Add(new(owner, package, actor, model, new(GroupKind.Actor, nextLabel, handlers.Length), handlers, binding));
            nextLabel += handlers.Length;
            nextPointer += handlers.Length;
        }
        return new(additions.ToArray(), additions.Select(actor => actor.Binding).ToArray(), calls, originalTargets);
    }

    private static Dictionary<(int Object, int Slot), CallTarget> BaselineCallTargets(JsmFile file)
    {
        int[] nativeGroups = file.NativeGroups();
        int[] logicalGroups = Enumerable.Range(0, file.Groups.Length).OrderBy(index => file.Groups[index].FirstScript).ToArray();
        Dictionary<(int Object, int Slot), CallTarget> targets = [];
        int pointer = 0;
        foreach ((int group, int objectId) in logicalGroups.Select((group, index) => (group, index)))
        {
            FieldGroup original = file.Groups[group];
            for (int slot = 0; slot < original.ScriptCount; slot++, pointer++)
            {
                int start = file.Scripts[pointer].Position;
                int end = pointer + 1 < file.Scripts.Length ? file.Scripts[pointer + 1].Position : file.End.Position;
                var returns = file.Code.AsSpan(start, end - start).ToArray().Where(word => word.Opcode == Opcode.RET).ToArray();
                bool subroutine = returns.Length > 0 && returns.All(word => word.Parameter == 9);
                targets.Add((objectId, slot), new(Array.IndexOf(nativeGroups, group), original.FirstScript + slot, pointer, subroutine));
            }
        }
        return targets;
    }

    private static void AddCall(List<Word> words, OwnedFieldScriptPatch owner, string package, FieldScriptAction action, ActorPlan plan)
    {
        FieldScriptCall call = action.Call!;
        if (action is { Parameter: not null } or { BranchHighByte: not null } or { Target: not null } || call.Priority is < 0 or > 7
            || action.Opcode is not ("REQ" or "REQSW" or "REQEW" or "GJMP"))
        {
            throw Problem(owner, "A symbolic call requires REQ, REQSW, REQEW or GJMP with a native priority from 0 to 7.");
        }
        CallTarget? target = call switch
        {
            { Actor: string actor, Handler: string handler, ObjectId: null, Slot: null } => plan.Calls.GetValueOrDefault((package, actor, handler)),
            { Actor: null, Handler: null, ObjectId: int obj, Slot: int slot } => plan.OriginalCalls.GetValueOrDefault((obj, slot)),
            _ => null
        };
        bool globalJump = action.Opcode == "GJMP";
        if (target is null || target.Subroutine != globalJump)
        {
            throw Problem(owner, "A symbolic call must resolve an existing compatible handler. GJMP uses a RET9 subroutine and REQ uses a request body.");
        }
        if (globalJump)
        {
            words.Add(new(Opcode.GJMP, target.Pointer));
            return;
        }
        // REQ consumes the native priority and then the absolute target label.
        words.Add(new(Opcode.PSHN_L, call.Priority));
        words.Add(new(Opcode.PSHN_L, target.Label));
        words.Add(new(Enum.Parse<Opcode>(action.Opcode), target.RawObject));
    }

    private static IEnumerable<FieldScriptAction> ActorActions(FieldScriptActor actor)
    {
        return actor.Handlers.SelectMany(handler => handler.Actions).Concat(VisibilityGuard(actor.Visibility));
    }

    private static IEnumerable<FieldScriptAction> VisibilityGuard(FieldScriptActorVisibility? visibility)
    {
        if (visibility?.StoryMinimum is int minimum)
        {
            yield return Op(Opcode.PSHM_W, 256);
            yield return Op(Opcode.PSHN_L, minimum);
            yield return Op(Opcode.CAL, 8);
            yield return Jump(Opcode.JPF, "hidden");
        }
        if (visibility?.StoryMaximum is int maximum)
        {
            yield return Op(Opcode.PSHM_W, 256);
            yield return Op(Opcode.PSHN_L, maximum);
            yield return Op(Opcode.CAL, 10);
            yield return Jump(Opcode.JPF, "hidden");
        }
        if (visibility?.PartyMember is int member)
        {
            yield return Op(Opcode.PSHN_L, member);
            yield return Op(Opcode.ISPARTY);
            yield return Op(Opcode.PSHI_L, 0);
            yield return Op(Opcode.PSHN_L, 0);
            yield return Op(Opcode.CAL, 8);
            yield return Jump(Opcode.JPF, "hidden");
        }
        if (visibility?.Variable is string variable)
        {
            yield return new() { Read = new(FieldScriptVariableScope.Global, variable) };
            foreach (FieldScriptAction literal in PushInteger(visibility.EqualsValue))
            {
                yield return literal;
            }
            yield return Op(Opcode.CAL, 6);
            yield return Jump(Opcode.JPF, "hidden");
        }
    }

    private static IEnumerable<FieldScriptAction> PushInteger(int value)
    {
        if (value is >= -0x80_0000 and <= 0x7f_ffff)
        {
            yield return Op(Opcode.PSHN_L, value);
            yield break;
        }
        yield return Op(Opcode.PSHN_L, value >> 16);
        yield return Op(Opcode.PSHN_L, 16);
        yield return Op(Opcode.CAL, 17);
        yield return Op(Opcode.PSHN_L, (ushort)value);
        yield return Op(Opcode.CAL, 13);
    }

    private static FieldScriptAction Op(Opcode opcode, int? parameter = null) => new() { Opcode = opcode.ToString(), Parameter = parameter };

    private static FieldScriptAction Jump(Opcode opcode, string target) => new() { Opcode = opcode.ToString(), Target = target };

    private static void AppendActorScripts(PreparedPlan plan, List<Word> words, List<BranchFixup> branches, IReadOnlyDictionary<(string Package, FieldScriptVariableScope Scope, string Name), int> bindingOperands, List<ScriptPointer> pointers)
    {
        foreach (ActorAddition addition in plan.Actors.Additions)
        {
            for (int slot = 0; slot < addition.Slots.Length; slot++)
            {
                FieldScriptActorHandler? handler = addition.Slots[slot];
                pointers.Add(new(words.Count, true));
                words.Add(new(Opcode.LBL, addition.Group.FirstScript + slot));
                if (slot == (int)FieldScriptActorEvent.Initialize && !addition.Actor.ScriptOnly)
                {
                    EmitInitialActor(addition, words, branches, bindingOperands, plan);
                }
                Dictionary<string, int> labels = new(StringComparer.Ordinal);
                int firstBranch = branches.Count;
                if (handler is not null)
                {
                    foreach (FieldScriptAction action in handler.Actions)
                    {
                        if (action.Label is string label && (!ValidLabel(label) || !labels.TryAdd(label, words.Count)))
                        {
                            throw Problem(addition.Owner, $"Actor '{addition.Actor.Name}' handler '{handler.Name}' has an invalid or duplicate label '{label}'.");
                        }
                        if (action.Opcode == "RET" && action.Parameter != (handler.Subroutine ? 9 : 8) || slot == (int)FieldScriptActorEvent.Update && action.Opcode == "RET")
                        {
                            throw Problem(addition.Owner, $"Actor '{addition.Actor.Name}' handler '{handler.Name}' has an incompatible native return.");
                        }
                        AddAction(words, branches, labels, addition.Owner, addition.Package, action, bindingOperands, plan, plan.Actors.OriginalCalls.Count);
                    }
                }
                if (branches.Skip(firstBranch).Any(branch => branch.BaselineTarget.HasValue))
                {
                    throw Problem(addition.Owner, "A new handler's relative branches stay within its own body. Use a typed call to enter another handler.");
                }
                if (slot == (int)FieldScriptActorEvent.Update)
                {
                    words.Add(new(Opcode.HALT));
                }
                words.Add(new(Opcode.RET, handler?.Subroutine == true ? 9 : 8));
            }
        }
    }

    private static void EmitInitialActor(ActorAddition addition, List<Word> words, List<BranchFixup> branches, IReadOnlyDictionary<(string Package, FieldScriptVariableScope Scope, string Name), int> bindingOperands, PreparedPlan plan)
    {
        if (addition.ModelId is not int modelId || addition.Actor.Model is not { } model || addition.Actor.Placement is not { } place)
        {
            throw Problem(addition.Owner, $"Actor '{addition.Actor.Name}' requires its selected model and placement.");
        }
        words.AddRange([
            new(Opcode.SETMODEL, modelId),
            new(Opcode.PSHN_L, model.RunAnimation),
            new(Opcode.PSHN_L, model.WalkAnimation),
            new(Opcode.BASEANIME, model.IdleAnimation),
            new(Opcode.PSHN_L, place.X), new(Opcode.PSHN_L, place.Y), new(Opcode.PSHN_L, place.Z), new(Opcode.SET3, place.Triangle),
            new(Opcode.PSHN_L, place.Direction), new(Opcode.DIR)
        ]);
        Dictionary<string, int> labels = new(StringComparer.Ordinal);
        foreach (FieldScriptAction action in VisibilityGuard(addition.Actor.Visibility))
        {
            AddAction(words, branches, labels, addition.Owner, addition.Package, action, bindingOperands, plan, plan.Actors.OriginalCalls.Count);
        }
        words.Add(new(Opcode.SHOW));
        if (addition.Slots[(int)FieldScriptActorEvent.Talk] is not { Actions.Count: > 0 })
        {
            words.Add(new(Opcode.TALKOFF));
        }
        if (addition.Slots[(int)FieldScriptActorEvent.Contact] is not { Actions.Count: > 0 })
        {
            words.Add(new(Opcode.PUSHOFF));
        }
        if (addition.Actor.Visibility is not null)
        {
            AddAction(words, branches, labels, addition.Owner, addition.Package, Jump(Opcode.JMP, "ready"), bindingOperands, plan, plan.Actors.OriginalCalls.Count);
            labels.Add("hidden", words.Count);
            words.Add(new(Opcode.HIDE));
            labels.Add("ready", words.Count);
        }
    }
}
