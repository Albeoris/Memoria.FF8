namespace Memoria.FF9.Runtime.Tests;

internal static class BattleTestInput
{
    internal static BattleCommandTiming WaitForCommand(Ff9Battle battle, string reason)
    {
        for (int i = 0; i < 60 && battle.CurrentTiming == null && !battle.Finished && battle.Units.Any(unit => unit.CommandIdle); i++)
        {
            battle.Tick();
        }
        return battle.CurrentTiming ?? throw new InvalidOperationException(reason);
    }
}
