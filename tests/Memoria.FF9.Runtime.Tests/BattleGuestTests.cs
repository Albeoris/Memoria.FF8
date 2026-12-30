using System.Text.Json;
using Memoria.Battle;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleGuestTests
{
    public static void Run(string? root)
    {
        PartyMember story = new() { Slot = 3, CharacterId = 8, SerialId = 4, Equipment = [1, 2, 3, 4, 5], Row = 1, Level = 9, Hp = 20 };
        PartyMember visitor = new Provider().Enter(story)!.Enter(story);
        Require(visitor is { Slot: 3, CharacterId: 8, SerialId: 4, Row: 1, Level: 15, Hp: 300 }, "script identity and guest stats");
        visitor.Hp = 10;
        visitor.Equipment[0] = 10;
        Require(story.Hp == 20 && story.Equipment[0] == 1, "dormant role ownership");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("FFIX guest profile passed. Installed-resource checks skipped.");
            return;
        }
        using Ff9Resources resources = new(root);
        BattleRuntimeTests.TestGuestCommands(resources);
        CheckVisitorTechniques(resources);
        CheckReturningMember(resources);
        CheckFieldRecovery(resources);
        CheckEscape(resources);
        CheckBattle(resources, menu: true);
        CheckBattle(resources, menu: false);
        CheckBattle(resources, menu: true, cancel: true);
        CheckSupport(resources);
        CheckSeries(resources, lethal: false);
        CheckSeries(resources, lethal: true);
        CheckSeries(resources, lethal: false, cancel: true);
        CheckChargedOrder(resources, cancel: false);
        CheckChargedOrder(resources, cancel: true);
        CheckChargedOrder(resources, cancel: false, reject: true);
        CheckChargedOrder(resources, cancel: false, sequence: true);
        CheckChargedOrder(resources, cancel: false, damageLimit: 3000, expectedDamage: 3000);
        CheckChargedOrder(resources, cancel: false, damageLimit: 16000, expectedDamage: 16000);
        CheckChargedOrder(resources, cancel: false, damageLimit: 16000, expectedDamage: 16000, linked: true);
        CheckChargedOrder(resources, cancel: false, damageLimit: int.MaxValue, expectedDamage: 27000);
        CheckChargedOrder(resources, cancel: false, fixedDamage: 34000);
        CheckChargedOrder(resources, cancel: false, damageLimit: 32000, expectedDamage: 32000, fixedDamage: 34000);
        CheckWeaponOrder(resources, menu: false);
        CheckWeaponOrder(resources, menu: true);
        Console.WriteLine("FFIX guest profiles, field recovery, contact sequences, charges, cancellation and settlement passed.");
    }

    private static void CheckVisitorTechniques(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        PartyState party = session.Progress.Party;
        PartyMember dragoon = party.Members[4];
        BattleTechnique jump = session.VisitorTechniques(dragoon, false).Single(technique => technique.Jump != null);
        BattleTechnique high = session.VisitorTechniques(dragoon, true).Single(technique => technique.Jump != null);
        Require(jump is { Targets.Scope: TargetScope.Single, Jump.Repeat: false } && high is { Targets.Scope: TargetScope.Group, Jump.Repeat: true, RequiresGauge: true }, "Trance changes a landing into a repeated group action");
        TechniqueJump clock = jump.Jump!;
        int ticks = clock.Rate(0);
        Require(!clock.Tick(ref ticks, 0) && ticks == 0 && clock.Tick(ref ticks, 0), "landing starts only when time becomes negative");
        Require(clock.Rate(CombatCondition.Haste) > clock.Rate(0) && clock.Rate(CombatCondition.Slow) < clock.Rate(0), "landing uses native status rates");
        party.Join(session.Catalog, 7, false, 7, 0, 7);
        int item = Array.FindIndex(session.Catalog.Weapons, weapon => (weapon.Category & 4) != 0 && weapon.Power > 10);
        session.Progress.AddItem(item, 1);
        int initial = session.Progress.ItemCount(item);
        BattleTechnique projectile = session.VisitorTechniques(party.Members[7], false).Single(technique => technique.Stock?.SourceId == item);
        int normal = projectile.Damage!(new(0, 0, 0, () => 0));
        int flying = projectile.Damage!(new(0, 0, 0, () => 0, Flying: true));
        Require(flying > normal && normal > 0 && session.Progress.ItemCount(item) == initial, "a damage quote does not spend the weapon");
        bool refused = false;
        try
        {
            session.SpendVisitorWeapons(new Dictionary<int, int> { [item] = 1, [int.MaxValue] = 1 });
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        Require(refused && session.Progress.ItemCount(item) == initial, "a stale debit leaves the whole inventory untouched");
        session.SpendVisitorWeapons(new Dictionary<int, int> { [item] = 1 });
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        Require(restored.Progress.ItemCount(item) == initial - 1, "the owner stores the completed throw once");
        Require(restored.VisitorTechniques(restored.Progress.Party.Members[7], true).Where(technique => technique.Stock?.SourceId == item).Sum(technique => technique.Stock!.Value.Count) == initial - 1, "the next menu sees only remaining weapons");
    }

    private static void CheckFieldRecovery(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        GameProgress progress = session.Progress;
        PartyState party = progress.Party;
        party.Slots = [0, -1, 1, -1];
        session.Machine.BindParty(party.Slots);
        Provider visitors = new();
        byte[] before = JsonSerializer.SerializeToUtf8Bytes(party.Members[0]);
        session.State.Menu = new PartyMenu { Action = PartyAction.Equipment, Page = PartyPage.Gear };
        session.BattleGuests = visitors;
        Confirm();
        Require(session.State.Menu.Page == PartyPage.Character && session.State.Menu.Choices(resources.Party, progress).Length == 0, "a newly bound guest cannot edit dormant equipment");
        PartyMember hero = PartyMenu.Members(progress)[0];
        Require(hero == visitors.Field && hero.SerialId == party.Members[0].SerialId, "menu and formation use the projected member");

        MovementTests.Commands(session, [0xf1, 0, 0, 5, 0, 0xf2, 0, 0, 255, 0, 0xd9, 0, 0, (byte)BattleCondition.Blind, 4]).Tick();
        IEventHost script = session;
        EventObject actor = session.Machine.Find(0)!;
        Require(script.Evaluate(actor, 82, [0]) == 5 && script.Evaluate(actor, 83, [0]) == 340, "field script reads the updated guest HP and its maximum");
        Require(script.Evaluate(actor, 110, [0]) == 24 && script.Evaluate(actor, 111, [0]) == 24, "field script clamps MP to the guest maximum");
        Require(visitors.LastFieldChange == (0, 5, 24, 0), "the status command updates the source world");

        progress.Inventory.Clear();
        progress.AddItem(236, 2);
        session.State.Menu = new PartyMenu { Action = PartyAction.Item, Page = PartyPage.Target };
        Confirm();
        Require(visitors.LastFieldChange == (0, 105, 24, 0) && progress.ItemCount(236) == 1, "an item updates only the guest and consumes one host potion");
        party.SetFieldVitals(0, hp: hero.MaxHp);
        Confirm();
        Require(visitors.LastFieldChange == (0, 340, 24, 0) && progress.ItemCount(236) == 1, "full guest HP keeps the host item");
        party.SetFieldVitals(0, hp: 0);
        PartySelection selection = PartySelection.Open(party, 1, 0);
        selection.Slots[2] = -1;
        Require(!selection.CanAccept(party), "a dormant member cannot satisfy the fighting party requirement");
        Confirm();
        Require(progress.ItemCount(236) == 1, "a potion cannot revive a guest");
        PartyMember caster = party.Members[1];
        caster.Abilities = [5, 1];
        caster.Mp = caster.MaxMp = 99;
        caster.Hp = 1;
        session.State.Menu = new PartyMenu { Action = PartyAction.Magic, Page = PartyPage.MagicTarget, Character = 1 };
        int[] spells = session.State.Menu.Choices(resources.Party, progress);
        session.State.Menu.Cursor = Array.IndexOf(spells, 5);
        Confirm();
        Require(caster.Mp == 91 && hero.Hp > 0 && selection.CanAccept(party), "field Life revives a guest with one native MP payment");
        int revived = hero.Hp;
        session.State.Menu.Cursor = Array.IndexOf(spells, 1);
        session.State.Menu.AllTargets = true;
        Confirm();
        Require(caster.Mp == 85 && caster.Hp > 1 && hero.Hp > revived && visitors.LastFieldChange.Hp == hero.Hp, "split healing reaches both worlds and charges the caster once");
        Require(before.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(party.Members[0])), "field recovery leaves the story member intact");
        session.State.Menu = new PartyMenu { Action = PartyAction.Item, Page = PartyPage.Target };
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        Require(restored.Progress.ItemCount(236) == 1 && restored.Progress.Party.FieldMember(0).Hp == party.Members[0].Hp, "the native save owns only the host inventory and story record");
        restored.BattleGuests = visitors;
        Require(PartyMenu.Members(restored.Progress)[0].Hp == hero.Hp && restored.State.Menu?.Page == PartyPage.Target, "the resumed recipient is the guest");

        void Confirm()
        {
            session.Tick(new FieldInput(Ff9Session.ConfirmButton));
            session.Tick();
        }
    }

    private static void CheckReturningMember(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        PartyMember member = session.Progress.Party.Members[0];
        member.Hp /= 2;
        member.Mp /= 2;
        BattleMemberReward earned = session.Award(member, 23, 1);
        Require(earned is { Levels: 1, Experience: 23 } && member.AbilityPoints.Sum() > 0, "visitor awards use the native equipment and level tables");
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        PartyMember saved = restored.Progress.Party.Members[0];
        Require(saved.Hp == member.Hp && saved.Mp == member.Mp && saved.AbilityPoints.SequenceEqual(member.AbilityPoints), "returned vitals and learning survive a field save");
        BattleUnit next = restored.CreateVisitor(saved);
        Require(next.Hp == member.Hp && next.Level == member.Level && next.Mp == member.Mp, "next encounter uses the returned profile");
        restored.Tick();
        Require(restored.Progress.Party.Members[0].Experience == 23, "first field tick preserves the acquired experience");
    }

    internal static void CheckEscape(Ff9Resources resources)
    {
        Provider provider = new() { ExpectVictory = false };
        BattleSkillTests.CheckEscapeGil(resources, fleeGil: true, millionaire: true, reward: 25, guests: provider);
        Require(provider.Calls == 1 && provider.Result is { Experience: 0, AbilityPoints: 0 }, "escape pays the party without granting guest progression");
    }

    private sealed class Provider : IBattleGuestProvider
    {
        internal bool ExpectVictory = true;
        internal int Stock = 1;
        internal int Calls;
        internal BattleGuestResult? Result;
        internal BattleGuestCommand? Support;
        internal BattleGuestCommand? Weapon;
        internal PartyMember Field { get; } = new() { Hp = 300, MaxHp = 340, Level = 15, Spirit = 20, Mp = 21, MaxMp = 24, Status = (int)BattleCondition.Blind };
        internal (int Slot, int Hp, int Mp, int Status) LastFieldChange;

        public PartyMember? FieldMember(int storySlot) => storySlot == 0 ? Field : null;

        public void SetFieldVitals(int storySlot, int hp, int mp, int status)
        {
            LastFieldChange = (storySlot, hp, mp, status);
        }

        public string? Name(int storySlot) => storySlot != 1 ? "Visitor" : null;

        public BattleGuest? Enter(PartyMember story)
        {
            if (Name(story.Slot) is not { } name)
            {
                return null;
            }
            PartyMember stats = new() { Hp = 300, MaxHp = 340, Level = 15, Attack = 35, Strength = 23, Magic = 50, Spirit = 20, Dexterity = 32, Mp = 21, MaxMp = 24 };
            BattleAttack damage = new(8, 9, 90, 1, 0, 2, 0, 7, 0, 0, 0);
            BattleGuestCommand spell = new("Burst", damage, 7)
            {
                ChangesStats = true,
                Stock = () => Stock,
                Spend = () =>
                {
                    Stock--;
                    return true;
                }
            };
            return new BattleGuest(name, stats, Support == null ? [spell, spell with { Name = "Unavailable", UnavailableReason = "Unsupported targeting." }] : [Support])
            {
                WeaponCommand = Weapon,
                Elements = new BattleElementDefense(4, 0, 0, 0),
                Reproject = () => new BattleGuest(name, new PartyMember { MaxHp = Stock == 0 ? 290 : 340, Dexterity = 27, Magic = 47, Strength = 21, Spirit = 19, Attack = 35 }, [])
                {
                    Elements = new BattleElementDefense(0, 0, 4, 0),
                    WeaponElements = 8
                },
                WeaponElements = 16,
                Immune = BattleCondition.Blind
            };
        }

        public IReadOnlyDictionary<int, BattleMemberReward> Settle(IReadOnlyList<BattleGuestResult> results, bool victory)
        {
            Require(victory == ExpectVictory && results.Count == 1, "single guest result with the correct encounter outcome");
            Calls++;
            Result = results.Single();
            if (!victory)
            {
                return new Dictionary<int, BattleMemberReward>();
            }
            return new Dictionary<int, BattleMemberReward> { [Result.StorySlot] = new(Result.Experience, 1, []) };
        }
    }

    private static void CheckSupport(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, -1, -1];
        int uses = 1;
        BattleGuestCommand chant = new("Support", new BattleAttack(20, 103, 0, 0, 100, 2, 0, 4, 0, 0, 0), 4, BattleCondition.Haste)
        {
            GroupUses = () => uses,
            SpendGroupUse = () =>
            {
                uses--;
            }
        };
        Provider provider = new() { Support = chant };
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: provider);
        IBattleEventHost host = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            host.WriteMember(unit.Slot, 40, unit.Slot == 0 ? ushort.MaxValue : 0);
        }
        for (int i = 0; i < 80 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }
        Press(Ff9Session.MenuButton);
        Press(0x40);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.SpecialButton);
        Require(uses == 1 && battle.SelectedMask == 3 && battle.CanGroup, "previewing split support preserves the group charge");
        Press(Ff9Session.ConfirmButton);
        for (int i = 0; i < 100 && battle.Actions.Count == 0; i++)
        {
            battle.Tick();
        }
        Require(uses == 0 && battle.Units[0].Mp == 17 && battle.Units.Take(2).All(unit => unit.Has(BattleCondition.Haste)), "one charge and two host status applications");

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    private static void CheckSeries(Ff9Resources resources, bool lethal, bool cancel = false)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, -1, -1];
        bool available = true;
        int activated = 0;
        BattleGuestCommand contact = new("Contact", new BattleAttack(8, 26, 0, 0, 10, 2, 0, 0, 0, 0, 0), 0)
        {
            RandomTarget = true
        };
        BattleGuestCommand cast = contact with
        {
            Contacts = 2,
            FollowUps = [contact],
            Available = () => available,
            CompletionHpCost = maximum => maximum * 30 / 100,
            ActivateLinks = _ =>
            {
                activated++;
                return new BattleGuestLinks(2, amount => amount / 2, (_, _, _) => (1, 0));
            }
        };
        Provider provider = new() { Support = cast };
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: provider);
        IBattleEventHost host = battle;
        BattleUnit actor = battle.Units[0];
        foreach (BattleUnit unit in battle.Units)
        {
            host.WriteMember(unit.Slot, 40, unit == actor ? ushort.MaxValue : 0);
        }
        for (int i = 0; i < 80 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }
        if (lethal)
        {
            host.WriteMember(0, 36, 20);
        }
        int opening = actor.Hp;
        Press(Ff9Session.MenuButton);
        Press(0x40);
        Press(0x40);
        Require(battle.Choices[battle.ChoiceIndex].Cost == 102 && activated == 0, "source HP cost quoted without payment");
        Press(Ff9Session.ConfirmButton);
        Require(battle.SelectedMask == 48, "random targeting previews the selection pool");
        Press(Ff9Session.ConfirmButton);
        available = !cancel;
        Require(actor.Queued && actor.Hp == opening, "queued blood payment is pending");
        for (int i = 0; i < 360 && actor.Queued; i++)
        {
            battle.Tick();
            if (battle.Actions.Count is > 0 and < 6)
            {
                Require(actor.Hp == opening + battle.Actions.Count, "each contact recovers HP before completion");
            }
        }
        if (cancel)
        {
            Require(!actor.Queued && activated == 0 && actor.Hp == opening && battle.Actions.Count == 0, "cancelled native quote preserves links and HP");
            return;
        }
        Require(activated == 1 && battle.Actions.Count == 6 && battle.Actions.All(hit => hit.TargetMask is 16 or 32 && hit.Damage == 5), "two casts of three independent contacts charge once");
        Require(actor.Hp == Math.Max(0, opening + 6 - 102) && actor.Has(BattleCondition.Death) == lethal && actor.Mp == 21, "completion HP charge can knock out the caster");

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    private sealed class InputWindow : IBattleGuestInteraction
    {
        public string Name => "Window";
        public string Value => Advances.ToString();
        public bool AcceptsInput => true;
        public bool Warning => false;
        public int Advances { get; private set; }

        public bool Advance(int held, int pressed)
        {
            Advances++;
            return (pressed & Ff9Session.SpecialButton) != 0;
        }
    }

    private static void CheckChargedOrder(Ff9Resources resources, bool cancel, int? damageLimit = null, int expectedDamage = 9999, bool linked = false, int? fixedDamage = null, bool reject = false, bool sequence = false)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, -1, -1];
        int ticks = 0;
        int selections = 0;
        int completed = 0;
        int defeated = 0;
        int spent = 0;
        InputWindow input = new();
        CombatOperation operation = fixedDamage.HasValue ? CombatOperation.FixedDamage : CombatOperation.Damage;
        CombatContact effect = new(new SpellEffect(operation), new CombatTargeting(TargetScope.Group, false, false), fixedDamage ?? 1, 0)
        {
            MagicDamage = fixedDamage.HasValue ? null : (_, _) => linked ? 9000 : 27000,
            DamageLimit = damageLimit
        };
        BattleGuestCommand contact = Ff9BattleProfile.BindContact("Contact", 0, effect);
        if (sequence)
        {
            CombatContact party = new(new SpellEffect(CombatOperation.Inflict, Conditions: CombatCondition.Haste), new CombatTargeting(TargetScope.Group, true, false), 0, 100);
            contact = contact with
            {
                SelectOwnTargets = true,
                DamageLimit = 1,
                BeginInteraction = () => input,
                NextContact = _ => Ff9BattleProfile.BindContact("Party", 0, party) with { SelectOwnTargets = true }
            };
        }
        BattleGuestCommand summon = new("Charge", new BattleAttack(8, 9, 1, 0, 0, 16, 0, 0, 0, 0, 0), 2)
        {
            Spend = () => ++spent == 1,
            DamageLimit = 1,
            ActivateLinks = linked ? _ => new BattleGuestLinks(ScaleDamage: amount => amount * 2) : null,
            Charge = new BattleGuestCharge(() => 12, (_, elapsed) =>
            {
                ticks = elapsed;
                return cancel && elapsed == 9 ? null : elapsed <= 10 ? 0 : 1;
            }, _ => false),
            SelectContact = selection =>
            {
                Require(ticks >= 22 && (uint)selection.RandomByte() <= 255, "the admitted summon draws a contact from the battle RNG");
                selections++;
                return reject ? null : contact;
            },
            Completed = () => completed++,
            DefeatedTarget = () => defeated++
        };
        Provider provider = new() { Support = summon };
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: provider);
        IBattleEventHost host = battle;
        BattleUnit actor = battle.Units[0];
        foreach (BattleUnit unit in battle.Units)
        {
            host.WriteMember(unit.Slot, 40, unit == actor ? ushort.MaxValue : 0);
        }
        for (int i = 0; i < 80 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }
        Press(Ff9Session.MenuButton);
        Press(0x40);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Require(ticks == 0, "a charge starts only after confirmation");
        Press(Ff9Session.ConfirmButton);
        for (int i = 0; i < 300 && actor.Queued; i++)
        {
            if (ticks < 22)
            {
                Require(battle.Actions.Count == 0, "a held charge cannot run early");
            }
            if (battle.Interaction == input)
            {
                Require(sequence && battle.Actions.Count == 0 && spent == 1, "an input window opens after one payment and before any impact");
                battle.Tick(new FieldInput(input.Advances == 3 ? Ff9Session.SpecialButton : 0));
            }
            else
            {
                battle.Tick();
            }
        }
        Require(!actor.Queued, "a finished or interrupted charge releases its owner");
        if (reject)
        {
            Require(selections == 1 && completed == 0 && actor.Mp == 21 && spent == 0 && battle.Actions.Count == 0, "an invalid selection consumes no resources");
        }
        else if (sequence)
        {
            Require(input.Advances == 4 && completed == 1 && spent == 1 && actor.Mp == 19, "source interaction and costs execute once per mixed sequence");
            Require(battle.Actions is [{ TargetMask: 48, Damage: 2 }, { TargetMask: 3 }] && battle.Units.Where(unit => unit.IsPlayer).All(unit => unit.Has(BattleCondition.Haste)), "follow-up retargets the party after an enemy contact");
        }
        else if (cancel)
        {
            Require(ticks == 9 && selections == 0 && completed == 0 && defeated == 0 && battle.Actions.Count == 0, "interrupted charge grants no progress");
        }
        else
        {
            Require(ticks >= 22 && selections == 1 && completed == 1 && defeated == 2, "one completed charge credits both defeated targets");
            Require(battle.Actions is [{ TargetMask: 48, Damage: var total }] && total == expectedDamage * 2, $"selected summon contact deals {expectedDamage} damage to each target");
        }

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    private static void CheckWeaponOrder(Ff9Resources resources, bool menu)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, -1, -1];
        int activated = 0;
        int completed = 0;
        BattleGuestCommand weapon = new("Strike", new BattleAttack(8, 1, 0, 0, 0, 8, 0, 0, 0, 0, 0), 0)
        {
            UseWeapon = true,
            RandomTarget = true,
            Contacts = 4,
            Accuracy = 255,
            ActivateLinks = _ =>
            {
                activated++;
                return new BattleGuestLinks(ScaleDamage: _ => 1);
            },
            Completed = () => completed++
        };
        Provider provider = new() { Weapon = weapon, Support = weapon with { Visible = () => false } };
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: provider);
        IBattleEventHost host = battle;
        BattleUnit actor = battle.Units[0];
        foreach (BattleUnit unit in battle.Units)
        {
            host.WriteMember(unit.Slot, 40, unit == actor ? ushort.MaxValue : 0);
        }
        for (int i = 0; i < 80 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }
        if (menu)
        {
            Press(Ff9Session.MenuButton);
            Require(!battle.Choices.Any(choice => choice.Guest != null), "locked techniques stay out of the command list");
            Press(Ff9Session.ConfirmButton);
            Require(battle.SelectedMask == 48, "weapon replacement selects its enemy pool");
        }
        Press(Ff9Session.ConfirmButton);
        for (int i = 0; i < 300 && actor.Queued; i++)
        {
            battle.Tick();
        }
        Require(activated == 1 && completed == 1 && battle.Actions.Count == 4 && battle.Actions.All(hit => hit.Kind == BattleActionKind.Attack && hit.TargetMask is 16 or 32), "replacement contacts run once per order from both attack entry points");

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    private static void CheckBattle(Ff9Resources resources, bool menu, bool cancel = false)
    {
        Provider provider = new();
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [-1, 0, -1, 1];
        byte[] before = JsonSerializer.SerializeToUtf8Bytes(progress.Party.Members[0]);
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: provider);
        BattleUnit actor = battle.Units[0];
        IBattleEventHost host = battle;
        Require(battle.HasGuests && battle.CharacterName(actor.Member!) == "Visitor" && actor is { Position: 1, Hp: 300, MaxHp: 340, Weapon.Element: 16, Elements.Immune: 4 }, "sparse formation and guest stats");
        Require(host.ReadMember(0, 70) == 0 && host.ReadMember(0, 65) == 1 && host.ReadMember(0, 43) == (int)BattleCondition.Blind, "event API sees guest in original role");
        bool rejected = false;
        try
        {
            battle.Capture(false);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        Require(rejected, "no live guest persistence");
        foreach (BattleUnit unit in battle.Units)
        {
            host.WriteMember(unit.Slot, 40, unit == actor ? ushort.MaxValue : 0);
        }
        for (int i = 0; i < 80 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }
        Require(battle.ReadySlot == 0, "guest ready");
        if (menu)
        {
            Press(Ff9Session.MenuButton);
            Press(0x40);
            Press(0x40);
            Require(battle.SelectedGuestCommand?.Name == "Burst" && battle.Choices[battle.ChoiceIndex].Count == 1, "source spells replace story commands");
            Press(0x40);
            Press(Ff9Session.ConfirmButton);
            Require(!battle.ChoosingTarget && battle.BattleMessage == "Unsupported targeting.", "unavailable action explains itself without a debit");
            Press(0x10);
            Press(Ff9Session.ConfirmButton);
            Require(battle.ChoosingTarget && battle.SelectedMask == 48, "group target selection");
            Press(Ff9Session.ConfirmButton);
        }
        else
        {
            battle.Tick(new FieldInput(Ff9Session.ConfirmButton, 0, 1));
        }
        Require(actor.Queued && actor.Mp == 21 && provider.Stock == 1, "queue and preview do not spend");
        if (cancel)
        {
            foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
            {
                host.WriteMember(enemy.Slot, 52, 0);
            }
        }
        for (int i = 0; i < 300 && !battle.Finished && (actor.Queued || !cancel); i++)
        {
            battle.Tick();
        }
        if (cancel)
        {
            Require(!actor.Queued && actor.Mp == 21 && provider.Stock == 1 && battle.Actions.Count == 0, "no valid target, no cost");
            return;
        }
        Require(battle.Finished && battle.Result == 1 && battle.Actions is [{ Kind: BattleActionKind.Spell, TargetMask: 48, Damage: > 0 }], "guest command won the formation");
        Require(actor.Mp == 14 && actor.MaxHp == 290 && provider.Stock == 0 && provider.Result is { StorySlot: 0, Hp: 290, Mp: 14, Experience: 23, AbilityPoints: 1 }, "cost, HP junction and guest reward");
        Require(actor is { Dexterity: 27, Magic: 47, Strength: 21, Spirit: 19, Elements.Half: 4, Weapon.Element: 8 } && !actor.Supports(SupportAbility.AutoLife), "refresh guest junctions without borrowing host equipment");
        Require(battle.Rewards.Members[0].Levels == 1 && actor.Member!.Level == 16 && progress.Party.Members[1].Experience == 23, "host and guest progression are independent");
        battle.Tick();
        Require(provider.Calls == 1 && before.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(progress.Party.Members[0])), "settle once and preserve the original character");

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Guest battle check failed for {description}.");
        }
    }
}
