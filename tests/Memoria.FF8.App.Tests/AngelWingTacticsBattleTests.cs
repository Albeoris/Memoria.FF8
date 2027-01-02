using System.IO.Compression;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AngelWingTacticsBattleTests
{
    private const int Rinoa = 4;
    private const int HeroCaster = 10;
    private const byte Hero = 19;
    private const byte Quake = 17;
    private const uint AngelWing = 1u << ((int)NativeStatusId.AngelWing - 16);
    private const uint Invincible = 1u << ((int)NativeStatusId.Invincible - 16);
    private const uint Double = 1u << ((int)NativeStatusId.Double - 16);
    private const uint Triple = 1u << ((int)NativeStatusId.Triple - 16);
    private const uint DoubleAndTriple = Double | Triple;
    private static readonly byte[] StockedSpells = [1, 4, 7, Quake];

    [Fact]
    public void Authored_package_casts_with_each_status_combination_in_a_regular_battle()
    {
        string? archivePath = Environment.GetEnvironmentVariable("MEMORIA_FF8_ANGEL_WING_PACKAGE");
        Assert.SkipUnless(File.Exists(archivePath), "Set MEMORIA_FF8_ANGEL_WING_PACKAGE to the current Angel Wing Tactics package ZIP.");
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("angel-wing-authored-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "tactics");
            Directory.CreateDirectory(Path.Combine(package, "gameplay"));
            using (ZipArchive archive = ZipFile.OpenRead(archivePath!))
            {
                foreach (string path in new[] { "mod.json", AngelWingMods.PayloadPath })
                {
                    Assert.IsType<ZipArchiveEntry>(archive.GetEntry("payload/" + path)).ExtractToFile(Path.Combine(package, path));
                }
            }
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1\n");
            using GameResourceHost resources = new(directory, temporary.FullName, watch: false, resourceLanguage: "en", modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources);
            using BattleAssets actions = new(directory, resources.Resources);
            byte cure = ReadSpellId("Cure");
            using GameWorld world = StartBattle(directory, assets, resources, [.. StockedSpells, cure]);
            BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
            AngelWingPolicy policy = Assert.IsType<AngelWingPolicy>(battle.ReadDefinition().AngelWingPolicy);
            Assert.Equal(new[] { NativeStatusId.Reflect, NativeStatusId.Petrify, NativeStatusId.Petrifying }, policy.ExcludedUtilityStatuses);
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.ModelId == Rinoa);
            UseAngelWing(world, battle, caster, assets);
            BattleCombatant injured = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.ModelId == HeroCaster);
            foreach (BattleCombatant ally in battle.Combatants.Where(actor => actor.IsPlayer && actor.IsAlive))
            {
                ally.CurrentHp = ally == injured ? ally.MaximumHp / 2 : ally.MaximumHp;
            }
            BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive && actor.IsAlive && !actor.Untargetable).ToArray();
            Assert.True(enemies.Length >= 3);
            foreach (BattleCombatant enemy in enemies)
            {
                enemy.CurrentHp = enemy.MaximumHp;
                enemy.SetNativeElementDefenses(Enumerable.Repeat(895, 8).ToArray());
            }

            AngelWingSpellSlot[] none = [AngelWingSpellSlot.Attack];
            AngelWingSpellSlot[] doubleOnly = [AngelWingSpellSlot.AllyUtility, AngelWingSpellSlot.Attack];
            AngelWingSpellSlot[] tripleOnly = [AngelWingSpellSlot.AllyUtility, AngelWingSpellSlot.Attack, AngelWingSpellSlot.Attack];
            CheckPlan(0, none);
            CheckPlan(Double, doubleOnly);
            CheckPlan(Triple, tripleOnly);
            CheckPlan(DoubleAndTriple, tripleOnly);
            foreach (BattleCombatant enemy in enemies)
            {
                int defense = enemy == enemies[0] ? 800 : 890;
                enemy.SetNativeElementDefenses([defense, defense, defense, 900, 900, 900, 900, 900]);
            }
            enemies[0].CurrentHp = 1;
            CheckPlan(Triple, tripleOnly, defeatedTarget: enemies[0].Id);

            byte ReadSpellId(string name) => checked((byte)Assert.Single(actions.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Id);

            void CheckPlan(uint statuses, AngelWingSpellSlot[] expected, string? defeatedTarget = null)
            {
                BattleSession branch = battle.ForkForContinuation();
                BattleCombatant rinoa = Assert.Single(branch.Combatants, actor => actor.Id == caster.Id);
                rinoa.NativeStatus1 = (rinoa.NativeStatus1 & ~DoubleAndTriple) | statuses;
                rinoa.Atb = BattleSession.AtbMaximum;
                int firstEvent = branch.Events.Count;
                branch.Tick();
                AngelWingTacticCast[] plan = (branch.ActiveAction?.AngelWingCasts ??
                    Assert.Single(branch.QueuedActions, command => command.ActorId == rinoa.Id).AngelWingCasts).ToArray();
                Assert.Equal(expected, plan.Select(cast => cast.Slot));
                Assert.Equal(plan.Length, plan.Select(cast => cast.SpellId).Distinct().Count());
                if (expected.Contains(AngelWingSpellSlot.AllyUtility))
                {
                    Assert.Equal(cure, plan[0].SpellId);
                    Assert.Equal(injured.Id, plan[0].Anchor.ActorId);
                }
                if (defeatedTarget is not null)
                {
                    Assert.All(plan.Skip(1), cast => Assert.Equal(defeatedTarget, cast.Anchor.ActorId));
                }

                for (int frame = 0; frame < 900 && rinoa.IsBusy; frame++)
                {
                    branch.Tick();
                }
                Assert.False(rinoa.IsBusy);
                string[] expectedSpells = plan.Select(cast => Assert.Single(actions.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.Id == cast.SpellId).NativeAction!.Name!).Order().ToArray();
                BattleEvent[] contacts = branch.Events.Skip(firstEvent).Where(entry => entry.Kind == "EffectContact" && entry.ActorId == rinoa.Id).ToArray();
                string[] presentedSpells = contacts.Select(entry => entry.Message).Distinct().Order().ToArray();
                Assert.True(expectedSpells.SequenceEqual(presentedSpells), $"Expected [{string.Join(", ", expectedSpells)}], received [{string.Join(", ", presentedSpells)}]. " +
                    string.Join(", ", branch.Combatants.Where(actor => !actor.IsPlayer).Select(actor => $"{actor.Name} {actor.CurrentHp}/{actor.MaximumHp}")));
                if (defeatedTarget is not null)
                {
                    Assert.False(branch.Combatants.Single(actor => actor.Id == defeatedTarget).IsAlive);
                    Assert.Single(contacts, entry => entry.TargetId == defeatedTarget);
                }
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Activating_Angel_Wing_replaces_active_Hero_when_the_policy_blocks_Invincible(bool enabled)
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("angel-wing-hero-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            WriteTacticsPackage(mods, Rules, enabled);
            using GameResourceHost resources = new(directory, temporary.FullName, watch: false, resourceLanguage: "en", modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources);
            using GameWorld world = StartBattle(directory, assets, resources);
            BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
            BattleCombatant rinoa = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.ModelId == Rinoa);
            BattleCombatant itemCaster = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.ModelId == HeroCaster);
            WaitForEntry(world, battle);
            foreach (BattleCombatant enemy in battle.Combatants.Where(actor => !actor.IsPlayer))
            {
                enemy.Suspended = true;
            }
            itemCaster.Atb = BattleSession.AtbMaximum;
            battle.QueueAction(itemCaster.Id, rinoa.Id, BattleAbility.Item, Hero);
            for (int frame = 0; frame < 600 && (itemCaster.IsBusy || rinoa.IsBusy); frame++)
            {
                battle.Tick();
            }
            Assert.False(itemCaster.IsBusy);
            Assert.False(rinoa.IsBusy, string.Join(" | ", battle.Events.TakeLast(8).Select(entry => entry.Message)));
            Assert.NotEqual(0u, rinoa.NativeStatus1 & Invincible);
            Assert.True(rinoa.ReceivedInvincibility);

            UseAngelWing(world, battle, rinoa, assets, expected: enabled);

            Assert.Equal(!enabled, (rinoa.NativeStatus1 & Invincible) != 0);
            Assert.True(rinoa.ReceivedInvincibility);
            if (enabled)
            {
                Assert.Equal(-1111, rinoa.NativeStatusTimers[(int)NativeStatusId.Invincible - 16]);
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(Triple)]
    [InlineData(DoubleAndTriple)]
    public void Concurrent_Meteor_copies_the_completed_battle_draw_and_finishes_with_Cure(uint statuses)
    {
        const int width = 416;
        const int height = 240;
        PixelBounds projection = ViewportLayout.Fit(320, 240, width, height);
        BattleSceneVisibleArea area = BattleSceneVisibleArea.FromViewport(width, height, projection.X, projection.Y, projection.Width, projection.Height);
        using IDisposable visibleArea = BattleSceneVisibleArea.Begin(area);
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("angel-wing-scene-copy-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            WriteTacticsPackage(mods, """
                {
                  "schemaVersion": 1,
                  "policy": {
                    "sequences": [
                      { "requiredStatuses": [], "slots": ["Attack"] },
                      { "requiredStatuses": ["Triple"], "slots": ["AllyUtility", "Attack"] },
                      { "requiredStatuses": ["Double", "Triple"], "slots": ["AllyUtility", "Attack"] }
                    ],
                    "elements": ["Fire", "Ice", "Lightning"],
                    "enemyStatusResistanceBelowPercent": 100,
                    "allyMissingHpAbovePercent": 20,
                    "preferDifferentEnemies": true,
                    "blockedIncomingStatuses": []
                  }
                }
                """, enabled: true);
            using GameResourceHost resources = new(directory, temporary.FullName, watch: false, resourceLanguage: "en", modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources);
            using BattleAssets actions = new(directory, resources.Resources);
            BattleActionDefinition cure = Assert.Single(actions.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.NativeAction?.Name == "Cure");
            BattleActionDefinition meteor = Assert.Single(actions.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.NativeAction?.Name == "Meteor");
            using GameWorld world = StartBattle(directory, assets, resources, [checked((byte)cure.Id), checked((byte)meteor.Id)]);
            BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.ModelId == Rinoa);
            UseAngelWing(world, battle, caster, assets);
            BattleCombatant injured = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.ModelId == HeroCaster);
            foreach (BattleCombatant ally in battle.Combatants.Where(actor => actor.IsPlayer && actor.IsAlive))
            {
                ally.CurrentHp = ally == injured ? ally.MaximumHp / 2 : ally.MaximumHp;
            }

            caster.NativeStatus1 |= statuses;
            caster.Atb = BattleSession.AtbMaximum;
            int firstEvent = battle.Events.Count;
            battle.Tick();
            Assert.Equal(new[] { cure.Id, meteor.Id }, battle.ActiveAction!.AngelWingCasts.Select(cast => (int)cast.SpellId));
            BattleSession? continuation = null;
            long? capturedSource = null;
            BattleRenderer renderer = new(width, height, projection);
            bool renderedCapture = false;
            for (int frame = 0; frame < 900 && caster.IsBusy; frame++)
            {
                NativeBattlePreparedPresentation previous = battle.PreparedPresentation!;
                battle.Tick();
                continuation?.Tick();
                NativeBattlePreparedPresentation prepared = battle.PreparedPresentation!;
                NativeBattleConcurrentEffectVisual? layer = prepared.ConcurrentEffects.SingleOrDefault(effect => effect.EffectId == meteor.NativeAction!.MagicId);
                if (layer is null)
                {
                    continue;
                }

                if (capturedSource is null && layer.Primitives.LastCommands.Select(command => command.Command.SceneCapture?.ReplaySourceId).FirstOrDefault(id => id.HasValue) is long source)
                {
                    Assert.Equal(area, layer.Primitives.SceneReplaySources![source].VisibleArea);
                    Assert.Same(previous.Primitives.SceneReplaySources![source], layer.Primitives.SceneReplaySources[source]);
                    capturedSource = source;
                    continuation = battle.ForkForContinuation();
                }
                if (!renderedCapture && capturedSource is long id && layer.Primitives.LastTextureSnapshots is { } snapshots && snapshots.Any(snapshot => snapshot.SceneCopies?.Any(region => region.Capture.ReplaySourceId == id) == true))
                {
                    Assert.DoesNotContain(id, prepared.Primitives.SceneReplaySources!.Keys);
                    Assert.Contains(id, layer.Primitives.SceneReplaySources!.Keys);
                    NativeBattlePreparedPresentation restored = continuation!.PreparedPresentation!;
                    byte[] expected = Render(prepared).ToArray();
                    byte[] actual = Render(restored);
                    Assert.Equal(expected, actual);
                    Assert.True(renderer.DrawnTriangles > 0);
                    renderedCapture = true;
                }
            }

            Assert.False(caster.IsBusy);
            Assert.True(renderedCapture, "The concurrent Meteor must sample its retained scene copy.");
            string[] contacts = battle.Events.Skip(firstEvent).Where(entry => entry.Kind == "EffectContact" && entry.ActorId == caster.Id).Select(entry => entry.Message).ToArray();
            Assert.Single(contacts, spell => spell == "Cure");
            Assert.Equal(10, contacts.Count(spell => spell == "Meteor"));
            Assert.Equal(contacts, continuation!.Events.Skip(firstEvent).Where(entry => entry.Kind == "EffectContact" && entry.ActorId == caster.Id).Select(entry => entry.Message));

            byte[] Render(NativeBattlePreparedPresentation presentation)
            {
                return renderer.RenderNativePrimitiveFrame(presentation.Primitives, presentation.Textures, capabilities: presentation.PrimitiveCapabilities, textureWindowCache: presentation.TextureWindows, uiFrame: presentation.UiFrame, uiTexture: actions.ReadNativePcUiIcons().Resolve, effectTextureSource: actions.EffectTextureSource, concurrentEffects: presentation.ConcurrentEffects);
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Installed_Angel_Wing_battle_applies_the_selected_rules(bool enabled)
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("angel-wing-rules-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            WriteTacticsPackage(mods, Rules, enabled);
            using GameResourceHost resources = new(directory, temporary.FullName, watch: false, resourceLanguage: "en", modLocations: new(mods, [mods], mods, mods));
            Assert.Equal(enabled, resources.GameplayPolicy.AngelWingPolicy is not null);
            using GameAssets assets = new(directory, resources: resources.Resources);
            byte[] selectedSpells = enabled ? StockedSpells[..3] : StockedSpells;
            using GameWorld world = StartBattle(directory, assets, resources, selectedSpells);
            BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
            Assert.Equal(enabled, battle.ReadDefinition().AngelWingPolicy is not null);
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.ModelId == Rinoa);
            UseAngelWing(world, battle, caster, assets);
            BattleCombatant itemCaster = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.ModelId == HeroCaster);
            BattleActionDefinition hero = Assert.Single(battle.ReadDefinition().ActionDefinitions, action => action.Ability == BattleAbility.Item && action.Id == Hero);
            Assert.True(BattleSession.IsInvincibilityItem(hero));
            if (enabled)
            {
                CheckHeroImmunity(battle, itemCaster, caster, hero);
                itemCaster.Atb = 0;
                BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive && actor.IsAlive && !actor.Untargetable).ToArray();
                Assert.True(enemies.Length >= 2);
                for (int index = 0; index < enemies.Length; index++)
                {
                    int[] defenses = Enumerable.Repeat(900, 8).ToArray();
                    if (index == 0)
                    {
                        defenses[0] = defenses[1] = 895;
                    }
                    if (index == 1)
                    {
                        defenses[2] = 895;
                    }
                    enemies[index].SetNativeElementDefenses(defenses);
                }
            }
            else
            {
                Assert.True(battle.CanReceiveInvincibility(caster, hero.NativeAction!));
            }
            caster.NativeStatus1 |= DoubleAndTriple;
            int? overlappingEffect = null;
            if (enabled)
            {
                AngelWingPolicy policy = Assert.IsType<AngelWingPolicy>(battle.ReadDefinition().AngelWingPolicy);
                AngelWingTacticCast[] planned = battle.PlanAngelWingTactics(caster, policy).ToArray();
                Assert.Equal(3, planned.Length);
                Assert.NotEqual(planned[0].Anchor.ActorId, planned[1].Anchor.ActorId);
                Assert.Contains(planned[2].Anchor.ActorId, planned.Take(2).Select(cast => cast.Anchor.ActorId));
                overlappingEffect = Assert.Single(battle.ReadDefinition().ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.Id == planned[2].SpellId).NativeAction!.MagicId;
            }
            caster.Atb = BattleSession.AtbMaximum;
            Assert.False(battle.CanChoosePlayerCommand(caster.Id));

            int eventsBefore = battle.Events.Count;
            int completed = 0;
            int lastConcurrentFrame = -1;
            int firstOverlapFrame = -1;
            int contactsBeforeOverlap = 0;
            BattleSession? restored = null;
            for (int frame = 0; frame < 850; frame++)
            {
                battle.Tick();
                restored?.Tick();
                int contacts = battle.Events.Skip(eventsBefore).Count(entry => entry is { Kind: "EffectContact", ActorId: { } owner } && owner == caster.Id);
                if (battle.PreparedPresentation is { } prepared && battle.Presentation?.Graphics.OriginalEffect?.Binding.Effect is { } primary)
                {
                    if (!enabled)
                    {
                        Assert.Empty(prepared.ConcurrentEffects);
                    }
                    else if (prepared.Primitives.LastCommands.Count > 0 && prepared.ConcurrentEffects.Any(effect => effect.EffectId != primary && effect.Primitives.LastCommands.Count > 0))
                    {
                        lastConcurrentFrame = frame;
                        if (restored is null)
                        {
                            restored = battle.ForkForContinuation();
                            Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(battle.Capture()), JsonSerializer.SerializeToElement(restored.Capture())));
                        }
                    }
                    if (primary == overlappingEffect && firstOverlapFrame < 0)
                    {
                        firstOverlapFrame = frame;
                        contactsBeforeOverlap = contacts;
                    }
                }
                if (contacts > 0 && !caster.IsBusy)
                {
                    completed = contacts;
                    break;
                }
            }
            Assert.True(completed > 0, "Angel Wing did not complete an autonomous cast.");
            Assert.All(selectedSpells, spell => Assert.Equal(2, Assert.Single(caster.MagicStocks, item => item.Id == spell).Count));
            if (enabled)
            {
                Assert.NotNull(restored);
                Assert.True(firstOverlapFrame > lastConcurrentFrame, "The elemental spell that shares an enemy must follow the disjoint elemental effects.");
                Assert.True(contactsBeforeOverlap >= 2 && completed > contactsBeforeOverlap, "Both the concurrent group and the overlapping spell must deliver contacts.");
                Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(battle.Capture()), JsonSerializer.SerializeToElement(restored.Capture())));
                CheckHeroImmunity(restored, restored.Combatants.Single(actor => actor.Id == itemCaster.Id), restored.Combatants.Single(actor => actor.Id == caster.Id), hero);
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    internal static void WriteTacticsPackage(string mods, string rules, bool enabled)
    {
        string package = Path.Combine(mods, "Memoria", "fixture-tactics");
        Directory.CreateDirectory(Path.Combine(package, "gameplay"));
        File.WriteAllText(Path.Combine(package, "mod.json"), """
            {
              "id": "fixture-tactics",
              "name": "Angel Wing fixture",
              "package": "Memoria",
              "requiresExplicitEnable": true,
              "description": { "en": "Controlled test policy." }
            }
            """);
        File.WriteAllText(Path.Combine(package, AngelWingMods.PayloadPath), rules);
        if (enabled)
        {
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1\n");
        }
    }

    private static GameWorld StartBattle(string directory, GameAssets assets, GameResourceHost resources, IReadOnlyList<byte>? stockedSpells = null)
    {
        GameSession initial = GameWorld.CreateColdProcess(assets);
        initial.StartNewGame();
        using (GameWorld boot = new(initial, directory, resources: resources.Resources, sharedAssets: assets))
        {
            boot.EnsureField();
            initial.SetEventState(boot.Events.Capture());
        }
        GameState field = initial.State with
        {
            FieldId = 133,
            FieldName = "cavern-component",
            EventState = null,
            DepartingFieldState = initial.State.EventState,
            FieldLoadContext = null,
            FieldRequestPacket = null
        };
        NativeSavedBattleFlags flags = field.SavedBattleFlags ?? assets.ReadNewGameSavedBattleFlags();
        GameSession session = new(field with { SavedBattleFlags = flags with { Value = (byte)(flags.Value | 0x30) } });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        GameWorld world = new(session, directory, resources: resources.Resources, sharedAssets: assets, modelOverrides: resources);
        try
        {
            world.EnsureField();
            world.Apply(new(PlayerActionKind.Wait, Frames: 4));
            NativeCharacterVitals vitals = (session.State.CharacterVitals! with { CombatParty = [0, 1, 2] }).WithExtendedRoster(true).Rest();
            NativeCharacterVital[] records = vitals.Records.Select(record => record with
            {
                MemberFlags = (ushort)(record.MemberFlags | 1),
                BonusSources = null,
                HitPointBonus = 2400,
                HitPoints = new(1200, 1200),
                Status = 0
            }).ToArray();
            for (int row = 0; row < Rinoa; row++)
            {
                records[row] = records[row] with { HitPoints = new(0, 0), Status = 1 };
            }
            NativeMagicStock[] stock = records[Rinoa].MagicInventory.Select(_ => new NativeMagicStock(0, 0)).ToArray();
            IReadOnlyList<byte> selectedSpells = stockedSpells ?? StockedSpells;
            for (int index = 0; index < selectedSpells.Count; index++)
            {
                stock[index] = new(selectedSpells[index], 2);
            }
            records[Rinoa] = records[Rinoa] with { HitPoints = new(1, 1), MagicInventory = stock };
            uint itemsCommand = checked((uint)(20 + vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)4)));
            records[HeroCaster] = records[HeroCaster] with { Junction = records[HeroCaster].Junction with { Commands = itemsCommand } };
            NativeEconomy economy = session.State.Economy!;
            NativeItemStock[] items = economy.Items.ToArray();
            int heroIndex = Array.FindIndex(items, item => item.ItemId == Hero);
            items[heroIndex >= 0 ? heroIndex : Array.FindIndex(items, item => item.ItemId == 0)] = new(Hero, 2);
            session.SetEconomy(economy with { Items = items });
            byte[] party = Enumerable.Range(0, 11).Select(row => (byte)row).ToArray();
            session.SetCharacterVitals((vitals with { Records = records }).WithBattleParty(party, party.Length));
            world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { BattleAllyCount = party.Length, AdditionalEnemies = 2 });
            string source = world.Events.Capture().GetProperty("ProgramHash").GetString()!;
            session.SetRandomEncounters(new(true, NativeRandomEncounterState.FromColdProcess(), new(SceneKind.Field, 133, world.Events.Frame, 0, source)));
            world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased));
            return world;
        }
        catch
        {
            world.Dispose();
            throw;
        }
    }

    private static void WaitForEntry(GameWorld world, BattleSession battle)
    {
        for (int frame = 0; frame < 300 && !battle.NativeEntryReady; frame++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick, Frames: 1));
        }
        Assert.True(battle.NativeEntryReady);
    }

    private static void UseAngelWing(GameWorld world, BattleSession battle, BattleCombatant caster, GameAssets assets, bool expected = true)
    {
        using BattleAssets actions = new(assets.GameDirectory, assets.Resources);
        BattleNativeAction limit = Assert.Single(actions.NativeActions, action => action is { Command: 19, KernelSection: 25, Statuses1: AngelWing });
        WaitForEntry(world, battle);
        caster.Atb = BattleSession.AtbMaximum;
        Assert.True(battle.CanChoosePlayerCommand(caster.Id), $"Rinoa HP {caster.CurrentHp}, statuses {caster.NativeStatus0:X}/{caster.NativeStatus1:X}, ready {caster.IsReady}, busy {caster.IsBusy}.");
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, execute: input => world.ApplyBattleInput(input));
        hud.SelectParty(caster.Id);
        hud.SetNativeCommandButtons(0x2000);
        Assert.Equal(BattleAbility.LimitBreak, hud.Commands[0]);
        hud.Choose(0);
        Assert.Equal(limit.ActionId, Assert.Single(hud.ActionChoices).NativeAction!.ActionId);
        hud.Choose(0);
        Assert.Equal(caster.Id, Assert.Single(hud.Targets).Id);
        hud.Attack();
        for (int frame = 0; frame < 400 && caster.IsBusy; frame++)
        {
            battle.Tick();
        }
        Assert.False(caster.IsBusy);
        Assert.Equal(expected, (caster.NativeStatus1 & AngelWing) != 0);
    }

    private static void CheckHeroImmunity(BattleSession battle, BattleCombatant itemCaster, BattleCombatant target, BattleActionDefinition hero)
    {
        itemCaster.Atb = BattleSession.AtbMaximum;
        Assert.False(battle.CanReceiveInvincibility(target, hero.NativeAction!));
        Assert.False(battle.CanUseInvincibilityItem(itemCaster, hero, target));
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction(itemCaster.Id, target.Id, BattleAbility.Item, Hero));
        Assert.Equal(2, Assert.Single(battle.Items, item => item.Id == Hero).Count);
        Assert.False(target.ReceivedInvincibility);
        Assert.DoesNotContain(battle.QueuedActions, command => command.ActorId == itemCaster.Id && command.Ability == BattleAbility.Item);
    }

    private const string Rules = """
        {
          "schemaVersion": 1,
          "policy": {
            "sequences": [
              { "requiredStatuses": [], "slots": ["Attack"] },
              { "requiredStatuses": ["Double", "Triple"], "slots": ["ElementalAttack", "ElementalAttack", "ElementalAttack", "Attack"] }
            ],
            "elements": ["Fire", "Ice", "Lightning"],
            "enemyStatusResistanceBelowPercent": 100,
            "allyMissingHpAbovePercent": 20,
            "preferDifferentEnemies": true,
            "blockedIncomingStatuses": ["Invincible"]
          }
        }
        """;
}
