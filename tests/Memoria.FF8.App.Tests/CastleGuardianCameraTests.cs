using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CastleGuardianCameraTests(ITestOutputHelper output)
{
    private const int Formation = 441;
    private const byte EntrySeed = 9;
    private const byte GuardianCommand = 245;
    private const byte Zantetsuken = 10;
    private const ushort ZantetsukenEffect = 327;
    private const string GuardianActor = "party-3";
    private const int CallbackBudget = 1200;

    [Fact]
    public void Installed_Zantetsuken_completes_through_a_singular_native_camera_frame()
    {
        string directory = TestResources.GameDirectory;
        string path = TestResources.FixturePath("App.Tests.CastleGuardianCameraTests.1");
        using GameAssets game = new(directory);
        GameSession session = new(PlayerStateLoader.Load(path, directory, sharedAssets: game));
        using GameWorld world = new(session, directory, sharedAssets: game);
        world.EnsureField();

        BattleSession battle = world.PrepareBattleEntry(Formation, 0, EntrySeed, session.State.GameplayPreferences.AtbMode).Battle;
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        Assert.Contains(battle.Combatants, actor => actor.Id == "enemy-8" && actor.IsActive);
        List<BattleDiagnosticEffectDispatch> dispatches = [];
        battle.DiagnosticEffectDispatched += dispatch =>
        {
            if (dispatch is { NativeCommand: GuardianCommand, ActionId: Zantetsuken, ExecutedEffect: ZantetsukenEffect })
            {
                dispatches.Add(dispatch);
            }
        };

        long? singularCallback = null;
        long? completionCallback = null;
        long? nextCallback = null;
        for (int callback = 0; callback < CallbackBudget && nextCallback is null; callback++)
        {
            BattleActionPresentation? guardian = battle.ActiveAction;
            int firstEvent = battle.Events.Count;
            battle.Tick();
            if (dispatches.Count == 0 || process.Camera.Projection is not { View: { } view })
            {
                continue;
            }

            bool singular = Determinant(view) == 0;
            if (singular && process.Graphics.OriginalEffect?.RequestedEffect == ZantetsukenEffect)
            {
                singularCallback ??= process.Graphics.Callback;
            }
            if (completionCallback is null &&
                guardian is { ActorId: GuardianActor, NativeQueuedCommand: GuardianCommand, ActionId: Zantetsuken, NativePlayerReaction: BattleNativePlayerReaction.AutomaticGuardian } &&
                battle.Events.Skip(firstEvent).Any(entry => entry.Kind == "ActionComplete" && entry.ActorId == GuardianActor && entry.TargetId == guardian.TargetId))
            {
                completionCallback = process.Graphics.Callback;
            }
            if (completionCallback is long completed && process.Graphics.Callback > completed && !singular)
            {
                nextCallback = process.Graphics.Callback;
            }
        }

        output.WriteLine($"Formation {Formation}, seed {EntrySeed}, singular callback {singularCallback}, completion callback {completionCallback}, next valid callback {nextCallback}.");
        BattleDiagnosticEffectDispatch invocation = Assert.Single(dispatches);
        Assert.Equal(GuardianActor, invocation.ActorId);
        Assert.Equal(ZantetsukenEffect, invocation.RequestedEffect);
        Assert.NotNull(singularCallback);
        Assert.NotNull(completionCallback);
        Assert.True(singularCallback <= completionCallback);
        Assert.NotNull(nextCallback);
    }

    private static long Determinant(NativeBattleActionMatrix view)
    {
        var rotation = view.Rotation;
        return (long)rotation[0] * (rotation[4] * rotation[8] - rotation[5] * rotation[7])
            - (long)rotation[1] * (rotation[3] * rotation[8] - rotation[5] * rotation[6])
            + (long)rotation[2] * (rotation[3] * rotation[7] - rotation[4] * rotation[6]);
    }
}
