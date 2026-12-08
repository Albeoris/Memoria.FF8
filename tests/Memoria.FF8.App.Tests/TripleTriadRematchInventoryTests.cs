using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class TripleTriadRematchInventoryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LevelBasedRandomDealsCommonOpponentFirstAndRestoresManualDeck(bool enoughLowerCards)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed card resources are required.");
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        int[] lower = enoughLowerCards ? [0, 1, 2] : [0];
        foreach (int id in lower.Concat([11, 12, 33, 34, 35, 36, 37, 85]))
        {
            cards = cards.Acquire(id, out _);
        }
        cards = cards.Transfer(85, 51, out _);
        GameSession cold = GameSession.CreateColdProcess();
        cold.StartNewGame();
        GameSession session = new(cold.State with
        {
            Scene = SceneKind.Field,
            FieldId = 147,
            FieldLoadContext = NativeFieldLoadContext.FromOriginalSave(147),
            CardInventory = cards,
            SeeD = null,
            GameplayPreferences = cold.State.GameplayPreferences with { TripleTriad = new TripleTriadSettings { RandomRedraws = 2 } },
            WorldControls = NativeWorldControlState.CreateNewGame() with { EventFlags104 = 0x10 }
        });
        string path = TestResources.ArtifactFile($"level-based-random-mod-{enoughLowerCards}.json");
        File.WriteAllText(path, """{"id":"test-level-based-random","name":"Test","package":"Test","description":{"en":"Test level-based Random."}}""");
        ModPackage package = new("Memoria/test-level-based-random", "Test", ModFormat.Memoria, null, true, ModEffectiveStatus.Active, ".") { Descriptor = NativeModDescriptor.Read(path) };
        ModFile rules = new(package.Id, ModFormat.Memoria, NativeGameplayRules.PayloadPath, 1, () => """{"schemaVersion":1,"tuning":[{"setting":"UseTripleTriadRandomLevel","value":1},{"setting":"ProtectedCommonCardMaximumId","value":10}]}"""u8.ToArray());
        GameplayTuningPolicy policy = GameplayTuningPolicy.FromCatalog(new(1, [package], [rules]));
        using GameWorld world = CreateWorld(session, directory, TripleTriadTradeRule.One, true, 147, 51, policy, commonLevelMask: 2);
        Assert.True(world.Events.TalkTo(0, true));
        world.Events.Step();
        TripleTriadController controller = world.EnsureTripleTriad()!;
        for (int tick = 0; tick < 45 && controller.AwaitingRules; tick++)
        {
            world.AdvanceTripleTriadPrompt(0);
        }
        NativeTripleTriadPlayState play = session.State.TripleTriadPlay!;
        Assert.True(world.Events.PendingTripleTriad!.UseRandomLevelSelection);
        uint seed = play.DealRandomState!.Value;
        TripleTriadOpponentHand expectedOpponent = TripleTriadOpponentGenerator.Generate(cards, 0, 200, 2, seed);
        Assert.Equal(expectedOpponent.Cards, play.OpponentHand);
        Assert.All(play.OpponentHand, id => Assert.InRange(id, 11, 21));
        uint choiceSeed = new TripleTriadRandom(expectedOpponent.RandomState).Draw(out _).State;
        Assert.Equal(choiceSeed, play.RandomState);
        Assert.Equal(new TripleTriadRandomLevelSelection(2, enoughLowerCards ? (byte)3 : (byte)0), play.RandomLevelSelection);
        Assert.Empty(controller.Deck);
        Assert.False(controller.Redraw());
        controller.ChooseCard(33);
        Assert.Equal(!enoughLowerCards, controller.Deck.Contains(33));
        controller.ChooseCard(0);
        Assert.Contains(0, controller.Deck);
        Assert.Equal(choiceSeed, session.State.TripleTriadPlay!.RandomState);
        string save = TestResources.ArtifactFile($"random-level-selection-{enoughLowerCards}.json");
        session.Save(save);
        if (enoughLowerCards)
        {
            NativeTripleTriadPlayState current = session.State.TripleTriadPlay!;
            GameSession changedPool = new(session.State with { TripleTriadPlay = current with { RandomLevelSelection = new TripleTriadRandomLevelSelection(2, 0) } });
            using GameWorld invalidWorld = CreateWorld(changedPool, directory, TripleTriadTradeRule.One, true, 147, 51, policy, commonLevelMask: 2);
            Assert.Throws<InvalidDataException>(() => invalidWorld.EnsureTripleTriad());
        }
        GameSession restored = new(GameSession.Load(save));
        using GameWorld resumedWorld = CreateWorld(restored, directory, TripleTriadTradeRule.One, true, 147, 51, policy, commonLevelMask: 2);
        TripleTriadController resumed = resumedWorld.EnsureTripleTriad()!;
        Assert.Equal(controller.Deck.ToArray(), resumed.Deck.ToArray());
        Assert.Equal(controller.Available.ToArray(), resumed.Available.ToArray());
        foreach (int id in enoughLowerCards ? new[] { 1, 2, 11, 12 } : new[] { 34, 35, 36 })
        {
            resumed.ChooseCard(id);
        }
        Assert.NotNull(resumed.Match);
        Assert.False(resumed.CanRedraw);
        Assert.Equal(TripleTriadPreparation.TossStartingSide(choiceSeed).RandomState, restored.State.TripleTriadPlay!.RandomState);
        if (resumed.Match.CurrentPlayer == 1)
        {
            Assert.True(resumed.AdvanceOpponent());
        }
        Assert.True(resumed.CompleteInstantly(true));
        resumed.Navigate(UiKey.Confirm);
        resumed.SelectTradeCard(0);
        Assert.True(resumed.AwaitingReplay);
        resumed.Navigate(UiKey.Confirm);
        TripleTriadController replay = resumedWorld.EnsureTripleTriad()!;
        NativeTripleTriadPlayState replayPlay = restored.State.TripleTriadPlay!;
        Assert.True(replayPlay.IsReplay);
        Assert.Empty(replay.Deck);
        Assert.False(replay.Redraw());
        TripleTriadOpponentHand replayOpponent = TripleTriadOpponentGenerator.Generate(restored.CardInventory!, 0, 200, 2, replayPlay.DealRandomState!.Value);
        Assert.Equal(replayOpponent.Cards, replayPlay.OpponentHand);
        var (replaySelection, replayRandomState) = TripleTriadRandomLevelSelection.Roll(restored.CardInventory!, 2, replayOpponent.RandomState, 5);
        Assert.Equal(replaySelection, replayPlay.RandomLevelSelection);
        Assert.Equal(replayRandomState, replayPlay.RandomState);
    }

    [Fact]
    public void TimedHumanPlacementResumesBeforeAwardingIncrementAndExpirySettles()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed card resources are required.");
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        foreach (int id in Enumerable.Range(0, 5))
        {
            cards = cards.Acquire(id, out _);
        }
        GameSession cold = GameSession.CreateColdProcess();
        cold.StartNewGame();
        NativeEventMemory memory = cold.EventMemory.Write(1020, 2, NativeScalarValue.Exact(1)).Write(1022, 1, NativeScalarValue.Exact(1));
        GameSession session = new(cold.State with
        {
            Scene = SceneKind.Field,
            FieldId = 600,
            FieldLoadContext = NativeFieldLoadContext.FromOriginalSave(600),
            CardInventory = cards,
            EventMemory = memory,
            SeeD = null,
            WorldControls = NativeWorldControlState.CreateNewGame() with { EventFlags104 = 0x10 }
        });
        string descriptorPath = TestResources.ArtifactFile("timed-card-test-mod.json");
        File.WriteAllText(descriptorPath, """{"id":"test-timed-cards","name":"Test","package":"Test","description":{"en":"Test timed cards."}}""");
        ModPackage package = new("Memoria/test-timed-cards", "Test", ModFormat.Memoria, null, true, ModEffectiveStatus.Active, ".") { Descriptor = NativeModDescriptor.Read(descriptorPath) };
        ModFile rules = new(package.Id, ModFormat.Memoria, NativeGameplayRules.PayloadPath, 1, () => """{"schemaVersion":1,"tuning":[{"setting":"UseTripleTriadTurnClock","value":1}]}"""u8.ToArray());
        GameplayTuningPolicy policy = GameplayTuningPolicy.FromCatalog(new(1, [package], [rules]));
        using GameWorld world = CreateWorld(session, directory, TripleTriadTradeRule.One, false, policy: policy);
        Assert.True(world.Events.TalkTo(0, true));
        world.Events.Step();
        TripleTriadController controller = world.EnsureTripleTriad()!;
        Assert.Equal(new TripleTriadClockSetup(1, 1), world.Events.PendingTripleTriad!.TurnClock);
        Assert.Equal(0, (int)session.EventMemory.Read(1020, 2));
        for (int tick = 0; tick < 45 && controller.AwaitingRules; tick++)
        {
            world.AdvanceTripleTriadPrompt(0);
            world.AdvanceTripleTriadClock(TimeSpan.FromMilliseconds(100));
        }
        foreach (int id in Enumerable.Range(0, 5))
        {
            controller.ChooseCard(id);
        }
        if (controller.Match!.CurrentPlayer == 1)
        {
            world.AdvanceTripleTriadClock(TimeSpan.FromMilliseconds(100));
            Assert.True(controller.AdvanceOpponent());
        }
        Assert.Equal(1_000_000, session.State.TripleTriadPlay!.TurnClock!.RemainingMicroseconds);
        controller.EnablePresentation();
        int opponentCell = Enumerable.Range(0, 9).FirstOrDefault(index => controller.Match.Board[index] is not null, -1);
        int cell = opponentCell < 0 ? 0 : Enumerable.Range(0, 9).MaxBy(index => Math.Abs(index / 3 - opponentCell / 3) + Math.Abs(index % 3 - opponentCell % 3));
        controller.Play(0, cell);
        TimeSpan frame = TimeSpan.FromMilliseconds(100);
        world.AdvanceTripleTriadClock(frame);
        controller.AdvancePresentation(frame);
        Assert.Equal(900_000, session.State.TripleTriadPlay!.TurnClock!.RemainingMicroseconds);
        Assert.True(session.State.TripleTriadPlay.TurnClock.PlacementRemainingMicroseconds > 0);
        string path = TestResources.ArtifactFile("timed-card-placement.json");
        session.Save(path);
        GameSession restored = new(GameSession.Load(path));
        using GameWorld resumedWorld = CreateWorld(restored, directory, TripleTriadTradeRule.One, false, policy: policy);
        TripleTriadController resumed = resumedWorld.EnsureTripleTriad()!;
        Assert.True(resumed.IsAnimating);
        Assert.False(resumed.AdvanceOpponent());
        for (int index = 0; index < 12 && resumed.IsAnimating; index++)
        {
            resumedWorld.AdvanceTripleTriadClock(frame);
        }
        Assert.False(resumed.IsAnimating);
        Assert.True(restored.State.TripleTriadPlay!.TurnClock!.RemainingMicroseconds > 1_000_000);
        Assert.True(resumed.AdvanceOpponent());
        uint random = restored.State.TripleTriadPlay!.RandomState;
        int placed = resumed.Match!.Board.Count(card => card is not null);
        for (int index = 0; index < 40 && resumed.Match.Outcome == TripleTriadOutcome.InProgress; index++)
        {
            resumedWorld.AdvanceTripleTriadClock(frame);
        }
        Assert.Equal(TripleTriadOutcome.OpponentWin, resumed.Match.Outcome);
        Assert.Equal(placed, resumed.Match.Board.Count(card => card is not null));
        Assert.Equal(random, restored.State.TripleTriadPlay!.RandomState);
        Assert.Equal(0, resumed.DisplayClockSeconds);
        resumed.Navigate(UiKey.Confirm);
        Assert.True(resumed.AwaitingReplay);
        resumed.Navigate(UiKey.Cancel);
        Assert.Equal(1, restored.CardInventory!.TripleTriadStatistics!.Losses);
        Assert.Equal(4, restored.CardInventory.TotalAvailableCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyRequestKeepsOriginalBoardWhileFuturePreferencesUseLargerBoard(bool activeMatch)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed card resources are required.");
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        foreach (int id in Enumerable.Range(0, 5))
        {
            cards = cards.Acquire(id, out _);
        }
        GameSession cold = GameSession.CreateColdProcess();
        cold.StartNewGame();
        GameSession session = new(cold.State with
        {
            Scene = SceneKind.Field,
            FieldId = 600,
            FieldLoadContext = NativeFieldLoadContext.FromOriginalSave(600),
            CardInventory = cards,
            SeeD = null,
            WorldControls = NativeWorldControlState.CreateNewGame() with { EventFlags104 = 0x10 }
        });
        using GameWorld world = CreateWorld(session, directory, TripleTriadTradeRule.One, true);
        Assert.True(world.Events.TalkTo(0, true));
        world.Events.Step();
        if (activeMatch)
        {
            TripleTriadController original = world.EnsureTripleTriad()!;
            for (int tick = 0; tick < 15; tick++)
            {
                world.AdvanceTripleTriadPrompt();
            }
            world.AdvanceTripleTriadPrompt(0);
            for (int tick = 0; tick < 15 && original.AwaitingRules; tick++)
            {
                world.AdvanceTripleTriadPrompt();
            }
            Assert.Equal(5, original.Match!.HandSize);
        }
        session.SetEventState(world.Events.Capture());
        GameplayPreferences futurePreferences = session.GameplayPreferences with { TripleTriad = new TripleTriadSettings { Width = 4, Height = 4, HandSize = 8, UseModifiedSamePlus = true } };
        JsonObject legacy = JsonSerializer.SerializeToNode(session.State with { GameplayPreferences = futurePreferences })!.AsObject();
        JsonObject request = legacy["EventState"]!["Scene"]!["TripleTriadRequest"]!.AsObject();
        request.Remove("Width");
        request.Remove("Height");
        request.Remove("HandSize");
        request.Remove("UseModifiedSamePlus");
        GameSession migrated = new(legacy.Deserialize<GameState>()!);
        using GameWorld restored = CreateWorld(migrated, directory, TripleTriadTradeRule.One, true);
        Assert.Equal(5, restored.Events.PendingTripleTriad!.HandSize);
        Assert.False(restored.Events.PendingTripleTriad.UseModifiedSamePlus);
        TripleTriadController resumed = restored.EnsureTripleTriad()!;
        Assert.False(resumed.Options.UseModifiedSamePlus);
        Assert.Equal((3, 3, 5), (resumed.Options.Width, resumed.Options.Height, resumed.Options.HandSize));
        Assert.Equal((4, 4, 8), (migrated.GameplayPreferences.TripleTriad.Width, migrated.GameplayPreferences.TripleTriad.Height, migrated.GameplayPreferences.TripleTriad.HandSize));
        if (activeMatch)
        {
            Assert.Equal(9, resumed.Match!.Board.Count);
        }
        string path = TestResources.ArtifactFile($"legacy-triad-request-{activeMatch}.json");
        migrated.Save(path);
        _ = GameSession.Load(path);
        foreach (int id in Enumerable.Range(5, 3))
        {
            cards = cards.Acquire(id, out _);
        }
        GameSession future = new(migrated.State with { EventState = null, TripleTriadPlay = null, CardInventory = cards });
        using GameWorld nextWorld = CreateWorld(future, directory, TripleTriadTradeRule.One, true);
        Assert.True(nextWorld.Events.TalkTo(0, true));
        nextWorld.Events.Step();
        Assert.Equal((4, 4, 8), (nextWorld.Events.PendingTripleTriad!.Width, nextWorld.Events.PendingTripleTriad.Height, nextWorld.Events.PendingTripleTriad.HandSize));
        Assert.Equal(8, nextWorld.EnsureTripleTriad()!.Options.HandSize);
        Assert.True(nextWorld.Events.PendingTripleTriad.UseModifiedSamePlus);
        Assert.True(nextWorld.ActiveTripleTriad!.Options.UseModifiedSamePlus);
    }

    [Theory]
    [InlineData(2, 2, false, 0)]
    [InlineData(4, 8, false, 0)]
    [InlineData(5, 5, false, 0)]
    [InlineData(5, 13, false, 0)]
    [InlineData(4, 8, true, 0)]
    [InlineData(2, 2, true, 1)]
    [InlineData(4, 7, true, 3)]
    [InlineData(5, 11, true, 4)]
    [InlineData(3, 50, false, 2)]
    public void ConfiguredRandomHostPreservesRedrawAndNextTurnAcrossStandaloneReload(int size, int handSize, bool useModifiedSamePlus, int blockedCount)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed card resources are required.");
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        foreach (int id in Enumerable.Range(0, Math.Max(2, handSize)).SelectMany(id => new[] { id, id }))
        {
            cards = cards.Acquire(id, out _);
        }
        GameSession cold = GameSession.CreateColdProcess();
        cold.StartNewGame();
        GameSession session = new(cold.State with
        {
            Scene = SceneKind.Field,
            FieldId = 600,
            FieldLoadContext = NativeFieldLoadContext.FromOriginalSave(600),
            CardInventory = cards,
            SeeD = null,
            GameplayPreferences = cold.State.GameplayPreferences with { TripleTriad = new TripleTriadSettings { Width = size, Height = size, HandSize = handSize, RandomRedraws = 2, UseModifiedSamePlus = useModifiedSamePlus, BlockedCellCount = blockedCount } },
            WorldControls = NativeWorldControlState.CreateNewGame() with { EventFlags104 = 0x10 }
        });
        using GameWorld world = CreateWorld(session, directory, TripleTriadTradeRule.All, true);
        Assert.True(world.Events.TalkTo(0, true));
        world.Events.Step();
        TripleTriadController controller = world.EnsureTripleTriad()!;
        for (int tick = 0; tick < 15; tick++)
        {
            world.AdvanceTripleTriadPrompt();
        }
        world.AdvanceTripleTriadPrompt(0);
        for (int tick = 0; tick < 15 && controller.AwaitingRules; tick++)
        {
            world.AdvanceTripleTriadPrompt();
        }
        Assert.Equal(blockedCount, world.Events.PendingTripleTriad!.BlockedCellCount);
        Assert.Equal(blockedCount, controller.Match!.BlockedCells.Count);
        Assert.Equal(useModifiedSamePlus, world.Events.PendingTripleTriad.UseModifiedSamePlus);
        Assert.Equal(useModifiedSamePlus, session.State.TripleTriadPlay!.UseModifiedSamePlus);
        Assert.Equal(useModifiedSamePlus, controller.Match!.UseModifiedSamePlus);
        Assert.Throws<InvalidDataException>(() => new GameSession(session.State with { TripleTriadPlay = session.State.TripleTriadPlay! with { UseModifiedSamePlus = !useModifiedSamePlus } }));
        Assert.Equal(size * size, controller.Match.Board.Count);
        Assert.Equal(handSize, controller.Deck.Count);
        TripleTriadSnapshot opening = controller.Match.CaptureSnapshot();
        uint openingRandom = session.State.TripleTriadPlay!.RandomState;
        TripleTriadPreparedHand expectedRedraw = TripleTriadPreparation.SelectRandomHand(cards, openingRandom, handSize);
        Assert.True(controller.Redraw());
        Assert.Equal(opening.StartingPlayer, controller.Match.StartingPlayer);
        Assert.Equal(opening.BoardElements, controller.Match.BoardElements);
        Assert.Equal(opening.BlockedCells, controller.Match.BlockedCells);
        Assert.Equal(expectedRedraw.RandomState, session.State.TripleTriadPlay!.RandomState);
        Assert.Equal(1, controller.RedrawsRemaining);
        Assert.Equal(1, session.State.TripleTriadPlay!.RedrawsUsed);
        string path = TestResources.ArtifactFile($"configured-triad-{size}-{handSize}-{useModifiedSamePlus}-{blockedCount}-redraw.json");
        session.Save(path);
        GameSession loadedSession = new(GameSession.Load(path) with { GameplayPreferences = session.GameplayPreferences with { TripleTriad = session.GameplayPreferences.TripleTriad with { UseModifiedSamePlus = !useModifiedSamePlus } } });
        using GameWorld loadedWorld = CreateWorld(loadedSession, directory, TripleTriadTradeRule.All, true);
        TripleTriadController loaded = loadedWorld.EnsureTripleTriad()!;
        Assert.Equal(useModifiedSamePlus, loaded.Options.UseModifiedSamePlus);
        Assert.Equal(useModifiedSamePlus, loaded.Match!.UseModifiedSamePlus);
        Assert.Equal(1, loaded.RedrawsRemaining);
        Assert.Equal(controller.Deck, loaded.Deck);
        Assert.Equal(JsonSerializer.Serialize(controller.Match.CaptureSnapshot()), JsonSerializer.Serialize(loaded.Match!.CaptureSnapshot()));
        Assert.True(controller.Redraw());
        Assert.True(loaded.Redraw());
        Assert.Equal(0, loaded.RedrawsRemaining);
        Assert.False(loaded.Redraw());
        Assert.Equal(JsonSerializer.Serialize(controller.Match!.CaptureSnapshot()), JsonSerializer.Serialize(loaded.Match!.CaptureSnapshot()));
        Assert.Equal(session.State.TripleTriadPlay.RandomState, loadedSession.State.TripleTriadPlay!.RandomState);
        if (controller.Match.CurrentPlayer == 1)
        {
            Assert.True(controller.AdvanceOpponent());
            Assert.True(loaded.AdvanceOpponent());
        }
        else
        {
            TripleTriadMove move = controller.Match.ChooseMove();
            controller.Play(move.HandIndex, move.CellIndex);
            loaded.Play(move.HandIndex, move.CellIndex);
        }
        Assert.False(loaded.CanRedraw);
        Assert.Null(session.State.TripleTriadPlay!.RewardParticipants);
        Assert.Equal(JsonSerializer.Serialize(controller.Match.CaptureSnapshot()), JsonSerializer.Serialize(loaded.Match.CaptureSnapshot()));
        Assert.Equal(cards.Cards, loadedSession.CardInventory!.Cards);
        while (controller.Match.Outcome == TripleTriadOutcome.InProgress)
        {
            if (controller.Match.CurrentPlayer == 1)
            {
                Assert.True(controller.AdvanceOpponent());
            }
            else
            {
                TripleTriadMove move = controller.Match.ChooseMove();
                controller.Play(move.HandIndex, move.CellIndex);
            }
        }
        NativeTripleTriadPlayState finalPlay = session.State.TripleTriadPlay!;
        Assert.Equal(Math.Min(size * size - blockedCount, handSize * 2), controller.Match.Board.Count(card => card is not null));
        Assert.NotNull(finalPlay.RewardParticipants);
        Assert.Equal(2 * Math.Min(handSize, (size * size + 1) / 2), finalPlay.RewardParticipants.Count(value => value));
        bool[] tamperedPool = finalPlay.RewardParticipants.ToArray();
        tamperedPool[0] = !tamperedPool[0];
        Assert.Throws<InvalidDataException>(() => new GameSession(session.State with { TripleTriadPlay = finalPlay with { RewardParticipants = tamperedPool } }));
        string finalPath = path + ".final.json";
        session.Save(finalPath);
        GameSession finalReload = new(GameSession.Load(finalPath));
        using GameWorld finalWorld = CreateWorld(finalReload, directory, TripleTriadTradeRule.All, true);
        Assert.NotNull(finalWorld.EnsureTripleTriad()!.Match);
        Assert.Equal(finalPlay.RewardParticipants, finalReload.State.TripleTriadPlay!.RewardParticipants);
        Assert.Equal(finalPlay.RandomState, finalReload.State.TripleTriadPlay.RandomState);
        controller.Navigate(UiKey.Confirm);
        Assert.True(controller.AwaitingReplay);
        controller.Navigate(UiKey.Confirm);
        TripleTriadController replay = world.EnsureTripleTriad()!;
        NativeTripleTriadPlayState next = session.State.TripleTriadPlay!;
        TripleTriadOpponentHand nextOpponent = TripleTriadOpponentGenerator.Generate(session.CardInventory!, 121, 200, 127, next.DealRandomState!.Value, handSize);
        TripleTriadPreparedHand nextPlayer = TripleTriadPreparation.SelectRandomHand(session.CardInventory!, nextOpponent.RandomState, handSize);
        TripleTriadPreparedBoard nextElements = TripleTriadPreparation.GenerateElements(replay.Rules, nextPlayer.RandomState, size, size);
        TripleTriadPreparedBlocks nextBlocks = TripleTriadPreparation.GenerateBlockedCells(blockedCount, nextElements.RandomState, size, size);
        Assert.Equal(nextBlocks.Cells, replay.Match!.BlockedCells);
        Assert.Equal(TripleTriadPreparation.TossStartingSide(nextBlocks.RandomState).RandomState, next.RandomState);
    }

    [Theory]
    [InlineData(TripleTriadTradeRule.One, false, false)]
    [InlineData(TripleTriadTradeRule.All, false, false)]
    [InlineData(TripleTriadTradeRule.Direct, false, false)]
    [InlineData(TripleTriadTradeRule.One, true, false)]
    [InlineData(TripleTriadTradeRule.All, true, false)]
    [InlineData(TripleTriadTradeRule.Direct, true, false)]
    [InlineData(TripleTriadTradeRule.One, false, true)]
    [InlineData(TripleTriadTradeRule.All, false, true)]
    [InlineData(TripleTriadTradeRule.Direct, false, true)]
    [InlineData(TripleTriadTradeRule.One, false, false, true)]
    [InlineData(TripleTriadTradeRule.All, false, false, true)]
    [InlineData(TripleTriadTradeRule.Direct, false, false, true)]
    public void ConsecutiveHostMatchesPublishExactlyOneSettlementAndRestoreFreshControllers(TripleTriadTradeRule rule, bool strongDeck, bool randomDeck, bool protectCommonCards = false)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed card resources are required.");
        TripleTriadCatalog catalog = TripleTriadCatalog.Load(directory);
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        foreach (int id in Enumerable.Range(0, 20).Append(0).Append(84).Concat(Enumerable.Range(105, 5)))
        {
            cards = cards.Acquire(id, out _);
        }
        cards = cards.Transfer(85, 121, out _);
        GameSession cold = GameSession.CreateColdProcess();
        cold.StartNewGame();
        GameSession session = new(cold.State with
        {
            Scene = SceneKind.Field,
            FieldId = 600,
            FieldLoadContext = NativeFieldLoadContext.FromOriginalSave(600),
            CardInventory = cards,
            SeeD = null,
            WorldControls = NativeWorldControlState.CreateNewGame() with { EventFlags104 = 0x10 }
        });
        int? protection = protectCommonCards ? 10 : null;
        GameplayTuningPolicy? policy = protection is null ? null : CardProtectionPolicy();
        using GameWorld world = CreateWorld(session, directory, rule, randomDeck, policy: policy);
        Assert.True(world.Events.TalkTo(0, true));
        world.Events.Step();
        TripleTriadController controller = world.EnsureTripleTriad()!;
        for (int tick = 0; tick < 15; tick++)
        {
            world.AdvanceTripleTriadPrompt();
        }
        world.AdvanceTripleTriadPrompt(0);
        for (int tick = 0; tick < 15 && controller.AwaitingRules; tick++)
        {
            world.AdvanceTripleTriadPrompt();
        }
        Assert.False(controller.AwaitingRules);
        long frame = world.Events.Frame;
        for (int round = 0; round < 3; round++)
        {
            IEnumerable<int> ids = strongDeck ? Enumerable.Range(0, 110).Reverse() : Enumerable.Range(0, 110);
            int[] selected = randomDeck ? controller.Deck.ToArray() : ids.SelectMany(id => Enumerable.Repeat(id, Math.Max(0, session.CardInventory!.AvailableCount(id)))).Take(5).ToArray();
            foreach (int id in selected)
            {
                controller.ChooseCard(id);
            }
            TripleTriadMatch match = controller.Match!;
            for (int turn = 0; turn < 9; turn++)
            {
                if (match.CurrentPlayer == 0)
                {
                    TripleTriadMove move = match.ChooseMove();
                    controller.Play(move.HandIndex, move.CellIndex);
                }
                else
                {
                    Assert.True(controller.AdvanceOpponent());
                }
            }
            Assert.NotEqual(TripleTriadOutcome.InProgress, match.Outcome);
            if (round == 0 && !randomDeck)
            {
                Assert.Equal(strongDeck ? TripleTriadOutcome.PlayerWin : TripleTriadOutcome.OpponentWin, match.Outcome);
            }
            NativeTripleTriadPlayState play = session.State.TripleTriadPlay!;
            Assert.Equal(protection, play.ProtectedCommonCardMaximumId);
            int[] slots = rule == TripleTriadTradeRule.Direct || match.Outcome == TripleTriadOutcome.Draw ? [] : rule == TripleTriadTradeRule.All ? [0, 1, 2, 3, 4] : [0];
            if (rule == TripleTriadTradeRule.One && match.Outcome == TripleTriadOutcome.OpponentWin)
            {
                IEnumerable<int> ranked = Enumerable.Range(0, 5).OrderByDescending(slot => catalog.TradePriority(selected[slot])).ThenBy(slot => slot);
                slots = TripleTriadTrade.FilterPlayerLosses(session.CardInventory!, selected, ranked, protection).Take(1).ToArray();
            }
            if (rule == TripleTriadTradeRule.All && match.Outcome == TripleTriadOutcome.OpponentWin)
            {
                slots = TripleTriadTrade.FilterPlayerLosses(session.CardInventory!, selected, slots, protection);
            }
            int result = match.Outcome == TripleTriadOutcome.PlayerWin ? 0 : match.Outcome == TripleTriadOutcome.OpponentWin ? 1 : 2;
            TripleTriadTradeResult settlement = TripleTriadTrade.Settle(session.CardInventory!, selected, play.OpponentHand, match.OriginalInstanceFinalOwners, rule, 121, play.RewardParticipants!, slots, protection);
            NativeCardInventory expected = settlement.Inventory.CompleteMatch(result, play.RandomState);
            controller.Navigate(UiKey.Confirm);
            if (!controller.AwaitingReplay)
            {
                controller.SelectTradeCard(0);
            }
            Assert.True(controller.AwaitingReplay);
            Assert.True(controller.CanReplay);
            controller.Navigate(UiKey.Confirm);
            TripleTriadController replay = world.EnsureTripleTriad()!;
            Assert.NotSame(controller, replay);
            string achievementContext = "cards/" + play.RequestIdentity + "/" + play.InitialRandomState.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(settlement.LostCardIds.Any(id => id >= NativeCardInventory.CommonCardCount), session.State.PendingOriginalAchievementActions.Any(fact => fact.ContextId.Value.StartsWith(achievementContext + "/actions/", StringComparison.Ordinal) && fact.Kind == OriginalAchievementActionKind.RareCardLost));
            Assert.DoesNotContain(session.State.PendingOriginalAchievementActions, fact => fact.Kind == OriginalAchievementActionKind.CardsClubMaster);
            Assert.Contains(session.State.PendingOriginalAchievementActions, fact => fact.Kind == OriginalAchievementActionKind.CardPlayed);
            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(session.CardInventory));
            if (protection is int lastCardId)
            {
                for (int id = 0; id <= lastCardId; id++)
                {
                    Assert.True(session.CardInventory!.AvailableCount(id) >= 1);
                }
            }
            Assert.Equal(round + 1, expected.TripleTriadStatistics!.Wins + expected.TripleTriadStatistics.Losses + expected.TripleTriadStatistics.Draws);
            Assert.Equal(frame, world.Events.Frame);
            Assert.Equal(randomDeck ? 5 : 0, replay.Deck.Count);
            Assert.Equal(randomDeck, replay.Match is not null);
            if (randomDeck)
            {
                NativeTripleTriadPlayState nextPlay = session.State.TripleTriadPlay!;
                TripleTriadOpponentHand nextOpponent = TripleTriadOpponentGenerator.Generate(expected, 121, 200, 127, expected.TripleTriadRandomState!.Value);
                TripleTriadPreparedHand nextPlayer = TripleTriadPreparation.SelectRandomHand(expected, nextOpponent.RandomState);
                TripleTriadPreparedBoard nextBoard = TripleTriadPreparation.GenerateElements(replay.Rules, nextPlayer.RandomState);
                TripleTriadStartingSide nextStarter = TripleTriadPreparation.TossStartingSide(nextBoard.RandomState);
                TripleTriadMatch freshMatch = TripleTriadMatch.Create(catalog.Cards, nextPlayer.Cards, nextOpponent.Cards, replay.Rules, 1 - nextStarter.NativeSide, nextBoard.Elements);
                Assert.Equal(nextPlayer.Cards, replay.Deck);
                Assert.Equal(nextStarter.RandomState, nextPlay.RandomState);
                Assert.Equal(JsonSerializer.Serialize(freshMatch.CaptureSnapshot()), JsonSerializer.Serialize(replay.Match!.CaptureSnapshot()));
                GameSession beforeSelection = new(session.State with { TripleTriadPlay = nextPlay with { SelectedCards = [], Match = null, RandomState = nextOpponent.RandomState } });
                using GameWorld resumedSelection = CreateWorld(beforeSelection, directory, rule, randomDeck, policy: policy);
                Assert.Equal(nextPlayer.Cards, resumedSelection.EnsureTripleTriad()!.Deck);
                Assert.Equal(JsonSerializer.Serialize(freshMatch.CaptureSnapshot()), JsonSerializer.Serialize(resumedSelection.ActiveTripleTriad!.Match!.CaptureSnapshot()));
            }
            Assert.Null(replay.TradingHand);
            Assert.False(replay.AwaitingRules);
            Assert.False(replay.AwaitingReplay);
            Assert.False(replay.IsAnimating);
            Assert.False(replay.ChoosingCell);
            Assert.Equal(TripleTriadTradePhase.None, replay.TradePhase);
            Assert.NotNull(replay.CreateMatch);
            Assert.NotNull(replay.ChooseOpponentMove);
            Assert.NotNull(replay.RestartDraw);
            Assert.Equal(0, replay.PromptFade);
            Assert.Equal(0, replay.Selection);
            Assert.Equal(0, replay.SelectedHand);
            Assert.Equal(4, replay.SelectedCell);
            foreach (int id in Enumerable.Range(0, 110))
            {
                Assert.Equal(expected.AvailableCount(id) - replay.Deck.Count(card => card == id), replay.Remaining(id));
            }
            GameSession reloaded = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
            using GameWorld restored = CreateWorld(reloaded, directory, rule, randomDeck, policy: policy);
            TripleTriadController loaded = restored.EnsureTripleTriad()!;
            Assert.Equal(replay.Available, loaded.Available);
            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(reloaded.CardInventory));
            Assert.Equal(replay.Deck, loaded.Deck);
            Assert.Equal(randomDeck, loaded.Match is not null);
            int[] nextHand = Enumerable.Range(0, 110).SelectMany(id => Enumerable.Repeat(id, Math.Max(0, expected.AvailableCount(id)))).Take(5).ToArray();
            if (!randomDeck)
            {
                loaded.ChooseCard(nextHand[0]);
            }
            GameSession selectedReload = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(reloaded.State))!);
            using GameWorld selectedWorld = CreateWorld(selectedReload, directory, rule, randomDeck, policy: policy);
            TripleTriadController selectedController = selectedWorld.EnsureTripleTriad()!;
            Assert.Equal(loaded.Deck, selectedController.Deck);
            foreach (int id in nextHand.Skip(1))
            {
                loaded.ChooseCard(id);
                selectedController.ChooseCard(id);
            }
            Assert.Equal(JsonSerializer.Serialize(loaded.Match!.CaptureSnapshot()), JsonSerializer.Serialize(selectedController.Match!.CaptureSnapshot()));
            Assert.Equal(reloaded.State.TripleTriadPlay!.RandomState, selectedReload.State.TripleTriadPlay!.RandomState);
            controller.Navigate(UiKey.Confirm);
            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(session.CardInventory));
            controller = replay;
        }
    }

    [Theory]
    [InlineData(965, 40, false)]
    [InlineData(965, 40, true)]
    [InlineData(965, 41, false)]
    [InlineData(965, 41, true)]
    [InlineData(965, 42, false)]
    [InlineData(965, 42, true)]
    [InlineData(965, 39, true)]
    [InlineData(965, 43, true)]
    [InlineData(600, 40, true)]
    [InlineData(600, 41, true)]
    [InlineData(600, 42, true)]
    public void OnlyPaidPrisonOpponentsReturnAfterOneMatch(int fieldId, int owner, bool strongDeck)
    {
        string directory = TestResources.GameDirectory;
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        foreach (int id in Enumerable.Range(0, 20).Concat(Enumerable.Range(105, 5)))
        {
            cards = cards.Acquire(id, out _);
        }
        GameSession cold = GameSession.CreateColdProcess();
        cold.StartNewGame();
        GameSession session = new(cold.State with
        {
            Scene = SceneKind.Field,
            FieldId = fieldId,
            FieldLoadContext = NativeFieldLoadContext.FromOriginalSave(fieldId),
            CardInventory = cards,
            SeeD = null,
            WorldControls = NativeWorldControlState.CreateNewGame() with { EventFlags104 = 0x10 }
        });
        using GameWorld world = CreateWorld(session, directory, TripleTriadTradeRule.All, false, fieldId, owner);
        Assert.True(world.Events.TalkTo(0, true));
        world.Events.Step();
        TripleTriadController controller = world.EnsureTripleTriad()!;
        for (int tick = 0; tick < 45 && controller.AwaitingRules; tick++)
        {
            world.AdvanceTripleTriadPrompt(0);
        }
        Assert.False(controller.AwaitingRules);
        IEnumerable<int> ids = strongDeck ? Enumerable.Range(0, 110).Reverse() : Enumerable.Range(0, 110);
        foreach (int id in ids.Where(id => cards.AvailableCount(id) > 0).Take(5))
        {
            controller.ChooseCard(id);
        }
        TripleTriadMatch match = controller.Match!;
        while (match.Outcome == TripleTriadOutcome.InProgress)
        {
            if (match.CurrentPlayer == 0)
            {
                TripleTriadMove move = match.ChooseMove();
                controller.Play(move.HandIndex, move.CellIndex);
            }
            else
            {
                Assert.True(controller.AdvanceOpponent());
            }
        }
        controller.Navigate(UiKey.Confirm);
        bool paidPrisonMatch = fieldId == 965 && owner is 40 or 41 or 42;
        Assert.Equal(!paidPrisonMatch, controller.AwaitingReplay);
        if (paidPrisonMatch)
        {
            Assert.Null(world.Events.PendingTripleTriad);
            Assert.Null(world.ActiveTripleTriad);
            Assert.Null(session.State.TripleTriadPlay);
            TripleTriadStatistics statistics = session.CardInventory!.TripleTriadStatistics!;
            Assert.Equal(1, statistics.Wins + statistics.Losses + statistics.Draws);
            string settled = JsonSerializer.Serialize(session.CardInventory);
            controller.Navigate(UiKey.Confirm);
            Assert.Equal(settled, JsonSerializer.Serialize(session.CardInventory));
        }
        else
        {
            Assert.NotNull(world.Events.PendingTripleTriad);
            Assert.Same(controller, world.ActiveTripleTriad);
        }
    }

    private static GameplayTuningPolicy CardProtectionPolicy()
    {
        string path = TestResources.ArtifactFile("card-protection-mod.json");
        File.WriteAllText(path, """{"id":"test-card-protection","name":"Test","package":"Test","description":{"en":"Test card protection."}}""");
        NativeModDescriptor descriptor = NativeModDescriptor.Read(path);
        ModPackage package = new("Memoria/test-card-protection", "Test", ModFormat.Memoria, null, true, ModEffectiveStatus.Active, ".") { Descriptor = descriptor };
        ModFile rules = new(package.Id, ModFormat.Memoria, NativeGameplayRules.PayloadPath, 1, () => """{"schemaVersion":1,"tuning":[{"setting":"ProtectedCommonCardMaximumId","value":10}]}"""u8.ToArray());
        return GameplayTuningPolicy.FromCatalog(new(1, [package], [rules]));
    }

    private static GameWorld CreateWorld(GameSession session, string directory, TripleTriadTradeRule rule, bool randomDeck, int fieldId = 600, int owner = 121, GameplayTuningPolicy? policy = null, int commonLevelMask = 127)
    {
        GameWorld world = new(session, directory, readGameplayPolicy: policy is null ? null : () => policy);
        List<(Jsm.Opcode Opcode, int Parameter)> operations = [(Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 8), (Jsm.Opcode.LBL, 1), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8), (Jsm.Opcode.LBL, 2)];
        operations.AddRange(new[] { owner, randomDeck ? 9 : 1, (int)rule, 200, 7, 4, commonLevelMask }.Select(value => (Jsm.Opcode.PSHN_L, value)));
        operations.AddRange([(Jsm.Opcode.CARDGAME, 0), (Jsm.Opcode.RET, 8)]);
        byte[] bytes = new byte[18 + operations.Count * 4];
        bytes[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 18);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), 5);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(16), (ushort)operations.Count);
        for (int index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            int encoded = operation.Parameter != 0 || operation.Opcode == Jsm.Opcode.PSHN_L ? (int)operation.Opcode << 24 | operation.Parameter & 0xFFFFFF : (int)operation.Opcode;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18 + index * 4), encoded);
        }
        world.Events.LoadField(fieldId, bytes, [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En, restoringCheckpoint: session.State.EventState is not null);
        if (session.State.EventState is { } snapshot)
        {
            world.Events.Restore(snapshot);
        }
        else
        {
            world.Events.Step();
        }
        return world;
    }
}
