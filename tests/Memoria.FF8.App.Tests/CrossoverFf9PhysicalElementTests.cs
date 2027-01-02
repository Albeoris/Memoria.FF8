using System.Runtime.CompilerServices;
using Memoria.Battle;
using Memoria.FF8.Runtime;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFf9PhysicalElementTests
{
    [Theory]
    [InlineData(0, 100)]
    [InlineData(25, 75)]
    [InlineData(50, 50)]
    [InlineData(100, 0)]
    public void PhysicalShareMatchesSourceImmunity(byte percent, int damage)
    {
        Assert.Equal(damage, CombatAffinities.MixPhysicalDamage(100, 0, percent));
        Assert.Equal(NativeBattleDamage.Element(100, 1, 900, true, percent), damage);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void FfixContactsPreserveTheNeutralPartOfGuestPhysicalHits(bool weapon, bool refresh)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX rules.");
        using Ff9Resources resources = new(path!);
        BattleResources encounter = resources.LoadBattle(305);
        BattleElementDefense immune = new(1, 0, 0, 0);
        BattleElementDefense absorb = new(0, 1, 0, 0);
        int projected = 0;
        int neutral = Strike(100, new(0, 0, 0, 0));
        Assert.True(neutral > 0);
        Assert.Equal(neutral, Strike(0, immune));
        Assert.Equal(neutral - neutral / 2, Strike(50, immune));
        Assert.Equal(0, Strike(100, immune));
        int recovery = Strike(100, absorb);
        Assert.True(recovery < 0);
        Assert.Equal(neutral + (recovery - neutral) / 4, Strike(25, absorb));

        int Strike(byte share, BattleElementDefense resistance)
        {
            BattleNativeAction action = new(2, 1, 1, 1)
            {
                MagicId = 1, AttackType = 1, Power = 36, HitCount = 1, TargetFlags = 0x50, AttackFlags = 0, DamagePresentation = 0, Element = 1, ElementPercent = share,
                StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
            };
            // A weapon-based command can stay in the menu while a junction changes.
            BattleNativeAction selected = refresh ? action with { Command = EngineGuardianAbilities.SightUnseeingCommand } : action;
            BattleNativeAction initial = refresh ? action with { ElementPercent = 100, Element = 2 } : action;
            CombatContact contact = Assert.IsType<CombatContact>(Ff8CombatActions.DescribeContact(selected, initial, false, 15, 0, null));
            Assert.Equal(initial.ElementPercent, contact.ElementPercent);
            BattleGuestCommand order = Ff9BattleProfile.BindContact("Strike", 0, contact) with { UseWeapon = weapon, ChangesStats = refresh };
            GameProgress progress = new();
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [0, -1, -1, -1];
            Ff9Battle battle = new(encounter, progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: new Visitor(order, share));
            IBattleEventHost host = battle;
            foreach (BattleUnit unit in battle.Units)
            {
                host.WriteMember(unit.Slot, 40, unit.Slot == 0 ? ushort.MaxValue : 0);
            }
            BattleUnit target = battle.Units.First(unit => !unit.IsPlayer);
            target.MaxHp = 9999;
            target.Hp = 5000;
            target.Defense = 7;
            target.Elements = resistance;
            while (battle.Frame < 20 && battle.ReadySlot == null)
            {
                battle.Tick();
            }
            if (weapon)
            {
                int forecast = ExpectedDamage(battle, battle.Units[0], target, null, -1);
                if (resistance.Immune != 0)
                {
                    Assert.Equal(projected - projected * share / 100, forecast);
                }
                else if (resistance.Absorb == 0)
                {
                    Assert.True(forecast > 0);
                    projected = forecast;
                }
            }
            CrossoverFf9HostTests.SelectGuestOrder(battle, command => command == order);
            while (battle.Frame < 120 && battle.Actions.Count == 0)
            {
                battle.Tick();
            }
            BattleAction result = Assert.Single(battle.Actions);
            Assert.Equal(0, result.Slot);
            Assert.Equal(1 << target.Slot, result.TargetMask);
            Assert.Equal(result.Damage, 5000 - target.Hp);
            return result.Damage;
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern int ExpectedDamage(Ff9Battle battle, BattleUnit actor, BattleUnit target, BattleAttack? ability, int abilityId);

    private sealed class Visitor(BattleGuestCommand command, byte share) : IBattleGuestProvider
    {
        public string Name(int storySlot) => "Visitor";
        public PartyMember? FieldMember(int storySlot) => null;
        public void SetFieldVitals(int storySlot, int hp, int mp, int status) => throw new NotSupportedException();
        public IReadOnlyDictionary<int, BattleMemberReward> Settle(IReadOnlyList<BattleGuestResult> results, bool victory) => throw new NotSupportedException();
        public BattleGuest Enter(PartyMember story)
        {
            PartyMember stats = new() { Hp = 300, MaxHp = 340, Level = 15, Attack = 35, Strength = 23, Magic = 50, Spirit = 20, Dexterity = 32, Mp = 21, MaxMp = 24 };
            BattleGuest current = new("Visitor", stats, [command]) { WeaponElements = 1, WeaponElementPercent = share, Accuracy = 255 };
            return command.ChangesStats ? current with { WeaponElements = 2, WeaponElementPercent = 100, Reproject = () => current } : current;
        }
    }
}
