using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class SessionTests
{
    internal static void Run(string? gameRoot)
    {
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
