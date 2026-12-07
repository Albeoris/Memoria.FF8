using System.Security.Cryptography;
using Albeoris.Games.FF8.Msd;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods.Tests;

public sealed class FieldScriptCompilerTests
{
    private const string Source = """
        using EvilForest.FF8;
        using static EvilForest.FF8.Values;
        public static class Field
        {
            public static void Define(FieldWriter field)
            {
                var actor = field.Group(GroupKind.Actor, "Actor");
                field.Script(actor, "First", callable: false, () =>
                {
                    field.SetPlayerControl(true);
                    field.Jump("Tail");
                    field.Return();
                });
                field.Script(actor, "Second", callable: true, () =>
                {
                    field.Push(20);
                    field.Label("Tail");
                    field.Wait(3);
                    field.Return();
                });
            }
        }
        """;

    [Fact]
    public void ScriptOnlyActorRunsItsUpdateWithoutAllocatingAModelOrPlacement()
    {
        byte[] baseline = FieldScriptCompiler.CompileSource(Source);
        OwnedFieldScriptPatch owner = Patch("listener");
        FieldScriptActor listener = new() { Name = "listener", ScriptOnly = true, Handlers = [new() { Name = "poll", Event = FieldScriptActorEvent.Update, Actions = [Action("NOP")] }] };
        FieldScriptPatch patch = owner.Patch with { Actors = [listener] };
        FieldScriptCompilation result = FieldScriptCompiler.Compile(baseline, Messages(), 226, "field", "en", [owner with { Patch = patch }], resolveActorModel: _ => throw new InvalidOperationException("Unexpected model lookup."));
        var binding = Assert.Single(result.Actors);
        Assert.Null(binding.ModelId);
        int update = Assert.Single(binding.Handlers).ScriptPointer;
        Assert.Equal(new[] { "LBL", "RET" }, FieldScriptCompiler.ReadInstructions(result.Program).Where(instruction => instruction.ScriptPointer == update - 1).Select(instruction => instruction.Opcode));
        Assert.Equal(new[] { "LBL", "NOP", "HALT", "RET" }, FieldScriptCompiler.ReadInstructions(result.Program).Where(instruction => instruction.ScriptPointer == update).Select(instruction => instruction.Opcode));
        FieldScriptPatch invalid = patch with { Actors = [listener with { ScriptOnly = false }] };
        Assert.Throws<InvalidDataException>(() => FieldScriptCompiler.Compile(baseline, Messages(), 226, "field", "en", [owner with { Patch = invalid }]));
    }

    [Fact]
    public void CompilesDisjointEditsAndRelocatesCrossScriptBranches()
    {
        byte[] baseline = FieldScriptCompiler.CompileSource(Source);
        IReadOnlyList<FieldScriptInstruction> instructions = FieldScriptCompiler.ReadInstructions(baseline);
        byte[] msd = Messages();
        OwnedFieldScriptPatch first = Patch("first", Edit(instructions[1], Action("UCOFF"), Action("NOP")));
        OwnedFieldScriptPatch second = Patch("second", Edit(instructions[5], Action("PSHN_L", 21)));
        FieldScriptCompilation result = FieldScriptCompiler.Compile(baseline, msd, 226, "field", "en", [second, first]);
        IReadOnlyList<FieldScriptInstruction> effective = FieldScriptCompiler.ReadInstructions(result.Program);
        Assert.Equal("UCOFF", effective[1].Opcode);
        Assert.Equal("NOP", effective[2].Opcode);
        Assert.Equal(7, effective[3].BranchTarget);
        Assert.Equal(21, effective[6].Parameter);
        Assert.Same(msd, result.Messages);
        Assert.Equal(result.Program, FieldScriptCompiler.Compile(baseline, msd, 226, "field", "en", [first, second]).Program);
    }

    [Fact]
    public void RejectsOverlappingEditsAndIncorrectOriginalWords()
    {
        byte[] baseline = FieldScriptCompiler.CompileSource(Source);
        FieldScriptInstruction instruction = FieldScriptCompiler.ReadInstructions(baseline)[1];
        OwnedFieldScriptPatch first = Patch("first", Edit(instruction, Action("UCOFF")));
        OwnedFieldScriptPatch second = Patch("second", Edit(instruction, Action("NOP")));
        InvalidDataException conflict = Assert.Throws<InvalidDataException>(() => FieldScriptCompiler.Compile(baseline, Messages(), 226, "field", "en", [second, first]));
        Assert.Contains("Memoria/first", conflict.Message, StringComparison.Ordinal);
        Assert.Contains("Memoria/second", conflict.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => FieldScriptCompiler.Compile(baseline, Messages(), 226, "field", "en", [Patch("changed", Edit(instruction with { EncodedWord = uint.MaxValue }, Action("NOP")))]));
    }

