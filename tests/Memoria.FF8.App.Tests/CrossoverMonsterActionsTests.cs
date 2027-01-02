using System.Reflection;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverMonsterActionsTests
{
    [Theory]
    [InlineData(29)]
    [InlineData(7)]
    public void Monster_command_publishes_once_at_native_contact_and_survives_escape(int command)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using GameAssets game = new(ff8!);
        using BattleAssets battleAssets = new(ff8!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        const short guardHound = 17;
        const short soldier = 16;
        Ff7EnemyCollectibleCard card = new("Guard Hound", 2, 4, 5, 2, 3, "none", new("ff7", 0, 1, 1));
        Ff7EnemyExtensionCatalog catalog = new([new(1, "test.monster-actions", [
            new() { EnemyId = guardHound, Ff8AbilityPoints = 4, Card = card, Devour = new(20, 30, 15, 15, 15), Removal = new("ordinary") },
            new() { EnemyId = soldier, Card = card with { Name = "MP" }, Devour = new(20, 30, 9, 9, 9), Removal = new("protected") }
        ])]);
        original.SetFullCombatEnabled(true);
        original.ConfigureEnemyExtensions(catalog, enabled: true);
        original.Host.StartEncounter(new(original.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(303)), 0);
        Ff7SessionSave initial = original.Capture();
        Ff7BattleSnapshot opening = initial.Battle!;
        opening = opening with { Actors = opening.Actors.Select(actor => actor.Identity == guardHound ? actor with { Actor = actor.Actor with { HitPoints = 1 } } : actor).ToArray() };
        using Ff7Session session = Ff7Session.Restore(installation, initial with { Battle = opening });
        Ff7BattleSession host = session.Battle!;

        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        NativeCharacterVitals origin = installed.DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int selection = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)command) + 20;
        Assert.True(selection >= 20);
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)selection } };
        GameplaySaveComponentDocument baseline = GameplaySaveSessionLoaderTests.Document(game, world: false);
        GameplaySaveComponentDocument document = baseline with { Characters = GameplaySaveCharacters.Capture(origin) };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture(), Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombat = new(0) };
        using CrossoverMixedBattle mixed = new(ff8!, source, host);
        BindGeometry(mixed);
        for (int tick = 0; tick < 1000 && host.ReadyPlayer != 0; tick++)
        {
            host.Advance();
        }
        Assert.Equal(0, host.ReadyPlayer);
        int donor = Assert.Single(host.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity == guardHound).Actor.Slot;
        ushort ability = CrossoverGuestAbilityCatalog.Key((byte)command, battleAssets.ReadNativeCommand((byte)command).ActionId);
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), option => option.Command == Ff7BattleCommand.Magic && option.Argument == ability);
        Assert.Null(option.UnsupportedReason);
        Assert.Equal((ushort)(1 << donor), option.ValidTargets);
        Assert.True(host.SubmitGuestMagic(0, donor, ability));
        for (int tick = 0; tick < 1000 && mixed.Actions.Invocation is null; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.NotNull(mixed.Actions.Invocation);
        Assert.Empty(host.GuestMonsterDefeats);
        Assert.Equal(1u, host.GuestAbilityTarget(donor).Actor.HitPoints);
        for (int tick = 0; tick < 2000 && !mixed.Actions.ContactPublished; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.NotNull(mixed.Actions.Invocation);
        Assert.True(mixed.Actions.TryForkActiveMonsterPresentation(out string? forkFailure), forkFailure);
        Assert.Single(host.GuestMonsterDefeats);
        for (int tick = 0; tick < 2000 && mixed.Actions.Invocation is not null; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.Null(mixed.Actions.Invocation);
        Ff7GuestMonsterDefeat defeat = Assert.Single(host.GuestMonsterDefeats);
        Assert.Equal(guardHound, defeat.EnemyId);
        Assert.Equal(command == 29 ? card : null, defeat.Card);
        Assert.Equal(command == 7 ? (byte)15 : (byte?)null, defeat.DevourEffect);
        Assert.Equal(0u, host.GuestAbilityTarget(donor).Actor.HitPoints);

        CombinedSessionSave checkpoint = source with { Ff7 = session.Capture(), MixedBattlePayload = mixed.Capture() };
        using (Ff7Session victory = Ff7Session.Restore(installation, checkpoint.Ff7! with { Battle = checkpoint.Ff7!.Battle! with { Outcome = Ff7BattleOutcome.Victory } }))
        {
            Ff7BattleReward preview = victory.Battle!.PreviewVictory();
            Assert.Equal(0u, preview.Experience);
            Assert.True(preview.AbilityPoints > 0);
            Assert.Equal(4u, preview.Ff8AbilityPoints);
            Assert.Equal(command == 29 ? new[] { guardHound } : [], preview.CapturedCardEnemyIds ?? []);
        }
        using Ff7Session copy = Ff7Session.Restore(installation, checkpoint.Ff7!);
        Ff7BattleSession fork = copy.Battle!;
        using CrossoverMixedBattle resumed = new(ff8!, checkpoint, fork);
        BindGeometry(resumed);
        Assert.Equal(defeat, Assert.Single(fork.GuestMonsterDefeats));
        for (int tick = 0; tick < 6000 && !fork.ResultReady; tick++)
        {
            copy.AdvanceTick(advanceClock: false, escapeBattleHeld: true);
        }
        Assert.Equal(Ff7BattleOutcome.Escaped, fork.Outcome);
        Assert.True(fork.ResultReady);
        CrossoverBattleVitalsSettlementResult settled = resumed.Settle(checkpoint with { Ff7 = copy.Capture() }, installation);
        GameplaySaveComponentDocument resulting = CrossoverSaveAdapter.ReadFf8(settled.Save);
        Assert.Equal(command == 29 ? 1 : -1, resulting.Progression!.Collections.Cards!.CrossoverCardCount(new(guardHound)));
        Assert.Equal(origin.Records[row].HitPointBonus + (command == 7 ? 10 : 0), resulting.Characters.Records[row].HitPointBonus);
        Assert.Equal(original.Progress.Inventory, settled.Save.Ff7!.Progress.Inventory);
        Assert.Same(settled.Save, CrossoverBattleVitalsSettlement.PrepareResult(settled.Save, installation, game).Save);

        void BindGeometry(CrossoverMixedBattle battle)
        {
            Ff7BattleRenderer renderer = new(archive, battle.Host.Formation.LocationId);
            MethodInfo readVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
            battle.BindForeignGeometry(slot => renderer.CaptureActorGeometry((Ff7BattleActorVisual)readVisual.Invoke(null, [battle.Host, battle.Host.Actors.Single(actor => actor.Actor.Slot == slot)])!));
        }
    }

    [Fact]
    public void Native_chance_boundaries_keep_roll_and_quantity_semantics()
    {
        int draws = 0;
        byte Roll()
        {
            draws++;
            return 255;
        }
        Assert.False(NativeBattleMonsterActionRules.RollCard(100, 100, 1, Roll));
        Assert.True(NativeBattleMonsterActionRules.RollCard(1, 256, 1, Roll));
        Assert.False(NativeBattleMonsterActionRules.RollDevour(101, 100, Roll));
        Assert.Equal(2, draws);
        Assert.False(NativeBattleMonsterActionRules.RollDevour(100, 100, Roll));
        Assert.Equal(3, draws);
    }

    [Fact]
    public void Captures_reserve_the_last_copy_before_victory_drops_are_projected()
    {
        Ff7EnemyCollectibleCard definition = new("Guard Hound", 2, 4, 5, 2, 3, "none", new("ff7", 0, 1, 1));
        Ff7MonsterCardReward additional = new(17, definition);
        Ff7GuestMonsterDefeat capture = new(303, 4, 0, 17, definition, null);
        Ff7GuestMonsterDefeat[] previous = Enumerable.Repeat(capture, CrossoverCardKey.MaximumCopies - 1).ToArray();
        NativeCardInventory empty = NativeCardInventory.CreateNewGame();
        NativeCardInventory initial = CrossoverGuestMonsterSettlement.ReceiveCards(empty, previous, null, out _);
        NativeCardInventory next = CrossoverGuestMonsterSettlement.ReceiveCards(initial, [capture], [additional], out Ff7MonsterCardReward[] received);
        Assert.Equal(CrossoverCardKey.MaximumCopies - 1, initial.CrossoverCardCount(new(17)));
        Assert.Equal(CrossoverCardKey.MaximumCopies, next.CrossoverCardCount(new(17)));
        Assert.Equal(additional, Assert.Single(received));
        Assert.Same(next, CrossoverGuestMonsterSettlement.ReceiveCards(next, [], [additional], out received));
        Assert.Empty(received);
    }

    [Theory]
    [InlineData(255, false, false, true)]
    [InlineData(0, false, false, false)]
    [InlineData(255, true, false, false)]
    [InlineData(255, false, true, false)]
    public void Protected_collectible_rolls_once_for_a_rewarding_native_defeat(byte rate, bool withdrew, bool suppressRewards, bool awarded)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        const short vlakorados = 197;
        var formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        SceneFormation formation = formations.Single(scene => scene.FormationId == 192);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        Ff7EnemyCollectibleCard card = new("Vlakorados", 4, 7, 4, 6, 2, "thunder", new("ff7", 78, 5, 1)) { DefeatRate = rate };
        Ff7EnemyExtensionCatalog catalog = new([new(1, "test.death-immune-card", [new() { EnemyId = vlakorados, Card = card, Removal = new("protected") }])]);
        Ff7BattleGuestVitalsBinding guest = new(Guid.NewGuid(), new string('A', 64), 0, original.Progress.Party[0], 0, 0, 500, 500, 7, 10, 10, 10);
        Ff7BattleSession host = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, requestFlags: suppressRewards ? (ushort)0x80 : (ushort)0, enemyExtensions: catalog, openingGuests: [new(guest)]);
        Ff7BattleActorState enemy = Assert.Single(host.Actors, actor => actor.Actor.Slot >= 4);
        Assert.False(host.CanForceRemoveGuestMonster(enemy.Actor.Slot));
        Ff7BattleSnapshot live = host.Capture();
        Ff7BattleRng rolls = new(kernel[2].Data.Span, live.Random);
        Ff7BattleRngState chance = rolls.Capture();
        while (rolls.NextByte() == 0)
        {
            chance = rolls.Capture();
        }
        Ff7BattleSnapshot terminal = live with
        {
            Actors = live.Actors.Select(actor => actor.Actor.Slot < 4 ? actor : actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | 1 } }).ToArray(),
            Outcome = Ff7BattleOutcome.Victory,
            Random = chance,
            WithdrawnMask = withdrew ? (ushort)(1 << enemy.Actor.Slot) : null
        };
        Ff7BattleSession result = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, requestFlags: terminal.RequestFlags, snapshot: terminal);
        Ff7BattleReward first = result.PreviewVictory();
        Assert.Equal(awarded ? new[] { new Ff7MonsterCardReward(vlakorados, card) } : [], first.DroppedMonsterCards ?? []);
        Assert.Equal(first.DroppedMonsterCards ?? [], result.PreviewVictory().DroppedMonsterCards ?? []);
        Ff7BattleRngState afterPreview = result.Capture().Random;
        Assert.Equal(chance.Indices, afterPreview.Indices);
        Assert.Equal(chance with { Indices = afterPreview.Indices }, afterPreview);
    }
}
