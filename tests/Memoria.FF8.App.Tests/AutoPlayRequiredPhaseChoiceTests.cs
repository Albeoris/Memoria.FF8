using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayRequiredPhaseChoiceTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(4, 5)]
    public void DirectPhaseAnswerUsesRelativeRowsInsteadOfMenuDefaults(int first, int selected)
    {
        (JsmProgram program, int prompt) = Prompt("ordinary", first, selected == first ? 0 : 1);
        AutoPlayPhaseChoice choice = Assert.IsType<AutoPlayPhaseChoice>(AutoPlayPhaseChoice.Read(program, program.Objects[0].Scripts[0], prompt, 7, first, first + 1, _ => 33));
        Assert.Equal(selected, choice.Selection);
        Assert.Equal(new[] { selected == first ? first + 1 : first }, choice.Declines);
        Assert.Null(AutoPlayPhaseChoice.Read(program, program.Objects[0].Scripts[0], prompt, 8, first, first + 1, _ => 33));
        Assert.Null(AutoPlayPhaseChoice.Read(program, program.Objects[0].Scripts[0], prompt, 7, first + 1, first + 2, _ => 33));
    }

    [Theory]
    [InlineData("wrong-current")]
    [InlineData("unknown-owner")]
    [InlineData("no-advance")]
    [InlineData("backward")]
    [InlineData("unrelated-word")]
    [InlineData("overlapping-write")]
    [InlineData("ambiguous")]
    [InlineData("meaningful-decline")]
    [InlineData("unknown-answer")]
    [InlineData("bypassed-gate")]
    [InlineData("skip-write-literal")]
    [InlineData("alternative-owner")]
    [InlineData("skip-question-arguments")]
    public void DirectPhaseProofRejectsUnownedAmbiguousOrMeaningfulAlternatives(string scenario)
    {
        (JsmProgram program, int prompt) = Prompt(scenario, 1, 1);
        int? Read(int address) => scenario == "unknown-owner" ? null : scenario == "wrong-current" ? 32 : address == 256 ? 33 : null;
        Assert.Null(AutoPlayPhaseChoice.Read(program, program.Objects[0].Scripts[0], prompt, 7, 1, 2, Read));
    }

    [Fact]
    public void AnotherPhaseOutsideThisQuestionsControlFlowDoesNotOwnItsAnswer()
    {
        (JsmProgram program, int prompt) = Prompt("other-phase", 1, 1);
        AutoPlayPhaseChoice choice = Assert.IsType<AutoPlayPhaseChoice>(AutoPlayPhaseChoice.Read(program, program.Objects[0].Scripts[0], prompt, 7, 1, 2, _ => 33));
        Assert.Equal(2, choice.Selection);
    }

    [Theory]
    [InlineData(true, 3, "line")]
    [InlineData(true, 7, "line")]
    [InlineData(false, 2, "talk")]
    [InlineData(false, 3, "push")]
    [InlineData(false, 7, null)]
    public void DeclinedChoicesKeepTheSameNativeContactOwnerAsDiscovery(bool line, int slot, string? expected)
    {
        EventScript[] scripts = Enumerable.Range(0, 8).Select(index => new EventScript(50 + index, 0, 1, FrozenSet<int>.Empty, FrozenSet<int>.Empty)).ToArray();
        EventObject owner = new(0, 0, scripts, IsDoor: line);
        Assert.Equal(expected, GameWorld.ReadAutoPlayChoiceEventKind(owner, scripts[slot].Id));
    }

    [Fact]
    public void OriginalContactChoiceRecognizesTheDirectStoryAdvance()
    {
        string directory = TestResources.GameDirectory;
        string isolated = TestResources.ArtifactDirectory;
        using GameResourceHost resources = new(directory, isolated, watch: false, modLocations: new(isolated, [isolated], isolated, isolated));
        using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
        JsmProgram program = JsmProgram.Read(assets.ReadFieldProgram(240));
        EventScript script = program.Objects[12].Scripts.Single(script => script.Id == 53);
        AutoPlayPhaseChoice? choice = AutoPlayPhaseChoice.Read(program, script, 316, 1, 1, 2, address => address == 256 ? 33 : null);
        log.WriteLine($"Current phase classifier: {choice}");
        Assert.NotNull(choice);
        Assert.Equal(2, choice.Selection);
        Assert.Contains(1, choice.Declines);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OriginalContactAdvancesForwardOnlyDialogueWithoutErasingAnEarlierDecline(bool previousDecline)
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_CONTACT_GOAL_SOURCE");
        Assert.SkipUnless(source is not null && File.Exists(source), "Select an original field contact checkpoint.");
        byte[] sourceHash = SHA256.HashData(File.ReadAllBytes(source!));
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-required-choice-");
        GameWorld? world = null;
        List<ScriptCommand> commands = [];
        List<DialogueOutcome> outcomes = [];
        try
        {
            string directory = TestResources.GameDirectory;
            using GameResourceHost resources = new(directory, output.FullName, watch: false, modLocations: new(output.FullName, [output.FullName], output.FullName, output.FullName));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            GameSession session = new(GameWorld.CreateColdProcess(directory).State);
            GameWorld World()
            {
                if (world is null)
                {
                    world = new(session, directory, sharedAssets: assets, validateWorldPresentation: false);
                    world.Events.CommandExecuted += command =>
                    {
                        if (command.FieldId == 240 && command.ObjectId == 12 && commands.Count < 256)
                        {
                            commands.Add(command);
                        }
                    };
                    world.Events.DialogueCompleted += outcomes.Add;
                }
                return world;
            }
            void Restore(GameState state)
            {
                world?.Dispose();
                world = null;
                session.Restore(state);
            }
            using AutoPlayController controller = new(session, World, Restore, Path.Combine(output.FullName, "run")) { StrategicCombat = true, ForwardOnlyDialogue = true, PlayMovies = true };
            controller.ResumeFrom(source!);
            World().EnsureField();
            Assert.Equal(33, session.State.WorldEntryMemory!.StoryWord);
            string[] results = session.State.AppliedBattleResultIds;
            const string choiceKey = "240:33:12:53:316:1:1:2";
            if (previousDecline)
            {
                controller.State.Coverage.Choices.RemoveAll(choice => choice.Key == choiceKey);
                controller.State.Coverage.Choices.Add(new() { Key = choiceKey, OptionCount = 2, FirstOption = 1, CompletedOptions = [1], ReplayDeferredReason = "A successful dialogue already returned native control." });
                controller.State.DialogueSelections[choiceKey] = 1;
                AutoPlayEventCoverage contact = controller.State.Coverage.Visits.Single(visit => visit.Visit.Key == "240:33").Events.Single(item => item.Event.Id == "240:line:12");
                string condition = contact.Event.ConditionSignature!;
                contact.Completed = true;
                contact.ObservedStoryChanged = false;
                contact.ObservedConditionSignature = condition;
                contact.Conditions ??= new();
                contact.Conditions.ConsumedEntries.Add(condition);
                contact.Conditions.ConsumedExits.Add(condition);
            }
            for (int step = 0; step < 128 && session.State.WorldEntryMemory!.StoryWord == 33; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
            }
            Assert.Equal(34, session.State.WorldEntryMemory!.StoryWord);
            Assert.Equal(2, controller.State.DialogueSelections[choiceKey]);
            Assert.Contains(commands, command => command.ScriptId == 53 && command.Operation == 300 && command.Name == "KEYON");
            Assert.Single(commands, command => command.ScriptId == 53 && command.Operation == 316 && command.Name == "AASK");
            Assert.Contains(outcomes, outcome => outcome is { FieldId: 240, ObjectId: 12, ScriptId: 53, Operation: 316, Choice: 2 });
            if (previousDecline)
            {
                Assert.Contains(1, controller.State.Coverage.Choices.Single(choice => choice.Key == choiceKey).CompletedOptions);
            }
            World().EnsureField();
            Assert.True(World().Apply(new(PlayerActionKind.Wait)).Accepted);
            Assert.Equal(240, session.State.FieldId);
            Assert.True(World().HasCurrentFieldAllocation);
            Assert.Equal(34, session.State.WorldEntryMemory!.StoryWord);
            Assert.Equal(1, World().Events.EventMemory.Read(720, 1).RequireExact());
            Assert.Equal(results, session.State.AppliedBattleResultIds);
            Assert.Equal(sourceHash, SHA256.HashData(File.ReadAllBytes(source!)));
            controller.SaveAndStop();
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }

    private static (JsmProgram Program, int Prompt) Prompt(string scenario, int first, int comparedAnswer)
    {
        List<(Jsm.Opcode Opcode, int Parameter)> operations = [];
        Dictionary<string, int> labels = [];
        List<(int Position, string Target)> jumps = [];
        void Add(Jsm.Opcode opcode, int parameter = 0) => operations.Add((opcode, parameter));
        void Mark(string name) => labels.Add(name, operations.Count);
        void Jump(Jsm.Opcode opcode, string target)
        {
            jumps.Add((operations.Count, target));
            Add(opcode);
        }
        Add(LBL);
        if (scenario == "bypassed-gate")
        {
            Add(PSHN_L, 0);
            Jump(JPF, "arguments");
        }
        Add(PSHM_W, 256);
        Add(PSHN_L, 33);
        Add(CAL, 6);
        Jump(JPF, scenario == "other-phase" ? "other" : scenario == "skip-write-literal" ? "literal" : "done");
        if (scenario == "skip-question-arguments")
        {
            Add(PSHN_L, 1);
            Jump(JPF, "arguments");
            Jump(JMP, "question");
        }
        Mark("arguments");
        foreach (int value in new[] { 0, 7, first, first + 1, first, first + 1, 250, 8 })
        {
            Add(PSHN_L, value);
        }
        int prompt = operations.Count;
        Mark("question");
        Add(AASK, 111);
        Add(PSHI_L, scenario == "unknown-answer" ? 1 : 0);
        Add(PSHN_L, comparedAnswer);
        Add(CAL, 6);
        Jump(JPF, "decline");
        if (scenario == "skip-write-literal")
        {
            Add(PSHN_L, 999);
            Jump(JMP, "write");
        }
        Mark("literal");
        Add(PSHN_L, scenario == "no-advance" ? 33 : scenario == "backward" ? 32 : 34);
        Mark("write");
        Add(POPM_W, scenario == "unrelated-word" ? 260 : 256);
        Jump(JMP, "done");
        Mark("decline");
        if (scenario is "ambiguous" or "meaningful-decline" or "overlapping-write" or "alternative-owner")
        {
            Add(PSHN_L, scenario == "ambiguous" ? 35 : 1);
            Add(scenario is "ambiguous" or "alternative-owner" ? POPM_W : POPM_B, scenario == "ambiguous" ? 256 : scenario == "alternative-owner" ? 260 : scenario == "overlapping-write" ? 257 : 720);
        }
        else
        {
            Add(UCON);
        }
        Mark("done");
        Add(RET, 8);
        if (scenario == "other-phase")
        {
            Mark("other");
            Add(PSHN_L, 99);
            Add(POPM_W, 256);
            Add(RET, 8);
        }
        foreach ((int position, string target) in jumps)
        {
            operations[position] = (operations[position].Opcode, labels[target] - position);
        }
        const int offset = 14;
        byte[] bytes = new byte[offset + operations.Count * 4];
        bytes[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), offset);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), (ushort)operations.Count);
        for (int index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + index * 4), (int)operation.Opcode << 24 | operation.Parameter & 0xFFFFFF);
        }
        return (JsmProgram.Read(bytes), prompt);
    }
}
