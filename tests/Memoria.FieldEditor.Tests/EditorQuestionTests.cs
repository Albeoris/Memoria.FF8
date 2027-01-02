using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorQuestionTests
{
    [Fact]
    public void QuestionMapsAnswerNamesToRelativeResultsAndKeepsCursorAndCancelAsAbsoluteLines()
    {
        EditorSceneQuestion question = new("request", "Will you come?", [new("Help", "wait 5\nwait 5\nsay yes"), new("Decline", "say no"), new("Ask why", "say explain")], 2, 1);
        Assert.Equal("Will you come?{Line}Help{Line}Decline{Line}Ask why", question.Message);
        string source = question.Compose();
        Assert.StartsWith("ask request 1 3 3 2", source, StringComparison.Ordinal);
        EditorSceneSyntax syntax = EditorSceneSyntax.Read(source);
        Assert.Equal(["wait 5", "wait 5", "say yes"], Actions(syntax, 0));
        Assert.Equal(["say no"], Actions(syntax, 1));
        Assert.Equal(["say explain"], Actions(syntax, 2));
        IReadOnlyList<FieldScriptAction> actions = EditorSceneActions.Parse(source);
        Assert.Equal(new int?[] { 1, 3, 3, 2 }, actions.Skip(2).Take(4).Select(action => action.Parameter));
        Assert.Equal("AASK", actions[8].Opcode);
        Assert.Equal(0, actions[10].Parameter);
        Assert.Equal("JPF", actions[12].Opcode);
        string[] labels = EditorSceneActions.Parse(source + "\n" + question.Compose()).Select(action => action.Label).OfType<string>().ToArray();
        Assert.Equal(labels.Length, labels.Distinct().Count());
        Assert.Throws<InvalidDataException>(() => (question with { Cancel = 3 }).Compose());
        Assert.Throws<InvalidDataException>(() => (question with { Prompt = "Bad{Line}prompt" }).Compose());
    }

    [Fact]
    public void ReopensGeneratedQuestionsWithoutRewritingSurroundingCommandsOrNestedLabels()
    {
        EditorSceneQuestion inner = new("detail", "Ready?", [new("Now", "wait 1"), new("Later", "")], 0, 1);
        EditorSceneQuestion outer = new("ask", "What next?", [new("Talk", inner.Compose()), new("Leave", "restore-input")], 1, 0);
        const string before = "# Heading\r\nsay opening\n\n";
        const string after = "\r\n# Custom ending\nwait 10\n";
        string source = before + outer.Compose() + after;
        EditorQuestionBlock block = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(source, "ask", "What next?\nTalk\nLeave"));
        Assert.Equal(source, block.Replace(block.Question));
        EditorSceneQuestion changed = block.Question with { Initial = 0, Cancel = 1, Answers = [block.Question.Answers[0], new("Leave", "wait 3")] };
        string result = block.Replace(changed);
        Assert.StartsWith(before + "ask ask 1 2 1 2", result, StringComparison.Ordinal);
        Assert.EndsWith(after, result, StringComparison.Ordinal);
        Assert.Contains(outer.Answers[0].Source, result, StringComparison.Ordinal);
        Assert.DoesNotContain("restore-input", result, StringComparison.Ordinal);
        Assert.Null(EditorQuestionBlock.Read(source.Replace("if-result eq 0", "if-result ne 0", StringComparison.Ordinal), "ask", "What next?\nTalk\nLeave"));
        Assert.Null(EditorQuestionBlock.Read("ask ask 1 2 1 2\nif-result eq 0 decline\nlabel decline", "ask", "What next?\nTalk\nLeave"));
    }

    [Fact]
    public void InvitationExampleReturnsZeroForHelpAndOneForDeclineOrCancel()
    {
        EditorSceneSyntax syntax = EditorSceneSyntax.Read("""
            say invitation
            ask question 1 2 1 2
            if-result eq 0 decline
            say agree
            set global rescueStage 2
            jump endChoice
            label decline
            say refuse
            set global rescueStage 1
            label endChoice
            """);
        Assert.Equal(["say invitation", "say agree", "set global rescueStage 2"], Actions(syntax, 0));
        Assert.Equal(["say invitation", "say refuse", "set global rescueStage 1"], Actions(syntax, 1));
    }

    [Fact]
    public void TracesMultipleComparisonsAndDoesNotAssumeGameStateOrAResultAfterAnotherOperation()
    {
        EditorSceneSyntax syntax = EditorSceneSyntax.Read("""
            ask query 2 4 2 3
            if-result lt 2 last
            if-result ne 1 middle
            say first
            jump done
            label middle
            say middle
            jump done
            label last
            say third
            label done
            if-variable global stage eq 0 busy
            say ready
            jump check
            label busy
            say busy
            label check
            give-card 35
            if-result eq 0 full
            say reward
            jump end
            label full
            say full
            label end
            """);
        Assert.Equal(["say first", "say ready", "say busy", "say reward", "say full"], Actions(syntax, 0));
        Assert.Equal(["say middle", "say ready", "say busy", "say reward", "say full"], Actions(syntax, 1));
        Assert.Equal(["say third", "say ready", "say busy", "say reward", "say full"], Actions(syntax, 2));
        EditorChoicePath path = EditorChoicePath.Trace(syntax, 0, 1);
        Assert.Equal([1, 2], path.Decisions.Order());
        Assert.Equal([11, 18], path.Uncertain.Order());
    }

    [Fact]
    public void OriginalChoiceCanContinueAfterActionsOrTransferWithoutChangingStockCancel()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        using GameAssets assets = new(install!);
        EditorField field = new(assets, 142);
        EditorScene scene = Assert.Single(field.ReadScenes(), entry => entry.Key == "Control_66_3110");
        EditorSceneStep choice = Assert.Single(field.ReadSceneSteps(scene, scene.Entry), step => step.Kind == EditorSceneStepKind.Choice);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-editor-choice-actions-");
        try
        {
            EditorMod mod = EditorMod.Create(temp.FullName, "choice-actions", "Choice actions");
            EditorDocument document = new(field, mod);
            document.ExtendChoice(choice, "Continue", "", "wait 2\nwait 2", EditorChoiceEnding.ContinueOriginal);
            document.Save();
            EditorDocument reopened = new(field, mod);
            Assert.Equal(choice.Operation, reopened.OriginalQuestion(Assert.Single(reopened.ActiveEdits))?.Operation);
            Assert.Equal(new EditorChoiceExtension("Continue", "", 2, "wait 2\nwait 2", EditorChoiceEnding.ContinueOriginal), reopened.ExtendedChoice(choice));
            IReadOnlyList<FieldScriptInstruction> linked = FieldScriptCompiler.ReadInstructions(reopened.Compile().Program);
            Assert.Equal(new int?[] { 0, 2, 0, 1 }, linked.Skip(choice.Operation - 6).Take(4).Select(op => op.Parameter));
            int stock = linked[choice.Operation + 4].BranchTarget!.Value;
            Assert.Equal(["WAIT", "WAIT", "POPI_L"], linked.Skip(choice.Operation + 5).Take(stock - choice.Operation - 5).Where(op => op.Opcode != "PSHN_L").Select(op => op.Opcode));
            Assert.Equal(0, linked[stock - 2].Parameter);
            Assert.Equal(0, linked[stock - 1].Parameter);
            Assert.Equal("PSHI_L", linked[stock].Opcode);
            FieldScriptEdit edit = Assert.Single(reopened.ActiveEdits);
            string decorated = edit.AuthoringSource!.Replace("text ", "# header\n text \t", StringComparison.Ordinal)
                .Replace("label ", "# final label\n  label  ", StringComparison.Ordinal)
                .ReplaceLineEndings("\r\n");
            reopened.SetEpisode(choice.Owner, edit.Operation, edit.Expect.Count, edit.Title!, edit.Actions, edit, decorated);
            Assert.Equal("wait 2\r\nwait 2", reopened.ExtendedChoice(choice)?.Actions);
            reopened.ExtendChoice(choice, "Continue", "", "wait 2\nwait 3", EditorChoiceEnding.ContinueOriginal);
            Assert.Equal(decorated.Replace("wait 2\r\nwait 2", "wait 2\r\nwait 3", StringComparison.Ordinal), Assert.Single(reopened.ActiveEdits).AuthoringSource);
            Assert.Throws<InvalidDataException>(() => reopened.ExtendChoice(choice, "Transfer", "", "wait 1", EditorChoiceEnding.Transfer));
            const string transfer = "transfer 219 98 -197 -1445 0 64";
            Assert.Throws<InvalidDataException>(() => reopened.ExtendChoice(choice, "Transfer", "", transfer + "\nwait 4", EditorChoiceEnding.FinishConversation));
            Assert.Throws<InvalidDataException>(() => reopened.ExtendChoice(choice, "Transfer", "", transfer + "\n" + transfer, EditorChoiceEnding.Transfer));
            Assert.Equal(EditorChoiceEnding.ContinueOriginal, reopened.ExtendedChoice(choice)?.Ending);
            reopened.ExtendChoice(choice, "Transfer", "Off we go.", transfer, EditorChoiceEnding.Transfer);
            Assert.Equal(new EditorChoiceExtension("Transfer", "Off we go.", 2, transfer, EditorChoiceEnding.Transfer), reopened.ExtendedChoice(choice));
            Assert.Single(reopened.ActiveEdits);
            linked = FieldScriptCompiler.ReadInstructions(reopened.Compile().Program);
            stock = linked[choice.Operation + 4].BranchTarget!.Value;
            Assert.Equal("MAPJUMP3", linked[stock - 1].Opcode);
            Assert.Equal("PSHI_L", linked[stock].Opcode);
            reopened.Undo();
            Assert.Equal(EditorChoiceEnding.ContinueOriginal, reopened.ExtendedChoice(choice)?.Ending);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static string[] Actions(EditorSceneSyntax syntax, int result)
    {
        int question = Array.FindIndex(syntax.Commands, command => command.Words[0] == "ask");
        EditorChoicePath path = EditorChoicePath.Trace(syntax, question, result);
        return syntax.Commands.Where((command, index) => path.Visible.Contains(index) && command.Words[0] is "wait" or "say" or "set").Select(command => string.Join(" ", command.Words)).ToArray();
    }
}
