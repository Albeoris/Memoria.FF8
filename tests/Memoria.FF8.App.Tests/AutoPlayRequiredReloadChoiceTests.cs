using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayRequiredReloadChoiceTests
{
    [Theory]
    [InlineData("241:155", "241:line:12", true)]
    [InlineData("241:145", "241:line:12", false)]
    [InlineData("241:156", "241:line:12", false)]
    [InlineData("241:155", "241:talk:12", false)]
    [InlineData("241:155", "241:line:13", false)]
    [InlineData("240:33", "240:line:12", false)]
    public void RequiredReloadInteractionUsesOnlyItsExistingAuthoredPolicy(string visit, string eventId, bool required)
    {
        Assert.Equal(required, AutoPlayTraversalPolicy.IsRequiredReloadInteraction(visit, eventId));
    }

    [Fact]
    public void APreferredOrdinaryInteractionDoesNotAuthorizeAStateReloadAnswer()
    {
        Assert.True(AutoPlayTraversalPolicy.ProgressionEntryOrder(new("240:33", "bg"), new("240:line:12", Memoria.AutoPlay.AutoPlayEventKind.Interaction)) < 0);
        Assert.False(AutoPlayTraversalPolicy.IsRequiredReloadInteraction("240:33", "240:line:12"));
        Assert.Equal(new AutoPlayReloadAppearance(0, 0), AutoPlayTraversalPolicy.RequiredReloadAppearance("241:155", "241:line:12"));
    }

    [Fact]
    public void OriginalNightClothingDeclineUsesTheActualPromptThenReachesTheFirstTrainingConsumer()
    {
        WithSource((source, hints, directory, assets, output) =>
        {
            using InstalledRun run = new(directory, assets, output, hints);
            run.Controller.ResumeFrom(source);
            run.World.EnsureField();
            Assert.Equal(241, run.Session.State.FieldId);
            Assert.Equal(155, run.Session.State.WorldEntryMemory!.StoryWord);
            Assert.Equal(2, run.Session.State.EventMemory.Read(720, 1).RequireExact());
            const string choice = "241:155:12:53:420:3:1:2";
            string[] results = run.Session.State.AppliedBattleResultIds;
            Assert.Equal(1, run.Controller.State.DialogueSelections[choice]);
            Assert.Contains(1, run.Controller.State.Coverage.Choices.Single(item => item.Key == choice).CompletedOptions);
            AutoPlayVisitGuard guard = run.Controller.State.VisitGuards.First(pair => pair.Value.FieldId == 241).Value;
            Assert.Equal("241:line:12", run.World.ReadAutoPlayDeclinedChoiceEvent(guard, 12, 53, 420, 3, 1, 2, 1, phaseChoice: true));
            DialogueState prompt = Assert.IsType<DialogueState>(run.World.CurrentDialogue);
            AutoPlayGuardedReloadChoice proof = Assert.IsType<AutoPlayGuardedReloadChoice>(run.World.ReadAutoPlayRequiredInteractionChoice(prompt));
            Assert.Equal(0, proof.RequiredValue);
            Assert.Equal(2, proof.Selection);
            Assert.Null(run.World.ReadAutoPlayRequiredInteractionChoice(prompt with { Operation = 373, MessageId = 2 }));
            Assert.Null(run.World.ReadAutoPlayPhaseChoice(prompt));
            for (int tick = 0; tick < 1024 && run.Session.State.FieldId != 226 && run.Controller.Error is null; tick++)
            {
                run.Controller.Advance(1);
            }
            Assert.True(run.Controller.Error is null, run.Controller.Error);
            Assert.Equal(0, run.Session.State.EventMemory.Read(720, 1).RequireExact());
            Assert.Equal(0, run.Session.State.CharacterAppearance!.Records[run.Session.State.CharacterVitals!.FindPhysicalRow(0)].Dress);
            Assert.Equal(2, run.Controller.State.DialogueSelections[choice]);
            Assert.Contains(1, run.Controller.State.Coverage.Choices.Single(item => item.Key == choice).CompletedOptions);
            Assert.Contains(run.Outcomes, outcome => outcome is { FieldId: 241, ObjectId: 12, ScriptId: 53, Operation: 420, Choice: 2 });
            Assert.Single(run.Outcomes, outcome => outcome is { FieldId: 241, ObjectId: 12, ScriptId: 53, Operation: 420, Choice: 2 });
            Assert.Equal(226, run.Session.State.FieldId);
            Assert.Contains(run.Commands, command => command is { FieldId: 170, Name: "MAPJUMP" or "MAPJUMP3" or "MAPJUMPO" } && command.Arguments[0] == 226);
            run.World.EnsureField();
            run.Controller.Advance(1);
            Assert.Equal(226, run.World.Events.FieldId);
            Assert.NotNull(run.World.Events.PlayerActor);
            Assert.Equal(0, run.World.Events.PlayerActor!.CharacterId);
            Assert.Equal(results, run.Session.State.AppliedBattleResultIds);
        }, interaction: true);
    }

    [Fact]
    public void OriginalRequiredPredicateProjectionIsPureAndMatchesTheObservedGoal()
    {
        WithSource((source, hints, directory, assets, output) =>
        {
            using InstalledRun run = new(directory, assets, output, hints);
            run.Controller.ResumeFrom(source);
            run.World.EnsureField();
            Assert.Equal(243, run.Session.State.FieldId);
            Assert.Equal(145, run.Session.State.WorldEntryMemory!.StoryWord);
            Assert.Equal(1, run.Session.State.EventMemory.Read(720, 1).RequireExact());
            GameState before = run.Session.State;
            long frame = run.World.Events.Frame;
            string hash = run.World.ReadAutoPlayFieldProgramHash(243);
            NativePersistentPredicateRead predicate = new("PSHM_B", 720, 1);
            EventPredicateState current = run.World.ReadAutoPlayConditions("243:line:13", 13);
            EventPredicateState projected = Assert.IsType<EventPredicateState>(run.World.ProjectAutoPlayPersistentByteWrite("243:line:13", 13, predicate, 2));
            Assert.True(hints.Contains("243:145", "243:line:13", hash, projected.Fingerprint));
            Assert.False(hints.Contains("243:145", "243:line:13", hash, current.Fingerprint));
            Assert.Equal(current.Fingerprint, run.World.ProjectAutoPlayPersistentByteWrite("243:line:13", 13, predicate, 1)!.Fingerprint);
            Assert.Null(run.World.ProjectAutoPlayPersistentByteWrite("243:line:13", 13, predicate, -1));
            Assert.Null(run.World.ProjectAutoPlayPersistentByteWrite("243:line:13", 13, predicate with { Address = 256 }, 2));
            Assert.Same(before, run.Session.State);
            Assert.Equal(frame, run.World.Events.Frame);
            Assert.Equal(1, run.Session.State.EventMemory.Read(720, 1).RequireExact());
        });
    }

    [Fact]
    public void OriginalDeclineObtainsUniformThenSeparatelyConsumesTheRequiredDepartureAcrossResumes()
    {
        WithSource((source, hints, directory, assets, output) =>
        {
            const string choice = "241:145:12:53:373:2:1:2";
            using InstalledRun first = new(directory, assets, Path.Combine(output, "first"), hints);
            first.Controller.ResumeFrom(source);
            first.World.EnsureField();
            string[] results = first.Session.State.AppliedBattleResultIds;
            Assert.Equal(1, first.Controller.State.DialogueSelections[choice]);
            Assert.Contains(1, first.Controller.State.Coverage.Choices.Single(item => item.Key == choice).CompletedOptions);
            for (int tick = 0; tick < 16 && first.Controller.State.RequiredReloadChoice is null && first.Controller.Error is null; tick++)
            {
                first.Controller.Advance(1);
            }
            Assert.Null(first.Controller.Error);
            AutoPlayRequiredReloadIntent intent = Assert.IsType<AutoPlayRequiredReloadIntent>(first.Controller.State.RequiredReloadChoice);
            Assert.Equal(choice, intent.ChoiceKey);
            Assert.Equal(1, first.Session.State.EventMemory.Read(720, 1).RequireExact());
            Assert.Equal(results, first.Session.State.AppliedBattleResultIds);
            first.Controller.SaveAndStop();

            using InstalledRun answer = new(directory, assets, Path.Combine(output, "answer"), hints);
            answer.Controller.ResumeFrom(first.Controller.LatestCheckpoint!);
            answer.World.EnsureField();
            Assert.Equal(JsonSerializer.Serialize(intent, AutoPlayController.JsonOptions), JsonSerializer.Serialize(answer.Controller.State.RequiredReloadChoice, AutoPlayController.JsonOptions));
            bool uniformReload = false;
            answer.World.BeforeFieldAllocation += world =>
            {
                if (world.Events.FieldId == 241 && answer.Session.State.FieldId == 241 && answer.Session.State.EventMemory.Read(720, 1).Values is [2])
                {
                    uniformReload = true;
                }
            };
            for (int tick = 0; tick < 512 && !(uniformReload && answer.Session.State.FieldId == 241 && answer.World.Events.Scene.NativeFieldInitialization is { Stage: NativeFieldInitializationStage.Completed }) && answer.Controller.Error is null; tick++)
            {
                answer.Controller.Advance(1);
            }
            Assert.True(answer.Controller.Error is null, answer.Controller.Error);
            Assert.True(uniformReload);
            Assert.Equal(241, answer.Session.State.FieldId);
            Assert.Equal(2, answer.Session.State.EventMemory.Read(720, 1).RequireExact());
            Assert.Equal(2, answer.Controller.State.DialogueSelections[choice]);
            Assert.Contains(1, answer.Controller.State.Coverage.Choices.Single(item => item.Key == choice).CompletedOptions);
            Assert.Single(answer.Commands, command => command is { FieldId: 241, ObjectId: 12, ScriptId: 53, Operation: 373, Name: "AASK" });
            Assert.Contains(answer.Outcomes, outcome => outcome is { FieldId: 241, ObjectId: 12, ScriptId: 53, Operation: 373, Choice: 2 });
            Assert.Equal(results, answer.Session.State.AppliedBattleResultIds);
            answer.Controller.SaveAndStop();

            using InstalledRun consumer = new(directory, assets, Path.Combine(output, "consumer"), hints);
            consumer.Controller.ResumeFrom(answer.Controller.LatestCheckpoint!);
            consumer.World.EnsureField();
            Assert.Equal(2, consumer.Session.State.EventMemory.Read(720, 1).RequireExact());
            for (int tick = 0; tick < 256 && consumer.Session.State.FieldId != 221 && consumer.Controller.Error is null; tick++)
            {
                consumer.Controller.Advance(1);
            }
            Assert.True(consumer.Controller.Error is null, consumer.Controller.Error);
            Assert.Equal(221, consumer.Session.State.FieldId);
            Assert.Contains(consumer.Commands, command => command is { FieldId: 243, Name: "MAPJUMPO" } && command.Arguments[0] == 221);
            consumer.World.EnsureField();
            consumer.Controller.Advance(1);
            Assert.Null(consumer.Controller.Error);
            Assert.Equal(221, consumer.World.Events.FieldId);
            Assert.True(consumer.World.Events.Frame > 0);
            Assert.Equal(results, consumer.Session.State.AppliedBattleResultIds);
        });
    }

    private static void WithSource(Action<string, AutoPlayGoalHints, string, GameAssets, string> action, bool interaction = false)
    {
        string source = Environment.GetEnvironmentVariable(interaction ? "MEMORIA_FF8_REQUIRED_INTERACTION_SOURCE" : "MEMORIA_FF8_REQUIRED_RELOAD_SOURCE") ?? TestResources.FixturePath(interaction ? "App.Tests.AutoPlayRequiredReloadChoiceTests.3" : "App.Tests.AutoPlayRequiredReloadChoiceTests.1");
        string catalog = Environment.GetEnvironmentVariable("MEMORIA_FF8_GOAL_HINTS") ?? TestResources.FixturePath("App.Tests.AutoPlayRequiredReloadChoiceTests.2");
        Assert.SkipUnless(source is not null && File.Exists(source) && catalog is not null && File.Exists(catalog), "Select an original stopped controller checkpoint and its observed goal catalog.");
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-required-reload-");
        try
        {
            byte[] original = SHA256.HashData(File.ReadAllBytes(source!));
            string directory = TestResources.GameDirectory;
            string mods = Path.Combine(output.FullName, "mods");
            Directory.CreateDirectory(mods);
            using GameResourceHost resources = new(directory, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            action(source!, AutoPlayGoalHints.Load(catalog!)!, directory, assets, Path.Combine(output.FullName, "runs"));
            Assert.Equal(original, SHA256.HashData(File.ReadAllBytes(source!)));
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }

    private sealed class InstalledRun : IDisposable
    {
        private readonly string directory;
        private readonly GameAssets assets;
        private GameWorld? world;
        public GameSession Session { get; }
        public AutoPlayController Controller { get; }
        public List<ScriptCommand> Commands { get; } = [];
        public List<DialogueOutcome> Outcomes { get; } = [];

        public InstalledRun(string directory, GameAssets assets, string output, AutoPlayGoalHints hints)
        {
            this.directory = directory;
            this.assets = assets;
            Session = new(GameWorld.CreateColdProcess(directory).State);
            Controller = new(Session, () => World, Restore, output) { StrategicCombat = true, ForwardOnlyDialogue = true, PlayMovies = true, StoryGoalHints = hints };
        }

        public GameWorld World
        {
            get
            {
                if (world is null)
                {
                    world = new(Session, directory, sharedAssets: assets, validateWorldPresentation: false);
                    world.Events.CommandExecuted += command =>
                    {
                        if (Commands.Count < 4096 && command.Name is "ASK" or "AASK" or "SETDRESS" or "MAPJUMP" or "MAPJUMP3" or "MAPJUMPO")
                        {
                            Commands.Add(command);
                        }
                    };
                    world.Events.DialogueCompleted += Outcomes.Add;
                }
                return world;
            }
        }

        private void Restore(GameState state)
        {
            world?.Dispose();
            world = null;
            Session.Restore(state);
        }

        public void Dispose()
        {
            Controller.Dispose();
            world?.Dispose();
        }
    }
}
