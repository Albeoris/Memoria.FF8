using Albeoris.Games.FF8.Msd;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorChoiceTests
{
    [Fact]
    public void AddAnswerToOriginalMagicQuestionKeepsTheOriginalCasesAndPersistsOneChange()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        using GameAssets assets = new(install!);
        EditorField field = new(assets, 142);
        EditorScene magic = Assert.Single(field.ReadScenes(), entry => entry.Key == "Control_66_3110");
        EditorSceneStep choice = Assert.Single(field.ReadSceneSteps(magic, magic.Entry), step => step.Kind == EditorSceneStepKind.Choice);
        Assert.Equal(70, choice.Message);
        Assert.Equal(new[] { 0, 1, 0, 1 }, choice.Choice);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-extra-choice-");
        try
        {
            string packageRoot = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTHORED_CHOICE_EXPORT") ?? temp.FullName;
            EditorMod mod = EditorMod.Create(packageRoot, "magic-choice", "Magic choice");
            EditorDocument document = new(field, mod);
            Assert.True(document.CanExtendChoice(choice));
            const string label = "Let's follow the rules.";
            const string reply = "All right. See you in class.";
            document.ExtendChoice(choice, label, reply);
            Assert.Equal(new EditorChoiceExtension(label, reply, 2), document.ExtendedChoice(choice));
            FieldScriptEdit edit = Assert.Single(document.ActiveEdits);
            Assert.Equal(choice.Owner.Pointer.Index, edit.ScriptPointer);
            Assert.Equal(field.Word(choice.Start + 1), edit.Expect[0]);
            FieldScriptCompilation linked = document.Compile();
            IReadOnlyList<FieldScriptInstruction> instructions = FieldScriptCompiler.ReadInstructions(linked.Program);
            FieldScriptInstruction ask = instructions[choice.Operation];
            Assert.Equal("AASK", ask.Opcode);
            Assert.Equal(new int?[] { 0, 2, 0, 1 }, instructions.Skip(ask.Operation - 6).Take(4).Select(word => word.Parameter));
            IReadOnlyList<string> messages = MsdFile.Read(linked.Messages, NativeTextEncoding.CreateField(field.Language, field.Name)).Texts;
            Assert.Equal(field.BankText[70], messages[70]);
            int authoredMessage = instructions[ask.Operation - 7].Parameter!.Value;
            Assert.Equal(field.BankText[70].Replace("{End}", "{Line}" + label + "{End}", StringComparison.Ordinal), linked.TextOverlays.GetValueOrDefault(authoredMessage, messages[authoredMessage]));
            FieldScriptInstruction newBranch = instructions[choice.Operation + 4];
            Assert.Equal("JPF", newBranch.Opcode);
            Assert.Equal("PSHI_L", instructions[newBranch.BranchTarget!.Value].Opcode);
            FieldScriptInstruction restore = instructions.Skip(choice.Operation + 5).First(word => word.Opcode == "JMP");
            Assert.Equal("UCON", instructions[restore.BranchTarget!.Value].Opcode);
            document.Undo();
            Assert.Null(document.ExtendedChoice(choice));
            Assert.Equal(field.Program, document.Compile().Program);
            document.Redo();
            Assert.Equal(linked.Program, document.Compile().Program);
            document.Save();
            EditorDocument opened = new(field, mod);
            Assert.Equal(new EditorChoiceExtension(label, reply, 2), opened.ExtendedChoice(choice));
            Assert.Equal(linked.Program, opened.Compile().Program);
            string preserved = edit.Actions[0].Text!;
            opened.Remove(Assert.Single(opened.ReadChanges()));
            opened.ExtendChoice(choice, "Ask again", "Yes.");
            Assert.NotEqual(preserved, Assert.Single(opened.ActiveEdits).Actions[0].Text);
            Assert.Equal(document.Patch.Dialogue[preserved]["en"], opened.Patch.Dialogue[preserved]["en"]);
            Assert.Equal(new EditorChoiceExtension("Ask again", "Yes.", 2), opened.ExtendedChoice(choice));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
