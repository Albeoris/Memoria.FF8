using System.Globalization;
using SkiaSharp;
using System.Runtime.InteropServices;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private TripleTriadCatalog? tripleTriadCatalog;
    private TripleTriadController? tripleTriad;
    private MenuArtworkProvider? tripleTriadArtwork;
    internal Func<int, (CrossoverCardDefinition Definition, Albeoris.Games.FF8.Imaging.PixelImage? Front)?>? ReadCrossoverCardArt { get; set; }
    public TripleTriadController? ActiveTripleTriad => tripleTriad;

    private void ConfigureTripleTriadHost()
    {
        Events.ValidateTripleTriad = request =>
        {
            if (session.CardInventory?.TripleTriadRandomState is null || session.CardInventory.TripleTriadStatistics is null)
            {
                return "CARDGAME requires its saved native RNG DWORD1CFEFB4 and result WORD counters; migrate this standalone explicitly.";
            }
            if (!Enum.IsDefined((TripleTriadTradeRule)request.TradeRule) || request.OpponentOwner == 0xF0)
            {
                return "CARDGAME requires an original trade rule and non-player opponent owner.";
            }
            _ = request.Rules;
            tripleTriadCatalog ??= TripleTriadCatalog.Load(assets.GameDirectory, assets.Resources);
            for (int empty = 1; empty <= request.Width * request.Height - request.BlockedCellCount; empty++)
            {
                if (!TripleTriadNativeAi.SupportsParameters(tripleTriadCatalog.AiParameters, request.Argument4, request.Argument5, empty))
                {
                    return "CARDGAME AI parameters require an unsupported native search profile.";
                }
            }
            return null;
        };
    }

    internal static string TripleTriadIdentity(NativeTripleTriadRequest request)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{request.FieldId}:{request.ProgramHash}:{request.Frame}:{request.ObjectId}:{request.ScriptId}:{request.Operation}:{request.FiberSequence}");
    }

    public TripleTriadController? EnsureTripleTriad()
    {
        NativeTripleTriadRequest? request = Events.PendingTripleTriad;
        if (request is null)
        {
            if (session.State.TripleTriadPlay is not null)
            {
                throw new InvalidDataException("A saved card module has no issuing CARDGAME wait.");
            }
            tripleTriad = null;
            return null;
        }
        if (tripleTriad is not null)
        {
            return tripleTriad;
        }
        tripleTriadCatalog ??= TripleTriadCatalog.Load(assets.GameDirectory, assets.Resources);
        NativeCardInventory cards = session.CardInventory ?? throw new InvalidDataException("CARDGAME has no saved inventory.");
        if (cards.TripleTriadStatistics is null)
        {
            throw new InvalidDataException("CARDGAME has no saved native outcome counters.");
        }
        TripleTriadSettings options = session.GameplayPreferences.TripleTriad with { Width = request.Width, Height = request.Height, HandSize = request.HandSize, BlockedCellCount = request.BlockedCellCount, UseModifiedSamePlus = request.UseModifiedSamePlus };
        uint seed = cards.TripleTriadRandomState ?? throw new InvalidDataException("CARDGAME has no saved RNG.");
        NativeTripleTriadPlayState? play = session.State.TripleTriadPlay;
        bool entering = play is null;
        if (play is null)
        {
            play = new NativeTripleTriadPlayState { Version = 1, BlockedCellCount = options.BlockedCellCount, UseModifiedSamePlus = options.UseModifiedSamePlus, Width = options.Width, Height = options.Height, HandSize = options.HandSize, RequestIdentity = TripleTriadIdentity(request), InitialRandomState = seed, RandomState = seed, DealRandomState = null, OpponentHand = [], SelectedCards = [], RulesAccepted = false, Prompt = TripleTriadPromptState.Create(seed), Match = null, ProtectedCommonCardMaximumId = session.State.GameplayPreferences.Tuning.ProtectedCommonCardMaximumId, TurnClock = request.TurnClock?.Start() };
            session.SetTripleTriadPlay(play);
        }
        play.Validate();
        options = options with { Width = play.Width, Height = play.Height, HandSize = play.HandSize, BlockedCellCount = play.BlockedCellCount, UseModifiedSamePlus = play.UseModifiedSamePlus };
        if (play.BlockedCellCount != request.BlockedCellCount || play.UseModifiedSamePlus != request.UseModifiedSamePlus || play.RequestIdentity != TripleTriadIdentity(request) || play.InitialRandomState != seed || play.TurnClock?.Setup != request.TurnClock)
        {
            throw new InvalidDataException("Saved Triple Triad module disagrees with its original request or saved RNG.");
        }
        IReadOnlyList<TripleTriadCard> definitions = CrossoverCards.MatchDefinitions(tripleTriadCatalog.Cards, cards);
        ValidateTripleTriadDeal(request, cards, play, definitions);
        Dictionary<int, int> collection = Enumerable.Range(0, NativeCardInventory.CardCount).ToDictionary(id => id, id => cards.AvailableCount(id));
        if (cards.CrossoverCards is { } guestCards)
        {
            foreach (var (enemyId, stock) in guestCards)
            {
                collection.Add(new CrossoverCardKey(enemyId).MatchId, stock.Count);
            }
        }
        string CardName(int id) => CrossoverCardKey.TryFromMatchId(id, out CrossoverCardKey key) ? cards.CrossoverCards![key.EnemyId].Definition.Name : tripleTriadCatalog.Name(id);
        TripleTriadController controller = new(definitions, collection, play.OpponentHand, CardName, request.Rules, options: options)
        {
            TurnClock = play.TurnClock,
            RulesClockDescription = request.TurnClock is { } clock ? tripleTriadCatalog.ClockDescription(clock) : null
        };
        if (play.RandomLevelSelection is { } selection)
        {
            controller.RestrictRandomLevelSelection(selection);
        }
        controller.RestoreRedrawsUsed(play.RedrawsUsed);
        if (!request.UseRandomLevelSelection)
        {
            controller.RedrawHand = () =>
            {
                NativeTripleTriadPlayState current = session.State.TripleTriadPlay!;
                TripleTriadPreparedHand hand = TripleTriadPreparation.SelectRandomHand(cards, current.RandomState, options.HandSize);
                session.SetTripleTriadPlay(current with { RandomState = hand.RandomState, RedrawsUsed = current.RedrawsUsed + 1 });
                return hand.Cards;
            };
        }
        controller.ConfigureCardModHints(tripleTriadCatalog.Refinements, GameSession.CanUseCardMod(session.State.CharacterVitals), session.State.GameplayPreferences.CardModOnce, session.State.RefinedCardIds, cards.CrossoverCards);
        controller.CreateMatch = selected =>
        {
            NativeTripleTriadPlayState current = session.State.TripleTriadPlay!;
            TripleTriadPreparedBoard board = TripleTriadPreparation.GenerateElements(request.Rules, current.RandomState, options.Width, options.Height);
            TripleTriadPreparedBlocks blocks = TripleTriadPreparation.GenerateBlockedCells(options.BlockedCellCount, board.RandomState, options.Width, options.Height);
            TripleTriadStartingSide starter = TripleTriadPreparation.TossStartingSide(blocks.RandomState);
            session.SetTripleTriadPlay(current with { RandomState = starter.RandomState });
            return TripleTriadMatch.Create(definitions, selected, current.OpponentHand, request.Rules, 1 - starter.NativeSide, board.Elements, options.Width, options.Height, options.UseModifiedSamePlus, blocks.Cells);
        };
        controller.ChooseOpponentMove = match =>
        {
            NativeTripleTriadPlayState current = session.State.TripleTriadPlay!;
            TripleTriadNativeAiResult choice = TripleTriadNativeAi.ChooseMove(definitions, tripleTriadCatalog.TradePriorities, match, tripleTriadCatalog.AiParameters, request.Argument4, request.Argument5, current.RandomState, current.OpponentHand, key => CrossoverCards.TradePriority(cards.CrossoverCards![key.EnemyId].Definition));
            session.SetTripleTriadPlay(current with { RandomState = choice.RandomState });
            return choice.Move;
        };
        controller.RestartDraw = match =>
        {
            NativeTripleTriadPlayState current = session.State.TripleTriadPlay!;
            TripleTriadPreparedBoard board = TripleTriadPreparation.GenerateElements(request.Rules, current.RandomState, options.Width, options.Height);
            match.RestartSuddenDeath(match.CurrentPlayer, board.Elements);
            controller.TurnClock = current.TurnClock?.Setup.Start();
            session.SetTripleTriadPlay(current with { RandomState = board.RandomState });
        };
        controller.RestoreDeck(play.SelectedCards);
        if (play.Match is not null)
        {
            controller.RestoreMatch(TripleTriadMatch.Restore(definitions, play.Match));
        }
        tripleTriad = controller;
        if (entering)
        {
            session.AcceptOriginalAchievementAction(OriginalAchievementActionKind.CardPlayed, "entry", "cards/" + play.RequestIdentity);
        }
        controller.Changed += CaptureTripleTriad;
        controller.CompletionRequested += BeginTripleTriadSettlement;
        if (!play.RulesAccepted)
        {
            controller.RuleChoiceRequested = choice => AdvanceTripleTriadPrompt(choice);
            controller.BeginRulesPrompt(((TripleTriadTradeRule)request.TradeRule).ToString(), () =>
            {
                SelectTripleTriadRandomHand(controller, cards, request);
                CaptureTripleTriad();
            }, () =>
            {
                NativeCardInventory cancelled = cards.CompleteMatch(-1, session.State.TripleTriadPlay!.RandomState);
                Events.ReturnFromTripleTriad(-1, () => session.CompleteTripleTriad(cancelled));
                tripleTriad = null;
                session.SetEventState(Events.Capture());
            });
        }
        else if (play.SelectedCards.Length == 0)
        {
            SelectTripleTriadRandomHand(controller, cards, request);
        }
        CaptureTripleTriad();
        SetTripleTriadPromptFade(controller, session.State.TripleTriadPlay!.Prompt);
        return controller;
    }

    public bool AdvanceTripleTriadClock(TimeSpan elapsed)
    {
        if (tripleTriad?.AdvanceTurnClock(elapsed) != true || session.State.TripleTriadPlay is not { } play)
        {
            return false;
        }
        if (tripleTriad.TurnClock?.Expired == true || (play.TurnClock is { PlacementRemainingMicroseconds: > 0 } && tripleTriad.TurnClock is { PlacementRemainingMicroseconds: 0 }))
        {
            CaptureTripleTriad();
        }
        else
        {
            session.SetTripleTriadPlay(play with { TurnClock = tripleTriad.TurnClock });
        }
        return true;
    }

    public void AdvanceTripleTriadPrompt(int? choice = null)
    {
        TripleTriadController? controller = EnsureTripleTriad();
        if (controller is not { AwaitingRules: true } || session.State.TripleTriadPlay is not { } play)
        {
            return;
        }
        TripleTriadPromptState prompt = play.Prompt.Advance(choice);
        SetTripleTriadPromptFade(controller, prompt);
        // Accepted is published together with the generated deck by the prompt callback below.
        if (prompt.Phase == TripleTriadPromptPhase.Accepted)
        {
            NativeTripleTriadRequest request = Events.PendingTripleTriad!;
            var (opponent, selection, randomState) = PrepareTripleTriadDecks(request, session.CardInventory!, prompt.RandomState, play.HandSize);
            session.SetTripleTriadPlay(play with { Prompt = prompt, RandomState = randomState, RulesAccepted = true, DealRandomState = prompt.RandomState, OpponentHand = opponent.Cards.ToArray(), RandomLevelSelection = selection });
            if (selection is not null)
            {
                controller.RestrictRandomLevelSelection(selection);
            }
            controller.CompleteRulesPrompt(true);
        }
        else if (prompt.Phase == TripleTriadPromptPhase.Cancelled)
        {
            // The final fade-out callback returns before any deck is generated.
            controller.CompleteRulesPrompt(false);
        }
        else
        {
            session.SetTripleTriadPlay(play with { Prompt = prompt, RandomState = prompt.RandomState });
            // Prompt callbacks change only the card module; retain the suspended field snapshot.
        }
    }

    private static void SetTripleTriadPromptFade(TripleTriadController controller, TripleTriadPromptState prompt)
    {
        controller.PromptFade = prompt.Phase switch
        {
            TripleTriadPromptPhase.FadingIn => 1 - prompt.PhaseCallbacks / 15f,
            TripleTriadPromptPhase.FadingOut => prompt.PhaseCallbacks / 15f,
            _ => 0
        };
    }

    private byte[] RenderTripleTriad(UiTheme? menuTheme)
    {
        UiView view = EnsureTripleTriad()!.BuildView();
        tripleTriadArtwork ??= new MenuArtworkProvider(assets.GameDirectory, resources, readCrossoverCardArt: ReadCrossoverCardArt ?? ReadCrossoverCardWithoutArtwork);
        using SKBitmap bitmap = new(renderWidth, renderHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap, assets.GameDirectory, resources, tripleTriadArtwork))
        {
            view.Resize(renderWidth, renderHeight);
            view.Draw(canvas, menuTheme ?? new UiTheme());
        }
        return PortableRaster.Rgba(bitmap);
    }

    private (CrossoverCardDefinition Definition, Albeoris.Games.FF8.Imaging.PixelImage? Front)? ReadCrossoverCardWithoutArtwork(int id)
    {
        return CrossoverCardKey.TryFromMatchId(id, out CrossoverCardKey key) && session.CardInventory?.CrossoverCards?.GetValueOrDefault(key.EnemyId) is { } stock ? (stock.Definition, null) : null;
    }

    private void ValidateTripleTriadDeal(NativeTripleTriadRequest request, NativeCardInventory cards, NativeTripleTriadPlayState play, IReadOnlyList<TripleTriadCard> definitions)
    {
        if (!play.RulesAccepted)
        {
            return;
        }
        if (play.RedrawsUsed > 0 && (!request.Rules.HasFlag(TripleTriadRules.Random) || request.UseRandomLevelSelection))
        {
            throw new InvalidDataException("Only a Random-rule hand can use redraws.");
        }
        var (expectedOpponent, expectedSelection, dealRandomState) = PrepareTripleTriadDecks(request, cards, play.DealRandomState!.Value, play.HandSize);
        if (!play.OpponentHand.SequenceEqual(expectedOpponent.Cards) || expectedSelection != play.RandomLevelSelection)
        {
            throw new InvalidDataException("Saved Triple Triad opponent hand disagrees with its native deal.");
        }
        uint initialBoardSeed = dealRandomState;
        TripleTriadPreparedHand? expectedPlayer = null;
        if (request.Rules.HasFlag(TripleTriadRules.Random) && !request.UseRandomLevelSelection && play.SelectedCards.Length != 0)
        {
            expectedPlayer = TripleTriadPreparation.SelectRandomHand(cards, expectedOpponent.RandomState, play.HandSize);
            initialBoardSeed = expectedPlayer.RandomState;
        }
        TripleTriadPreparedBoard expectedBoard = TripleTriadPreparation.GenerateElements(request.Rules, initialBoardSeed, play.Width, play.Height);
        TripleTriadPreparedBlocks expectedBlocks = TripleTriadPreparation.GenerateBlockedCells(play.BlockedCellCount, expectedBoard.RandomState, play.Width, play.Height);
        TripleTriadStartingSide expectedStarter = TripleTriadPreparation.TossStartingSide(expectedBlocks.RandomState);
        uint redrawSeed = expectedStarter.RandomState;
        for (int redraw = 0; redraw < play.RedrawsUsed; redraw++)
        {
            expectedPlayer = TripleTriadPreparation.SelectRandomHand(cards, redrawSeed, play.HandSize);
            redrawSeed = expectedPlayer.RandomState;
        }
        if (expectedPlayer is not null)
        {
            if (play.SelectedCards.Length != play.HandSize || !play.SelectedCards.SequenceEqual(expectedPlayer.Cards))
            {
                throw new InvalidDataException("Saved Random hand disagrees with its native selection.");
            }
        }
        if (play.Match is { } savedMatch)
        {
            _ = TripleTriadMatch.Restore(definitions, savedMatch);
            int[] originalCards = play.SelectedCards.Concat(play.OpponentHand).ToArray();
            if (!savedMatch.BlockedCells.SequenceEqual(expectedBlocks.Cells) || savedMatch.UseModifiedSamePlus != request.UseModifiedSamePlus || savedMatch.Rules != request.Rules || Enumerable.Range(0, 2 * play.HandSize).Any(index => savedMatch.InitialHands[savedMatch.InstanceOrder[index] / play.HandSize][savedMatch.InstanceOrder[index] % play.HandSize] != originalCards[index]))
            {
                throw new InvalidDataException("Saved Triple Triad rules or card instances disagree with their native request and selected decks.");
            }
            if (savedMatch.Round == 0)
            {
                if (!savedMatch.BoardElements.SequenceEqual(expectedBoard.Elements) || savedMatch.StartingPlayer != 1 - expectedStarter.NativeSide)
                {
                    throw new InvalidDataException("Saved Triple Triad initial board or starter disagrees with its native random draws.");
                }
            }
        }
        else if (play.RandomState != dealRandomState)
        {
            throw new InvalidDataException("An unfinished manual selection has consumed unexpected native random draws.");
        }
    }

    private static (TripleTriadOpponentHand Opponent, TripleTriadRandomLevelSelection? Selection, uint RandomState) PrepareTripleTriadDecks(NativeTripleTriadRequest request, NativeCardInventory cards, uint seed, int handSize)
    {
        byte rareOwner = request.UseRandomLevelSelection ? (byte)0 : request.OpponentOwner;
        TripleTriadOpponentHand opponent = TripleTriadOpponentGenerator.Generate(cards, rareOwner, request.RareChance, request.CommonLevelMask, seed, handSize);
        if (!request.UseRandomLevelSelection)
        {
            return (opponent, null, opponent.RandomState);
        }
        var (selection, randomState) = TripleTriadRandomLevelSelection.Roll(cards, request.CommonLevelMask, opponent.RandomState, handSize);
        return (opponent, selection, randomState);
    }

    private void CaptureTripleTriad()
    {
        if (tripleTriad is null || session.State.TripleTriadPlay is not { } play)
        {
            return;
        }
        NativeTripleTriadPlayState candidate = play with { SelectedCards = tripleTriad.Deck.ToArray(), Match = tripleTriad.Match?.CaptureSnapshot(), TurnClock = tripleTriad.TurnClock };
        if (candidate.RewardParticipants is null && candidate.TurnClock is not { PlacementRemainingMicroseconds: > 0 } && tripleTriad.Match is { Outcome: not TripleTriadOutcome.InProgress, CanRestartSuddenDeath: false } completed)
        {
            TripleTriadPreparedRewardPool pool = TripleTriadPreparation.GenerateRewardPool(completed.CaptureSnapshot(), candidate.RandomState);
            candidate = candidate with { RewardParticipants = pool.Participants.ToArray(), RewardRandomState = candidate.RandomState, RandomState = pool.RandomState };
        }
        session.SetTripleTriadPlay(candidate);
        session.SetEventState(Events.Capture());
    }

    private void BeginTripleTriadSettlement()
    {
        TripleTriadMatch match = tripleTriad?.Match ?? throw new InvalidOperationException("No card match is ready for settlement.");
        NativeTripleTriadRequest request = Events.PendingTripleTriad!;
        if (match.Outcome == TripleTriadOutcome.InProgress || match.CanRestartSuddenDeath)
        {
            throw new InvalidOperationException("Finish all required rounds before trading cards.");
        }
        TripleTriadTradeRule rule = (TripleTriadTradeRule)request.TradeRule;
        CaptureTripleTriad();
        NativeTripleTriadPlayState play = session.State.TripleTriadPlay!;
        IReadOnlyList<bool> participants = play.RewardParticipants!;
        int? protection = play.ProtectedCommonCardMaximumId;
        int losingSide = match.Outcome == TripleTriadOutcome.PlayerWin ? 1 : 0;
        int[] eligibleSlots = Enumerable.Range(0, match.HandSize).Where(slot => participants[losingSide * match.HandSize + slot]).ToArray();
        int difference = TripleTriadTrade.DifferenceForWinner(match.PlayerScore, match.HandSize, match.Outcome);
        IReadOnlyList<int> losingHand = losingSide == 1 ? play.OpponentHand : play.SelectedCards;
        bool originalAllOrder = protection is not null && match.Outcome == TripleTriadOutcome.OpponentWin && (rule == TripleTriadTradeRule.All
            || rule == TripleTriadTradeRule.Diff && match.HandSize == 5 && difference >= 5);
        IEnumerable<int> orderedSlots = rule == TripleTriadTradeRule.Direct ? [] : originalAllOrder ? eligibleSlots : eligibleSlots.OrderByDescending(slot => CrossoverCardKey.TryFromMatchId(losingHand[slot], out CrossoverCardKey key) ? CrossoverCards.TradePriority(session.CardInventory!.CrossoverCards![key.EnemyId].Definition) : tripleTriadCatalog!.TradePriority(losingHand[slot])).ThenBy(slot => slot);
        if (match.Outcome == TripleTriadOutcome.OpponentWin && rule != TripleTriadTradeRule.Direct)
        {
            orderedSlots = TripleTriadTrade.FilterPlayerLosses(session.CardInventory!, play.SelectedCards, orderedSlots, protection);
        }
        int[] available = orderedSlots.ToArray();
        int count = rule switch
        {
            TripleTriadTradeRule.One => Math.Min(1, available.Length),
            TripleTriadTradeRule.Diff => Math.Min(available.Length, difference),
            TripleTriadTradeRule.All => available.Length,
            _ => 0
        };
        if (match.Outcome == TripleTriadOutcome.Draw)
        {
            count = 0;
        }
        bool chooseCards = match.Outcome == TripleTriadOutcome.PlayerWin && count > 0 && count < eligibleSlots.Length && rule is TripleTriadTradeRule.One or TripleTriadTradeRule.Diff;
        int[] slots = chooseCards ? [] : available.Take(count).ToArray();
        IReadOnlyList<int> owners = match.OriginalInstanceFinalOwners;
        if (rule == TripleTriadTradeRule.Direct && protection is not null)
        {
            owners = TripleTriadTrade.ProtectDirectOwners(session.CardInventory!, play.SelectedCards, play.OpponentHand, owners, participants, protection);
        }
        tripleTriad!.BeginTradeSettlement(play.SelectedCards, play.OpponentHand, owners, rule, count, chooseCards, slots, CompleteTripleTriad, participants);
    }

    private void CompleteTripleTriad(int[] selectedSlots)
    {
        NativeTripleTriadRequest request = Events.PendingTripleTriad!;
        NativeTripleTriadPlayState play = session.State.TripleTriadPlay!;
        TripleTriadMatch match = tripleTriad!.Match!;
        TripleTriadTradeResult settlement = TripleTriadTrade.Settle(session.CardInventory!, play.SelectedCards, play.OpponentHand, match.OriginalInstanceFinalOwners, (TripleTriadTradeRule)request.TradeRule, request.OpponentOwner, play.RewardParticipants!, selectedSlots, play.ProtectedCommonCardMaximumId, match.ForfeitingPlayer);
        int result = match.Outcome == TripleTriadOutcome.PlayerWin ? 0 : match.Outcome == TripleTriadOutcome.OpponentWin ? 1 : 2;
        NativeCardInventory next = settlement.Inventory.CompleteMatch(result, play.RandomState);
        bool rareCardLost = settlement.LostCardIds.Any(id => id is >= NativeCardInventory.CommonCardCount and < NativeCardInventory.CardCount);
        bool cardsClubMaster = request.OpponentOwner == 0xCA && settlement.TookOpponentInstance;
        void ReturnToField()
        {
            tripleTriad.FinishSession();
            Events.ReturnFromTripleTriad(result, () => session.CompleteTripleTriad(next, rareCardLost, cardsClubMaster));
            tripleTriad = null;
            session.SetEventState(Events.Capture());
        }
        // The prison opponents charge 200 gil (owner 40), 500 gil (41) and 300 gil (42).
        // Their field scripts collect the fee and grant the corresponding item or Battle Meter reward.
        // Allow only one match per CARDGAME request: an in-module replay would bypass that settlement
        // and the next entry's payment check. Return to the field before another paid match can start.
        if (request.FieldId == 965 && request.OpponentOwner is 40 or 41 or 42)
        {
            ReturnToField();
            return;
        }
        tripleTriad.BeginReplayPrompt(() => RestartTripleTriad(next, rareCardLost, cardsClubMaster), ReturnToField, next.TotalAvailableCount >= match.HandSize);
    }

    private void RestartTripleTriad(NativeCardInventory inventory, bool rareCardLost = false, bool cardsClubMaster = false)
    {
        NativeTripleTriadRequest request = Events.PendingTripleTriad!;
        TripleTriadSettings options = tripleTriad!.Options;
        uint seed = inventory.TripleTriadRandomState!.Value;
        var (opponent, selection, randomState) = PrepareTripleTriadDecks(request, inventory, seed, options.HandSize);
        NativeTripleTriadPlayState play = new()
        {
            Version = 1,
            BlockedCellCount = options.BlockedCellCount,
            UseModifiedSamePlus = options.UseModifiedSamePlus,
            Width = options.Width,
            Height = options.Height,
            HandSize = options.HandSize,
            ProtectedCommonCardMaximumId = session.State.GameplayPreferences.Tuning.ProtectedCommonCardMaximumId,
            TurnClock = request.TurnClock?.Start(),
            RequestIdentity = TripleTriadIdentity(request),
            InitialRandomState = seed,
            RandomState = randomState,
            DealRandomState = seed,
            OpponentHand = opponent.Cards.ToArray(),
            RandomLevelSelection = selection,
            SelectedCards = [],
            RulesAccepted = true,
            IsReplay = true,
            Prompt = new TripleTriadPromptState(TripleTriadPromptPhase.Accepted, 0, seed),
            Match = null
        };
        session.CompleteTripleTriad(inventory, rareCardLost, cardsClubMaster);
        session.SetTripleTriadPlay(play);
        tripleTriad = null;
        EnsureTripleTriad();
    }

    private void SelectTripleTriadRandomHand(TripleTriadController controller, NativeCardInventory cards, NativeTripleTriadRequest request)
    {
        if (!request.Rules.HasFlag(TripleTriadRules.Random) || request.UseRandomLevelSelection)
        {
            return;
        }
        TripleTriadPreparedHand random = TripleTriadPreparation.SelectRandomHand(cards, session.State.TripleTriadPlay!.RandomState, controller.Options.HandSize);
        session.SetTripleTriadPlay(session.State.TripleTriadPlay! with { RandomState = random.RandomState });
        controller.DealHand(random.Cards);
    }

    private PlayerActionResult ApplyTripleTriad(PlayerAction action)
    {
        TripleTriadController? controller = EnsureTripleTriad();
        if (controller is null)
        {
            return new PlayerActionResult(false, NextTrigger, 0, "No CARDGAME is active.");
        }
        if (action.Frames < 1)
        {
            return new PlayerActionResult(false, NextTrigger, 0, "Card module input requires a positive callback count.");
        }
        switch (action.Kind)
        {
            case PlayerActionKind.TriadSelectCard:
                controller.ChooseCard(action.Value);
                break;
            case PlayerActionKind.TriadPlaceCard:
                if (controller.Match is null || (uint)action.Value >= controller.Match.HandSize || action.Quantity is not int cell || (uint)cell >= controller.Match.Board.Count || controller.Match.Hands[0][action.Value] is null)
                {
                    return new PlayerActionResult(false, NextTrigger, 0, "Card placement requires a valid hand slot and Quantity=board cell.");
                }
                controller.Play(action.Value, cell);
                break;
            case PlayerActionKind.TriadAutoMove:
                if (controller.Match?.CurrentPlayer == 1)
                {
                    controller.AdvanceOpponent();
                }
                else if (controller.Match?.Outcome == TripleTriadOutcome.InProgress)
                {
                    TripleTriadMove move = controller.Match.ChooseMove();
                    controller.Play(move.HandIndex, move.CellIndex);
                }
                break;
            case PlayerActionKind.TriadTradeCard:
                controller.SelectTradeCard(action.Value);
                break;
            case PlayerActionKind.Confirm:
                controller.Navigate(UiKey.Confirm);
                break;
            case PlayerActionKind.Cancel when controller.AwaitingRules || controller.AwaitingReplay:
                controller.Navigate(UiKey.Cancel);
                break;
            case PlayerActionKind.Wait when controller.AwaitingRules:
                for (int callback = 0; callback < action.Frames && Events.PendingTripleTriad is not null && controller.AwaitingRules; callback++)
                {
                    AdvanceTripleTriadPrompt();
                }
                break;
            case PlayerActionKind.Wait when controller.TurnClock is { Expired: false }:
                TimeSpan frame = TimeSpan.FromSeconds(1d / 60);
                for (int callback = 0; callback < action.Frames; callback++)
                {
                    if (!AdvanceTripleTriadClock(frame))
                    {
                        break;
                    }
                }
                break;
            default:
                return new PlayerActionResult(false, NextTrigger, 0, "Unsupported card-module input.");
        }
        return new PlayerActionResult(true, NextTrigger, 0);
    }
}
