using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class TrainingCenterRescueInstalledTests
{
    private const string PackageName = "Training Center Rescue";
    private const string PackageId = "memoria-training-center-rescue";
    private const int Corridor = 226;
    private const int Clearing = 219;
    private const int Student = 11;
    private const int RewardCard = 35;

    [Theory]
    [InlineData("original")]
    [InlineData("decline")]
    [InlineData("victory")]
    [InlineData("full")]
    [InlineData("escape")]
    public void BundledRescuePreservesOriginalEntryAndAwardsAtMostOneCard(string route)
    {
        PlayBundledRescue(route);
    }

    [Fact]
    public void InstantDefeatCommitsTheNativeGameOverWithoutAwardingTheCard()
    {
        PlayBundledRescue("instant defeat");
    }

    private static void PlayBundledRescue(string route)
    {
        string game = TestResources.GameDirectory;
        string root = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        InstallBundledPackage(mods);
        ModDirectories locations = new(mods, [mods], Path.Combine(root, "settings"), Path.Combine(root, "legacy-mods"));
        using GameResourceHost resources = new(game, applicationBaseDirectory: root, watch: false, modsDirectory: mods, resourceLanguage: "en", modLocations: locations);
        Assert.Equal(ModEffectiveStatus.Active, resources.Mods.Catalog.Packages.Single(package => package.Id == $"Memoria/{PackageId}").Status);

        LaunchOptions options = new() { GameDirectory = game, ModsDirectory = mods, ResourceLanguage = "en", FieldEditorFreshEntry = true, FieldEditorTargetField = Corridor };
        FieldEditorTestState test = new(Story: 17, Party: [0], Bytes: new Dictionary<int, int> { [434] = route == "original" ? 24 : 16 }, Spawn: new(186, new(1234, 76, -242), 192));
        GameSession session = FieldEditorStartup.CreateSession(options, test, out SceneEventState? startupScene, resources);
        using GameWorld world = new(session, game, resources: resources.Resources, modelOverrides: resources, readSceneMods: () => resources.SceneMods)
        {
            EditorInitialScene = startupScene,
            EditorInitialParty = FieldEditorStartup.FieldParty(options, test)
        };
        session.SetFullBattlePlaythrough(true);
        world.EnsureField();
        int initialCardCount = CardCount();

        if (route == "original")
        {
            StepUntil(() => world.Events.NextTrigger.Kind == PlayerTriggerKind.Playable, 700, "the already completed original scene to settle");
            AssertQuiet(200, 0, initialCardCount);
            var first = world.Events.Actors[Student];
            var second = world.Events.Actors[12];
            Assert.True(first.Active && first.Visible && second.Active && second.Visible);
            Assert.Equal((-34, -324), (first.X, first.Y));
            Assert.Equal((-255, -324), (second.X, second.Y));
            return;
        }

        StepUntil(() => Dialogue() is not null, 900, "the student's automatic invitation");
        Assert.Equal((-200, -27), (world.Events.Actors[Student].X, world.Events.Actors[Student].Y));
        Assert.False(world.Events.Actors[12].Active);
        Confirm();
        StepUntil(() => Dialogue() is { FirstChoice: 1, LastChoice: 2 }, 160, "the two-choice question");
        int choice = route == "decline" ? 2 : 1;
        Assert.True(world.Apply(new(PlayerActionKind.Choose, choice)).Accepted);
        StepUntil(() => Dialogue() is { FirstChoice: null }, 160, "the chosen reply");
        Confirm();

        if (route == "decline")
        {
            StepUntil(() => !world.Events.Actors[Student].Visible, 1000, "the student to run to the instructor exit");
            Assert.Equal(1420, world.Events.Actors[Student].X);
            Assert.Equal(Corridor, session.State.FieldId);
            Assert.True(world.Events.IsUserControlEnabled);
            AssertQuiet(40, 1, initialCardCount);
            return;
        }

        StepUntil(() => Dialogue() is not null && session.State.FieldId == Clearing, 1800, "the paired escort and clearing arrival");
        Assert.Equal(2, Stage());
        Assert.All(new[] { 5, 9, 10 }, actor => Assert.True(world.Events.Actors[actor].Active));
        Assert.All(new[] { 2, 3, 4 }, actor => Assert.False(world.Events.Actors[actor].Active));
        Confirm();
        StepUntil(() => world.Events.PendingInteractiveBattle is not null, 300, "the clearing encounter");
        Assert.Equal(61, world.Events.PendingInteractiveBattle!.Encounter);
        Assert.Equal(51, Assert.Single(world.BattleResources.LoadEncounter(61).Enemies).ModelId);

        if (route == "instant defeat")
        {
            CompleteInstantDefeat(world);
            Assert.Equal(75, world.Events.FieldId);
            Assert.Equal(initialCardCount, CardCount());
            return;
        }

        NativeCardInventory originalCards = session.State.CardInventory!;
        bool full = route == "full";
        if (full)
        {
            NativeCardInventory inventory = originalCards;
            while (inventory.AvailableCount(RewardCard) < 100)
            {
                inventory = inventory.Acquire(RewardCard, out int result);
                Assert.Equal(0, result);
            }
            session.SetCardInventory(inventory);
        }

        bool escape = route == "escape";
        CompleteBattle(world, session, escape);
        StepUntil(() => Dialogue() is not null, 300, "the result dialogue");
        int expectedCards = full ? 100 : escape ? initialCardCount : 1;
        Assert.Equal(expectedCards, CardCount());
        Confirm();
        StepUntil(() => world.Events.FieldId == Corridor && world.Events.NextTrigger.Kind == PlayerTriggerKind.Playable, 700, "the return to the corridor");
        Assert.Equal(17, session.State.WorldEntryMemory!.StoryWord);

        if (escape)
        {
            AssertQuiet(80, 5, initialCardCount);
            return;
        }

        if (full)
        {
            Assert.Equal(3, Stage());
            session.SetCardInventory(originalCards);
            Assert.True(world.Events.TalkTo(Student));
            StepUntil(() => Dialogue() is not null, 300, "the pending reward retry");
            Assert.Equal(4, Stage());
            Assert.Equal(1, CardCount());
            Assert.False(world.HasPendingBattle);
            Confirm();
            StepUntil(() => world.Events.IsUserControlEnabled && !world.Events.IsDialogueOpen, 300, "the player to regain control");
        }

        AssertQuiet(80, 4, 1);

        DialogueState? Dialogue() => world.Events.CurrentDialogue is { } dialogue && world.Events.CanReceiveDialogueInput(dialogue) ? dialogue : null;

        int Stage() => session.State.FieldScriptGlobals?.SingleOrDefault(item => item.Package == PackageId && item.Name == "rescueStage")?.Value ?? 0;

        int CardCount() => session.State.CardInventory!.AvailableCount(RewardCard);

        void Confirm()
        {
            Assert.True(world.Apply(new(PlayerActionKind.Confirm)).Accepted);
        }

        void StepUntil(Func<bool> done, int limit, string boundary)
        {
            for (int tick = 0; tick < limit && !done(); tick++)
            {
                world.EnsureField();
                world.Events.Step();
            }
            Assert.True(done(), $"Timed out waiting for {boundary} in field {world.Events.FieldId} at frame {world.Events.Frame}.");
        }

        void AssertQuiet(int callbacks, int stage, int cardCount)
        {
            for (int tick = 0; tick < callbacks; tick++)
            {
                world.Events.Step();
                Assert.False(world.Events.IsDialogueOpen);
                Assert.False(world.HasPendingBattle);
            }
            Assert.Equal(stage, Stage());
            Assert.Equal(cardCount, CardCount());
        }
    }

    private static void CompleteInstantDefeat(GameWorld world)
    {
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 4));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        for (int tick = 0; tick < 1200 && !battle.CanAdmitDebugOutcome; tick++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(battle.CanAdmitDebugOutcome);
        Assert.True(Assert.Single(battle.Combatants, actor => actor.IsPlayer).IsAlive);
        world.ApplyBattleInput(new(BattleInputKind.InstantDefeat));
        for (int tick = 0; tick < 1200 && world.Battle is not null; tick++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.Equal(BattleOutcome.Defeat, battle.Outcome);
        Assert.Equal<byte?>(1, battle.NativeResult);
        Assert.Null(world.Battle);
    }

    private static void CompleteBattle(GameWorld world, GameSession session, bool escape)
    {
        NativeCharacterVitals vitals = session.State.CharacterVitals!;
        NativeCharacterVital[] characters = vitals.Records.ToArray();
        characters[0] = characters[0] with { HitPointBonus = 9000, StatBonuses = characters[0].StatBonuses.Select(_ => (byte)200).ToArray(), BonusSources = null };
        session.SetCharacterVitals((vitals with { Records = characters }).WithSavedHitPoints(0, 8000));
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 4));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        if (escape)
        {
            Assert.False(battle.EscapeDisabled);
            battle.PublishNativeEscapeButtons(3);
        }
        int attacks = 0;
        for (int tick = 0; tick < 9000 && world.Battle is not null && !battle.CanReturnToField; tick++)
        {
            BattleInput command = escape ? new(BattleInputKind.Tick) : AutoPlayController.PlanBattleInput(battle);
            if (command.Kind == BattleInputKind.Action)
            {
                attacks++;
            }
            world.ApplyBattleInput(command);
        }
        if (!escape)
        {
            Assert.True(attacks > 0);
        }
        Assert.Equal(escape ? BattleOutcome.Escaped : BattleOutcome.Victory, battle.Outcome);
        Assert.Equal<byte?>(escape ? (byte)2 : (byte)4, battle.NativeResult);
        Assert.True(battle.CanReturnToField);
        world.ApplyBattleInput(new(BattleInputKind.Return));
    }

    private static void InstallBundledPackage(string mods)
    {
        string source = Path.Combine(AppContext.BaseDirectory, "BundledMods", "Memoria", PackageName);
        string destination = Path.Combine(mods, "Memoria", PackageName);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        string settings = Path.Combine(destination, "mod.ini");
        File.WriteAllText(settings, "enabled = 1\n");
    }
}
