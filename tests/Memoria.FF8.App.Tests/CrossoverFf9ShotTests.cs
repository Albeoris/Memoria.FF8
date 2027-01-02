using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFf9ShotTests
{
    [Fact]
    public void RejectedInputWaitsForANewTriggerAndExpiresWithoutAContact()
    {
        int requests = 0;
        CrossoverFf9Host.ShotSeries choice = new("Shot", 80, new("Round", new(2, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0), 0), () => 1, () =>
        {
            requests++;
            return false;
        });
        for (int i = 0; i < 10 && !choice.AcceptsInput; i++)
        {
            Assert.False(choice.Advance(0, 0));
        }
        Assert.True(choice.AcceptsInput);
        Assert.False(choice.Advance(Ff9Session.SpecialButton, Ff9Session.SpecialButton));
        Assert.True(choice.AcceptsInput);
        bool expired = false;
        for (int i = 0; i < 100 && !expired; i++)
        {
            expired = choice.Advance(Ff9Session.SpecialButton, 0);
        }
        Assert.True(expired);
        Assert.Null(choice.Selected);
        Assert.Equal(1, requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void FiringSpendsOneRoundPerAcceptedContactAndOnlyThenTeachesTheAmmunition(int rounds)
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVIII and FFIX resources.");
        using GameAssets game = new(viii!);
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        NativeCharacterVitals initial = game.ReadNewGameCharacterVitals();
        byte identity = checked((byte)BattleLimitFamilyRules.SourceCharacter(BattleLimitFamily.Shot));
        int row = initial.FindPhysicalRow(identity);
        initial.Records[row] = initial.Records[row] with { HitPoints = new(1, 1) };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(initial) };
        GameplaySaveProgression progress = document.Progression!;
        NativeItemStock[] stock = document.Economy.Items.ToArray();
        ushort ammunition = NativeBattleShotWidgetState.Ammunition(0);
        for (ushort round = 0; round < 8; round++)
        {
            Assert.Equal(2, NativeBattleItemStockRules.Add(stock, NativeBattleShotWidgetState.Ammunition(round), 2));
        }
        document = document with
        {
            Economy = document.Economy with { Items = stock },
            Progression = progress with { Collections = progress.Collections with { ShotAvailability = 0 } }
        };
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
        Ff9Battle battle = new(resources.LoadBattle(305), session.Progress, resources.Party, new byte[2048], seed: 26, pattern: 1, retainEffectGraphics: false, guests: visitors);
        IBattleEventHost host = battle;
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 35, ushort.MaxValue);
            host.WriteMember(enemy.Slot, 36, ushort.MaxValue);
        }
        BattleGuestCommand[] optionsByAmmo = battle.Units[0].Guest!.Spells.Where(command => command.SelectContact != null).ToArray();
        Assert.Equal(8, optionsByAmmo.Length);
        Assert.All(optionsByAmmo, entry => Assert.True(entry.UnavailableReason == null, $"{entry.Name}: {entry.UnavailableReason}"));
        BattleGuestCommand option = optionsByAmmo[0];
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
        for (int i = 0; i < 120 && battle.Interaction == null; i++)
        {
            Tick();
        }
        CrossoverFf9Host.ShotSeries choice = Assert.IsType<CrossoverFf9Host.ShotSeries>(battle.Interaction);
        Assert.Same(envelope, visitors.Current);
        for (int shot = 0; shot < rounds; shot++)
        {
            for (int i = 0; i < 150 && !(battle.Interaction == choice && choice.AcceptsInput); i++)
            {
                Tick();
            }
            Assert.Same(choice, battle.Interaction);
            Assert.True(choice.AcceptsInput, choice.Value);
            Tick(Ff9Session.SpecialButton);
            Assert.Null(battle.Interaction);
            Assert.Same(choice, battle.ActiveSeries);
            Tick(Ff9Session.SpecialButton);
            Tick();
            if (rounds == 2 && shot == 0)
            {
                for (int i = 0; i < 150 && !battle.Actions.Any(action => action.Slot == 0); i++)
                {
                    Tick();
                }
                BattleAction first = Assert.Single(battle.Actions, action => action.Slot == 0);
                BattleUnit defeated = Assert.Single(battle.Units, unit => unit.Mask == first.TargetMask);
                host.WriteMember(defeated.Slot, 36, 0);
            }
        }
        if (rounds < 2)
        {
            Tick(Ff9Session.CancelButton);
        }
        for (int i = 0; i < 400 && battle.ActiveSeries != null; i++)
        {
            Tick();
        }
        Assert.Null(battle.ActiveSeries);
        Assert.Equal(rounds, battle.Actions.Count(action => action.Slot == 0));
        Assert.All(battle.Actions.Where(action => action.Slot == 0), action => Assert.True(action.TargetMask >= 16));
        if (rounds == 2)
        {
            Assert.Equal(2, battle.Actions.Where(action => action.Slot == 0).Select(action => action.TargetMask).Distinct().Count());
        }
        Assert.Contains($"({2 - rounds})", option.DisplayName);
        Assert.Same(envelope, visitors.Current);
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 36, 0);
        }
        for (int i = 0; i < 900 && !battle.Finished; i++)
        {
            battle.Tick();
        }
        Assert.True(battle.Finished);
        GameplaySaveComponentDocument restored = CrossoverSaveAdapter.ReadFf8(visitors.Current);
        Assert.Equal(rounds == 0 ? 0 : 1, (int)restored.Progression!.Collections.ShotAvailability!);
        Assert.Equal(2 - rounds, restored.Economy.Items.Where(item => item.ItemId == ammunition).Sum(item => item.Count));
        Assert.Equal(2, document.Economy.Items.Single(item => item.ItemId == ammunition).Count);
        Assert.Equal(initial.Records[row].MagicInventory, restored.RestoreCharacterVitals(game.ReadNewGameCharacterVitals()).Records[row].MagicInventory);

        void Tick(int button = 0)
        {
            foreach (BattleUnit member in battle.Units.Skip(1))
            {
                host.WriteMember(member.Slot, 40, 0);
            }
            battle.Tick(new FieldInput(button));
        }
    }
}
