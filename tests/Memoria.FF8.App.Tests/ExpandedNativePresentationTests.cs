using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ExpandedNativePresentationTests
{
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(11)]
    public void Installed_presentation_uses_the_owning_device_and_full_typed_roster(ushort effect)
    {
        VerifyScenario(effect, effect == 7 ? MegaPhoenixScenario : world => CreateScenario(world, effect));
    }

    [Fact]
    public void Installed_cinematic_branch_reads_the_live_typed_participant_status()
    {
        VerifyScenario(233, ArmadodoScenario);
    }

    [Theory]
    [InlineData(130, 11)]
    [InlineData(226, 6)]
    public void Installed_enemy_effect_delivers_every_scheduled_contact(ushort effect, int contacts)
    {
        VerifyScenario(effect, world => EnemyScenario(world, effect), contacts);
    }

    [Fact]
    public void Installed_breath_keeps_captured_body_triangles_live_for_all_fibres()
    {
        VerifyScenario(129, world => EnemyScenario(world, 129));
    }

    [Fact]
    public void Installed_mad_rush_finishes_every_target_act()
    {
        VerifyScenario(273, MadRushScenario, requireQuiescence: false);
    }

    [Fact]
    public void Installed_boomerang_sword_crosses_every_prepared_actor()
    {
        VerifyScenario(304, world => EnemyScenario(world, 304));
    }

    [Fact]
    public void Installed_gravity_bomb_draws_and_delivers_both_native_contacts()
    {
        using RemasteredGameDataSource source = OpenSelectedLooseBattleResources();
        VerifyScenario(311, GravityBombScenario, expectedContacts: 2, selectedResources: new ResourceService(source, "en"));
    }

    [Fact]
    public void Selected_loose_Full_Cure_Slots_draws_and_reaches_all_native_contacts()
    {
        using RemasteredGameDataSource source = OpenSelectedLooseBattleResources();
        NativeBattleSlotsContinuationTests.VerifySupportSlots(51, 280, new ResourceService(source, "en"));
    }

    [Fact]
    public void Installed_heartbreak_draws_and_delivers_its_native_contact()
    {
        using RemasteredGameDataSource source = OpenSelectedLooseBattleResources();
        VerifyScenario(31, HeartbreakScenario, expectedContacts: 1, selectedResources: new ResourceService(source, "en"));
    }

    internal static RemasteredGameDataSource OpenSelectedLooseBattleResources()
    {
        string directory = TestResources.GameDirectory;
        string[] paths = ["data/lang-en/battle.fl", "data/lang-en/battle.fi", "data/lang-en/battle.fs", "data/lang-en/main.fl", "data/lang-en/main.fi", "data/lang-en/main.fs", "data/magic.fl", "data/magic.fi", "data/magic.fs"];
        string looseRoot = Path.Combine(directory, "DEMASTER_EXP");
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")) && paths.All(path => File.Exists(Path.Combine(looseRoot, path))), "Select an installed Remastered profile with loose battle, main and magic archives.");
        RemasteredGameDataSource source = new(directory, "en");
        source.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile(path, path, 1, () => File.OpenRead(Path.Combine(looseRoot, path)))));
        source.SealLooseData();
        return source;
    }

    [Fact]
    public void Installed_morph_preserves_its_self_context_without_publishing_an_impact()
    {
        VerifyScenario(172, world => EnemyScenario(world, 172), expectedContacts: 0);
    }

    [Fact]
    public void Installed_BGH251F2_death_keeps_its_self_context_without_publishing_an_impact()
    {
        VerifyScenario(298, world => EnemyScenario(world, 298), expectedContacts: 0);
    }

    [Fact]
    public void Installed_red_giant_death_drains_its_dissolve_without_publishing_an_impact()
    {
        VerifyScenario(316, world => EnemyScenario(world, 316), expectedContacts: 0);
    }

    [Theory]
    [InlineData(71, 1)]
    [InlineData(72, 5)]
    [InlineData(73, 11)]
    public void Installed_blue_magic_publishes_its_learned_native_limit(ushort effect, int contacts)
    {
        VerifyScenario(effect, world => BlueMagicScenario(world, effect), contacts);
    }

    [Fact]
    public void Installed_level_death_publishes_all_enemy_blue_magic_contacts()
    {
        VerifyScenario(74, world => BlueMagicScenario(world, 74), 5);
    }

    private static void VerifyScenario(ushort effect, Func<GameWorld, DiagnosticBattleRequest> createScenario, int expectedContacts = 11, bool requireQuiescence = true, ResourceService? selectedResources = null)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory, resources: selectedResources);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        GameWorld world = new(session, directory, resources: selectedResources, sharedAssets: assets);
        try
        {
            DiagnosticBattleRequest request = createScenario(world);
            DiagnosticBattleDriverRecipe driver = request.Driver!;
            BattleSession battle = world.StartDiagnosticBattle(request);
            string? focalActor = driver.EnemyTrigger?.ActorId ?? driver.Input.ActorId;
            List<BattleDiagnosticEffectDispatch> dispatches = [];
            if (driver.EnemyTrigger is not null)
            {
                battle.DiagnosticEffectDispatched += dispatches.Add;
            }
            for (int tick = 0; tick < 1200 && !RecreateGame.DiagnosticCommandReady(battle, driver); tick++)
            {
                if (battle.NativeEntryReady && battle.ObserveDiagnosticDrainBlockers().Count == 0)
                {
                    battle.AdvanceTurn();
                }
                battle.Tick();
            }
            Assert.True(RecreateGame.DiagnosticCommandReady(battle, driver));
            if (driver.LimitSelection is { } selection)
            {
                BattleDiagnosticLimitSelectionReceipt chosen = battle.SelectDiagnosticLimit(driver.Input.ActorId!, selection);
                Assert.True(chosen.Accepted);
                Assert.Equal(3, chosen.CommandOwner);
                Assert.Equal((byte)15, chosen.Command);
            }
            if (driver.EnemyAbility is { } enemy)
            {
                battle.SubmitDiagnosticEnemyAbility(driver.Input.ActorId!, enemy, driver.ExpectedEffect);
            }
            else
            {
                driver.EnemyTrigger?.Prepare(battle);
                world.ApplyBattleInput(driver.Input);
            }
            BattleScenePresentation scene = new(world.BattleResources, battle.ReadDefinition());
            bool rendered = false;
            bool entered = false;
            long? token = null;
            BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            for (int tick = 0; tick < 1400 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0 || battle.GuardianForceCasts.Count != 0 || battle.ObserveDiagnosticDrainBlockers().Count != 0); tick++)
            {
                battle.Tick();
                bool current = process.Graphics.OriginalEffect?.RequestedEffect == effect;
                entered |= current;
                if (current)
                {
                    token ??= process.ActiveActionToken;
                }
                if (!requireQuiescence && token is long focal && process.IsActionComplete(focal))
                {
                    break;
                }
                if (effect == 6 && !rendered && current &&
                    battle.PreparedPresentation is { } prepared && prepared.Primitives.LastCommands.Any(command => command.DrawMode.TexturePage is ushort page && (page & 0x180) == 0x100))
                {
                    Assert.Equal(NativeBattlePcDirectTextureFormat.Rgb555, prepared.PrimitiveCapabilities?.DirectTextureFormat);
                    Assert.NotEmpty(scene.Render(battle, 320, 240));
                    rendered = true;
                }
                if (effect is 31 or 311 && !rendered && current &&
                    battle.PreparedPresentation is { } projected && projected.Primitives.LastCommands.Any(packet => effect == 31
                        ? packet.Command.Packet.Bank == "20DFAB8" && packet.Command.ScreenCoverage == NativeBattleScreenCoverage.Full
                        : packet.Command.PilotGeometry?.Identity.Effect == effect))
                {
                    Assert.NotEmpty(scene.Render(battle, 320, 240));
                    rendered = true;
                }
            }
            Assert.True(entered);
            NativeBattleOriginalEffectState? remaining = process.Graphics.OriginalEffect;
            Assert.True(requireQuiescence ? battle.ObserveDiagnosticDrainBlockers().Count == 0 : token is long selected && process.IsActionComplete(selected),
                $"Effect {remaining?.RequestedEffect}, descriptor {remaining?.ReturnedDescriptor:X}, action {battle.ActiveAction?.Ability}/{battle.ActiveAction?.ActionId}, contacts {battle.Events.Count(entry => entry.Kind == "EffectContact" && entry.ActorId == driver.Input.ActorId)}, events {string.Join(", ", battle.Events.TakeLast(10).Select(entry => $"{entry.Kind}/{entry.ActorId}/{entry.TargetId}"))}.");
            if (effect == 6)
            {
                Assert.True(rendered);
            }
            else
            {
                if (effect is 31 or 311)
                {
                    Assert.True(rendered);
                }
                if (effect == 311)
                {
                    Assert.Contains(new BattleStock(25, 1), battle.Items);
                }
                string?[] recipients = battle.Events.Where(entry => entry.Kind == "EffectContact" && entry.ActorId == focalActor).Select(entry => entry.TargetId).ToArray();
                Assert.Equal(expectedContacts, recipients.Length);
                Assert.Equal(expectedContacts, recipients.Distinct().Count());
                if (driver.EnemyTrigger is { } trigger)
                {
                    BattleDiagnosticEffectDispatch actual = Assert.Single(dispatches, dispatch => dispatch.RequestedEffect == effect);
                    Assert.Equal(trigger.ActorId, actual.ActorId);
                    Assert.Equal(trigger.Callback, actual.NativeAiCallbackStage);
                    Assert.Equal(trigger.ScriptSha256, actual.NativeAiScriptSha256);
                    Assert.Equal(driver.ExpectedNativeAction, actual.ActionId);
                    Assert.Equal(driver.ExpectedNativeCommand, actual.NativeCommand);
                }
                if (effect == 7)
                {
                    Assert.Equal(Enumerable.Range(0, 11).Select(index => $"party-{index}"), recipients);
                    Assert.True(battle.Combatants.Single(actor => actor.Id == "party-1").IsAlive);
                    Assert.Contains(new BattleStock(8, 1), battle.Items);
                }
            }
            world.Dispose();
        }
        catch
        {
            try
            {
                world.Dispose();
            }
            catch (InvalidOperationException)
            {
                // The failed action may still own its published presentation.
            }
            throw;
        }
    }

    private static DiagnosticBattleRequest CreateScenario(GameWorld world, ushort effect)
    {
        bool guardian = effect == 6;
        int formation = guardian ? 585 : 284;
        int stage = guardian ? 102 : 49;
        int enemyModel = guardian ? 16 : 131;
        (int Formation, int Slot)[] donorSlots = guardian
            ? [(274, 0), (361, 2), (613, 2), (464, 1)]
            : [(323, 0), (459, 1), (356, 0), (142, 3), (39, 0)];
        ImmutableArray<BattleEnemyRosterSource> donors = donorSlots.Select(slot => new BattleEnemyRosterSource(slot.Formation, slot.Slot, world.BattleResources.FormationSourceHash(slot.Formation))).ToImmutableArray();
        DiagnosticCharacterPreparation character = guardian
            ? new(0, 0, [], [7, 0]) { HitPoints = 486, Commands = [new(0, 21)] }
            : new(0, 0, [], [0]) { HitPoints = 486, Level = 7, MagicCommand = new(0, 20) };
        DiagnosticGuardianForcePreparation[] forces = guardian ? [new(7, true), new(0, true)] : [new(0, true)];
        BattleInput command = guardian
            ? new(BattleInputKind.Action, ActorId: "party-0", TargetId: "enemy-0", Ability: BattleAbility.GuardianForce, ActionId: 7)
            : new(BattleInputKind.Action, ActorId: "enemy-0", TargetId: "party-0", Ability: BattleAbility.EnemyAbility, ActionId: 9);
        return new(formation, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new(forces.ToImmutableArray(), [character], true),
            Target = new("enemy-0", stage, enemyModel, 0, 3, 0xC3u, 1, null, null),
            Roster = new(donors, 0),
            Driver = new(command, effect)
            {
                ExpectedNativeCommand = guardian ? (byte)254 : (byte)8,
                ExpectedNativeAction = guardian ? 71 : 9,
                EnemyAbility = guardian ? null : new(131, 0, 0, 2, 8, 9, 14, 204)
            }
        };
    }

    private static DiagnosticBattleRequest HeartbreakScenario(GameWorld world)
    {
        Assert.Equal(20, world.BattleResources.LoadEncounter(142).StageId);
        Assert.Contains(world.BattleResources.NativeActions, action => action is { Command: 8, ActionId: 26, MagicId: 31 });
        DiagnosticCharacterPreparation target = new(0, 0, [], [0]) { HitPoints = 486 };
        BattleInput command = new(BattleInputKind.Action, ActorId: "enemy-0", TargetId: "party-0", Ability: BattleAbility.EnemyAbility, ActionId: 26);
        return new(142, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([new(0, true)], [target], true) { CombatParty = [0, 255, 255] },
            Driver = new(command, 31) { ExpectedNativeCommand = 8, ExpectedNativeAction = 26, EnemyAbility = new(23, 0, 0, 2, 8, 26, 13, 201) }
        };
    }

    private static DiagnosticBattleRequest GravityBombScenario(GameWorld world)
    {
        Assert.SkipUnless(world.BattleResources.NativeActions.Any(action => action is { Command: 4, ActionId: 25, MagicId: 311 }), "Select installed resources that bind Gravity Bomb to effect 311.");
        DiagnosticCharacterPreparation caster = new(0, 0, [], [0]) { HitPoints = 486, Commands = [new(0, 23)] };
        BattleInput command = new(BattleInputKind.Action, ActorId: "party-0", TargetId: "enemy-0", Ability: BattleAbility.Item, ActionId: 25);
        return new(147, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([new(0, true)], [caster], true) { CombatParty = [0, 255, 255], Items = [new(25, 2)] },
            Driver = new(command, 311) { ExpectedNativeCommand = 4, ExpectedNativeAction = 25 }
        };
    }

    private static DiagnosticBattleRequest MegaPhoenixScenario(GameWorld world)
    {
        (int Formation, int Slot)[] donorSlots = [(563, 0), (182, 0), (680, 1), (138, 1)];
        ImmutableArray<BattleEnemyRosterSource> donors = donorSlots.Select(slot => new BattleEnemyRosterSource(slot.Formation, slot.Slot, world.BattleResources.FormationSourceHash(slot.Formation))).ToImmutableArray();
        DiagnosticCharacterPreparation caster = new(0, 0, [], [0]) { HitPoints = 486, Commands = [new(0, 23)] };
        DiagnosticCharacterPreparation target = new(1, 1, [], []) { HitPoints = 0, KnockedOut = true };
        BattleInput command = new(BattleInputKind.Action, ActorId: "party-0", TargetId: "party-1", Ability: BattleAbility.Item, ActionId: 8);
        return new(657, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([new(0, true)], [caster, target], true) { CombatParty = [0, 1, 255], Items = [new(8, 2)] },
            Target = new("enemy-1", 128, 6, 1, 3, 0xC3u, 1, null, null),
            Roster = new(donors, 1),
            Driver = new(command, 7) { ExpectedNativeCommand = 4, ExpectedNativeAction = 8 }
        };
    }

    private static DiagnosticBattleRequest ArmadodoScenario(GameWorld world)
    {
        (int Formation, int Slot)[] donorSlots = [(324, 1), (437, 1), (680, 1), (402, 0), (20, 0)];
        ImmutableArray<BattleEnemyRosterSource> donors = donorSlots.Select(slot => new BattleEnemyRosterSource(slot.Formation, slot.Slot, world.BattleResources.FormationSourceHash(slot.Formation))).ToImmutableArray();
        DiagnosticCharacterPreparation character = new(0, 0, [], [0]) { HitPoints = 486, Level = 7, MagicCommand = new(0, 20) };
        BattleInput command = new(BattleInputKind.Action, ActorId: "enemy-0", TargetId: "party-0", Ability: BattleAbility.EnemyAbility, ActionId: 49);
        return new(185, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([new(0, true)], [character], true),
            Target = new("enemy-0", 48, 27, 0, 3, 0xC3u, 1, null, null),
            Roster = new(donors, 0),
            Driver = new(command, 233) { ExpectedNativeCommand = 8, ExpectedNativeAction = 49, EnemyAbility = new(27, 0, 0, 4, 8, 49, 12, 204) }
        };
    }

    private static DiagnosticBattleRequest EnemyScenario(GameWorld world, ushort effect)
    {
        (int Formation, int Stage, int Model, byte AbilitySlot, ushort Action, byte Sequence, byte Selector, (int Formation, int Slot)[] Donors) scenario = effect switch
        {
            129 => (553, 105, 53, 3, 102, 12, 204, [(388, 2), (659, 0), (92, 1), (414, 1), (673, 2)]),
            130 => (662, 105, 48, 2, 185, 13, 204, [(579, 1), (671, 1), (360, 1), (551, 1), (716, 0)]),
            172 => (124, 35, 29, 1, 53, 13, 200, [(58, 0), (395, 0), (416, 1), (53, 0), (628, 1)]),
            226 => (548, 107, 46, 6, 276, 11, 205, [(408, 0), (574, 1), (370, 2), (527, 1), (36, 0)]),
            304 => (133, 75, 79, 3, 159, 13, 204, [(388, 2), (659, 0), (92, 1), (414, 1), (673, 2)]),
            298 => (194, 52, 102, 0, 119, 14, 200, [(374, 3), (822, 0), (448, 1), (324, 0), (680, 1)]),
            316 => (441, 124, 130, 3, 203, 15, 200, [(321, 0), (397, 0), (356, 0), (148, 0), (368, 0)]),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        var (formation, stage, model, abilitySlot, action, sequence, selector, donorSlots) = scenario;
        ImmutableArray<BattleEnemyRosterSource> donors = donorSlots.Select(donor => new BattleEnemyRosterSource(donor.Formation, donor.Slot, world.BattleResources.FormationSourceHash(donor.Formation))).ToImmutableArray();
        DiagnosticCharacterPreparation character = new(0, 0, effect == 316 ? [new(1, 2)] : [], [0]) { HitPoints = 486, Level = effect == 316 ? null : 7, MagicCommand = new(0, 20) };
        const string caster = "enemy-0";
        string? deathScript = effect switch
        {
            298 => "766F805929FC3E1E689A966A5CE95F46D512DC996D5974B205169054D0CE89A6",
            316 => "CE81CE501CDF73D852E4BC4105D16D76F1C0E44A2BC3EF0F33AB8323B576FA28",
            _ => null
        };
        BattleInput command = effect switch
        {
            298 => new(BattleInputKind.Action, ActorId: "party-10", TargetId: caster, Ability: BattleAbility.Attack, ActionId: 0),
            316 => new(BattleInputKind.Action, ActorId: "party-0", TargetId: caster, Ability: BattleAbility.Magic, ActionId: 1),
            _ => new(BattleInputKind.Action, ActorId: caster, TargetId: selector == 204 ? "party-0" : caster, Ability: BattleAbility.EnemyAbility, ActionId: action)
        };
        return new(formation, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([new(0, true)], [character], true),
            Target = new(caster, stage, model, 0, 3, 0xC3u, 1, null, null),
            Roster = new(donors, 0),
            Driver = new(command, effect)
            {
                ExpectedNativeCommand = 8,
                ExpectedNativeAction = action,
                EnemyAbility = deathScript is null ? new(model, 0, 0, abilitySlot, 8, action, sequence, selector) : null,
                EnemyTrigger = deathScript is null ? null : new(caster, model, 0, null, 3, deathScript)
            }
        };
    }

    private static DiagnosticBattleRequest MadRushScenario(GameWorld world)
    {
        (int Formation, int Slot)[] donorSlots = [(388, 2), (659, 0), (92, 1), (673, 2)];
        ImmutableArray<BattleEnemyRosterSource> donors = donorSlots.Select(donor => new BattleEnemyRosterSource(donor.Formation, donor.Slot, world.BattleResources.FormationSourceHash(donor.Formation))).ToImmutableArray();
        DiagnosticGuardianForcePreparation eden = new(15, true) { LearningAbility = 27, AbilityPoints = 60 };
        DiagnosticCharacterPreparation caster = new(0, 0, [], [15]) { HitPoints = 486, Commands = [new(0, 27)] };
        BattleInput command = new(BattleInputKind.Action, ActorId: "party-0", TargetId: "party-0", Ability: BattleAbility.NativeCommand, ActionId: 24 << 16 | 3);
        return new(625, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([eden], [caster], true),
            Target = new("enemy-0", 132, 33, 0, 3, 0xC3u, 1, null, null),
            Roster = new(donors, 0),
            Driver = new(command, 273) { ExpectedNativeCommand = 24, ExpectedNativeAction = 3 }
        };
    }

    private static DiagnosticBattleRequest BlueMagicScenario(GameWorld world, ushort effect)
    {
        (int Formation, int Stage, int Model, byte Slot, ushort Action, (int Formation, int Slot)[] Donors) scenario = effect switch
        {
            71 => (25, 2, 14, 1, 0, [(825, 2), (40, 3), (574, 1), (183, 1)]),
            72 => (605, 114, 33, 0, 5, [(391, 0), (666, 0), (679, 0), (834, 1)]),
            73 => (59, 12, 15, 1, 13, [(535, 0), (281, 0), (538, 0), (527, 1)]),
            74 => (655, 128, 6, 0, 3, [(657, 0), (570, 0), (529, 0), (112, 0)]),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        var (formation, stage, model, slot, action, donorSlots) = scenario;
        ImmutableArray<BattleEnemyRosterSource> donors = donorSlots.Select(donor => new BattleEnemyRosterSource(donor.Formation, donor.Slot, world.BattleResources.FormationSourceHash(donor.Formation))).ToImmutableArray();
        DiagnosticCharacterPreparation quistis = new(3, 3, [], [0]) { HitPoints = 6, MagicCommand = new(0, 20) };
        string enemy = $"enemy-{slot}";
        BattleInput command = new(BattleInputKind.Action, ActorId: "party-3", TargetId: effect == 73 ? "party-3" : enemy, Ability: BattleAbility.LimitBreak, ActionId: 15 << 16 | action);
        return new(formation, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([new(0, true)], [quistis], true)
            {
                CombatParty = [3, 255, 255],
                Limits = new() { LearnBlueMagic = (ushort)(1 << action) }
            },
            Target = new(enemy, stage, model, slot, 3, 0xC3u, 1, null, null),
            Roster = new(donors, slot),
            Driver = new(command, effect) { ExpectedNativeCommand = 15, ExpectedNativeAction = action, LimitSelection = new(1, 1, 256) }
        };
    }
}
