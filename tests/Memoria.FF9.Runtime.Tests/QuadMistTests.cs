using System.Buffers.Binary;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class QuadMistTests
{
    private const int Confirm = Ff9Session.ConfirmButton;
    private const int Cancel = Ff9Session.CancelButton;

    public static void Run(string? gameRoot)
    {
        QuadMistDecks decks = new(new byte[500], new byte[1024], new byte[512]);
        QuadMistRules rules = new(decks, [100, 0, 0, 0, 0, 0, 0, 0, 0], Enumerable.Range(1, 15).ToArray(), [100], [42], [99]);
        CheckDuels(rules);
        CheckCollection(rules);
        CheckReturnedCopies(rules);
        CheckPrizes(rules);
        CheckAudio(rules);
        CheckPresentation(rules);
        CheckDuelRestore(rules);
        CheckPerfectRestore(rules);
        if (gameRoot == null)
        {
            return;
        }
        using Ff9Resources resources = new(gameRoot);
        CheckInstalled(resources);
        CheckAudioResources(resources);
        CheckSession(resources);
        CheckTournament(resources);
    }

    private static void CheckDuels(QuadMistRules rules)
    {
        QuadMistPiece defender = new(0, 20, 0, 44, 37, 0);
        QuadMistPiece attacker = new(0, 13, 0, 49, 8, 0);
        Require(attacker.Duel(defender) == (13, 44), "physical defense");
        Require((attacker with { Type = 1 }).Duel(defender) == (13, 37), "magical defense");
        Require((attacker with { Type = 2 }).Duel(defender) == (13, 37), "flexible defense");
        Require((attacker with { Type = 3 }).Duel(defender) == (49, 20), "assault extrema");

        GameProgress progress = new();
        QuadMistMatch match = Board();
        match.Pieces[0] = attacker with { Attack = 255, Arrows = 5 };
        match.Pieces[5] = defender with { Physical = 1, Arrows = 65 };
        match.Board[6] = 5;
        match.Board[2] = 6;
        match.Board[1] = 7;
        match.Handle(Confirm, progress, rules);
        Require(match.BlueScore == 4 && match.Combo == 1 << 2 && !match.Red[7], "direct capture and one-hop combo");
        Require(match.DisplayRed(6) && match.DisplayRed(2) && match.DisplayRed(1), "duel starts with the defending colors");
        Require(match.CardPoints(true) == 255 && match.CardPoints(false) == 1, "duel starts with card values");
        while (match.DuelTick < 78)
        {
            match.Handle(0, progress, rules);
        }
        Require(match.CardPoints(true) < 255 && match.CardPoints(true) > match.AttackRoll, "attack counter interpolates to the result");
        while (match.DuelTick < 129)
        {
            match.Handle(0, progress, rules);
        }
        Require(!match.DisplayRed(6) && match.DisplayRed(2) && match.DisplayRed(1), "duel flips before combo and direct captures");
        Require(match.CardPoints(true) == match.AttackRoll && match.CardPoints(false) == match.DefenseRoll, "final card values match the recorded rolls");
        match.Handle(Confirm, progress, rules);
        Require(match.Phase == QuadMistPhase.Opponent, "turn passes after all duels");

        match = Board();
        match.Pieces[0] = attacker with { Attack = 0, Arrows = 21 };
        match.Pieces[5] = defender with { Physical = 0, Arrows = 64 };
        match.Board[6] = 5;
        match.Board[9] = 1;
        match.Board[1] = 6;
        match.Handle(Confirm, progress, rules);
        Require(match.AttackRoll == 0 && match.DefenseRoll == 0 && match.Red[0] && match.Red[1] && match.Red[6], "ties favor defense and cancel direct captures");

        match = Board();
        match.Pieces[0] = attacker with { Attack = 255, Arrows = 5 };
        match.Pieces[5] = defender with { Physical = 0, Arrows = 64 };
        match.Pieces[6] = defender with { Physical = 0, Arrows = 16 };
        match.Board[6] = 5;
        match.Board[1] = 6;
        match.Handle(Confirm, progress, rules);
        Require(match.Phase == QuadMistPhase.Target && match.Cursor == 5, "duel cursor stays on placed card");
        AdvanceAnimation(match, progress, rules);
        match.Handle(0x10, progress, rules);
        match.Handle(0x10, progress, rules);
        Require(match.Cursor == 1, "target cursor stops at top edge");
        match.Handle(0x20, progress, rules);
        ulong before = progress.CardCollection.Random.State;
        match.Handle(Confirm, progress, rules);
        Require(match.Cursor == 2 && match.Phase == QuadMistPhase.Target && progress.CardCollection.Random.State == before, "invalid target does not resolve a duel");
        match.Handle(0x40, progress, rules);
        match.Handle(Confirm, progress, rules);
        Require(match.Defender == 6 && !match.Red[5] && match.Red[6], "selected target resolved first");
        match.Handle(Confirm, progress, rules);
        Require(match.Phase == QuadMistPhase.Battle && match.Defender == 1 && !match.Red[6], "remaining mutual arrow resolves after victory");
    }

    private static void AdvanceAnimation(QuadMistMatch match, GameProgress progress, QuadMistRules rules)
    {
        QuadMistPhase phase = match.Phase;
        while (match.Phase == phase && match.Delay != 0)
        {
            match.Handle(0, progress, rules);
        }
    }

    private static QuadMistMatch Board()
    {
        return new QuadMistMatch
        {
            Board = Enumerable.Repeat(QuadMistMatch.Empty, 16).ToArray(),
            Red = [false, false, false, false, false, true, true, true, true, true],
            Pieces = new QuadMistPiece[10],
            Phase = QuadMistPhase.Place,
            PlayerTurn = true,
            Cursor = 5
        };
    }

    private static void CheckCollection(QuadMistRules rules)
    {
        GameProgress progress = new();
        progress.AddItem(512, 5);
        progress.CardCollection.Wins = 1;
        QuadMistMatch match = QuadMistMatch.Open(progress, rules, 0);
        match.Handle(0x800, progress, rules);
        match.Handle(Confirm, progress, rules);
        Require(match.Selection.SequenceEqual([1]) && match.Copies(progress.CardCollection).Length == 4, "choose second copy");
        match.Handle(Cancel, progress, rules);
        match.Handle(0x400, progress, rules);
        match.Handle(Confirm, progress, rules);
        Require(match.Selection.SequenceEqual([1]), "wrap left to the copy just returned to the end of the list");
        match.Handle(Cancel, progress, rules);
        match.Handle(Cancel, progress, rules);
        match.Handle(0x10, progress, rules);
        Require(!match.Handle(Confirm, progress, rules) && progress.Cards.Count == 5, "decline challenge");
        match = QuadMistMatch.Open(progress, rules, 42);
        match.Handle(Cancel, progress, rules);
        Require(match.Phase == QuadMistPhase.Select, "tournament is mandatory");
        GameProgress novice = new();
        novice.AddItem(521, 2);
        _ = QuadMistMatch.Open(novice, rules, 1);
        Require(novice.Cards.Count == 10 && novice.Cards.Take(2).SequenceEqual([9, 9]), "starter cards supplement existing stock");
    }

    private static void CheckPrizes(QuadMistRules rules)
    {
        GameProgress progress = new();
        progress.AddItem(512, 100);
        QuadMistMatch match = QuadMistMatch.Open(progress, rules, 0);
        for (int i = 0; i < 100 && match.Phase != QuadMistPhase.Coin; i++)
        {
            match.Handle(match.NextButton(progress), progress, rules);
        }
        Require(match.Phase == QuadMistPhase.Coin, "first hand confirmed");
        match.Board = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, -1, -1, -1, -1, -1, -1];
        match.Pieces[0] = match.Pieces[0] with { Type = 2 };
        int promoted = match.Selection[0];
        match.Phase = QuadMistPhase.Battle;
        match.Handle(Confirm, progress, rules);
        Require(match.Result == QuadMistResult.Draw && progress.CardCollection.Draws == 1, "draw statistics");
        match.Handle(Confirm, progress, rules);
        Require(match.Phase == QuadMistPhase.Rematch && progress.Cards.Count == 100, "draw has no prize");
        Require(progress.CardCollection.Pieces[promoted].Type == 2, "draw retains the duel promotion");
        match.Phase = QuadMistPhase.Battle;
        Array.Clear(match.Red);
        match.Handle(Confirm, progress, rules);
        match.Handle(Confirm, progress, rules);
        Require(match.Phase == QuadMistPhase.ReturnHands && progress.Cards.Count == 100, "hands return before any prize changes owner");
        AdvanceAnimation(match, progress, rules);
        Require(progress.CardCollection.Pieces[0] == match.Pieces[0], "perfect does not improve the winning hand");
        for (int i = 0; i < 5; i++)
        {
            Require(match.TransferIndex == i && match.Transferred.Length == i + 1 && progress.Cards.Count == 101 + i, "each perfect prize is transferred once");
            AdvanceAnimation(match, progress, rules);
            match.Handle(Confirm, progress, rules);
            Require(match.Phase == QuadMistPhase.ReturnPrize, "each prize travels to the winner");
            AdvanceAnimation(match, progress, rules);
        }
        for (int i = 0; i < 30 && match.Discarding; i++)
        {
            match.Handle(match.NextButton(progress), progress, rules);
        }
        Require(match.Phase == QuadMistPhase.Rematch && progress.Cards.Count == 100 && progress.CardCollection.Pieces.Count == 100, "discard to collection limit");

        GameProgress loser = new();
        loser.AddItem(512, 5);
        QuadMistMatch loss = QuadMistMatch.Open(loser, rules, 0);
        for (int i = 0; i < 50 && loss.Phase != QuadMistPhase.Coin; i++)
        {
            loss.Handle(loss.NextButton(loser), loser, rules);
        }
        Require(loss.Phase == QuadMistPhase.Coin, "second hand confirmed");
        loss.Board = (int[])match.Board.Clone();
        loss.Red[1] = true;
        loss.Red[3] = true;
        loss.Phase = QuadMistPhase.Battle;
        loss.Handle(Confirm, loser, rules);
        loss.Handle(Confirm, loser, rules);
        AdvanceAnimation(loss, loser, rules);
        Require(loss.Transferred.SequenceEqual([1]) && loser.Cards.Count == 4 && loss.LostCard.HasValue, "opponent takes first eligible prize");
        AdvanceAnimation(loss, loser, rules);
        loss.Handle(Confirm, loser, rules);
        AdvanceAnimation(loss, loser, rules);
        Require(loss.Phase == QuadMistPhase.Insufficient && !loss.Handle(Confirm, loser, rules), "insufficient stock ends challenge");
    }

    private static void CheckInstalled(Ff9Resources resources)
    {
        QuadMistRules rules = resources.CardRules;
        Require(rules.Category(0) == 0 && rules.Category(99) == 6 && rules.TournamentStages.SequenceEqual([124, 125, 126, 127]), "installed card categories and tournament");
        Require(rules.ArrowWeights.Sum() == 100 && rules.CardThresholds.Count == 15 && rules.WisdomThresholds.Count == 4, "installed probabilities");
        Require(resources.CardNames.Count >= 100 && resources.InterfaceText.ContainsKey("QuadMistTournamentDraw"), "installed card names and prompts");
        for (int stage = 0; stage < rules.Decks.Stages.Count; stage++)
        {
            GameProgress progress = new();
            progress.CardCollection.Random.State = (ulong)stage;
            QuadMistMatch match = QuadMistMatch.Open(progress, rules, stage);
            int steps = 0;
            while (match.Handle(match.NextButton(progress), progress, rules))
            {
                Require(++steps < 4096, "opponent progression");
                if (match.Delay <= 1)
                {
                    match.Validate(progress, rules);
                }
            }
            QuadMistCollection stock = progress.CardCollection;
            Require(stock.Wins + stock.Losses + stock.Draws >= 1 && stock.Result == match.Result, "tally per opponent");
            Require(progress.Cards.SequenceEqual(stock.Pieces.Select(piece => (int)piece.Id)), "inventory follows transfers");
            if (rules.TournamentStages.Contains(stage))
            {
                Require(stock.Result != QuadMistResult.Draw, "tournament draw starts a rematch");
            }
        }
    }

    private static void CheckSession(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.AddItem(516, 5);
        game = Ff9Session.Restore(resources, game.Capture());
        Require(game.Progress.CardCollection.Pieces.Count == 0, "load preserves unrolled stock");
        Host host = new(game);
        EventMachine machine = Machine(host, [0xae, 1, 125, 124, 0, 127, 0xaf]);
        machine.Tick();
        Require(game.State.QuadMist?.Stage == 124 && game.Progress.Cards.Count == 5, "expression stage and event stop");
        QuadMistMatch match = game.State.QuadMist!;
        match.Selection.Add(99);
        try
        {
            Ff9Session.Restore(resources, game.Capture());
            throw new InvalidOperationException("Bad Tetra Master stock index accepted.");
        }
        catch (InvalidDataException)
        {
            match.Selection.Clear();
        }
        int frame = game.State.Frame;
        Ff9AutoPlayController auto = new(game);
        HashSet<QuadMistPhase> restored = [];
        for (int tick = 0; tick < 4096 && game.State.QuadMist is { } cards; tick++)
        {
            if (restored.Add(cards.Phase))
            {
                byte[] snapshot = game.Capture();
                ulong random = game.Progress.CardCollection.Random.State;
                game = Ff9Session.Restore(resources, snapshot);
                Require(random == game.Progress.CardCollection.Random.State && game.State.QuadMist?.Phase == cards.Phase, "restore exact card phase and random stream");
                auto = new Ff9AutoPlayController(game);
                host.Session = game;
            }
            game.Tick(auto.NextInput());
        }
        Require(game.State.QuadMist == null && game.State.Frame == frame && restored.Contains(QuadMistPhase.Place), "auto input suspends field until match end");
        Require(host.ReadSystem(18) == (int)game.Progress.CardCollection.Result && host.ReadSystem(19) == game.Progress.Cards.Count, "event result and collection count");
        machine.Tick();
        Require(host.ReadSystem(19) == 0 && game.Progress.CardCollection.Pieces.Count == 0, "clear all cards resumes after match");
    }

    private static void CheckTournament(Ff9Resources resources)
    {
        byte[] field = resources.ReadEvent("field", 1903);
        int start = 128 + BinaryPrimitives.ReadUInt16LittleEndian(field.AsSpan(128 + 8 * 15));
        ReadOnlySpan<byte> commands = field.AsSpan(start + 0x19D, 51);
        Require(commands[0] == 0xae && commands[4] == 0xc7 && commands[^7] == 0x7a, "installed stadium event boundary");
        Ff9Session game = Ff9Session.NewGame(resources);
        Host host = new(game);
        EventMachine eventMachine = Machine(host, commands);
        FieldMusicState fieldMusic = new(new FieldTrack(12, 72, -1), null);
        game.Progress.Music = fieldMusic;
        List<FieldSound> sounds = [];
        game.Sound += sounds.Add;
        eventMachine.Tick();
        Require(game.State.QuadMist?.Stage == 124 && host.Result == null && sounds.All(cue => cue.Parameter != 24), "stadium script waits for player");
        Require(game.Progress.Music is { Current.Id: 66, Suspended: { Id: 12, Held: true } }, "Tetra Master suspends field music");
        game = Ff9Session.Restore(resources, game.Capture());
        game.Sound += sounds.Add;
        host.Session = game;
        Ff9AutoPlayController auto = new(game);
        for (int tick = 0; game.State.QuadMist != null && tick < 4096; tick++)
        {
            game.Tick(auto.NextInput());
        }
        Require(game.State.QuadMist == null && host.Result == null && sounds.All(cue => cue.Parameter != 24), "stadium challenge ends before the script resumes");
        Require(sounds.Count(cue => cue.Command == 0 && cue.Id == 66) == 1 && sounds.Count(cue => cue.Command == 0x0100 && cue.Id == 66) == 1 && game.Progress.Music == fieldMusic, "one song across restore and rematches, then resume the field");
        Require(sounds.Any(cue => cue == new FieldSound(0xd000, 1857, 0, 128, 127)) && sounds.Any(cue => cue.Id is 2331 or 2332 or 1852), "card placement and final score reach field audio");
        eventMachine.Tick();
        Require(sounds[^1].Parameter == 24 && host.Result == (int)game.Progress.CardCollection.Result, "stadium resumes with sound command and reads outcome");
    }

    private static EventMachine Machine(Host host, ReadOnlySpan<byte> commands)
    {
        byte[] source = new byte[143 + commands.Length];
        "EV"u8.CopyTo(source);
        source[2] = 2;
        source[3] = 1;
        source[128] = 8;
        source[130] = checked((byte)(commands.Length + 7));
        source[132] = 8;
        source[137] = 1;
        source[140] = 4;
        commands.CopyTo(source.AsSpan(142));
        source[^1] = 4;
        return new EventMachine(EventProgram.Parse(source), host, new byte[2048]);
    }

    private sealed class Host(IEventHost session) : IEventHost
    {
        public IEventHost Session { get; set; } = session;
        public EventResult Execute(EventObject actor, int opcode, EventArguments args) => Session.Execute(actor, opcode, args);
        public int Evaluate(EventObject actor, int operation, int[] operands) => Session.Evaluate(actor, operation, operands);
        public int? Result { get; private set; }

        public int ReadSystem(int index)
        {
            int value = Session.ReadSystem(index);
            if (index == 18)
            {
                Result = value;
            }
            return value;
        }

        public int ReadObject(int id, int property) => Session.ReadObject(id, property);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Tetra Master check failed: " + message);
        }
    }
}
