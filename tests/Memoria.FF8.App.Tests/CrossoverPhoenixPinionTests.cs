using System.Reflection;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverPhoenixPinionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pinion_uses_the_source_item_and_persists_the_later_automatic_Phoenix(bool acquiredGuardian)
    {
        const ushort pinion = 31;
        const byte originalFlags = 0x10;
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using GameAssets game = new(ff8!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        Ff7Progress party = initial.Progress with { Party = [0, 1, 255] };
        using Ff7Session session = StartBattle(party);
        Ff7BattleSession host = session.Battle!;
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int selection = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)4) + 20;
        Assert.True(selection >= 20);
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)selection } };
        origin.GuardianForces[0] = origin.GuardianForces[0] with { Flags = acquiredGuardian ? (byte)1 : (byte)0 };
        GameplaySaveComponentDocument baseline = GameplaySaveSessionLoaderTests.Document(game, world: false);
        NativeItemStock[] stock = baseline.Economy!.Items.ToArray();
        Assert.Equal(2, NativeBattleItemStockRules.Add(stock, pinion, 2));
        GameplaySaveComponentDocument document = baseline with
        {
            Characters = GameplaySaveCharacters.Capture(origin),
            Economy = baseline.Economy with { Items = stock },
            Progression = baseline.Progression! with
            {
                Story = baseline.Progression.Story with { BattleFlags = new(originalFlags, null, null, null) }
            }
        };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture(), Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombat = new(0) };
        using CrossoverMixedBattle mixed = new(ff8!, source, host);
        BindGeometry(mixed);
        Ff7BattleActorState resident = KnockOut(host, 1);
        for (int tick = 0; tick < 1000 && host.ReadyPlayer != 0; tick++)
        {
            host.Advance();
        }
        Assert.Equal(0, host.ReadyPlayer);
        Ff7BattleActorState enemy = host.Actors.First(actor => actor.Actor.Slot >= 4);
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), option => option.Command == Ff7BattleCommand.Item && option.Argument == pinion);
        Assert.Equal(2, mixed.Actions.ItemStock(pinion));
        Assert.False(host.SubmitGuestItem(0, 0, pinion));
        Assert.Empty(mixed.Actions.Capture().Items!.Ledger);
        if (acquiredGuardian)
        {
            Assert.Null(option.UnsupportedReason);
            Assert.True(host.SubmitGuestItem(0, enemy.Actor.Slot, pinion));
            bool flame = false;
            bool revival = false;
            for (int tick = 0; tick < 6000 && (!revival || host.Action is not null); tick++)
            {
                host.Advance(waitForCommand: true);
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                flame |= mixed.Actions.ActiveAbility?.Presentation.Action is { MagicId: 140, PresentationInvocation.Command: 244 };
                revival |= host.Action?.Command.GuestAbility == 0xF5FF;
            }
            Assert.True(flame);
            Assert.True(revival);
            Assert.True(host.Actors.Single(actor => actor.Actor.Slot == enemy.Actor.Slot).Actor.HitPoints < enemy.Actor.HitPoints);
            Assert.Equal(resident.Actor.MaxHitPoints / 8, host.Actors.Single(actor => actor.Actor.Slot == 1).Actor.HitPoints);
            Assert.False(Assert.Single(mixed.Actions.Capture().Items!.Ledger).Refunded);
        }
        else
        {
            Assert.Contains("acquired Guardian Force", option.UnsupportedReason);
            Assert.False(host.SubmitGuestItem(0, enemy.Actor.Slot, pinion));
            Assert.Empty(mixed.Actions.Capture().Items!.Ledger);
        }
        Assert.Equal(acquiredGuardian ? 1 : 2, mixed.Actions.ItemStock(pinion));
        for (int tick = 0; tick < 6000 && !host.ResultReady; tick++)
        {
            session.AdvanceTick(advanceClock: false, escapeBattleHeld: true);
        }
        Assert.True(host.ResultReady);
        CrossoverBattleVitalsSettlementResult result = mixed.Settle(source with { Ff7 = session.Capture() }, installation);
        GameplaySaveComponentDocument settled = CrossoverSaveAdapter.ReadFf8(result.Save);
        Assert.Equal((byte)(originalFlags | (acquiredGuardian ? 4 : 0)), settled.Progression!.Story.BattleFlags!.Value);
        Assert.Equal(acquiredGuardian ? 1 : 2, settled.Economy!.Items.Single(item => item.ItemId == pinion).Count);

        using Ff7Session later = StartBattle(initial.Progress with { Party = [0, 255, 255] });
        using CrossoverMixedBattle next = new(ff8!, source with { Ff7 = later.Capture(), Ff8Payload = result.Save.Ff8Payload }, later.Battle!);
        KnockOut(next.Host, 0);
        Ff7BattleGuestSupportSelection? automatic = next.Actions.SelectAutomaticSupport(next.Host, Ff7BattleGuestSupportStage.Defeat, gilgameshUsed: false, summonOccupied: false, () => 0);
        Assert.Equal(acquiredGuardian ? (ushort)0xF501 : null, automatic?.Ability);

        Ff7Session StartBattle(Ff7Progress progress)
        {
            Ff7Session opened = Ff7Session.Restore(installation, initial with { Progress = progress });
            opened.SetFullCombatEnabled(true);
            opened.Host.StartEncounter(new(opened.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(303)), 0);
            return opened;
        }

        void BindGeometry(CrossoverMixedBattle battle)
        {
            Ff7BattleRenderer renderer = new(archive, battle.Host.Formation.LocationId);
            MethodInfo readVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
            battle.BindForeignGeometry(slot => renderer.CaptureActorGeometry((Ff7BattleActorVisual)readVisual.Invoke(null, [battle.Host, battle.Host.Actors.Single(actor => actor.Actor.Slot == slot)])!));
        }
    }

    private static Ff7BattleActorState KnockOut(Ff7BattleSession host, int slot)
    {
        Ff7BattleSnapshot state = host.Capture();
        Ff7BattleActorState target = state.Actors.Single(actor => actor.Actor.Slot == slot);
        int row = Array.IndexOf(state.Actors, target);
        state.Actors[row] = target with
        {
            Actor = target.Actor with { HitPoints = 0, Statuses = Ff7NativeBattleActionResolver.Death },
            AwaitingTurn = false,
            Timers = Ff7NativeBattleStatusClock.Apply(target.Timers, target.Actor.Statuses, Ff7NativeBattleActionResolver.Death)
        };
        typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, state);
        return target;
    }
}
