using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class SessionTests
{
    internal static void Run(string? gameRoot)
    {
        TestInventory();
        IReadOnlyDictionary<int, string> messages = FieldMessages.Parse("[STRT=1,1]A[STRT=2,1]B[ENDN][TXID=4][STRT=3,1]C[ENDN]"u8);
        Require(messages.Count == 3 && FieldMessages.PlainText(messages[1]) == "B" && FieldMessages.PlainText(messages[4]) == "C", "sparse message offsets");
        if (gameRoot == null)
        {
            return;
        }

        using Ff9Resources resources = new(gameRoot);
        BattleResources battle = resources.LoadBattle(336);
        Require(battle.Scene.Monsters.Count == 3 && battle.Scene.Monsters[0].MaxHp == 10188 && battle.Messages.ContainsKey(19), "formation, script and message bank use the same scene");
        Ff9Session game = Ff9Session.NewGame(resources);
        AdvanceUntil(game, state => state.Movie is { Playing: true, Frame: > 1 }, 256);
        Ff9Session resumed = Ff9Session.Restore(resources, game.Capture());
        game.Tick();
        resumed.Tick();
        Require(resumed.Capture().AsSpan().SequenceEqual(game.Capture()), "movie and actors continued after restore");
        AdvanceUntil(resumed, state => state.UserControl, 5000);
        Require(resumed.Field.Id == 50 && resumed.Machine.ControlId == 17 && resumed.Progress.Party.Slots.SequenceEqual([0, -1, -1, -1]), "script-controlled field and party");
        var before = resumed.State.Actors[17].Position;
        Ff9Session after = Ff9Session.Restore(resources, resumed.Capture());
        after.Tick(new FieldInput(0, 0, 1));
        Require(after.State.Actors[17].Position.Z > before.Z && after.State.Actors[17].Triangle >= 0, "walk after field restore");
        AdvanceUntil(resumed, state => state.Naming.HasValue, 512);
        Require(resumed.State.Naming == 0, "walk into trigger and confirm dialogue");
        AdvanceUntil(resumed, _ => resumed.Battle != null, 1024);
        Require(resumed.Battle?.Resources.Id == 336, "event selected first encounter");
        int battleFrame = resumed.State.Frame;
        bool rejected = false;
        try
        {
            resumed.Capture();
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        Require(rejected, "no field-only checkpoint inside battle");
        AdvanceUntil(resumed, _ => resumed.Battle == null, 4096);
        Require(resumed.State.Frame == battleFrame && resumed.Progress.BattleResult == 1, "victory resumes the suspended field");
        Ff9Session returned = Ff9Session.Restore(resources, resumed.Capture());
        Require(returned.State.ReturningFromBattle && returned.Machine.Find(0)?.Tag == 10, "battle continuation retained by save");
        AdvanceUntil(returned, state => state.Map == 52, 1500);
        AdvanceUntil(returned, state => state.Map == 100 && state.UserControl, 5500);
        Require(returned.Machine.ControlId == 19 && returned.Progress.ItemCount(262) == 1, "briefing choice, movie, and key item before control");
        Ff9Session streets = Ff9Session.Restore(resources, returned.Capture());
        AdvanceUntil(streets, state => state.Map == 104, 2200);
        AdvanceUntil(streets, state => state.Map == 103, 1000);
        Require(streets.Progress.Cards.SequenceEqual([0, 1, 2]), "ticket booth returns to the square with three individual cards");
        Ff9Session square = Ff9Session.Restore(resources, streets.Capture());
        AdvanceUntil(square, state => state.Map == 116, 5400);
        Require(square.Progress.Cards.SequenceEqual(streets.Progress.Cards), "alley, belfry and ladder keep the ticket booth reward");
        Ff9Session roofs = Ff9Session.Restore(resources, square.Capture());
        AdvanceUntil(roofs, state => state.Map == 61, 3000);
        AdvanceUntil(roofs, _ => roofs.Battle?.Resources.Id == 338, 6000);
        AdvanceUntil(roofs, state => state.Map == 64, 3000);
        Require(roofs.Progress.BattleResult == 1, "roof crossings and stage battle transition to the duel");
        Ff9Session duel = Ff9Session.Restore(resources, roofs.Capture());
        int purse = duel.Progress.Gil;
        AdvanceUntil(duel, state => state.Map == 150, 5000);
        Require(duel.Progress.Gil == purse + 10000, "duel reward from reacting to the displayed button prompts");
    }

    private static void TestInventory()
    {
        DialogState choices = new() { ChoiceCount = 5, ChoiceMask = 0b10101 };
        Require(choices.NextChoice(0, 1) == 2 && choices.NextChoice(0, -1) == 4 && choices.NextChoice(4, 1) == 0, "masked choice indices and wrapping");
        GameProgress progress = new();
        progress.AddItem(6, 105);
        progress.AddItem(262, 1);
        progress.AddItem(518, 2);
        Require(progress.ItemCount(6) == 99 && progress.ItemCount(262) == 1 && progress.ItemCount(518) == 2, "independent item categories");
        progress.RemoveItem(6, 200);
        progress.RemoveItem(262, 1);
        progress.RemoveItem(518, 1);
        Require(progress.ItemCount(6) == 0 && progress.ItemCount(262) == 0 && progress.ItemCount(518) == 2, "field removal excludes cards");
        progress.ChangeGil(10000000);
        Require(progress.Gil == 9999999, "currency limit");
        progress.ChangeGil(-10000000);
        Require(progress.Gil == 0, "insufficient funds");
    }

    private static void AdvanceUntil(Ff9Session game, Func<FieldState, bool> condition, int limit)
    {
        Ff9AutoPlayController controller = new(game);
        for (int i = 0; i < limit; i++)
        {
            if (condition(game.State))
            {
                return;
            }
            game.Tick(controller.NextInput());
        }
        throw new InvalidOperationException($"Expected event did not occur on map {game.State.Map} at frame {game.State.Frame}.");
    }

    private static void Require(bool value, string contract)
    {
        if (!value)
        {
            throw new InvalidOperationException(contract);
        }
    }
}
