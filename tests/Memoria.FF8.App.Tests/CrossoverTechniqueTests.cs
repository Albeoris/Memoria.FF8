using System.Collections.Immutable;
using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverTechniqueTests
{
    [Fact]
    public void PersistentConditionsRetainTheirNativeRoundingAndLeaveHealingAndGuaranteedHitsAlone()
    {
        CombatModifiers sadness = Ff7NativeBattleDamage.PersistentModifiers(0x10);
        CombatModifiers fury = Ff7NativeBattleDamage.PersistentModifiers(0x20);
        Assert.Equal(71, sadness.Incoming(101));
        Assert.Equal(-101, sadness.Incoming(-101));
        Assert.Equal(101, sadness.Accuracy(101));
        Assert.Equal(101, fury.Incoming(101));
        Assert.Equal(71, fury.Accuracy(101));
        Assert.Equal(255, fury.Accuracy(255));
        Assert.Equal(100, Ff7NativeBattleDamage.PersistentModifiers(0xCF).Accuracy(100));
    }

    [Fact]
    public void SpellsMayShareAnInstalledActionWithoutSharingTheirPricesOrCounters()
    {
        SpellTemplate template = new(new(CombatOperation.Damage, CombatElement.Fire), 6);
        CombatSpell first = new("A", 2, template, 0) { Uses = 1 };
        CombatSpell second = first with { Name = "B", Cost = 6, Uses = 2 };
        var slots = CombatSpell.BindCommands([first, second], new[] { 1 }, _ => template, id => id, BattleMagicPoints.AdditionalSlots, Ff8BattleProfile.Profile).ToArray();
        Assert.Equal(2, slots.Length);
        Assert.NotEqual(slots[0].Slot, slots[1].Slot);
        Assert.Equal(slots[0].Host, slots[1].Host);
        BattleMagicPoints points = new(20, 20, slots.ToImmutableDictionary(pair => pair.Slot, pair => pair.Source));
        points = points.Spend(slots[1].Slot, false);
        Assert.Equal(14, points.Current);
        Assert.Equal(1, points.Quote(slots[0].Slot).Available);
        Assert.Equal(1, points.Quote(slots[1].Slot).Available);
    }

    [Fact]
    public void CastsProjectOnlyReversibleConditionsAndRetainTheOriginalCommand()
    {
        SpellEffect cure = new(CombatOperation.Remove, Conditions: CombatCondition.Frog | CombatCondition.Poison);
        SpellEffect gravity = new(CombatOperation.CurrentHpFraction, CombatElement.Gravity);
        SpellTemplate[] installed = [new(new(CombatOperation.Remove, Conditions: CombatCondition.Poison), 0), new(new(CombatOperation.CurrentHpFraction), 25)];
        CombatSpell[] source = [new("Heal", 4, new(cure, 0), 0), new("Fraction", 7, new(gravity, 25), 0)];
        var commands = CombatSpell.BindCommands(source, new[] { 1, 2 }, id => installed[id - 1], id => id, BattleMagicPoints.AdditionalSlots, Ff8BattleProfile.Profile).ToArray();
        Assert.Equal(source, commands.Select(pair => pair.Source));
        Assert.Null(Ff8BattleProfile.Profile.Project(cure with { Operation = CombatOperation.Inflict }));
        Assert.Null(Ff8BattleProfile.Profile.Project(gravity with { Operation = CombatOperation.Damage }));
        Assert.Null(Ff8BattleProfile.Profile.Project(cure with { Conditions = CombatCondition.Frog }));
        Assert.Equal(cure, Ff7BattleProfile.Profile.Project(cure));
        Assert.Equal(installed[0].Effect, Ff9BattleProfile.Profile.Project(cure));
    }

    [Fact]
    public void SharedStockSurvivesContinuationAndTheLastItemCannotBeCommittedTwice()
    {
        TechniqueStock item = new(3, 1);
        BattleTechnique technique = new("Weapon", "Throw", new(TargetScope.Single, false, false), _ => 40) { Stock = item };
        TechniqueInventory inventory = new([technique, technique]);
        Assert.Null(technique.Unavailable(null, inventory));
        TechniqueInventory after = inventory.Restore(inventory.Spend(item).Spent);
        Assert.NotNull(technique.Unavailable(null, after));
        Assert.Throws<InvalidOperationException>(() => after.Spend(item));
        Assert.Throws<InvalidDataException>(() => after.Restore(new Dictionary<int, int> { [3] = 2 }));
        Assert.Equal(1, inventory.Available(item));
    }

    private static void WithInstalledMageInEight(Action<BattleSession> verify, Func<BattleCombatantDefinition, BattleCombatantDefinition>? configure = null)
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVIII and FFIX resources.");
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        nine.Machine.Globals[16] = 1;
        PartyMember source = nine.Progress.Party.Members[1];
        source.Abilities = nine.Catalog.Menus[source.MenuType].SelectMany(id => nine.Catalog.Commands[id].Abilities).ToArray();
        using GameAssets game = new(viii!);
        GameSession session = GameWorld.CreateColdProcess(game);
        session.StartNewGame();
        using GameWorld world = new(session, viii!, sharedAssets: game);
        world.EnsureField();
        CombinedSessionSave saved = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff9Payload = nine.Capture(),
            Mappings = [new(SessionGame.Ff8, 0, SessionGame.Ff9, 1, CharacterMappingAssociations.GuestProfile)]
        }, GameplaySaveSessionLoaderTests.Document(game, world: false));
        world.ConfigureCrossover(() => saved, updated => saved = updated, () => throw new InvalidOperationException(), ix);
        BattleSession original = world.PrepareBattleEntry(512, 0, 0, BattleAtbMode.Normal).Battle;
        if (configure != null)
        {
            BattleSnapshot snapshot = original.CaptureForContinuation();
            BattleDefinition definition = snapshot.Definition with
            {
                Combatants = snapshot.Definition.Combatants.Select(actor => actor.MagicPoints == null ? actor : configure(actor)).ToArray()
            };
            original = InstalledBattlePresentation.Restore(snapshot with { Definition = definition }, game, world.BattleResources);
        }
        verify(original);
    }

    [Theory]
    [InlineData(CombatOperation.Damage, 40)]
    [InlineData(CombatOperation.FixedDamage, 17)]
    [InlineData(CombatOperation.Inflict, 0)]
    [InlineData(CombatOperation.CurrentHpFraction, 37)]
    [InlineData(CombatOperation.MaximumHpFraction, 23)]
    public void DirectContactsUseTheSelectedOperationThroughThePlayerQueue(CombatOperation operation, int power)
    {
        CombatTargeting targets = new(TargetScope.Single, false, false);
        SpellEffect effect = new(operation, Conditions: operation == CombatOperation.Inflict ? CombatCondition.Blind : CombatCondition.None);
        BattleTechnique technique = new("Contact", "Skill", targets)
        {
            Contact = new(effect, targets, power, 100) { Physical = operation is CombatOperation.Inflict or CombatOperation.Damage, AlwaysHits = true },
            Damage = operation == CombatOperation.Damage ? context => context.Target.HasFlag(CombatCondition.Protect) ? power / 2 : power : null
        };
        WithInstalledMageInEight(session => CheckDirectContact(session, operation, power), actor => actor with { Techniques = [technique] });
    }

    private static void CheckDirectContact(BattleSession session, CombatOperation operation, int power)
    {
        BattleCombatant caster = session.Combatants.First(actor => actor.MagicPoints != null);
        for (int tick = 0; tick < 1800 && !session.ReadyPlayerCommandOrder.Contains(caster); tick++)
        {
            session.Tick();
        }
        BattleCombatant target = session.Combatants.First(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
        BattleActionDefinition choice = Assert.Single(session.TechniqueChoices(caster));
        Assert.False(BattleSession.IsValidSelectedActionTarget(caster, choice, caster));
        Assert.True(BattleSession.IsValidSelectedActionTarget(caster, choice, target));
        target.CurrentHp = target.MaximumHp / 2;
        int initial = target.CurrentHp;
        if (operation == CombatOperation.Damage)
        {
            target.NativeStatus1 |= 0x20;
        }
        int expected = operation switch
        {
            CombatOperation.Damage => power / 2,
            CombatOperation.MaximumHpFraction => target.MaximumHp * power / 100,
            CombatOperation.CurrentHpFraction => initial * power / 100,
            _ => power
        };
        session.QueueAction(caster.Id, target.Id, BattleAbility.Technique, choice.Id);
        for (int tick = 0; tick < 1800 && caster.IsBusy; tick++)
        {
            session.Tick();
        }
        Assert.False(caster.IsBusy);
        Assert.Equal(initial - expected, target.CurrentHp);
        if (operation == CombatOperation.Inflict)
        {
            Assert.NotEqual(0, target.NativeStatus0 & 8);
        }
    }

    [Fact]
    public void RepeatedSpellInAnAdditionalSlotUsesItsOwnPriceAndOnlyHitsThePaidTargetOnceWithTheWeapon()
    {
        int selected = 0;
        WithInstalledMageInEight(Verify, Configure);

        BattleCombatantDefinition Configure(BattleCombatantDefinition actor)
        {
            BattleMagicPoints pool = actor.MagicPoints!;
            var (id, source) = pool.Spells.First(pair => pair.Value.Template.Effect.Operation == CombatOperation.Damage && pair.Key <= ushort.MaxValue);
            selected = BattleMagicPoints.AdditionalSlots(id).First(key => !pool.Spells.ContainsKey(key));
            CombatSpell spell = source with { Cost = 1, DoubleCast = true, FollowWithWeapon = true, Contact = source.Contact! with { Power = 1 } };
            return actor with
            {
                MagicPoints = pool with { Spells = pool.Spells.Add(selected, spell), Templates = pool.Templates.Add(selected, id) }
            };
        }

        void Verify(BattleSession battle)
        {
            BattleCombatant actor = battle.Combatants.First(unit => unit.MagicPoints != null);
            int mp = actor.MagicPoints!.Current;
            for (int tick = 0; tick < 1800 && !battle.ReadyPlayerCommandOrder.Contains(actor); tick++)
            {
                battle.Tick();
            }
            BattleCombatant target = battle.Combatants.First(unit => !unit.IsPlayer && unit.IsAlive && !unit.Untargetable);
            Assert.True(selected > ushort.MaxValue);
            battle.QueueAction(actor.Id, target.Id, BattleAbility.Magic, selected, magicTargets: [target.Id, target.Id]);
            Assert.Empty(battle.MagicVitals!.MagicSystem.Reservations);
            BattleSession resumed = battle.ForkForContinuation();
            BattleCombatant continued = resumed.Combatants.Single(unit => unit.Id == actor.Id);
            for (int tick = 0; tick < 2400 && continued.IsBusy; tick++)
            {
                resumed.Tick();
            }
            Assert.False(continued.IsBusy);
            Assert.Equal(mp - 2, continued.MagicPoints!.Current);
            Assert.Equal(3, resumed.Events.Count(entry => entry.ActorId == actor.Id && entry.TargetId == target.Id && entry.Kind is "Damage" or "Miss"));
            Assert.Empty(resumed.MagicVitals!.MagicSystem.Reservations);
            Assert.Equal(mp, actor.MagicPoints!.Current);
        }
    }

    [Fact]
    public void InstalledDoubleMagicInEightKeepsBothSourceSelectionsAndDebits()
    {
        WithInstalledMageInEight(CheckDoubleMagic);
    }

    private static void CheckDoubleMagic(BattleSession original)
    {
        BattleCombatant caster = original.Combatants.First(actor => actor.IsPlayer);
        NativeBattleWeaponSetupPowerRule setup = new(null, (byte)caster.ModelId, 1, null, null, null, null);
        Assert.False(setup.Matches(caster, original.MagicVitals));
        caster.RestoreGauge(new(255, true));
        BattleMagicPoints pool = caster.MagicPoints!;
        for (int tick = 0; tick < 1800 && !original.ReadyPlayerCommandOrder.Contains(caster); tick++)
        {
            original.Tick();
        }
        BattleCombatant target = original.Combatants.First(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
        List<BattleInput> selected = [];
        BattleHudController hud = new(original, (_, _) => Assert.Fail("Expected a spell."), () => { }, () => { }, execute: selected.Add, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.Choose(hud.Commands.ToList().IndexOf(BattleAbility.Magic));
        var options = hud.ActionChoices.Where(choice => choice.Available && pool.CanPair(choice.Id) && choice.Effect == BattleActionEffect.Damage).OrderBy(choice => pool.Spells[choice.Id].Cost).Take(2).ToArray();
        Assert.Equal(2, options.Length);
        int first = options[0].Id;
        int second = options[1].Id;
        hud.Choose(hud.ActionChoices.ToList().FindIndex(choice => choice.Id == first));
        Assert.Equal(2, hud.MagicCastCount);
        hud.SelectTarget(target.Id, confirm: true);
        Assert.Empty(selected);
        Assert.False(hud.SelectingTarget);
        hud.Choose(hud.ActionChoices.ToList().FindIndex(choice => choice.Id == second));
        hud.SelectTarget(target.Id, confirm: true);
        BattleInput request = Assert.Single(selected);
        Assert.Equal(first, request.ActionId);
        Assert.Equal(second, request.SecondSpell?.Id);
        original.QueueAction(request);
        BattleSession resumed = original.ForkForContinuation();
        int remaining = pool.Current - pool.Spells[first].Cost - pool.Spells[second].Cost;
        BattleCombatant visitor = resumed.Combatants.Single(actor => actor.Id == caster.Id);
        for (int tick = 0; tick < 1800 && visitor.IsBusy; tick++)
        {
            resumed.Tick();
        }
        Assert.Equal(remaining, visitor.MagicPoints!.Current);
        Assert.Equal(pool.Current, caster.MagicPoints!.Current);
        CombatGaugeRules rules = caster.SourceDefinition.GaugeRules!;
        Assert.Equal(rules.Spend(rules.Spend(new(255, true), true), true), visitor.Gauge);
    }

    [Theory]
    [InlineData(SessionGame.Ff7, 0)]
    [InlineData(SessionGame.Ff9, 4)]
    [InlineData(SessionGame.Ff9, 5)]
    [InlineData(SessionGame.Ff9, 7)]
    public void InstalledTechniqueUsesEightCommandQueueAndSpendsOnlyOnCompletion(SessionGame origin, int member)
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(viii) && Directory.Exists(ix), "Select the three installed games.");
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        nine.Progress.Party.Join(resources.Party, 7, false, 7, 0, 7);
        nine.Progress.Party.Join(resources.Party, 5, false, 5, 0, 5);
        int weapon = Array.FindIndex(nine.Catalog.Weapons, entry => (entry.Category & 4) != 0 && entry.Power > 10);
        nine.Progress.AddItem(weapon, 1);
        int stock = nine.Progress.ItemCount(weapon);
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session seven = Ff7Session.NewGame(installation);
        Ff7SessionSave source = seven.Capture();
        source.Progress.Characters[0].NativeRecord[15] = byte.MaxValue;
        using GameAssets game = new(viii!);
        GameSession session = GameWorld.CreateColdProcess(game);
        session.StartNewGame();
        using GameWorld world = new(session, viii!, sharedAssets: game);
        world.EnsureField();
        NativeCharacterVitals party = game.ReadNewGameCharacterVitals().Rest() with { CombatParty = [0, 255, 255] };
        session.SetCharacterVitals(party);
        CombinedSessionSave saved = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff7 = source,
            Ff9Payload = nine.Capture(),
            Mappings = [new(SessionGame.Ff8, 0, origin, member, CharacterMappingAssociations.GuestProfile)]
        }, GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(party) });
        world.ConfigureCrossover(() => saved, updated => saved = updated, () => installation, ix);
        BattleSession original = world.PrepareBattleEntry(512, 0, 0, BattleAtbMode.Normal).Battle;
        BattleCombatant caster = original.Combatants.First(actor => actor.IsPlayer);
        CombatGauge? initial = caster.Gauge;
        for (int tick = 0; tick < 1800 && !original.ReadyPlayerCommandOrder.Contains(caster); tick++)
        {
            original.Tick();
        }
        BattleCombatant target = original.Combatants.First(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
        if (member == 5)
        {
            target.CurrentHp = 1;
        }
        List<BattleInput> selected = [];
        BattleHudController hud = new(original, (_, _) => Assert.Fail("Expected a technique."), () => { }, () => { }, execute: selected.Add, readPresentationUi: BattleHudTestPresentation.Visible);
        Assert.Contains(BattleAbility.Technique, hud.Commands);
        hud.Choose(hud.Commands.ToList().IndexOf(BattleAbility.Technique));
        int index = hud.ActionChoices.ToList().FindIndex(choice => member switch
        {
            4 => caster.Technique(choice.Id).Jump != null,
            5 => caster.Technique(choice.Id).Meal != null,
            7 => caster.Technique(choice.Id).Stock?.SourceId == weapon,
            _ => caster.Technique(choice.Id).ConsumesGauge
        });
        Assert.True(index >= 0);
        Assert.Null(original.TechniqueUnavailable(caster, hud.ActionChoices[index].Id));
        hud.Choose(index);
        hud.SelectTarget(target.Id, confirm: true);
        BattleInput request = Assert.Single(selected);
        Assert.Equal(BattleAbility.Technique, request.Ability);
        original.QueueAction(request);
        Assert.Equal(initial, caster.Gauge);
        Assert.Empty(original.TechniqueDebits);
        BattleSession resumed = original.ForkForContinuation();
        BattleCombatant visitor = resumed.Combatants.Single(actor => actor.Id == caster.Id);
        Assert.Equal(member == 4, visitor.Untargetable);
        Assert.Equal(member == 4, visitor.Hidden);
        for (int tick = 0; tick < 2400 && visitor.IsBusy && resumed.Outcome == BattleOutcome.Active; tick++)
        {
            resumed.Tick();
        }
        Assert.False(visitor.Hidden);
        Assert.False(visitor.Untargetable);
        BattleCombatant recipient = resumed.Combatants.Single(actor => actor.Id == target.Id);
        if (member == 5)
        {
            Assert.True((recipient.NativeStatus1 & 0x10000) != 0 || !recipient.IsAlive);
        }
        else
        {
            Assert.True(recipient.CurrentHp < target.CurrentHp);
        }
        Assert.Equal(initial, caster.Gauge);
        if (origin == SessionGame.Ff7)
        {
            Assert.False(visitor.Gauge?.Active);
            Assert.Empty(resumed.TechniqueChoices(visitor));
        }
        if (member == 7)
        {
            Assert.Equal(1, resumed.TechniqueDebits[weapon]);
            Assert.Empty(original.TechniqueDebits);
        }
        for (int frame = 0; frame < 1800 && resumed.Outcome == BattleOutcome.Active; frame++)
        {
            BattleCombatant? enemy = resumed.Combatants.FirstOrDefault(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
            if (resumed.ReadyPlayerCommandOrder.Contains(visitor) && enemy != null)
            {
                enemy.CurrentHp = 1;
                resumed.QueueAttack(visitor.Id, enemy.Id);
            }
            resumed.Tick();
        }
        Assert.Equal(BattleOutcome.Victory, resumed.Outcome);
        BattleEncounterOccurrence occurrence = new("technique", 512, world.BattleResources.FormationSourceHash(512), SceneKind.Field, session.State.FieldId, 0, new string('A', 64), null);
        session.SetPendingBattleEncounter(occurrence);
        BattleResult result = world.CaptureBattleOutcome(resumed, occurrence);
        world.ApplyBattleResult(occurrence, result, admittedDefinition: resumed.ReadDefinition());
        Ff9Session returned = Ff9Session.Restore(resources, saved.Ff9Payload!, retainEffectGraphics: false);
        Assert.Equal(member == 7 ? stock - 1 : stock, returned.Progress.ItemCount(weapon));
        Assert.Equal(origin == SessionGame.Ff7 ? visitor.Gauge!.Value.Value : byte.MaxValue, saved.Ff7!.Progress.Characters[0].NativeRecord[15]);
    }
}
