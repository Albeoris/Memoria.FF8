using System.Reflection;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

internal static class BattleReturnContinuation
{
    public static GameState CaptureHost(GameSession source)
    {
        return source.PrepareSnapshot() with { Battle = null, NativeBattleMemory = source.State.NativeBattleMemory };
    }

    public static void Attach(GameWorld host, GameSession session, BattleSession continuation)
    {
        // The exploration owners belong to the host checkpoint. The live combat
        // allocation stays in the private continuation and never enters a player save.
        Assert.Null(host.Battle);
        Assert.NotNull(session.State.PendingBattleEncounter);
        long callbacks = continuation.NativeHostCallbacks ?? throw new InvalidDataException("A hosted battle continuation requires its callback count.");
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(GameWorld).GetField("battle", instance)!.SetValue(host, continuation);
        typeof(GameWorld).GetField("synchronizedNativeBattleCallbacks", instance)!.SetValue(host, callbacks);
        session.SetLiveBattle(continuation);
    }
}
