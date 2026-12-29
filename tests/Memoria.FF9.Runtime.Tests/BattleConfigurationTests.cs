using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleConfigurationTests
{
    internal static void Run(Ff9Resources resources)
    {
        TestClock(resources);
        TestCommandQueue(resources);
        TestCameras(resources);
    }

    private static Ff9Session Start(Ff9Resources resources, bool random = true)
    {
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.Progress.Party.Slots = [0, 1, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.Progress.AddItem(236, 1);
        session.Progress.Random.State = 1;
        session.StartFieldBattle(358, 0, random);
        Ff9Battle battle = session.Battle!;
        foreach (BattleUnit unit in battle.Units)
        {
            unit.Atb = unit.Slot == 0 ? unit.MaxAtb : 0;
        }
        return session;
    }

    private static void TestClock(Ff9Resources resources)
    {
        Ff9Session session = Start(resources);
        Ff9Battle battle = session.Battle!;
        for (int tick = 0; tick < 16 && battle.ReadySlot == null; tick++)
        {
            session.Tick();
        }
        Require(battle.ReadySlot == 0, "the first character can choose an order");
        BattleUnit ally = battle.Units[1];
        ally.Status |= (uint)BattleCondition.Protect;
        ally.StatusTime[23] = 1000;
        int initial = ally.Atb;
        Press(0x10);
        Require(battle.SelectingCommand && battle.SelectedCommand == 14 && ally.Atb > initial, "Wait charges on the main command panel");
        int gauge = ally.Atb;
        int timer = ally.StatusTime[23];
        int frame = battle.Frame;
        Press(Ff9Session.ConfirmButton);
        Require(!battle.SelectingCommand && !battle.ChoosingTarget && ally.Atb == gauge && ally.StatusTime[23] == timer, "the item list holds gauges and status timers");
        Press(Ff9Session.ConfirmButton);
        Require(battle.ChoosingTarget && ally.Atb == gauge && battle.Frame > frame, "Wait preserves the target selection while the battle clock runs");
        session = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        battle = session.Battle!;
        ally = battle.Units[1];
        session.Tick(new FieldInput(0) { BattleMenu = true });
        Require(battle.ChoosingTarget && ally.Atb == gauge && ally.StatusTime[23] == timer, "a restored target selection keeps waiting");
        session.Configuration.Settings = session.Configuration.Settings with { ActiveTime = true };
        session.Tick(new FieldInput(0) { BattleMenu = true });
        Require(battle.ChoosingTarget && ally.Atb > gauge && ally.StatusTime[23] < timer, "Active advances gauges and timers in the restored target group");
        Press(Ff9Session.CancelButton);
        Require(!battle.SelectingCommand && !battle.ChoosingTarget && ally.Atb > gauge, "Active returns to a live item list");
        session.Configuration.Settings = session.Configuration.Settings with { ActiveTime = false };
        gauge = ally.Atb;
        Press(Ff9Session.CancelButton);
        Require(battle.SelectingCommand && ally.Atb > gauge, "leaving the item list resumes Wait");

        void Press(int buttons)
        {
            session.Tick(new FieldInput(buttons) { BattleMenu = true });
            session.Tick(new FieldInput(0) { BattleMenu = true });
        }
    }

    private static void TestCommandQueue(Ff9Resources resources)
    {
        Ff9Session session = Start(resources);
        Ff9Battle battle = session.Battle!;
        BattleUnit first = battle.Units[0];
        battle.Units[1].Atb = battle.Units[1].MaxAtb;
        for (int tick = 0; tick < 16 && battle.ReadySlot == null; tick++)
        {
            session.Tick();
        }
        session.Tick(new FieldInput(Ff9Session.CancelButton));
        session.Tick(new FieldInput(Ff9Session.MenuButton));
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(battle.ReadySlot == 1 && battle.ChoosingTarget, "the second actor can aim while the first prepares Defend");
        for (int tick = 0; tick < 64; tick++)
        {
            session.Tick();
        }
        Require(first.Stance is { Motion: 9, Waiting: true } && battle.CurrentTiming == null && !first.Has(BattleCondition.Defend), "Wait holds the next ordinary order after the stance is ready");
        session.Configuration.Settings = session.Configuration.Settings with { ActiveTime = true };
        session.Tick();
        Require(battle.CurrentTiming?.Kind == BattleActionKind.Defend, "Active releases the queued order");
        session.Configuration.Settings = session.Configuration.Settings with { ActiveTime = false };
        for (int tick = 0; tick < 64 && battle.CurrentTiming != null; tick++)
        {
            session.Tick();
        }
        Require(battle.ChoosingTarget && battle.CurrentTiming == null && first.Has(BattleCondition.Defend), "Wait lets a running command finish");
    }

    private static void TestCameras(Ff9Resources resources)
    {
        Ff9Session session = Start(resources);
        Ff9Battle battle = session.Battle!;
        BattleCommandTiming timing = new(BattleActionKind.EnemyCommand, 4, 0, 1, 0, 1, 2);
        GameplayRandom expected = new() { State = session.Progress.Random.State };
        Require(battle.SelectEnemyCamera(timing, required: false) == (expected.Byte() < 128) && expected.State == session.Progress.Random.State, "dynamic optional cameras consume the shared roll");
        session.Configuration.Settings = session.Configuration.Settings with { FixedCamera = true };
        Require(!battle.SelectEnemyCamera(timing, required: false) && battle.SelectEnemyCamera(timing, required: true) && expected.State == session.Progress.Random.State, "Fixed preserves required shots and consumes no optional camera roll");

        int regular = Ff9BattleEffectNative.CaptureCamera(resources, battle).Count;
        session = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        session.Configuration.Settings = session.Configuration.Settings with { FixedCamera = true, SkipBattleCamera = true };
        Require(session.RandomEncounter && Ff9BattleEffectNative.CaptureCamera(resources, session.Battle!).Count < regular, "Skip shortens the native camera on a restored random encounter");
        Ff9Session scripted = Start(resources, random: false);
        scripted.Configuration.Settings = session.Configuration.Settings;
        Require(Ff9BattleEffectNative.CaptureCamera(resources, scripted.Battle!).Count == regular, "Skip leaves the scripted opening intact");
    }

    private static void Require(bool value, string condition)
    {
        if (!value)
        {
            throw new InvalidOperationException($"Battle configuration failed: {condition}.");
        }
    }
}