    [Fact]
    public void CompilesSourceEditsBackToTheSameProgramAndPreservesNoOpIdentity()
    {
        byte[] baseline = FieldScriptCompiler.CompileSource(Source);
        Assert.Empty(FieldScriptCompiler.CompileSourceEdit(baseline, FieldScriptCompiler.ExportSource(baseline, "field")));
        string edited = Source.Replace("field.SetPlayerControl(true);", "field.SetPlayerControl(false);\n                    field.Command(Opcode.NOP);", StringComparison.Ordinal)
            .Replace("field.Push(20);", "field.Push(21);", StringComparison.Ordinal);
        IReadOnlyList<FieldScriptEdit> edits = FieldScriptCompiler.CompileSourceEdit(baseline, edited);
        Assert.Equal(2, edits.Count);
        Assert.Equal(FieldScriptCompiler.CompileSource(edited), FieldScriptCompiler.Compile(baseline, Messages(), 226, "field", "en", [Patch("source", edits.ToArray())]).Program);
        FieldScriptInstruction noOp = FieldScriptCompiler.ReadInstructions(baseline)[1];
        Assert.Same(baseline, FieldScriptCompiler.Compile(baseline, Messages(), 226, "field", "en", [Patch("same", Edit(noOp, Action(noOp.Opcode)))]).Program);
    }

    [Fact]
    public void WritesLocalAndGlobalOperandsAndAppendsSelectedLanguageText()
    {
        byte[] baseline = FieldScriptCompiler.CompileSource(Source);
        byte[] msd = Messages();
        var global = new FieldScriptVariableRef(FieldScriptVariableScope.Global, "flag");
        var local = new FieldScriptVariableRef(FieldScriptVariableScope.Field, "flag");
        FieldScriptEdit edit = Edit(FieldScriptCompiler.ReadInstructions(baseline)[1], Action("PSHN_L", 2), new FieldScriptAction { Write = global },
            new FieldScriptAction { Read = global }, new FieldScriptAction { Write = local }, new FieldScriptAction { Read = local }, new FieldScriptAction { Text = "reply" });
        OwnedFieldScriptPatch owner = Patch("translated", edit);
        owner = owner with
        {
            Patch = owner.Patch with
            {
                Edits = [],
                Variants = [new FieldScriptVariant { ProgramSha256 = Convert.ToHexString(SHA256.HashData(baseline)), Languages = ["en"], Edits = [edit] }],
                Variables = [new("flag", FieldScriptVariableScope.Field), new("flag", FieldScriptVariableScope.Global)],
                Dialogue = new() { ["reply"] = new() { ["en"] = "One\nTwo", ["ru"] = "Сначала\nДальше" } }
            }
        };
        FieldScriptCompilation result = FieldScriptCompiler.Compile(baseline, msd, 226, "field", "en", [owner], "ru");
        Assert.Equal(new[] { "Original{End}", "One{Line}Two{End}" }, MsdFile.Read(result.Messages, NativeTextEncoding.CreateField("en", "field")).Texts);
        Assert.Equal("Сначала{Line}Дальше{End}", result.TextOverlays[1]);
        FieldScriptBindingTable bindings = Assert.IsType<FieldScriptBindingTable>(result.Bindings);
        Assert.Equal(FieldScriptVariableScope.Global, bindings.At(FieldScriptBindingTable.OperandBase).Scope);
        Assert.Equal(FieldScriptVariableScope.Field, bindings.At(FieldScriptBindingTable.OperandBase + 1).Scope);
        IReadOnlyList<FieldScriptInstruction> operations = FieldScriptCompiler.ReadInstructions(result.Program);
        Assert.Equal("POPM_L", operations[2].Opcode);
        Assert.Equal(FieldScriptBindingTable.OperandBase, operations[2].Parameter);
        Assert.Equal("PSHM_L", operations[5].Opcode);
        Assert.Equal(FieldScriptBindingTable.OperandBase + 1, operations[5].Parameter);
        Assert.Equal(1, operations[6].Parameter);
        Assert.Throws<InvalidDataException>(() => FieldScriptCompiler.Compile(baseline, msd, 226, "field", "fr", [owner]));
    }

