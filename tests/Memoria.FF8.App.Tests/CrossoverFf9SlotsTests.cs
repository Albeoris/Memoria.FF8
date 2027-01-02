using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFf9SlotsTests
{
    [Fact]
    public void DealRetainsTheNativeCrisisRollStreamAndConsumesOneReveal()
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii), "Select installed FFVIII resources.");
        using GameAssets game = new(viii!);
        using BattleAssets assets = new(viii!);
        int id = BattleLimitFamilyRules.SourceCharacter(BattleLimitFamily.Slot);
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(game.ReadNewGameCharacterVitals(), assets, id);
        BattleNativeLimitDefinition rules = kit.ReadLimitFamily(BattleLimitFamily.Slot)!;
        NativeBattleRandomState before = NativeBattleRandomState.Initialize(29);
        NativeGlobalRandomState global = new(579);
        BattleNativeSlotsDeal deal = CrossoverGuestSlots.Deal(1, kit, 4, null, before, global, out NativeBattleRandomState after, out NativeGlobalRandomState revealed);
        Assert.Equal(9, deal.Candidates.Length);
        Assert.Equal(global.Draw(out ushort mask), revealed);
        Assert.Equal(mask & 511, deal.RevealMask);
        NativeBattleRandomState random = before;
        foreach (BattleNativeSlotsRoll result in deal.Candidates)
        {
            Assert.Equal(NativeBattleSlotsRules.Roll(rules, kit.Level, 4, random, out NativeBattleRandomState next, weaponId: kit.Weapon), result);
            random = next;
        }
        Assert.Equal(random.Lane, after.Lane);
        Assert.Equal(random.Indexes.ToArray(), after.Indexes.ToArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SlotsAllowsRerollsOrOneNativeDealAndSettlesOnlyAcceptedContacts(bool cards, bool decline)
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVIII and FFIX resources.");
        using GameAssets game = new(viii!);
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        NativeCharacterVitals initial = game.ReadNewGameCharacterVitals();
        byte identity = checked((byte)BattleLimitFamilyRules.SourceCharacter(BattleLimitFamily.Slot));
        int row = initial.FindPhysicalRow(identity);
        initial.Records[row] = initial.Records[row] with { HitPoints = new(1, 1) };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(initial) };
        GameplaySaveProgression progress = document.Progression!;
        NativeGlobalRandomState global = progress.Clocks.GlobalRandom!;
        document = document with
        {
            Limits = document.Limits with { SpecialMagicFlags = 0 },
            Progression = progress with { Rules = progress.Rules with { Preferences = progress.Rules.Preferences with { SelphieCardSlots = cards } } }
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
        Ff9Battle battle = new(resources.LoadBattle(305), session.Progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: visitors);
        IBattleEventHost host = battle;
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 35, ushort.MaxValue);
            host.WriteMember(enemy.Slot, 36, ushort.MaxValue);
        }
        BattleGuestCommand option = Assert.Single(battle.Units[0].Guest!.Spells, command => command.SelectContact != null);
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
        CrossoverFf9Host.SlotChoice choice = Assert.IsType<CrossoverFf9Host.SlotChoice>(battle.Interaction);
        Assert.Same(envelope, visitors.Current);
        BattleNativeSlotsRoll first = choice.Current;
        Assert.False(string.IsNullOrEmpty(choice.Value));
        Tick();
        Assert.Same(first, choice.Current);
        Assert.Empty(battle.Actions);
        Press(Ff9Session.SpecialButton);
        Assert.NotSame(first, choice.Current);
        Assert.Same(envelope, visitors.Current);

        if (cards)
        {
            BattleNativeSlotsDeal deal = Assert.IsType<BattleNativeSlotsDeal>(choice.Deal);
            _ = global.Draw(out ushort mask);
            int reveal = mask & ((1 << deal.Candidates.Length) - 1);
            Assert.Equal(reveal, deal.RevealMask);
            Assert.Equal(2 * deal.CrisisLevel + 1, deal.Candidates.Length);
            for (int i = 1; i < deal.Candidates.Length; i++)
            {
                Press(Ff9Session.SpecialButton);
            }
            Assert.Same(first, choice.Current);
            for (int i = 0; i < deal.Candidates.Length && !choice.AcceptsInput; i++)
            {
                Press(Ff9Session.SpecialButton);
            }
            Press(Ff9Session.ConfirmButton);
            Assert.False(choice.CanCycle);
            Assert.Same(choice, battle.Interaction);
        }
        else
        {
            for (int i = 0; i < 128 && (!choice.AcceptsInput || choice.Current.Repetitions == 1); i++)
            {
                Press(Ff9Session.SpecialButton);
            }
            Assert.True(choice.Current.Repetitions > 1);
        }
        Assert.True(decline || choice.AcceptsInput, choice.Value);
        Press(decline ? Ff9Session.CancelButton : Ff9Session.ConfirmButton);
        Assert.Null(battle.Interaction);
        int expected = decline ? 0 : choice.Current.Repetitions * choice.Selected!.Contacts;
        for (int i = 0; i < 2000 && battle.Actions.Count(action => action.Slot == 0) < expected; i++)
        {
            Tick();
        }
        Assert.Equal(expected, battle.Actions.Count(action => action.Slot == 0));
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
        Assert.Equal(cards ? global.Draw(out _) : global, restored.Progression!.Clocks.GlobalRandom);
        Assert.Equal(initial.Records[row].MagicInventory, restored.RestoreCharacterVitals(game.ReadNewGameCharacterVitals()).Records[row].MagicInventory);
        if (decline)
        {
            Assert.Equal((byte)0, restored.Limits.SpecialMagicFlags);
        }

        void Tick(int button = 0)
        {
            foreach (BattleUnit member in battle.Units.Skip(1))
            {
                host.WriteMember(member.Slot, 40, 0);
            }
            battle.Tick(new FieldInput(button));
        }

        void Press(int button)
        {
            Tick(button);
            Tick();
        }
    }
}
