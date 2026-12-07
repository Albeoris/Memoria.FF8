using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Resources;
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

    [Theory]
    [InlineData("decline")]
    [InlineData("victory")]
    public void EditorAuthoredPackageChoosesARescueBranchAndAwardsAtMostOneCard(string route)
    {
        PlayBundledRescue(route, AuthoredSource());
    }

    [Theory]
    [InlineData("decline")]
    [InlineData("victory")]
    public void EditorAuthoredRussianDialogueUsesTheSameInstalledEnglishFieldProgram(string route)
    {
        PlayBundledRescue(route, AuthoredSource(), "ru");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("ja")]
    [InlineData("ru")]
    public void EditorAuthoredInvitationAndBothOptionsUseTheSelectedContentLanguage(string language)
    {
        PlayBundledRescue("invitation", AuthoredSource(), language);
    }

    private static string AuthoredSource()
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTHORED_RESCUE_PACKAGE");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(source) && File.Exists(Path.Combine(source, NativeModDescriptor.FileName)), "Set MEMORIA_FF8_AUTHORED_RESCUE_PACKAGE to an editor-authored package directory.");
        return source!;
    }

    private static void PlayBundledRescue(string route, string? authoredSource = null, string? contentLanguage = null)
    {
        string game = TestResources.GameDirectory;
        string root = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        bool bundled = authoredSource is null;
        string source = authoredSource ?? Path.Combine(AppContext.BaseDirectory, "BundledMods", "Memoria", PackageName);
        NativeModDescriptor descriptor = NativeModDescriptor.Read(Path.Combine(source, NativeModDescriptor.FileName));
        if (!bundled)
        {
            Assert.NotEqual(PackageId, descriptor.Id);
        }
        InstallPackage(source, mods, descriptor.Id);
        ModDirectories locations = new(mods, [mods], Path.Combine(root, "settings"), Path.Combine(root, "legacy-mods"));
        using GameResourceHost resources = new(game, applicationBaseDirectory: root, watch: false, modsDirectory: mods, resourceLanguage: "en", modLocations: locations, fieldScriptContentLanguage: contentLanguage);
        Assert.SkipUnless(resources.Resources.Source.Edition == GameDataEdition.Classic, "Training Center Rescue requires a Classic installation.");
        Assert.Equal("en", resources.Resources.ResourceLanguage);
        Assert.Equal(descriptor.RuntimePackageId, Assert.Single(resources.Mods.Catalog.Packages, package => package.Status == ModEffectiveStatus.Active).Id);
        (string Invitation, string Question) localized = InvitationText(contentLanguage ?? "en");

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
        if (!bundled && contentLanguage is null && route == "decline" && Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTHORED_RESCUE_START_SAVE") is { Length: > 0 } startSave)
        {
            Assert.False(File.Exists(startSave), "Choose a new path for the pre-invitation standalone save.");
            Assert.Null(world.Events.CurrentDialogue);
            Assert.InRange(world.Events.Frame, 0, 1);
            session.Save(startSave, compact: true);
            GameSession replay = new(GameSession.Load(startSave));
            using GameWorld restored = new(replay, game, resources: resources.Resources, modelOverrides: resources, readSceneMods: () => resources.SceneMods);
            restored.EnsureField();
            Assert.Equal(world.Events.Frame, restored.Events.Frame);
            for (int callback = 0; callback < 900 && restored.Events.CurrentDialogue is null; callback++)
            {
                restored.Events.Step();
            }
            Assert.Equal(localized.Invitation, VisibleText(Assert.IsType<DialogueState>(restored.Events.CurrentDialogue)));
        }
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

        bool ranAlone = false;
        var startingStudent = (world.Events.Actors[Student].X, world.Events.Actors[Student].Y);
        StepUntil(() =>
        {
            ActorState student = world.Events.Actors[Student];
            ActorState second = world.Events.Actors[12];
            if (student is { Active: true, Visible: true } && (!second.Active || !second.Visible) && (student.X, student.Y) != startingStudent
                && (student.NativeScriptMovement is { Active: true } || student.MovementTarget is not null))
            {
                ranAlone = true;
            }
            return Dialogue() is not null;
        }, 900, "the student's automatic invitation");
        if (!bundled)
        {
            Assert.True(ranAlone, "The inviting student should visibly move alone before speaking.");
            Assert.Equal(localized.Invitation, VisibleText(Dialogue()!));
        }
        if (bundled)
        {
            Assert.Equal((-200, -27), (world.Events.Actors[Student].X, world.Events.Actors[Student].Y));
            Assert.False(world.Events.Actors[12].Active);
        }
        Confirm();
        StepUntil(() => Dialogue() is { FirstChoice: 1, LastChoice: 2 }, 160, "the two-choice question");
        if (!bundled)
        {
            Assert.Equal(localized.Question, VisibleText(Dialogue()!));
        }
        if (route == "invitation")
        {
            return;
        }
        int choice = route == "decline" ? 2 : 1;
        Assert.True(world.Apply(new(PlayerActionKind.Choose, choice)).Accepted);
        StepUntil(() => Dialogue() is { FirstChoice: null }, 160, "the chosen reply");
        if (!bundled && route == "decline")
        {
            Assert.Contains(contentLanguage == "ru" ? "Я позову инструктора." : "I will tell an instructor.", Dialogue()!.Text, StringComparison.Ordinal);
        }
        Confirm();

        if (route == "decline")
        {
            bool departed = false;
            var invitationPosition = (world.Events.Actors[Student].X, world.Events.Actors[Student].Y);
            StepUntil(() =>
            {
                ActorState student = world.Events.Actors[Student];
                departed |= student.Visible && (student.X, student.Y) != invitationPosition;
                return !student.Visible && world.Events.IsUserControlEnabled && !world.Events.IsDialogueOpen && Stage() == 1;
            }, 1000, "the declined invitation and run to the instructor exit");
            if (bundled)
            {
                Assert.Equal(1420, world.Events.Actors[Student].X);
            }
            else
            {
                Assert.True(departed, "The departing student should visibly move after the refusal.");
            }
            Assert.Equal(Corridor, session.State.FieldId);
            Assert.True(world.Events.IsUserControlEnabled);
            AssertQuiet(40, 1, initialCardCount);
            return;
        }

        StepUntil(() => Dialogue() is not null && session.State.FieldId == Clearing, 1800, "the paired escort and clearing arrival");
        Assert.Equal(2, Stage());
        Assert.All(new[] { 5, 9, 10 }, actor => Assert.True(world.Events.Actors[actor].Active));
        Assert.All(new[] { 2, 3, 4 }, actor => Assert.False(world.Events.Actors[actor].Active));
        if (!bundled)
        {
            FieldEditorScene clearing = world.InspectEditorField();
            Assert.All(new[] { 5, 9, 10 }, objectId => Assert.Contains(clearing.Actors, actor => actor.ObjectId == objectId && actor is { Active: true, Visible: true, ModelId: >= 0 }));
        }
        else if (route == "victory")
        {
            AssertClearingActorsAreOnScreen(world);
        }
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
        int cardsAfterBattle = CardCount();
        StepUntil(() => Dialogue() is not null, 300, "the result dialogue");
        int expectedCards = full ? 100 : escape ? initialCardCount : cardsAfterBattle + 1;
        Assert.Equal(expectedCards, CardCount());
        if (!bundled)
        {
            string reward = contentLanguage == "ru"
                ? "Возьми карту тиранозавра. Видеть её не могу."
                : "Take this card. It's a T-Rexaur. I can't stand looking at it.";
            Assert.Equal(0, initialCardCount);
            Assert.Equal(0, cardsAfterBattle);
            Assert.Equal(1, CardCount());
            Assert.Equal(reward, VisibleText(Dialogue()!));
        }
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

        AssertQuiet(80, 4, full ? initialCardCount + 1 : expectedCards);
        if (!bundled)
        {
            string save = Path.Combine(root, "completed-rescue.ff8save");
            session.Save(save, compact: true);
            GameSession retry = FieldEditorStartup.CreateSession(options with { StatePath = save }, test, out SceneEventState? retryScene, resources);
            using GameWorld restarted = new(retry, game, resources: resources.Resources, modelOverrides: resources, readSceneMods: () => resources.SceneMods)
            {
                EditorInitialScene = retryScene,
                EditorInitialParty = FieldEditorStartup.FieldParty(options, test)
            };
            restarted.EnsureField();
            for (int callback = 0; callback < 350; callback++)
            {
                restarted.Events.Step();
                Assert.False(restarted.Events.IsDialogueOpen);
                Assert.False(restarted.HasPendingBattle);
                Assert.Equal(expectedCards, Math.Max(0, retry.State.CardInventory!.AvailableCount(RewardCard)));
            }
        }

        DialogueState? Dialogue() => world.Events.CurrentDialogue is { } dialogue && world.Events.CanReceiveDialogueInput(dialogue) ? dialogue : null;

        int Stage() => session.State.FieldScriptGlobals?.SingleOrDefault(item => item.Package == descriptor.Id && item.Name == "rescueStage")?.Value ?? 0;

        int CardCount() => Math.Max(0, session.State.CardInventory!.AvailableCount(RewardCard));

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

    private static void AssertClearingActorsAreOnScreen(GameWorld world)
    {
        foreach (var (width, height) in new[] { (640, 480), (960, 540) })
        {
            world.SetRenderSize(width, height);
            byte[] clearing = world.Render(TimeSpan.Zero, rareCardMarkers: false, nativeFieldShadows: false).ToArray();
            foreach (int objectId in new[] { 0, 5, 9, 10 })
            {
                world.ApplyEditorPreview(new(objectId, Visible: false));
                byte[] withoutActor = world.Render(TimeSpan.Zero, rareCardMarkers: false, nativeFieldShadows: false);
                world.ClearEditorPreview();
                int visiblePixels = 0;
                for (int offset = 0; offset < clearing.Length; offset += 4)
                {
                    if (!clearing.AsSpan(offset, 3).SequenceEqual(withoutActor.AsSpan(offset, 3)))
                    {
                        visiblePixels++;
                    }
                }
                Assert.True(visiblePixels >= width * height / 200, $"Clearing actor {objectId} contributes only {visiblePixels} pixels at {width}×{height}.");
            }
        }
    }

    private static (string Invitation, string Question) InvitationText(string language)
    {
        return language switch
        {
            "de" => ("Ein Archeodinos hat meinen Freund in die Enge getrieben. Hilf uns!", "Hilfst du uns?\nIch komme mit\nNein"),
            "fr" => ("Un T-Rex a coincé mon camarade. Aide-nous !", "Tu nous aides ?\nJe viens avec toi\nNon"),
            "es" => ("Un T-Rex ha acorralado a mi compañero. ¡Ayúdanos!", "¿Nos ayudarás?\nVoy contigo\nNo"),
            "it" => ("Un T-Rex ha messo alle strette un mio compagno. Aiutaci!", "Ci aiuti?\nVengo con te\nNo"),
            "ja" => ("仲間がアルケオダイノスに追い詰められた。助けて！", "助けてくれる？\n一緒に行く\nいいえ"),
            "ru" => ("Моего товарища зажал тиранозавр. Помоги!", "Поможешь нам?\nПойду с тобой\nНет"),
            _ => ("A T-Rexaur has my friend cornered. Please help!", "Will you help us?\nI'll come with you\nNo")
        };
    }

    private static string VisibleText(DialogueState dialogue)
    {
        return dialogue.Text.Replace("{Line}", "\n", StringComparison.Ordinal).Replace("{End}", "", StringComparison.Ordinal);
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
                Assert.Equal(BattleAbility.Attack, command.Ability);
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

    private static void InstallPackage(string source, string mods, string id)
    {
        string destination = Path.Combine(mods, "Memoria", id);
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
