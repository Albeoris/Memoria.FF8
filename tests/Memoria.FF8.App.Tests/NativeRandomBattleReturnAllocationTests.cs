using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeRandomBattleReturnAllocationTests
{
    [Fact]
    public void RandomVictoryResumesFieldWithBoundedAllocationsAndReportsRegistration()
    {
        string game = TestResources.GameDirectory;
        GameSession session = GameWorld.CreateColdProcess(game);
        session.StartNewGame();
        session.SetFullBattlePlaythrough(true);
        using GameWorld world = new(session, game);
        world.EnsureField();
        session.RequestField(new FieldTransition(797, 0, 0, 0, 0));
        ExpandedBattleInstalledEntry.Prepare(world, session, _ =>
        {
        }, 155, allies: 3, additionalEnemies: 0);
        BattleSession active = ExpandedBattleInstalledEntry.Start(world);
        long fieldFrame = world.Events.Frame;
        ExpandedBattleInstalledEntry.AdmitDebugVictory(world);
        for (int callback = 0; callback < 2400 && !active.CanReturnToField; callback++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(active.CanReturnToField);

        DiagnosticHostPhaseTiming timing = new(false) { CaptureEnabled = true };
        world.HostPhaseTiming = timing;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        world.ApplyBattleInput(new(BattleInputKind.Return));
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        DiagnosticHostFramePhases phases = timing.CompleteInterval();
        TestContext.Current.TestOutputHelper!.WriteLine($"Battle return allocated {allocated} bytes, including {phases.BattleFieldRegistrationBytes} for registration.");
        Assert.Null(world.Battle);
        Assert.False(world.HasPendingBattle);
        Assert.Equal(fieldFrame + 1, world.Events.Frame);
        Assert.True(phases.BattleFieldRegistration > 0);
        Assert.InRange(phases.BattleFieldRegistrationBytes, 1, phases.BattleReturnBytes);
        Assert.InRange(phases.BattleReturnBytes, 1, allocated);
        Assert.True(allocated < 60L * 1024 * 1024, $"Battle return allocated {allocated} bytes.");
        Assert.Null(world.Events.LastFault);
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
        Assert.Null(world.Events.LastFault);
    }
}
