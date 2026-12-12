using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayRequiredReloadChoiceTests
{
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

    private static void WithSource(Action<string, AutoPlayGoalHints, string, GameAssets, string> action)
    {
        string source = Environment.GetEnvironmentVariable("MEMORIA_FF8_REQUIRED_RELOAD_SOURCE") ?? TestResources.FixturePath("App.Tests.AutoPlayRequiredReloadChoiceTests.1");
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
                        if (Commands.Count < 4096)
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
