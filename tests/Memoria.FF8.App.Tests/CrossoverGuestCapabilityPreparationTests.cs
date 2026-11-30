using System.Diagnostics;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestCapabilityPreparationTests
{
    [Fact]
    public async Task Interactive_work_preempts_speculation_and_round_retirement_cancels_the_rest()
    {
        string installation = TestResources.GameDirectory;
        CancellationToken stop = TestContext.Current.CancellationToken;
        using CancellationTokenSource round = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using CrossoverGuestCapabilityPreparation work = new(installation);
        TimeSpan limit = TimeSpan.FromSeconds(15);
        TaskCompletionSource running = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource interrupted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string?> background = work.Enqueue("background", round.Token, (_, _, token) =>
        {
            running.TrySetResult();
            token.WaitHandle.WaitOne();
            interrupted.TrySetResult();
            token.ThrowIfCancellationRequested();
            return null;
        });

        await running.Task.WaitAsync(limit, stop);
        Task<string?> selected = work.Enqueue("selected", round.Token, (_, _, _) => "Exact refusal");
        work.Prioritize("selected");
        Assert.Equal("Exact refusal", await selected.WaitAsync(limit, stop));
        await interrupted.Task.WaitAsync(limit, stop);
        Assert.False(background.IsCompleted);

        round.Cancel();
        work.Retire(round.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => background.WaitAsync(limit, stop));
    }

    [Fact]
    public async Task Original_potion_is_admitted_and_consumed_once_with_worker_preparation()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root), "Select the original FFVII installation.");
        string ff8Root = TestResources.GameDirectory;
        using GameAssets game = new(ff8Root);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int itemAbility = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)4) + 20;
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)itemAbility } };
        origin = origin.WithSavedHitPoints(row, 100);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);

        using Ff7Session session = Ff7Session.NewGame(Ff7Installation.Discover(ff7Root!));
        session.SetFullCombatEnabled(true);
        session.Host.StartEncounter(new(0x70001, 0, 7, 0, new FieldBattleCommand(33)), 0);
        Ff7BattleSession battle = Assert.IsType<Ff7BattleSession>(session.Battle);
        CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture(), Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombat = new(0) };
        using CrossoverMixedBattle mixed = new(ff8Root, save, battle);
        mixed.EnableCapabilityPreparation(ff8Root);
        int stock = mixed.Actions.ItemStock(1);
        Assert.True(stock > 0);
        Stopwatch timeout = Stopwatch.StartNew();
        CancellationToken stop = TestContext.Current.CancellationToken;

        while (timeout.Elapsed < TimeSpan.FromSeconds(15))
        {
            battle.Advance(waitForCommand: battle.ReadyPlayer is not null);
            mixed.PrepareCommandCapabilities();
            if (battle.ReadyPlayer == 0 && battle.Commands(0).Any(option => option.Command == Ff7BattleCommand.Item && option.Argument == 1 && (option.ValidTargets & 1) != 0))
            {
                break;
            }
            await Task.Delay(1, stop);
        }
        Assert.True(battle.SubmitGuestItem(0, 0, 1));
        Assert.Equal(stock - 1, mixed.Actions.ItemStock(1));
        timeout.Restart();
        while (timeout.Elapsed < TimeSpan.FromSeconds(15) && battle.LastHit is not { Source: 0, Target: 0, AttackId: 1 } && battle.GuestAbilityFailure is null)
        {
            battle.Advance(waitForCommand: true);
            mixed.PrepareCommandCapabilities();
            await Task.Delay(1, stop);
        }
        Assert.Null(battle.GuestAbilityFailure);
        Ff7BattleHit hit = Assert.IsType<Ff7BattleHit>(battle.LastHit);
        Assert.Equal((0, 0, 1, -200), (hit.Source, hit.Target, (int)hit.AttackId, hit.Damage.Damage));
        Assert.Equal(stock - 1, mixed.Actions.ItemStock(1));
    }
}
