using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class QuadMistTests
{
    private static QuadMistMatch Deal(GameProgress progress, QuadMistRules rules)
    {
        progress.CardCollection.Wins = 1;
        for (int id = 0; id < 5; id++)
        {
            progress.AddItem(512 + id, 1);
        }
        QuadMistMatch match = QuadMistMatch.Open(progress, rules, 0);
        match.Selection = [3, 0, 4, 2, 1];
        match.Phase = QuadMistPhase.Confirm;
        match.Yes = true;
        match.Handle(Confirm, progress, rules);
        if (match.Phase == QuadMistPhase.Blocks)
        {
            match.Handle(0, progress, rules);
            match = Restore(match, progress, rules);
            AdvanceAnimation(match, progress, rules);
        }
        Require(match.Phase == QuadMistPhase.Coin, "coin follows block setup");
        return match;
    }

    private static QuadMistMatch Restore(QuadMistMatch match, GameProgress progress, QuadMistRules rules)
    {
        QuadMistMatch copy = JsonSerializer.Deserialize<QuadMistMatch>(JsonSerializer.SerializeToUtf8Bytes(match))!;
        copy.Validate(progress, rules);
        return copy;
    }

    private static void CheckReturnedCopies(QuadMistRules rules)
    {
        GameProgress progress = new();
        progress.AddItem(512, 6);
        progress.AddItem(513, 2);
        QuadMistCollection stock = progress.CardCollection;
        stock.Wins = 1;
        QuadMistMatch match = QuadMistMatch.Open(progress, rules, 0);
        for (int i = 0; i < stock.Pieces.Count; i++)
        {
            stock.Pieces[i] = stock.Pieces[i] with { Arrows = (byte)(1 << i) };
        }
        QuadMistPiece[] original = [..stock.Pieces];
        ulong random = stock.Random.State;

        match.Handle(Confirm, progress, rules);
        match.Handle(0x40, progress, rules);
        match.Handle(0x800, progress, rules);
        match.Handle(Cancel, progress, rules);
        match = Restore(match, progress, rules);
        Require(match is { Cursor: 1, Offset: 1 } && match.Selection.Count == 0, "undo leaves the preview on another card and its selected copy");
        match.Handle(Confirm, progress, rules);
        match.Handle(0x10, progress, rules);
        Require(match.Selection.SequenceEqual([7]) && match.Copies(stock).SequenceEqual([1, 2, 3, 4, 5, 0]), "returned copies follow the unselected copies after loading");

        for (int i = 0; i < 4; i++)
        {
            match.Handle(Confirm, progress, rules);
        }
        Require(match.Phase == QuadMistPhase.Confirm, "five cards open hand confirmation");
        match.Handle(Cancel, progress, rules);
        match = Restore(match, progress, rules);
        Require(match.Copies(stock).SequenceEqual([5, 0, 4]), "declining a hand appends its fifth card after the earlier return");

        match.SamplePointer(new(QuadMistPointerAction.Unselect, 1));
        match.Handle(0, progress, rules);
        match = Restore(match, progress, rules);
        Require(match.Copies(stock).SequenceEqual([5, 0, 4, 1]), "removing a card by pointer follows the same copy order");
        match.SamplePointer(new(QuadMistPointerAction.NextCopy));
        match.Handle(0, progress, rules);
        match.SamplePointer(new(QuadMistPointerAction.Confirm));
        match.Handle(0, progress, rules);
        match = Restore(match, progress, rules);
        Require(match.Selection.SequenceEqual([7, 2, 3, 0]) && match.Copies(stock).SequenceEqual([5, 4, 1]), "the returned copy can be picked exactly once");
        Require(original.SequenceEqual(stock.Pieces) && stock.Random.State == random, "selecting copies never reorders or rerolls the owned collection");

        JsonObject saved = JsonSerializer.SerializeToNode(match)!.AsObject();
        Require(saved.Remove("ReturnedCopies"), "copy order is saved with the picker");
        QuadMistMatch legacy = saved.Deserialize<QuadMistMatch>()!;
        legacy.Validate(progress, rules);
        legacy.Handle(Confirm, progress, rules);
        Require(legacy.Selection.SequenceEqual([7, 2, 3, 0, 1]), "older snapshots resume in the original stock order");

        match.Handle(Confirm, progress, rules);
        match.Handle(Confirm, progress, rules);
        match = Restore(match, progress, rules);
        Require(match.Phase == QuadMistPhase.Blocks && match.Selection.SequenceEqual([7, 2, 3, 0, 5]) && match.Pieces[3] == original[0], "the deal keeps the returned card and its arrows");

        saved["ReturnedCopies"] = new JsonArray(7);
        try
        {
            saved.Deserialize<QuadMistMatch>()!.Validate(progress, rules);
            throw new InvalidOperationException("Accepted a Tetra Master copy in both the hand and the return list.");
        }
        catch (InvalidDataException)
        {
        }

        match.Board = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, -1, -1, -1, -1, -1, -1];
        match.BlockOrder = [];
        match.Red[5] = false;
        match.Phase = QuadMistPhase.Battle;
        match.Delay = 0;
        match.Handle(0, progress, rules);
        match.Handle(Confirm, progress, rules);
        match = Restore(match, progress, rules);
        AdvanceAnimation(match, progress, rules);
        Require(stock.Pieces.SequenceEqual([..match.Pieces.Take(6), original[6], original[4], original[1]]), "a victory stores the winning hand and prize ahead of the remaining picker copies");
        Require(progress.Cards.SequenceEqual(stock.Pieces.Select(piece => (int)piece.Id)), "event item IDs follow the saved hand and reserve order");
        match = Restore(match, progress, rules);
        AdvanceAnimation(match, progress, rules);
        match.Handle(Confirm, progress, rules);
        AdvanceAnimation(match, progress, rules);
        match.Yes = true;
        match.Handle(Confirm, progress, rules);
        match.Handle(Confirm, progress, rules);
        Require(match.Selection.SequenceEqual([1]) && stock.Pieces[1] == original[2], "a rematch offers played copies before the remaining stock");
    }

    private static void CheckPresentation(QuadMistRules rules)
    {
        GameProgress progress = new();
        QuadMistMatch match = Deal(progress, rules);
        match.PlayerTurn = false;
        GameplayRandom expected = new();
        progress.CardCollection.Random.State = 0;
        int pause = 15 + expected.Range(16);
        int steps = Math.Max(0, expected.Range(23) - 2);
        match.Handle(Confirm, progress, rules);
        Require(match.ThinkTicks == pause && match.FakeSelections == steps && steps >= 5, "AI rolls a pause then fake selections");
        int cues = 0;
        int elapsed = 0;
        while (match.Phase == QuadMistPhase.Opponent)
        {
            int tick = elapsed - pause;
            int index = tick < 0 ? -1 : tick / 8;
            Require(match.OpponentSelection == index, "AI shows each candidate for four two-tick intervals");
            Require(progress.CardCollection.Random.State == expected.State, "rendering the opponent hand does not reroll the choice");
            match = Restore(match, progress, rules);
            int remaining = match.Delay;
            match.Handle(0, progress, rules, sound =>
            {
                if (sound.Id == 1857 && remaining != 1)
                {
                    cues++;
                }
            });
            elapsed += QuadMistMatch.TicksPerStep;
        }
        Require(elapsed >= pause + steps * 2 && elapsed < pause + steps * 2 + QuadMistMatch.TicksPerStep, "AI think duration");
        Require(cues == (steps + 3) / 4 && match.RedScore == 1, "one cue per fake selection then a single placement");

        GameProgress legacy = new();
        match = Deal(legacy, rules);
        match.PlayerTurn = false;
        match.Phase = QuadMistPhase.Opponent;
        match.Delay = 16;
        ulong state = legacy.CardCollection.Random.State;
        match = Restore(match, legacy, rules);
        match.Handle(0, legacy, rules);
        Require(match.Delay == 15 && legacy.CardCollection.Random.State == state, "older thinking delay resumes without extra random calls");
    }

    private static void CheckDuelRestore(QuadMistRules rules)
    {
        GameProgress progress = new();
        QuadMistMatch match = Deal(progress, rules);
        Array.Fill(match.Board, QuadMistMatch.Empty);
        match.Phase = QuadMistPhase.Place;
        match.Delay = 0;
        match.PlayerTurn = true;
        match.Cursor = 5;
        match.Board[6] = 5;
        match.Pieces[0] = match.Pieces[0] with { Arrows = 4 };
        match.Pieces[5] = match.Pieces[5] with { Arrows = 64 };
        match.Handle(Confirm, progress, rules);
        match = Restore(match, progress, rules);
        Require(match.Defender == 6 && match.AttackRoll == 0 && match.DefenseRoll == 0, "valid reciprocal duel");
        match.AttackRoll = match.DefenseRoll = 1;
        match.DefenseStart = 2;
        Reject("attack roll reaches its upper limit");
        match.AttackStart = 2;
        match.DefenseStart = 1;
        Reject("defense roll reaches its upper limit");
        match.AttackStart = match.DefenseStart = 0;
        match = Restore(match, progress, rules);
        match.Pieces[5] = match.Pieces[5] with { Arrows = 0 };
        Reject("missing counter-arrow");
        match.Pieces[5] = match.Pieces[5] with { Arrows = 64 };
        match.Board[6] = QuadMistMatch.Empty;
        match.Board[7] = 5;
        match.Defender = 7;
        Reject("nonadjacent defender");

        void Reject(string reason)
        {
            try
            {
                match.Validate(progress, rules);
            }
            catch (InvalidDataException)
            {
                return;
            }
            throw new InvalidDataException($"Accepted invalid Tetra Master duel with {reason}.");
        }
    }

    private static void CheckPerfectRestore(QuadMistRules rules)
    {
        foreach (bool win in new[] { false, true })
        {
            GameProgress progress = new();
            QuadMistMatch match = Deal(progress, rules);
            match.Board = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, -1, -1, -1, -1, -1, -1];
            Array.Fill(match.Red, !win);
            match.Phase = QuadMistPhase.Battle;
            match.Delay = 0;
            match.Handle(0, progress, rules);
            match.Handle(Confirm, progress, rules);
            match = Restore(match, progress, rules);
            AdvanceAnimation(match, progress, rules);
            for (int i = 0; i < 5; i++)
            {
                match = Restore(match, progress, rules);
                Require(progress.Cards.Count == (win ? 6 + i : 4 - i), "perfect award advances one card per acknowledgement");
                Require(progress.CardCollection.Pieces.SequenceEqual(win ? match.Pieces.Take(6 + i) : match.Pieces.Skip(i + 1).Take(4 - i)), "each transfer preserves the hand order");
                if (!win)
                {
                    Require(match.LostCard == match.Pieces[i] && !progress.Cards.Contains(match.Pieces[i].Id), "perfect loss removes the correct original slot");
                }
                AdvanceAnimation(match, progress, rules);
                if (i == 4)
                {
                    // Pre-animation saves had already changed the entire inventory.
                    QuadMistMatch old = Restore(match, progress, rules);
                    old.TransferIndex = 0;
                    old = Restore(old, progress, rules);
                    int[] ids = progress.Cards.ToArray();
                    old.Handle(Confirm, progress, rules);
                    AdvanceAnimation(old, progress, rules);
                    Require(old.TransferIndex == 1 && ids.SequenceEqual(progress.Cards), "old perfect transfer is not awarded again");
                }
                match.Handle(Confirm, progress, rules);
                match = Restore(match, progress, rules);
                AdvanceAnimation(match, progress, rules);
            }
            Require(match.Phase == (win ? QuadMistPhase.Rematch : QuadMistPhase.Insufficient), "perfect award reaches rematch or insufficient stock");
        }
    }
}
