using System.Text.Json;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorQuestTests
{
    [Theory]
    [InlineData("eq")]
    [InlineData("ne")]
    [InlineData("gt")]
    [InlineData("ge")]
    [InlineData("lt")]
    [InlineData("le")]
    [InlineData("bit-clear")]
    [InlineData("bit-set")]
    public void EditorComparisonsAndEmittedNativeOperatorsAgree(string comparison)
    {
        FieldScriptVariableDeclaration stage = new("stage", FieldScriptVariableScope.Global);
        int operand = comparison.StartsWith("bit-", StringComparison.Ordinal) ? -1 : 0;
        IReadOnlyList<FieldScriptAction> actions = EditorSceneActions.Parse(EditorQuest.Condition(stage, comparison, operand, "wait 1", "wait 2"));
        Assert.Equal("JPF", actions.First(item => item.Target is not null).Opcode);
        foreach (int value in new[] { -1, 0, 1 })
        {
            int result = value;
            int right = 0;
            foreach (FieldScriptAction operation in actions.TakeWhile(item => item.Opcode != "JPF"))
            {
                if (operation.Opcode == "PSHN_L")
                {
                    right = operation.Parameter!.Value;
                }
                else if (operation.Opcode == "CAL")
                {
                    result = NativeScalarCalculation.Resolve(operation.Parameter!.Value, result, right).RequireExact();
                }
            }
            Assert.Equal(EditorChoicePath.Compare(value, comparison, operand), result != 0);
        }
    }

    [Fact]
    public void BattleSuppressionGuardUsesTheCurrentGameControlByte()
    {
        IReadOnlyList<FieldScriptAction> actions = EditorSceneActions.Parse(EditorQuest.Battle(61, 0, "give-card 35", "", ""));
        Assert.Equal("PSHM_B", actions[0].Opcode);
        Assert.Equal("JPF", actions[5].Opcode);
        Assert.Equal(actions[^1].Label, actions[5].Target);
        NativeWorldControlState controls = NativeWorldControlState.CreateNewGame();
        foreach (uint flags in new uint[] { 0, 0x18, 0x20, 0x38, 0xFFFF })
        {
            NativeWorldControlState state = controls with { EventFlags104 = flags };
            int value = state.ReadEventBytes(actions[0].Parameter!.Value, 1);
            int masked = NativeScalarCalculation.Resolve(actions[2].Parameter!.Value, value, actions[1].Parameter!.Value).RequireExact();
            int enabled = NativeScalarCalculation.Resolve(actions[4].Parameter!.Value, masked, actions[3].Parameter!.Value).RequireExact();
            Assert.Equal(!state.ScriptBattleDisabled20, enabled != 0);
        }
    }

    [Theory]
    [InlineData("ne", 7)]
    [InlineData("gt", 8)]
    [InlineData("ge", 11)]
    [InlineData("bit-set", 7)]
    public void ExistingActionBytesWinWhenOldComparisonTextDisagrees(string test, int storedOperator)
    {
        string source = $"if-variable global stage {test} 4 elsewhere";
        FieldScriptAction[] previous = EditorSceneActions.Parse(source).ToArray();
        previous[^2] = previous[^2] with { Parameter = storedOperator };
        string reopened = EditorSceneActions.Format(previous, source);
        Assert.NotEqual(source, reopened);
        Assert.Equal(previous, EditorSceneActions.Parse(reopened));
    }

    [Fact]
    public void NamedConditionsRoundTripAndReportReadsAndWritesForEachScope()
    {
        FieldScriptVariableDeclaration stage = new("stage", FieldScriptVariableScope.Global) { States = new Dictionary<int, string> { [0] = "Начало", [4] = "Квест завершён" } };
        FieldScriptVariableDeclaration local = new("stage", FieldScriptVariableScope.Field);
        stage.ValidateStates();
        Assert.Throws<InvalidDataException>(() => (stage with { States = new Dictionary<int, string> { [1] = "End", [2] = "end" } }).ValidateStates());
        Assert.Throws<InvalidDataException>(() => (stage with { States = new Dictionary<int, string> { [0x800000] = "End" } }).ValidateStates());
        string block = EditorQuest.Condition(stage, "eq", 4, EditorQuest.Assignment(stage, 0), EditorQuest.Assignment(local, 2));
        FieldScriptEdit edit = new() { ScriptPointer = 3, Operation = 5, Title = "Quest", Actions = EditorSceneActions.Parse(block) };
        FieldScriptPatch patch = new() { SchemaVersion = 1, FieldId = 92, FieldName = "room", Variables = [stage, local], Variants = [new() { Languages = ["en"], Edits = [edit] }] };
        string json = JsonSerializer.Serialize(patch, FieldScriptMods.JsonOptions);
        EditorQuest reopened = new(JsonSerializer.Deserialize<FieldScriptPatch>(json, FieldScriptMods.JsonOptions)!, []);
        Assert.Equal("Квест завершён", reopened.Patch.Variables[0].States![4]);
        Assert.Null(reopened.Patch.Variables[1].States);
        Assert.Equal([false, true], reopened.References(stage).Select(item => item.Write));
        Assert.True(Assert.Single(reopened.References(local)).Write);
        Assert.Contains("Quest #3 @5", reopened.References(stage).First().Location, StringComparison.Ordinal);
        Assert.Equal(4, edit.Actions[1].Parameter);
        Assert.Equal("CAL", edit.Actions[2].Opcode);
        Assert.Equal(6, edit.Actions[2].Parameter);
        Assert.Equal("JPF", edit.Actions[3].Opcode);
    }

    [Fact]
    public void BattleUsesIndependentNativeResultsAndOnlyMarksSuccessfulHandover()
    {
        FieldScriptVariableDeclaration receipt = new("received", FieldScriptVariableScope.Global);
        string handover = EditorQuest.Card(35, receipt, "say awarded", "say full");
        string source = EditorQuest.Battle(61, 8, handover, "say lost", "say retreat");
        IReadOnlyList<FieldScriptAction> operations = EditorSceneActions.Parse(source);
        Assert.Equal("PSHM_B", operations[0].Opcode);
        Assert.Equal(104, operations[0].Parameter);
        Assert.Equal(32, operations[1].Parameter);
        int start = operations.ToList().FindIndex(action => action.Opcode == "BATTLE");
        Assert.Equal("BATTLERESULT", operations[start + 1].Opcode);
        Assert.Equal("PSHI_L", operations[start + 2].Opcode);
        Assert.Equal(4, operations[start + 3].Parameter);
        Assert.Equal("received", Assert.Single(operations, action => action.Write is not null).Write!.Name);
        Assert.Equal(["give-card 35", "set global received 1", "say awarded"], Trace(4, 0, false));
        Assert.Equal(["give-card 35", "say full"], Trace(4, -1, false));
        Assert.Empty(Trace(4, 0, true));
        Assert.Empty(Trace(4, 0, false, suppressed: true));
        Assert.Equal(["say lost"], Trace(1, 0, false));
        Assert.Equal(["say retreat"], Trace(2, 0, false));
        Assert.Empty(Trace(0, 0, false));
        Assert.Equal("battle 61 0", EditorQuest.Battle(61, 0, "", "", ""));
        Assert.Equal("give-card 35", EditorQuest.Card(35, null, "", ""));
        Assert.Throws<InvalidDataException>(() => EditorQuest.Card(35, receipt with { Scope = FieldScriptVariableScope.Field }, "", ""));
        Assert.Throws<InvalidDataException>(() => EditorQuest.Battle(1024, 0, "", "", ""));

        string[] Trace(int outcome, int cardResult, bool received, bool suppressed = false)
        {
            string[][] lines = EditorSceneSyntax.Read(source).Commands.Select(command => command.Words).ToArray();
            int result = outcome;
            List<string> observed = [];
            for (int i = 0; i < lines.Length; i++)
            {
                string[] words = lines[i];
                if (words[0] == "jump" || words[0] == "if-memory" && suppressed || words[0] == "if-result" && words[2] != result.ToString(System.Globalization.CultureInfo.InvariantCulture) || words[0] == "if-variable" && received)
                {
                    int target = Array.FindIndex(lines, line => line[0] == "label" && line[1] == words[^1]);
                    Assert.True(target > i);
                    i = target;
                }
                else if (words[0] is "set" or "give-card" or "say")
                {
                    observed.Add(string.Join(" ", words));
                    if (words[0] == "give-card")
                    {
                        result = cardResult;
                    }
                }
            }
            return observed.ToArray();
        }
    }

    [Fact]
    public void TransferUsesRoundedTerrainHeightAndRejectsLocksAndRoundingOutsideTheMesh()
    {
        FieldEditorTriangle floor = new(7, new(0, 0, 0), new(10, 0, 20), new(0, 10, 0), false);
        FieldEditorGroundHit hit = new(7, new(3.2f, 4.1f, 6.4f));
        Assert.Equal(new FieldEditorSpawn(7, new(3, 4, 6)), EditorWindow.TransferPoint(floor, hit));
        Assert.Null(EditorWindow.TransferPoint(floor with { Locked = true }, hit));
        Assert.Null(EditorWindow.TransferPoint(floor with { Id = 8 }, hit));
        Assert.Null(EditorWindow.TransferPoint(floor, new(7, new(8, 8, 0))));
        FieldEditorTriangle narrow = new(7, new(0, 0, 0), new(2, 0, 20), new(0, 3, 0), false);
        Assert.Null(EditorWindow.TransferPoint(narrow, new(7, new(1.51f, 0.6f, 15.1f))));
        IReadOnlyList<FieldScriptAction> actions = EditorSceneActions.Parse("transfer 219 7 3 4 6 192");
        Assert.Equal(new int?[] { 219, 3, 4, 6, 192, 7 }, actions.Select(action => action.Parameter));
        Assert.Equal("MAPJUMP3", actions[^1].Opcode);
    }
}
