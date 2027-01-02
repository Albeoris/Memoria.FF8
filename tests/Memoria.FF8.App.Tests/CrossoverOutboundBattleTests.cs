using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using MenuInput = Memoria.FF8.GameUi.MenuInput;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverOutboundBattleTests
{
    [Fact]
    public void TheCurrentFormReplacesOnlyItsOwnCommandsAndKeepsTheQueuedOperation()
    {
        CombatTargeting target = new(TargetScope.Single, false, false);
        BattleTechnique eat = new("Eat", "Eat", target) { Meal = new(4) };
        BattleTechnique cook = eat with { Name = "Cook", Meal = new(2), RequiresGauge = true };
        BattleTechnique jump = new("Jump", "Jump", target, _ => 1) { Jump = new(10, false, _ => 1) };
        BattleTechnique repeat = jump with { Jump = new(10, true, _ => 1), RequiresGauge = true };
        BattleTechnique[] commands = [eat, cook, jump, repeat];
        CombatGauge active = new(255, true);
        Assert.Equal(new[] { eat, jump }, commands.Where(command => command.InCurrentForm(null, commands)));
        Assert.Equal(new[] { cook, repeat }, commands.Where(command => command.InCurrentForm(active, commands)));
        Assert.True(eat.InCurrentForm(active, [eat, repeat]));
        Assert.True(jump.InCurrentForm(active, [jump, cook]));
        TechniqueInventory inventory = new(commands);
        Assert.Null(eat.Unavailable(active, inventory));
        Assert.NotNull(cook.Unavailable(null, inventory));
    }

    [Fact]
    public void TwoVisitorsKeepDistinctOwnersAndSettleTheSourceInventoryOnlyOnce()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(ix), "Select installed FFVII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        nine.Progress.Party.Join(nine.Catalog, 7, false, 7, 0, 7);
        int weapon = Array.FindIndex(nine.Catalog.Weapons, entry => (entry.Category & 4) != 0 && entry.Power > 10);
        nine.Progress.AddItem(weapon, 1);
        byte[] source = nine.Capture();
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleSpell[] spells = Ff7NativeBattleSpells.Catalog(kernel).ToArray();
        Ff7BattleVisitor thrower;
        Ff7BattleVisitor caster;
        using (CrossoverFf9Guest visitors = new(ix!, source))
        {
            thrower = Ff7Scene.PrepareBattleVisitor(1, visitors, 7, spells);
            caster = Ff7Scene.PrepareBattleVisitor(0, visitors, 1, spells);
        }
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[324];
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        Ff7BattleSession Open(Ff7BattleVisitor[] guests, Ff7BattleSnapshot? snapshot = null) => new(formation, original.Progress with { Party = [0, 1, 255] }, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, battleVisitors: guests);
        Assert.Throws<InvalidOperationException>(() => Open([thrower, thrower with { StoryCharacter = 0 }]));
        Ff7BattleVisitor[] party = [thrower, caster];
        Ff7BattleSnapshot opening = Open(party).Capture();
        Assert.Equal(1, opening.Actors[0].VisitorOriginSlot);
        Assert.Equal(7, opening.Actors[1].VisitorOriginSlot);
        Assert.Throws<InvalidDataException>(() => Open([thrower with { OriginSlot = 1 }, caster with { OriginSlot = 7 }], opening));
        Ff7BattleSnapshot terminal = opening with
        {
            Actors = opening.Actors.Select(actor => actor.Actor.Slot switch
            {
                0 => actor with { VisitorOriginSlot = null, Actor = actor.Actor with { MagicPoints = 1 } },
                1 => actor with { Actor = actor.Actor with { HitPoints = 2 } },
                _ => actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | 1 } }
            }).ToArray(),
            Outcome = Ff7BattleOutcome.Victory,
            VisitorStockSpent = System.Collections.Immutable.ImmutableDictionary<int, int>.Empty.Add(weapon, 1)
        };
        Ff7BattleSession result = Open(party, terminal);
        Assert.Equal(1, result.Actors[0].VisitorOriginSlot);
        byte[] payload = Ff7Scene.SettledVisitorPayload(ix, source, result, new(0, 1, 1, []));
        Ff9Session returned = Ff9Session.Restore(resources, payload, retainEffectGraphics: false);
        PartyMember[] members = returned.Progress.Party.Members;
        Assert.Equal(1, members[1].Mp);
        Assert.Equal(caster.Hp, members[1].Hp);
        Assert.Equal(2, members[7].Hp);
        Assert.Equal(thrower.Mp, members[7].Mp);
        Assert.Equal(nine.Progress.Party.Members[1].Experience + 1, members[1].Experience);
        Assert.Equal(nine.Progress.Party.Members[7].Experience + 1, members[7].Experience);
        Assert.Equal(nine.Progress.Party.Members[0].Experience, members[0].Experience);
        Assert.Equal(nine.Progress.ItemCount(weapon) - 1, returned.Progress.ItemCount(weapon));
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public void InstalledTechniquesSurviveTheQueueAndChargeTheirOwnResource(int member, bool trance)
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(ix), "Select installed FFVII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        nine.Machine.Globals[16] = 1;
        nine.Progress.Party.Join(nine.Catalog, 7, false, 7, 0, 7);
        nine.Progress.Party.Join(nine.Catalog, 5, false, 5, 0, 5);
        int weapon = Array.FindIndex(nine.Catalog.Weapons, entry => (entry.Category & 4) != 0 && entry.Power > 10);
        nine.Progress.AddItem(weapon, 1);
        int before = nine.Progress.ItemCount(weapon);
        byte[] source = nine.Capture();
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleVisitor visitor;
        using (CrossoverFf9Guest visitors = new(ix!, source))
        {
            PartyMember actor = visitors.Member(member);
            actor.Abilities = visitors.Session.Catalog.Menus[actor.MenuType].SelectMany(id => visitors.Session.Catalog.Commands[id].Abilities).ToArray();
            actor.MaxMp = actor.Mp = 200;
            visitor = Ff7Scene.PrepareBattleVisitor(0, visitors, member, Ff7NativeBattleSpells.Catalog(kernel).ToArray());
            if (trance)
            {
                visitor = visitor with { Gauge = visitor.Gauge! with { Initial = new(255, true) } };
            }
        }
        Ff7VisitorMenu menu = trance ? visitor.ActiveCommands! : visitor.Commands;
        BattleTechnique selected = menu.Techniques.First(technique => member switch
        {
            7 => technique.Stock?.SourceId == weapon,
            4 => technique.Jump != null,
            5 => technique.Meal != null,
            2 => technique.Inspect,
            _ => technique.Contact?.Physical == true && technique.Cost > 0
        });
        Ff7EnemyExtensionCatalog? meals = selected.Meal.HasValue ? new([new(1, "test.visitor.meal", [
            new() { EnemyId = 17, Devour = new(20, 30, 15, 15, 15), Removal = new("ordinary") },
            new() { EnemyId = 16, Devour = new(20, 30, 9, 9, 9), Removal = new("protected") }
        ])]) : null;
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[meals == null ? 324 : 303];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, original.Progress with { Party = [0, 255, 255] }, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1, requestFlags: 4, animations: animations, battleVisitors: [visitor], guestEquipmentSlots: new HashSet<int> { 0 }, snapshot: snapshot, enemyExtensions: meals);
        Ff7BattleSession host = Open();
        for (int tick = 0; tick < 1800 && host.ReadyPlayer is null; tick++)
        {
            host.Advance();
        }
        Ff7BattleCommandOption ReadOption() => host.PlayerMenuCommands(0).First(choice => choice.Command == Ff7BattleCommand.Technique && choice.DisplayName == selected.Name);
        if (selected.Meal is { } meal)
        {
            Assert.NotNull(ReadOption().UnsupportedReason);
            Assert.Equal(trance ? 2 : 4, meal.Divisor);
            Ff7BattleSnapshot opening = host.Capture();
            host = Open(opening with { Actors = opening.Actors.Select(actor => actor.Actor.Slot < 4 ? actor : actor with { Actor = actor.Actor with { HitPoints = 1 } }).ToArray() });
            Assert.All(host.Actors.Where(actor => actor.Identity == 16), actor => Assert.Equal(0, ReadOption().ValidTargets & (1 << actor.Actor.Slot)));
        }
        Ff7BattleCommandOption option = ReadOption();
        Assert.Null(option.UnsupportedReason);
        ushort candidates = (ushort)(option.ValidTargets & ~0xF);
        ushort targets = option.SelectSingle ? (ushort)(candidates & -candidates) : candidates;
        Assert.True(host.Submit(0, option.Command, option.Argument, targets));
        Assert.Empty(host.VisitorStockSpent);
        host = Open(host.Capture());
        bool airborne = false;
        for (int tick = 0; tick < 2400 && host.LastHit?.Source != 0 && host.LastSense == null; tick++)
        {
            host.Advance();
            if (!airborne && host.Actors[0].VisitorJump != null)
            {
                airborne = true;
                Assert.Equal(0u, host.Actors[0].Actor.Conditions & 8);
                Assert.False(host.ActorModelOutput(0).Visible);
                host = Open(host.Capture());
            }
        }
        Assert.Equal(selected.Jump != null, airborne);
        if (selected.Inspect)
        {
            Assert.Equal(selected.Name, host.LastSense?.Title);
            Assert.Equal(visitor.Mp - selected.Cost, host.Actors[0].Actor.MagicPoints);
            return;
        }
        Assert.True(host.LastHit is { Source: 0, Target: >= 4 });
        if (selected.Meal != null)
        {
            Ff7BattleActorState defeated = host.Actors.Single(actor => actor.Actor.Slot == host.LastHit.Target);
            Assert.Equal(17, defeated.Identity);
            Assert.Equal(0u, defeated.Actor.HitPoints);
            Assert.False(defeated.Morphed);
            Assert.Empty(host.GuestMonsterDefeats);
        }
        else
        {
            Assert.True(host.LastHit.Damage.Damage > 0);
        }
        Assert.Null(host.Actors[0].VisitorJump);
        Assert.Equal(8u, host.Actors[0].Actor.Conditions & 8);
        Assert.Equal(visitor.Mp - selected.Cost, host.Actors[0].Actor.MagicPoints);
        int count = selected.Stock.HasValue ? 1 : 0;
        Assert.Equal(count, host.VisitorStockSpent.GetValueOrDefault(weapon));
        host = Open(host.Capture());
        host.Advance();
        Assert.Equal(count, host.VisitorStockSpent.GetValueOrDefault(weapon));
        if (selected.Jump is { Repeat: true })
        {
            for (int tick = 0; tick < 800 && host.Actors[0].VisitorJump == null; tick++)
            {
                host.Advance();
            }
            Assert.True(host.Actors[0].VisitorJump is { ActiveMenu: true } && host.Actors[0].VisitorGauge is { Active: true, Value: < 255 });
        }
        using CrossoverFf9Guest returned = new(ix!, source);
        returned.Spend(host.VisitorStockSpent);
        Assert.Equal(before - count, returned.Session.Progress.ItemCount(weapon));
    }

    [Fact]
    public void GuestChargesAreIndependentOfMpAndGroupUsesAndRejectCorruptRestoration()
    {
        CombatSpell choice = new("Spell", 4, new(new(CombatOperation.Damage), 6), 0)
        {
            Targets = new(TargetScope.SelectableGroup, false, false),
            Uses = 2,
            GroupUses = 1
        };
        BattleMagicPoints pool = new(20, 20, System.Collections.Immutable.ImmutableDictionary<int, CombatSpell>.Empty.Add(3, choice));
        pool.Validate();
        Assert.Equal(2, pool.Quote(3).Available);
        BattleMagicPoints once = pool.Spend(3, true);
        Assert.Equal(16, once.Current);
        Assert.Equal(1, once.Quote(3).Available);
        Assert.False(once.CanGroup(3));
        Assert.Throws<InvalidOperationException>(() => once.Spend(3, true));
        BattleMagicPoints twice = once.Spend(3, false);
        Assert.Equal(12, twice.Current);
        Assert.False(twice.Quote(3).Allowed);
        Assert.Throws<InvalidOperationException>(() => twice.Spend(3, false));
        Assert.Throws<InvalidDataException>(() => (once with { Uses = once.Uses.SetItem(3, 3) }).Validate());
        Assert.Throws<InvalidDataException>(() => (once with { GroupUses = once.GroupUses.SetItem(3, -1) }).Validate());
        Assert.True(pool.CanGroup(3));
        Assert.Equal(0, Ff7BattleProfile.StatusThreshold(0));
    }

    [Fact]
    public void ProfilesRoundTripEachBitAndPreserveUntranslatableSourceState()
    {
        foreach (ConditionMap profile in new[] { Ff7BattleProfile.Conditions, Ff8BattleProfile.Conditions, Ff9BattleProfile.Conditions })
        {
            for (int index = 0; index < 64; index++)
            {
                ulong mask = 1UL << index;
                Assert.Equal(profile.NativeMask & mask, profile.Write(profile.Read(mask)));
            }
        }
        for (int index = 0; index <= byte.MaxValue; index++)
        {
            Assert.Equal(index, Ff8BattleProfile.Elements(Ff8BattleProfile.Elements((byte)index)));
            Assert.Equal(index, Ff9BattleProfile.Elements(Ff9BattleProfile.Elements((byte)index)));
        }
        Assert.Equal(CombatElement.Shadow, Ff9BattleProfile.Elements((byte)128));
        Assert.Equal(CombatElement.Poison, Ff8BattleProfile.Elements((byte)16));
        Assert.Equal(CombatElement.Gravity, Ff7BattleProfile.Elements((ushort)32));
        Assert.Equal(0u, CrossoverFf9Affinity.SevenStatuses((uint)BattleCondition.Virus));
        Assert.Equal(0x8040, CrossoverFf9Affinity.ToEight(BattleCondition.Zombie, 0x8002));
    }

    [Fact]
    public void DirectTransferKeepsZombieAndFloatDefensesAndTheWeaponStatusRate()
    {
        CombatAffinities defense = new(CombatElement.Water, 0, 0, 0, 0, CombatCondition.Sleep, CombatCondition.Zombie | CombatCondition.Float, CombatCondition.Float | CombatCondition.AutoLife, CombatCondition.Regen) { OnHitChance = 19 };
        CrossoverVisitor guest = new("Visitor", 12, 340, 410, 8, 28, 19, 17, 15, 23, 12, 18, 8, 6, 14, false, false, defense, [], []);
        BattleCombatantDefinition resident = new() { ModelId = 0, WeaponId = 3, WeaponProfile = new(3, 0, 1, BattleWeaponCapabilities.Gunblade, 1), DrainPercent = 20 };
        BattleCombatantDefinition actor = GameWorld.BindVisitor(resident, guest, [], command => new(command, "Command", 0, 0));
        Assert.Equal(200, actor.NativeStatusResistances[6]);
        Assert.Equal(200, actor.NativeStatusResistances[8 + 13]);
        Assert.Equal(0x2010u, actor.NativeStatus1);
        Assert.True(actor.AutoRevive);
        Assert.True(actor.AutoRegen);
        Assert.Equal(3, actor.WeaponId);
        Assert.Equal(BattleWeaponCapabilities.None, actor.WeaponProfile!.Capabilities);
        Assert.Equal(0, actor.DrainPercent);
        Ff7BattleVisitor seven = Ff7Scene.PrepareBattleVisitor(0, guest, []);
        Assert.Equal(Ff7NativeBattleActionResolver.Sleep, seven.Stats.Equipment.AttackStatuses);
        Assert.Equal(5, seven.WeaponStatusThreshold);
    }

    [Fact]
    public void FieldMenuProjectsBothVisitorsAndOnlySpendsOnTheirHomeRecords()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVII, FFVIII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session seven = Ff7Session.NewGame(installation);
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        nine.Progress.Party.Members[1].Hp = 1;
        using GameAssets game = new(viii!);
        GameState bootstrap = ExpandedBattleEffectMatrixTests.PrepareField(viii!);
        GameSession session = new(bootstrap with { FieldId = 132, FieldName = "field_132", GlobalRandom = new(917) });
        session.RequestField(new FieldTransition(133, -105, -1751, 22, 128));
        session.SetDepartingFieldState(bootstrap.DepartingFieldState);
        using GameWorld world = new(session, viii!, sharedAssets: game);
        world.EnsureField();
        for (int callback = 0; callback < 60 && !world.Events.CanAcceptMovementInput; callback++)
        {
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        }
        Assert.True(world.Events.CanAcceptMovementInput);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(game);
        int cure = Enumerable.Range(1, 56).Single(id => catalog.MagicName(id) == "Cure");
        int potion = Enumerable.Range(1, 255).Single(id => catalog.ItemName(id) == "Potion");
        NativeCharacterVitals vitals = session.State.CharacterVitals!.ChangeMagicStock(0, cure, 3, MagicOperationReason.ScriptReward, out _);
        vitals = vitals with { Records = vitals.Records.Select(record => record with { MemberFlags = 1 }).ToArray(), CombatParty = [0, 1, 2] };
        session.SetCharacterVitals(vitals);
        session.SetEconomy(session.State.Economy!.AddItem(potion, 2, out _));
        int count = session.State.Economy!.Items.Single(stock => stock.ItemId == potion).Count;
        Ff7SessionSave initial = seven.Capture();
        CrossoverFf7Guest guest = new(installation, initial, 0);
        CombinedSessionSave saved = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff7 = guest.Apply(initial, 1, guest.Stats.MagicPoints, 0, 0),
            Ff9Payload = nine.Capture(),
            Mappings = [new(SessionGame.Ff8, 1, SessionGame.Ff7, 0, CharacterMappingAssociations.GuestProfile), new(SessionGame.Ff8, 2, SessionGame.Ff9, 1, CharacterMappingAssociations.GuestProfile)]
        }, GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(vitals) });
        world.ConfigureCrossover(() => saved, updated => saved = updated, () => installation, ix);
        MenuData Menu()
        {
            MenuData data = LiveMenuData.Build(session.State, catalog: catalog);
            world.ProjectFieldVisitors(data, catalog);
            return data;
        }
        MenuData before = Menu();
        Assert.Equal(guest.Name, before.Characters.Single(character => character.NativeId == 1).Name);
        Assert.Equal(nine.Progress.Party.Members[1].Level, before.Characters.Single(character => character.NativeId == 2).Level);
        Assert.Equal(1, before.Characters.Single(character => character.NativeId == 2).CurrentHp);
        Assert.True(world.Apply(new(PlayerActionKind.UseFieldItem, potion, Quantity: 1)).Accepted);
        Assert.True(world.Apply(new(PlayerActionKind.UseFieldMagic, 1, $"0:{cure}:2")).Accepted);
        MenuData after = Menu();
        Ff9Session restored = Ff9Session.Restore(resources, saved.Ff9Payload!, retainEffectGraphics: false);
        Assert.True(restored.Progress.Party.Members[1].Hp > 1);
        Assert.Equal(restored.Progress.Party.Members[1].Hp, after.Characters.Single(character => character.NativeId == 2).CurrentHp);
        Assert.True(saved.Ff7!.Progress.Characters[0].HitPoints > 1);
        Assert.Equal(saved.Ff7.Progress.Characters[0].HitPoints, after.Characters.Single(character => character.NativeId == 1).CurrentHp);
        Assert.Equal(count - 1, session.State.Economy!.Items.Single(stock => stock.ItemId == potion).Count);
        Assert.Equal(vitals.GetMagicCount(0, cure) - 1, session.State.CharacterVitals!.GetMagicCount(0, cure));
        Assert.Equal(vitals.Records[1].HitPoints, session.State.CharacterVitals.Records[1].HitPoints);
        Assert.Equal(vitals.Records[2].HitPoints, session.State.CharacterVitals.Records[2].HitPoints);
        Assert.Equal(vitals.Records[2].Junction.MagicJunctions, session.State.CharacterVitals.Records[2].Junction.MagicJunctions);
        int growthItem = Enumerable.Range(1, 255).First(id => catalog.FieldItem(id) is { Type: 20, SupportsCharacterUse: true });
        session.SetEconomy(session.State.Economy!.AddItem(growthItem, 1, out _));
        NativeEconomy held = session.State.Economy!;
        PlayerActionResult blocked = world.Apply(new(PlayerActionKind.UseFieldItem, growthItem, Quantity: 1));
        Assert.False(blocked.Accepted);
        Assert.True(blocked.PresentMenuRejection);
        Assert.Same(held, session.State.Economy);
        saved = saved with { Mappings = [new(SessionGame.Ff8, 1, SessionGame.Ff9, 1, CharacterMappingAssociations.GuestProfile)] };
        MenuCharacter reassigned = Menu().Characters.Single(character => character.NativeId == 1);
        Assert.Equal(restored.Progress.Party.Members[1].Hp, reassigned.CurrentHp);
        Assert.Equal(nine.CharacterName(nine.Progress.Party.Members[1]), reassigned.Name);
        saved = saved with { Mappings = [] };
        Assert.DoesNotContain(Menu().Characters, character => character.IsVisitor);
    }

    [Fact]
    public void OneHostTemplatePreservesDistinctVisitorChoicesAndHigherRanks()
    {
        Ff7BattleAttack attack = new(255, 255, 0, 0, 65535, 65535, 65535, 0x13, 17, 0x22, 8, 0, 255, 255, 0, 0, 1, 65535);
        SpellEffect effect = Ff7BattleProfile.DescribeSpell(attack)!.Value.Effect;
        CombatTargeting targets = new(TargetScope.Single, false, false);
        CombatSpell first = new("First", 2, new(effect, 10), 0) { Contact = new(effect, targets, 10, 0), SourceId = 40 };
        CombatSpell second = first with { Name = "Second", Cost = 3, SourceId = 45, DoubleCast = true };
        CombatSpell third = new("Third", 7, new(effect, 42), 1) { Contact = new(effect, targets, 42, 0), SourceId = 50 };
        CombatSpell unsupported = third with { Name = "No operation", Contact = null, SourceId = 55 };
        CrossoverVisitor guest = new("Visitor", 12, 340, 410, 8, 28, 19, 17, 15, 23, 12, 18, 8, 6, 14, false, false, Ff7BattleProfile.Affinities(default), [first, second, third, unsupported], []);
        Ff7VisitorMenu menu = Ff7Scene.PrepareBattleVisitor(2, guest, [new(5, attack)]).Commands;
        Assert.Equal(3, menu.Spells.Select(spell => spell.AttackId).Distinct().Count());
        Assert.Equal(new[] { "First", "Second", "Third" }, menu.Spells.Select(spell => menu.SpellNames[spell.AttackId]));
        Assert.Equal(new ushort[] { 2, 3, 7 }, menu.Spells.Select(spell => spell.Attack.CastingCost));
        Assert.Equal(42, menu.Spells[2].Attack.Power);
        Assert.All(menu.Spells, spell => Assert.Equal(attack.AttackEffect, spell.Attack.AttackEffect));
        Assert.Equal(menu.Spells[1].AttackId, Assert.Single(menu.DoubleCastSpells));
        Assert.Equal(unsupported.Name, Assert.Single(menu.Unavailable));
    }

    [Fact]
    public void VisitorsKeepTheirOwnMagicPointsStatusesAndEquipmentInBothHosts()
    {
        Ff7EquipmentEffects defense = new(0x40, 1, 2, 4, 8, 0, Ff7NativeBattleStatuses.Silence, Ff7NativeBattleStatuses.Haste, 0, null);
        CrossoverVisitor guest = new("Visitor", 12, 340, 410, 8, 28, 19, 17, 15, 23, 12, 18, 8, 6, 14, false, false, Ff7BattleProfile.Affinities(defense), [], []);
        BattleCombatantDefinition resident = new() { Id = "story", Name = "Story", IsPlayer = true, ModelId = 2, MagicRecordId = 2, EquipmentIds = [3], AutoRegen = true, Abilities = [BattleAbility.Draw] };
        BattleCombatantDefinition eight = GameWorld.BindVisitor(resident, guest, [], command => new(command, $"Command {command}", 0, 0));
        Assert.Equal(2, eight.ModelId);
        Assert.Equal(guest.Name, eight.Name);
        Assert.Equal(guest.Hp, eight.CurrentHp);
        Assert.Equal(guest.Mp, eight.MagicPoints!.Current);
        Assert.Empty(eight.EquipmentIds);
        Assert.False(eight.AutoRegen);
        Assert.Equal(2u, eight.NativeStatus1);
        Assert.Equal(200, eight.NativeStatusResistances[4]);
        Assert.Equal(new[] { 700, 850, 900, 1000, 800, 800, 800, 800 }, eight.ElementDefenses);
        Assert.Equal(new[] { BattleAbility.Attack, BattleAbility.Item }, eight.Abilities);
        Ff7BattleVisitor seven = Ff7Scene.PrepareBattleVisitor(2, guest, []);
        Assert.Equal(guest.Name, seven.Name);
        Assert.Equal(guest.Hp, seven.Hp);
        Assert.Equal(guest.Mp, seven.Mp);
        Assert.Equal(defense, seven.Stats.Equipment);
        Assert.Equal(guest.Magic, seven.Stats.Actor.Magic);
        Assert.Equal("Story", resident.Name);
        Assert.True(resident.AutoRegen);
    }

    [Fact]
    public void MatchingRequiresTheSameOperationElementAndStatusRegardlessOfVisualOrAbilityId()
    {
        SpellEffect fire = new(CombatOperation.Damage, CombatElement.Fire);
        SpellTemplate[] tiers = [new(fire, 12), new(fire, 27), new(fire, 48)];
        CombatSpell[] spells = [CombatSpell.Learn("First", 6, tiers[0], tiers), CombatSpell.Learn("Second", 10, tiers[1], tiers)];
        var catalog = new[]
        {
            (Id: 7, Effect: fire with { Elements = CombatElement.Ice }, Power: 12),
            (Id: 8, Effect: fire with { Conditions = CombatCondition.Poison }, Power: 12),
            (Id: 5, Effect: fire, Power: 24),
            (Id: 4, Effect: fire, Power: 8),
            (Id: 3, Effect: fire with { Operation = CombatOperation.Heal }, Power: 8)
        };
        var pairs = CombatSpell.Bind(spells, catalog, entry => new(entry.Effect, entry.Power));
        Assert.Equal(new[] { (4, 6), (5, 10) }, pairs.Select(pair => (pair.Host.Id, pair.Source.Cost)));
        var isolated = CombatSpell.Bind([spells[1]], catalog, entry => new(entry.Effect, entry.Power));
        Assert.Equal(5, Assert.Single(isolated).Host.Id);
        CombatSpell third = CombatSpell.Learn("Third", 24, tiers[2], tiers);
        Assert.Empty(CombatSpell.Bind([third], catalog, entry => new(entry.Effect, entry.Power)));
    }

    [Theory]
    [InlineData(SessionGame.Ff7, 0)]
    [InlineData(SessionGame.Ff7, 0x63)]
    [InlineData(SessionGame.Ff7, 0x5A)]
    [InlineData(SessionGame.Ff7, 0x5C)]
    [InlineData(SessionGame.Ff7, 0x5D)]
    [InlineData(SessionGame.Ff9, 0)]
    public void QueuedVisitorMagicSpendsOnceOnCompletionAndContinuesFromAPrivateFork(SessionGame source, int support)
    {
        bool repeat = support == 0x63;
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(root) && Directory.Exists(source == SessionGame.Ff7 ? vii : ix), "Select installed FFVIII and source resources.");
        using GameAssets game = new(root!);
        Ff7Installation? installation = source == SessionGame.Ff7 ? Ff7Installation.Discover(vii!) : null;
        using Ff7Session? seven = installation is null ? null : Ff7Session.NewGame(installation);
        using Ff9Resources? resources = source == SessionGame.Ff9 ? new(ix!) : null;
        Ff9Session? nine = resources is null ? null : Ff9Session.NewGame(resources, retainEffectGraphics: false);
        GameSession session = GameWorld.CreateColdProcess(game);
        session.StartNewGame();
        using GameWorld world = new(session, root!, sharedAssets: game);
        world.EnsureField();
        NativeCharacterVitals vitals = session.State.CharacterVitals!;
        CombinedSessionSave saved = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff7 = support > 0 ? LinkedCaster.WithSupport(installation!, seven!, summon: false, support: (byte)support) : seven?.Capture(),
            Ff9Payload = nine?.Capture(),
            Mappings = [new(SessionGame.Ff8, 0, source, seven is null ? 1 : 0, CharacterMappingAssociations.GuestProfile)]
        }, GameplaySaveSessionLoaderTests.Document(game, world: false));
        world.ConfigureCrossover(() => saved, updated => saved = updated, () => installation ?? throw new InvalidOperationException(), ix);
        BattleSession original = world.PrepareBattleEntry(512, 0, 0, BattleAtbMode.Normal).Battle;
        BattleCombatant caster = original.Combatants.First(actor => actor.IsPlayer);
        BattleMagicPoints pool = Assert.IsType<BattleMagicPoints>(caster.MagicPoints);
        BattleActionDefinition spell = original.ActionDefinitions.First(action => action.Ability == BattleAbility.Magic && action.Effect == BattleActionEffect.Damage && pool.Spells.ContainsKey(action.Id));
        if (repeat)
        {
            Assert.Equal(4, caster.MagicPoints!.ContactCount(spell.Id));
        }
        if (support == 0x5A)
        {
            Assert.NotNull(pool.Spells[spell.Id].AbsorbHp);
        }
        if (support == 0x5D)
        {
            Assert.True(pool.Spells[spell.Id].Steal);
            Assert.All(original.Combatants.Where(actor => !actor.IsPlayer), actor => Assert.NotNull(actor.NativeMug));
        }
        Assert.Null(caster.LoadoutRow);
        Assert.Empty(caster.MagicStocks);
        Assert.DoesNotContain(caster.NativeMagicSlots, stock => stock.Count > 0);
        Assert.Equal(0, original.GetMagicStockCapacity(caster.Id, spell.Id));
        Assert.Null(original.GetMagicJunctionOwner(caster.Id, spell.Id));
        for (int tick = 0; tick < 1200 && !original.ReadyPlayerCommandOrder.Contains(caster); tick++)
        {
            original.Tick();
        }
        BattleCombatant target = original.Combatants.First(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
        if (support == 0x5A)
        {
            caster.CurrentHp = caster.MaximumHp / 2;
        }
        int initialHp = caster.CurrentHp;
        BattleInput group = new(BattleInputKind.Action, ActorId: caster.Id, TargetId: target.Id, Ability: BattleAbility.Magic, ActionId: spell.Id) { GroupMagic = true };
        if (source == SessionGame.Ff9)
        {
            Assert.True(pool.CanGroup(spell.Id));
            List<BattleInput> selected = [];
            BattleHudController hud = new(original, (_, _) => Assert.Fail("Expected a magic command."), () => { }, () => { }, execute: selected.Add, readPresentationUi: BattleHudTestPresentation.Visible);
            hud.Choose(1);
            int index = hud.ActionChoices.ToList().FindIndex(choice => choice.Id == spell.Id);
            Assert.True(index >= 0);
            hud.Choose(index);
            Assert.NotNull(hud.GroupMagicHint);
            Assert.False(hud.SelectingTargetGroup);
            hud.Navigate(MenuInput.Alternate);
            Assert.True(hud.SelectingTargetGroup);
            hud.SelectTarget(target.Id, confirm: true);
            BattleInput request = Assert.Single(selected);
            Assert.True(request.GroupMagic);
            Assert.Equal(spell.Id, request.ActionId);
            original.QueueAction(request);
        }
        else
        {
            Assert.False(pool.CanGroup(spell.Id));
            Assert.Throws<InvalidOperationException>(() => original.QueueAction(group));
            original.QueueAction(caster.Id, target.Id, BattleAbility.Magic, spell.Id);
        }
        Assert.Equal(pool.Current, caster.MagicPoints!.Current);
        BattleSession resumed = original.ForkForContinuation();
        foreach (BattleSession active in new[] { original, resumed })
        {
            for (int tick = 0; tick < 1200 && active.Combatants[0].MagicPoints!.Current == pool.Current; tick++)
            {
                active.Tick();
            }
            int remaining = pool.Current - pool.Spells[spell.Id].Cost;
            Assert.Equal(remaining, active.Combatants[0].MagicPoints!.Current);
            Assert.Equal(remaining / pool.Spells[spell.Id].Cost, active.QuoteMagic(caster.Id, spell.Id).Available);
            if (support == 0x5C)
            {
                Assert.True(pool.Spells[spell.Id].FollowWithWeapon);
                for (int tick = 0; tick < 1200 && active.Combatants[0].IsBusy; tick++)
                {
                    active.Tick();
                }
                Assert.Equal(remaining, active.Combatants[0].MagicPoints!.Current);
                Assert.Equal(2, active.Events.Count(entry => entry.ActorId == caster.Id && entry.TargetId == target.Id && entry.Kind is "Damage" or "Miss"));
            }
            if (repeat)
            {
                Assert.Equal(4, active.Events.Count(entry => entry.ActorId == caster.Id && entry.TargetId == target.Id && entry.Kind == "Damage"));
                Assert.Equal(1, active.Combatants[0].MagicPoints!.ContactCount(spell.Id));
            }
            if (support == 0x5A)
            {
                Assert.True(active.Combatants[0].CurrentHp > initialHp);
            }
            Assert.Equal(vitals.GetMagicCount(0, spell.Id), active.MagicVitals!.GetMagicCount(0, spell.Id));
            Assert.Empty(active.MagicVitals!.MagicSystem.Reservations);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstalledNineInSevenUsesTheVisitorsSpellAndPaysItsMpCostThroughTheCastingCommand(bool duplicate)
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(ix), "Select installed FFVII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        using CrossoverFf9Guest visitors = new(ix!, nine.Capture());
        CrossoverVisitor profile = visitors.Read(1);
        if (duplicate)
        {
            CombatSpell learned = profile.Spells.First(choice => choice.Cost > 0 && choice.Template.Effect.Operation == CombatOperation.Damage);
            profile = profile with { Spells = [learned, learned with { Cost = 1, Name = "Alternative" }] };
        }
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleVisitor visitor = Ff7Scene.PrepareBattleVisitor(0, profile, Ff7NativeBattleSpells.Catalog(kernel));
        Assert.NotEmpty(visitor.Commands.Spells);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[324];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleSession host = new(formation, original.Progress with { Party = [0, 255, 255] }, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1, requestFlags: 4, animations: animations, battleVisitors: [visitor], guestEquipmentSlots: new HashSet<int> { 0 });
        Assert.Equal((uint)profile.Hp, host.Actors[0].Actor.HitPoints);
        for (int tick = 0; tick < 1800 && host.ReadyPlayer is null; tick++)
        {
            host.Advance();
        }
        Assert.Equal(0, host.ReadyPlayer);
        Ff7BattleCommandOption spell = host.PlayerMenuCommands(0).First(choice => choice.Command == Ff7BattleCommand.Magic && choice.Cost > 0 && choice.ValidTargets != 0 && (!duplicate || choice.DisplayName == "Alternative"));
        Assert.Contains(profile.Spells, choice => choice.Cost == spell.Cost);
        Assert.True(spell.GroupUses > 0);
        ushort target = (ushort)(spell.ValidTargets & ~0xF);
        Assert.True(host.Submit(0, spell.Command, spell.Argument, target, group: true));
        Assert.Equal(profile.Mp, host.Actors[0].Actor.MagicPoints);
        host = new(formation, original.Progress with { Party = [0, 255, 255] }, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1, snapshot: host.Capture(), animations: animations, battleVisitors: [visitor]);
        Assert.Equal(profile.Name, host.Name(0));
        for (int tick = 0; tick < 1800 && host.Actors[0].Actor.MagicPoints == profile.Mp; tick++)
        {
            host.Advance();
        }
        Assert.Equal(profile.Mp - spell.Cost, host.Actors[0].Actor.MagicPoints);
        visitors.Apply(1, profile.Hp, host.Actors[0].Actor.MagicPoints, 1, 1, 0, 0);
        Ff9Session returned = Ff9Session.Restore(resources, visitors.Capture(), retainEffectGraphics: false);
        Assert.Equal(profile.Mp - spell.Cost, returned.Progress.Party.Members[1].Mp);
        Assert.Equal(nine.Progress.Party.Members[1].Experience + 1, returned.Progress.Party.Members[1].Experience);
        byte[] payload = visitors.Capture();
        CrossoverFieldVisitors field = new([new(SessionGame.Ff7, 0, SessionGame.Ff9, 1, CharacterMappingAssociations.GuestProfile)], null, ix, () => payload, changed => payload = changed);
        Assert.False(field.CanEquipBracelet(0));
        Assert.Equal(profile.Hp, field.Read().Hp);
        field.SetFieldHitPoints(0, 1);
        Assert.Equal(1, field.Read().Hp);
        Assert.Equal(profile.Mp - spell.Cost, field.Profile(0)!.Mp);
        field.Recover(true);
        Ff9Session rested = Ff9Session.Restore(resources, payload, retainEffectGraphics: false);
        Assert.Equal(profile.MaxHp, rested.Progress.Party.Members[1].Hp);
        Assert.Equal(profile.MaxMp, rested.Progress.Party.Members[1].Mp);
    }

    [Fact]
    public void InstalledSevenAndNineVisitEightAndOnlyTheirHomeRecordsReceiveRewards()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVII, FFVIII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session seven = Ff7Session.NewGame(installation);
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        using GameAssets game = new(viii!);
        GameSession session = GameWorld.CreateColdProcess(game);
        session.StartNewGame();
        using GameWorld world = new(session, viii!, sharedAssets: game);
        world.EnsureField();
        nine.Machine.Globals[16] = 1;
        nine.Progress.Party.Members[0].Trance = 254;
        NativeCharacterVitals source = game.ReadNewGameCharacterVitals().AcquireGuardianForce(1).ToggleGuardianForceJunction(0, 1).Rest();
        source = source with { CombatParty = [0, 1, 255] };
        session.SetCharacterVitals(source);
        CombinedSessionSave saved = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff7 = seven.Capture(),
            Ff9Payload = nine.Capture(),
            Mappings = [new(SessionGame.Ff8, 0, SessionGame.Ff7, 0, CharacterMappingAssociations.GuestProfile), new(SessionGame.Ff8, 1, SessionGame.Ff9, 0, CharacterMappingAssociations.GuestProfile)]
        }, GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(source) });
        int commits = 0;
        world.ConfigureCrossover(() => saved, updated =>
        {
            saved = updated;
            commits++;
        }, () => installation, ix);
        BattleSession active = world.PrepareBattleEntry(512, 0, 0, BattleAtbMode.Normal).Battle;
        BattleCombatant[] visitors = active.Combatants.Where(actor => actor.IsPlayer).ToArray();
        Assert.Equal(2, visitors.Length);
        Assert.Equal(seven.Progress.Characters[0].Name, visitors[0].Name);
        Assert.Equal(nine.CharacterName(nine.Progress.Party.Members[0]), visitors[1].Name);
        Assert.All(visitors, actor => Assert.NotNull(actor.MagicPoints));
        BattleCombatant attacker = active.Combatants.First(actor => !actor.IsPlayer);
        Assert.True(visitors[0].Gauge.HasValue);
        Assert.Equal(new CombatGauge(254, false), visitors[1].Gauge);
        CombatGauge? before = visitors[0].Gauge;
        active.UpdateDamageGauge(visitors[1], visitors[0], visitors[0].MaximumHp / 2);
        Assert.Equal(before, visitors[0].Gauge);
        active.UpdateDamageGauge(attacker, visitors[0], visitors[0].MaximumHp / 2);
        Assert.True(visitors[0].Gauge!.Value.Value > before!.Value.Value);
        for (int attempt = 0; attempt < 10 && visitors[1].Gauge?.Active != true; attempt++)
        {
            active.UpdateDamageGauge(attacker, visitors[1], 1);
        }
        Assert.True(visitors[1].Gauge?.Active);
        BattleSession continuation = active.ForkForContinuation();
        Assert.Equal(visitors[0].Gauge, continuation.Combatants[0].Gauge);
        Assert.Equal(visitors[1].Gauge, continuation.Combatants[1].Gauge);
        Assert.True(continuation.Combatants[1].MagicPoints!.GaugeActive);
        for (int frame = 0; frame < 1800 && active.Outcome == BattleOutcome.Active; frame++)
        {
            BattleCombatant? player = active.ReadyPlayerCommandOrder.FirstOrDefault();
            BattleCombatant? enemy = active.Combatants.FirstOrDefault(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
            if (player is not null && enemy is not null)
            {
                enemy.CurrentHp = 1;
                active.QueueAttack(player.Id, enemy.Id);
            }
            active.Tick();
        }
        Assert.Equal(BattleOutcome.Victory, active.Outcome);
        BattleEncounterOccurrence occurrence = new("visiting-party", 512, world.BattleResources.FormationSourceHash(512), SceneKind.Field, session.State.FieldId, 0, new string('A', 64), null);
        session.SetPendingBattleEncounter(occurrence);
        BattleResult result = world.CaptureBattleOutcome(active, occurrence);
        Assert.Equal(0, commits);
        world.ApplyBattleResult(occurrence, result, admittedDefinition: active.ReadDefinition());
        Assert.Equal(1, commits);
        Assert.Empty(world.LastBattleRewards!.GuardianForceAbilityPoints);
        Assert.True(world.LastBattleRewards.VisitorAbilityPoints > 0);
        Assert.Equal(source.Records[0].Experience, session.State.CharacterVitals!.Records[0].Experience);
        Assert.Equal(source.Records[1].HitPoints, session.State.CharacterVitals!.Records[1].HitPoints);
        Assert.Equal(seven.Progress.Characters[0].Experience + world.LastBattleRewards.CharacterExperience[0], saved.Ff7!.Progress.Characters[0].Experience);
        Ff9Session returned = Ff9Session.Restore(resources, saved.Ff9Payload!, retainEffectGraphics: false);
        Assert.Equal(nine.Progress.Party.Members[0].Experience + world.LastBattleRewards.CharacterExperience[1], returned.Progress.Party.Members[0].Experience);
        Assert.Equal(visitors[1].CurrentHp, returned.Progress.Party.Members[0].Hp);
        Assert.Equal(0, returned.Progress.Party.Members[0].Trance);
        Assert.Equal(visitors[0].Gauge!.Value.Value, saved.Ff7.Progress.Characters[0].NativeRecord[15]);
        Assert.Throws<InvalidOperationException>(() => world.ApplyBattleResult(occurrence, result, admittedDefinition: active.ReadDefinition()));
        Assert.Equal(1, commits);
    }
}
