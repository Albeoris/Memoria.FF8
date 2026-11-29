using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

internal static class NativeBattleLogicalTestFixture
{
    internal static BattleSession PrepareAction(BattleSession battle)
    {
        Assert.Equal(BattleActionPhase.Windup, battle.ActiveAction?.Phase);
        BattleSession candidate = BattleSession.Restore(battle.Capture());
        PreparingExpandedHostedAction(candidate) = true;
        CommitExpandedAction(candidate, candidate.ActiveAction!);
        return candidate;
    }

    internal static ImmutableArray<BattleSession.ExpandedHostedOperation> ReadPreparedOperations(BattleSession battle)
    {
        return ExpandedOperationCursor(battle).Operations;
    }

    internal static ImmutableArray<ExpandedBattleContact> ResolveGuardianContacts(BattleSession battle)
    {
        var invocation = Assert.Single(ReadPreparedOperations(battle).OfType<BattleSession.ExpandedHostedInvocation>(), invocation => invocation.PendingGuardian);
        return ResolveExpandedGuardianContacts(battle, invocation, 100, []);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "expandedOperationCursor")]
    private static extern ref BattleSession.ExpandedOperationCursor ExpandedOperationCursor(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern ImmutableArray<ExpandedBattleContact> ResolveExpandedGuardianContacts(BattleSession battle, BattleSession.ExpandedHostedInvocation invocation, byte percent, ImmutableArray<BattleDiagnosticNativeContact> proof);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "preparingExpandedHostedAction")]
    private static extern ref bool PreparingExpandedHostedAction(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void CommitExpandedAction(BattleSession battle, BattleActionPresentation action);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    internal static extern void RunNativeAi(BattleSession battle, BattleCombatant actor, int callback);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    internal static extern void DispatchGuardianForceCasts(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    internal static extern void DispatchExpandedGuardianForceCharges(BattleSession battle);
}
