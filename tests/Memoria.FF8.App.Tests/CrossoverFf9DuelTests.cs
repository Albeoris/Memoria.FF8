using Memoria.Battle;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFf9DuelTests
{
    [Fact]
    public void EveryInstalledDuelMoveAndFinisherBindsToAHostContact()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(directory), "Select installed FFVIII resources.");
        using GameAssets game = new(directory!);
        using BattleAssets assets = new(directory!);
        byte identity = checked((byte)BattleLimitFamilyRules.SourceCharacter(BattleLimitFamily.Duel));
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(game.ReadNewGameCharacterVitals(), assets, identity);
        BattleNativeLimitDefinition rules = kit.ReadLimitFamily(BattleLimitFamily.Duel)!;
        GameplayTuning tuning = new() { DuelTimerWeapon = kit.Weapon, DuelTimerRawBonus = 3 };
        BattleNativeDuelState state = CrossoverGuestDuel.Start(kit, tuning, 1, BattleTargetRequest.None, out _);
        Assert.Equal(NativeBattleDuelRules.Timer(rules, 1, 3), state.RemainingTimer);
        var choices = Enumerable.Range(0, rules.DuelMoveSets.Length / 4).SelectMany(index => NativeBattleDuelRules.Choices(rules, (byte)index, ushort.MaxValue, assets.NativeActions));
        BattleNativeAction[] actions = choices.Select(choice => CrossoverGuestDuel.Action(assets.NativeActions, choice)).Distinct().ToArray();
        Assert.Contains(actions, action => action.Command == 239);
        foreach (BattleNativeAction action in actions)
        {
            CombatContact? contact = Ff8CombatActions.DescribeContact(action, kit.Attack, kit.HasGunblade, kit.Level, 100, null);
            BattleGuestCommand order = Ff9BattleProfile.BindContact(action.Name!, 0, contact);
            Assert.True(order.UnavailableReason == null, $"{action.Command}/{action.ActionId} {action.Name} {order.UnavailableReason}");
            if (action.AttackType == 7)
            {
                Assert.Equal(new CombatFraction(action.Power, 16), order.Fraction);
            }
        }
    }

    [Fact]
    public void APhysicalFractionKeepsItsDenominatorUntilImpact()
    {
        CombatFraction fraction = new(3, 16);
        CombatContact contact = new(new(CombatOperation.CurrentHpFraction), new(TargetScope.Single, false, false), fraction.Of(100), 0) { Physical = true, Fraction = fraction };
        BattleGuestCommand order = Ff9BattleProfile.BindContact("Duel", 0, contact);
        Assert.Null(order.UnavailableReason);
        Assert.Equal(187, order.Fraction!.Value.Of(999));
        Assert.Throws<InvalidDataException>(() => new CombatFraction(1, 0).Of(20));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void DuelUsesTheOpeningThenNativeButtonsOrAutomaticInputWithoutRestartingTheTimer(bool automatic, bool timeout)
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVIII and FFIX resources.");
        using GameAssets game = new(viii!);
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        NativeCharacterVitals initial = game.ReadNewGameCharacterVitals();
        byte identity = checked((byte)BattleLimitFamilyRules.SourceCharacter(BattleLimitFamily.Duel));
        int row = initial.FindPhysicalRow(identity);
        initial.Records[row] = initial.Records[row] with { HitPoints = new(1, 1) };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(initial) };
        document = document with { Limits = document.Limits with { DuelFlags = 0x3FF, Options = automatic ? (ushort)2 : (ushort)0 } };
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff9Payload = session.Capture(),
            Mappings = [new(SessionGame.Ff9, 0, SessionGame.Ff8, identity, CharacterMappingAssociations.GuestProfile)]
        }, document);
        LaunchOptions options = new() { GameDirectory = viii!, Ff9GameDirectory = ix };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(envelope, options);
        CrossoverFf9Host visitors = CrossoverFf9Host.Attach(session, envelope, options, appearance);
        session.Progress.Party.Slots = [0, 1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(305), session.Progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: visitors);
        IBattleEventHost host = battle;
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 35, ushort.MaxValue);
            host.WriteMember(enemy.Slot, 36, ushort.MaxValue);
        }
        BattleGuestCommand option = Assert.Single(battle.Units[0].Guest!.Spells, command => command.SelectContact != null);
        Assert.Null(option.UnavailableReason);
        for (int i = 0; i < 80; i++)
        {
            host.WriteMember(0, 40, 0);
            Tick();
            host.WriteMember(0, 40, ushort.MaxValue);
            Tick();
            if (battle.ReadySlot == 0 && option.Visible!())
            {
                break;
            }
        }
        Assert.True(option.Visible!());
        CrossoverFf9HostTests.SelectGuestOrder(battle, entry => ReferenceEquals(entry, option));
        for (int i = 0; i < 200 && battle.ActiveSeries == null; i++)
        {
            Tick();
        }
        CrossoverFf9Host.DuelSeries duel = Assert.IsType<CrossoverFf9Host.DuelSeries>(battle.ActiveSeries);
        for (int i = 0; i < 240 && duel.State.WidgetPhase != 4; i++)
        {
            Tick();
        }
        Assert.Single(battle.Actions, action => action.Slot == 0);
        Assert.NotEmpty(duel.Choices);
        Assert.Equal(!automatic, duel.AcceptsInput);
        if (!automatic && !timeout)
        {
            BattleNativeDuelChoice move = duel.Choices.First(choice => !choice.Finisher);
            foreach (ushort buttons in move.Buttons)
            {
                duel.SetButtons(buttons);
                Tick();
                duel.SetButtons(0);
                Tick();
            }
            Assert.False(duel.Warning);
            Assert.Equal(move.MoveSetId, duel.State.MoveSetId);
        }
        short previous = duel.State.RemainingTimer;
        for (int i = 0; i < 1800 && battle.ActiveSeries != null; i++)
        {
            Tick();
            Assert.True(duel.State.RemainingTimer <= previous);
            previous = duel.State.RemainingTimer;
        }
        Assert.Null(battle.ActiveSeries);
        int contacts = battle.Actions.Count(action => action.Slot == 0);
        Assert.True(automatic ? contacts > 1 : contacts == (timeout ? 1 : 2), $"Duel published {contacts} contacts.");

        void Tick()
        {
            foreach (BattleUnit member in battle.Units.Skip(1))
            {
                host.WriteMember(member.Slot, 40, 0);
            }
            battle.Tick();
        }
    }
}