    [Fact]
    public void RecompilingEditedPackageSourceKeepsNamedOperandsAndAuthoredDialogue()
    {
        byte[] baseline = FieldScriptCompiler.CompileSource(Source);
        byte[] msd = Messages();
        FieldScriptVariableRef flag = new(FieldScriptVariableScope.Global, "flag");
        FieldScriptEdit edit = Edit(FieldScriptCompiler.ReadInstructions(baseline)[1], Action("PSHN_L", 2), new FieldScriptAction { Write = flag },
            new FieldScriptAction { Read = flag }, new FieldScriptAction { Opcode = "JPF", Target = "skipReply" },
            Action("PSHN_L", 0), new FieldScriptAction { Text = "reply" }, Action("PSHN_L", 36), Action("PSHN_L", 8), Action("AMESW"),
            new FieldScriptAction { Label = "skipReply" }, Action("UCON"));
        OwnedFieldScriptPatch owner = Patch("authored", edit);
        owner = owner with { Patch = owner.Patch with { Variables = [new("flag", FieldScriptVariableScope.Global)], Dialogue = new() { ["reply"] = new() { ["en"] = "Authored" } } } };
        FieldScriptCompilation current = FieldScriptCompiler.Compile(baseline, msd, 226, "field", "en", [owner]);
        string source = FieldScriptCompiler.ExportSource(current.Program, "field");
        string edited = source.Replace("field.Wait(frames: 3);", "field.Wait(frames: 5);", StringComparison.Ordinal);
        Assert.NotEqual(source, edited);

        IReadOnlyList<FieldScriptEdit> changes = FieldScriptCompiler.CompileSourceEdit(baseline, edited, current, owner.PackageId);
        FieldScriptAction[] actions = changes.SelectMany(change => change.Actions).ToArray();
        Assert.Contains(actions, action => action.Read == flag);
        Assert.Contains(actions, action => action.Write == flag);
        Assert.Contains(actions, action => action.Text == "reply");
        Assert.Throws<InvalidDataException>(() => FieldScriptCompiler.CompileSourceEdit(baseline, edited));

        FieldScriptCompilation rebuilt = FieldScriptCompiler.Compile(baseline, msd, 226, "field", "en", [owner with { Patch = owner.Patch with { Edits = changes } }]);
        Assert.Equal(FieldScriptCompiler.CompileSource(edited), rebuilt.Program);
        Assert.Equal(current.Messages, rebuilt.Messages);
        Assert.Equal(current.Bindings!.Bindings, rebuilt.Bindings!.Bindings);
        FieldScriptInstruction branch = Assert.Single(FieldScriptCompiler.ReadInstructions(rebuilt.Program), instruction => instruction.Opcode == "JPF");
        Assert.Equal("UCON", FieldScriptCompiler.ReadInstructions(rebuilt.Program)[branch.BranchTarget!.Value].Opcode);
    }

    [Fact]
    public void DeclarationOnlyPackageLeavesNativeBytesUnchangedAndExposesTheInitialValue()
    {
        byte[] program = FieldScriptCompiler.CompileSource(Source);
        byte[] msd = Messages();
        OwnedFieldScriptPatch owner = Patch("declaration");
        owner = owner with { Patch = owner.Patch with { Variables = [new("flag", FieldScriptVariableScope.Global, 5)] } };
        FieldScriptCompilation result = FieldScriptCompiler.Compile(program, msd, 226, "field", "en", [owner]);

        Assert.Same(program, result.Program);
        Assert.Same(msd, result.Messages);
        FieldScriptBinding declaration = Assert.Single(result.Bindings!.Bindings);
        Assert.Equal(5, FieldScriptVariableState.Read(null, declaration));
    }

    private static FieldScriptAction Action(string opcode, int? parameter = null) => new() { Opcode = opcode, Parameter = parameter };

    private static FieldScriptEdit Edit(FieldScriptInstruction instruction, params FieldScriptAction[] actions) =>
        new() { ScriptPointer = instruction.ScriptPointer, Operation = instruction.Operation, Expect = [instruction.EncodedWord], Actions = actions };

    private static OwnedFieldScriptPatch Patch(string package, params FieldScriptEdit[] edits) =>
        new("Memoria/" + package, "field-scripts/field.json", new FieldScriptPatch { SchemaVersion = 1, FieldId = 226, FieldName = "field", Edits = edits });

    private static byte[] Messages()
    {
        MsdFile msd = new(NativeTextEncoding.CreateField("en", "field"));
        msd.Texts.Add("Original{End}");
        return msd.Write();
    }
}
