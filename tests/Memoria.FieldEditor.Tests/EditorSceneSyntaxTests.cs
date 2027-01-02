using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorSceneSyntaxTests
{
    private const string Message = "Which gate?\nWest\nEast";

    [Fact]
    public void QuestionEditsChangeOnlySelectedOperandsAndBodyWithMixedWhitespaceAndRepeatedKeys()
    {
        string first = Question().Compose() + "\n# other instance\r\n";
        string second = Decorate(Question().Compose());
        string source = first + second + "\n# continue\r\nwait 42";
        EditorSceneSyntax syntax = EditorSceneSyntax.Read(source);
        EditorSceneCommand ask = syntax.Commands.Last(command => command.Words[0] == "ask");
        Assert.Equal(9, ask.ActionCount);
        Assert.Equal("AASK", syntax.Actions[ask.FirstAction + ask.ActionCount - 1].Opcode);
        Assert.Equal(first.Length, ask.LineStart);
        Assert.Null(EditorQuestionBlock.Read(syntax, "gate", Message, ask.Line + 1));
        EditorQuestionBlock block = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(syntax, "gate", Message, ask.Line));
        Assert.Equal(source, block.Replace(block.Question));
        Assert.Equal("wait 11", block.Question.Answers[0].Source);
        string updated = block.Replace(block.Question with
        {
            Key = "exit",
            Initial = 1,
            Answers = [block.Question.Answers[0] with { Source = "wait 15\nwait 16" }, block.Question.Answers[1]]
        });
        Assert.Equal(first + second.Replace("gate\t1  2 +1", "exit\t1  2 2", StringComparison.Ordinal).Replace("wait 11", "wait 15\r\nwait 16", StringComparison.Ordinal) + "\n# continue\r\nwait 42", updated);
        Assert.NotNull(EditorQuestionBlock.Read(updated, "exit", Message, ask.Line));
    }

    [Fact]
    public void GuardAndLabelChecksRejectAmbiguousOrAlteredControlFlow()
    {
        string source = Question().Compose();
        string end = EditorSceneSyntax.Read(source).Commands[^1].Words[1];
        Assert.Null(EditorQuestionBlock.Read(source.Replace("if-result eq 1", "if-result eq 0", StringComparison.Ordinal), "gate", Message));
        Assert.Null(EditorQuestionBlock.Read(source.Replace("jump " + end, "jump other", StringComparison.Ordinal), "gate", Message));
        Assert.Null(EditorQuestionBlock.Read(source + "\nlabel " + end, "gate", Message));
        Assert.Null(EditorQuestionBlock.Read("branch " + end + "\n" + source, "gate", Message));
        Assert.Null(EditorQuestionBlock.Read(source.Replace("wait 11", "wait ?", StringComparison.Ordinal), "gate", Message));
        EditorQuestionBlock block = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(source, "gate", Message));
        Assert.Throws<InvalidDataException>(() => block.Replace(block.Question with { Answers = [new("West", "jump " + end), new("East", "")] }));
    }

    [Fact]
    public void AddedAndRemovedAnswersRetainUnchangedBranchesAndRenumberTargets()
    {
        string source = Decorate(Question().Compose());
        EditorQuestionBlock block = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(source, "gate", Message));
        EditorSceneQuestion extra = block.Question with { Answers = [.. block.Question.Answers, new("North", "wait 33")] };
        string added = block.Replace(extra);
        EditorQuestionBlock expanded = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(added, "gate", Message + "\nNorth"));
        Assert.Equal(source, expanded.Replace(expanded.Question with { Answers = expanded.Question.Answers.Take(2).ToArray() }));
        string removed = expanded.Replace(expanded.Question with { Answers = expanded.Question.Answers.Skip(1).ToArray() });
        EditorQuestionBlock result = Assert.IsType<EditorQuestionBlock>(EditorQuestionBlock.Read(removed, "gate", "Which gate?\nEast\nNorth"));
        Assert.Equal(["wait 12", "wait 33"], result.Question.Answers.Select(answer => answer.Source));
        Assert.Contains("# keep this gap", removed, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogueAndVariableReferencesUseSourceRangesAcrossExpandedActions()
    {
        const string source = "# intro\r\n  say gate \r\n\r\n\task  gate 1 2 1 2  \n# stage\n  set global stage 2\r\nread global stage";
        FieldScriptEdit edit = new() { ScriptPointer = 3, Operation = 5, Title = "Gate", Actions = EditorSceneActions.Parse(source), AuthoringSource = source };
        FieldScriptPatch patch = new() { SchemaVersion = 1, FieldId = 92, FieldName = "room", Edits = [edit] };
        EditorDialogueUse use = EditorDocument.DialogueTargets(patch)[1];
        (int start, int end) = use.CommandRange(source);
        Assert.Equal("ask  gate 1 2 1 2", source[start..end]);
        Assert.Throws<InvalidDataException>(() => use.CommandRange(source.Replace("ask  gate", "ask  ticket", StringComparison.Ordinal)));
        EditorQuest quest = new(patch, []);
        EditorVariableReference[] references = quest.References(new("stage", FieldScriptVariableScope.Global)).ToArray();
        Assert.Equal([true, false], references.Select(reference => reference.Write));
        Assert.EndsWith(" · 6", references[0].Location, StringComparison.Ordinal);
        Assert.EndsWith(" · 7", references[1].Location, StringComparison.Ordinal);
        FieldScriptAction[] imported = [new() { Label = "begin", Write = new(FieldScriptVariableScope.Global, "stage") }];
        EditorSceneSyntax fallback = EditorSceneSyntax.ForActions(imported, source);
        Assert.Equal(0, fallback.Commands[0].ActionCount);
        Assert.Equal("write", fallback.Commands[1].Words[0]);
        Assert.Equal(0, fallback.Commands[1].FirstAction);
    }

    [Fact]
    public void WhitespaceDoesNotChangeTheLinkedProgramAndCodeNavigationFindsTheAuthoredLine()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && File.Exists(Path.Combine(install, "FF8_EN.exe")), "Set MEMORIA_FF8_GAME_DIR to installed Classic English FFVIII resources.");
        using GameAssets assets = new(install!);
        EditorField field = new(assets, 226);
        EditorDocument document = new(field, null);
        EditorHandler handler = field.Handlers.Single(item => item.Pointer.Index == 60);
        EditorSceneQuestion question = Question();
        document.SetDialogueBank(question.Key, new Dictionary<string, string> { ["en"] = question.Message });
        string initial = question.Compose();
        document.SetEpisode(handler, 558, 0, "Gate", EditorSceneActions.Parse(initial), authoringSource: initial);
        byte[] expected = document.Compile().Program;
        string formatted = Decorate(initial);
        document.SetEpisode(handler, 558, 0, "Gate", EditorSceneActions.Parse(formatted), Assert.Single(document.ActiveEdits), formatted);
        Assert.Equal(expected, document.Compile().Program);
        EditorSourceMap map = EditorSourceMap.Read(document, false, out _);
        int line = EditorSceneSyntax.Read(formatted).Commands.Last(command => command.Words[0] == "wait").Line;
        int offset = Assert.IsType<int>(map.Offset(558, true, line));
        Assert.Equal(line, map.Target(offset)?.Line);
    }

    private static EditorSceneQuestion Question() => new("gate", "Which gate?", [new("West", "wait 11"), new("East", "wait 12")], 0, 1);

    private static string Decorate(string source)
    {
        string formatted = source.Replace("ask gate 1 2 1 2", "\task  gate\t1  2 +1  2 0 36 8  ", StringComparison.Ordinal)
            .Replace("if-result eq", "  # keep this gap\n\n  if-result \t eq", StringComparison.Ordinal)
            .Replace("jump ", "\t# end of answer\n jump  ", StringComparison.Ordinal)
            .Replace("label ", " # label\n  label\t", StringComparison.Ordinal)
            .ReplaceLineEndings("\r\n");
        Assert.Equal(EditorSceneActions.Parse(source), EditorSceneActions.Parse(formatted));
        return formatted;
    }
}
