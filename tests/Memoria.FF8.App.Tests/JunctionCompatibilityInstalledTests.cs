using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionCompatibilityInstalledTests
{
    [Fact]
    public void AuthoredHealingStatReachesFieldAndBattleAndClearsWhenDisabled()
    {
        string? gameDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(gameDirectory), "Configure the Classic English game directory.");
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("ff8-native-healing-");
        try
        {
            string mods = Path.Combine(fixture.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "healing-stat-fixture");
            string gameplay = Directory.CreateDirectory(Path.Combine(package, "gameplay")).FullName;
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"healing-stat-fixture","package":"Test","name":"Authored healing","description":{"en":"Independent healing rule."}}""");
            File.WriteAllText(Path.Combine(package, "mod.ini"), "[Mod]\nenabled=1\n");
            File.WriteAllText(Path.Combine(gameplay, "rules.json"), """{"schemaVersion":1,"healingStat":{"magicWeight":4,"spiritWeight":7,"powerScaleNumerator":3,"powerScaleDivisor":20,"flatBonus":12,"useForZombieRevival":true}}""");
            ModDirectories locations = new(mods, [], mods, mods);
            string cache = Path.Combine(fixture.FullName, "empty-cache");
            using GameResourceHost host = new(gameDirectory!, applicationBaseDirectory: fixture.FullName, watch: false, modLocations: locations, compatibilityCatalogDirectory: cache);
            using GameAssets selected = new(gameDirectory!, resources: host.Resources);
            GameplayTuning effective = host.GameplayPolicy.Apply(new());
            NativeStatDefinitions field = selected.ReadNewGameCharacterVitals().Definitions;
            Assert.Equal(new NativeHealingStatRule(4, 7, 3, 20, 12, true), effective.HealingStat);
            Assert.Equal(effective.HealingStat, field.HealingStat);
            Assert.Null(host.GameplayPolicy.EditConfigured(new(), effective).HealingStat);

            ModOperationResult disable = host.Mods.SetEnabled("Memoria/healing-stat-fixture", false);
            Assert.True(disable.Success, disable.Error);
            using GameResourceHost reopened = new(gameDirectory!, applicationBaseDirectory: fixture.FullName, watch: false, modLocations: locations, compatibilityCatalogDirectory: cache);
            using GameAssets original = new(gameDirectory!, resources: reopened.Resources);
            Assert.Null(reopened.GameplayPolicy.Apply(effective).HealingStat);
            Assert.Null(original.SelectStatPolicies(field).HealingStat);
        }
        finally
        {
            fixture.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void IndependentlyAuthoredTablesReachNamedSemanticTargets(string installationVariable)
    {
        string? gameDirectory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(gameDirectory), "Configure the corresponding installed game.");
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("ff8-native-tables-");
        try
        {
            string mods = Path.Combine(fixture.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "independent-table-rules");
            string tables = Directory.CreateDirectory(Path.Combine(package, "tables")).FullName;
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"independent-table-rules","package":"Test","name":"Authored tables","description":{"en":"Independent table values."}}""");
            File.WriteAllText(Path.Combine(tables, "scan-text.json"), """{"schemaVersion":1,"descriptions":[{"id":7,"text":"Fixture scan"}]}""");
            File.WriteAllText(Path.Combine(tables, "triple-triad-definitions.json"), """{"schemaVersion":1,"cards":[{"id":3,"top":10,"element":"Wind"}]}""");
            File.WriteAllText(Path.Combine(tables, "triple-triad-text.json"), """{"schemaVersion":1,"names":[{"id":4,"text":"Fixture name"}],"descriptions":[{"id":18,"text":"Fixture card"}]}""");
            File.WriteAllText(Path.Combine(tables, "seed-salary.json"), """{"schemaVersion":1,"salaries":[{"rank":4,"gil":7310}]}""");
            File.WriteAllText(Path.Combine(tables, "menu-rules.json"), """{"schemaVersion":1,"seeDExamLevelDivisor":3,"seeDRankPointCap":3155,"weaponRemodelPriceMultiplier":21,"callShops":[{"id":12,"dreamWorld":false}]}""");
            string effects = Directory.CreateDirectory(Path.Combine(tables, "effect-presentation")).FullName;
            File.WriteAllText(Path.Combine(effects, "heal-timing.json"), """{"schemaVersion":1,"effect":59,"operation":"recovery-counters","recoveryCounters":{"targetRelease":11,"contact":17}}""");
            string damage = Directory.CreateDirectory(Path.Combine(tables, "damage-preparation")).FullName;
            File.WriteAllText(Path.Combine(damage, "local-percentage.json"), """{"schemaVersion":1,"stage":"enemy-resistance","attackType":8,"resistance":[{"savedStatus":256,"shift":2}]}""");
            File.WriteAllText(Path.Combine(damage, "local-healing-shell.json"), """{"schemaVersion":1,"stage":"curative-shell","ignoreCurativeShell":true}""");
            string weaponDamage = Directory.CreateDirectory(Path.Combine(tables, "weapon-damage")).FullName;
            File.WriteAllText(Path.Combine(weaponDamage, "local-low-hp.json"), """{"schemaVersion":1,"rules":{"weaponSetupPower":[{"equipped":{"character":2,"weapon":14},"criticalHpPower":17}]}}""");
            string gameplay = Directory.CreateDirectory(Path.Combine(package, "gameplay")).FullName;
            File.WriteAllText(Path.Combine(gameplay, "gf-rules.json"), """{"schemaVersion":1,"growthBonus":{"abilityId":90,"sharedExperienceMultiplier":3,"abilityPointMultiplier":4}}""");
            File.WriteAllText(Path.Combine(gameplay, "rules.json"), """{"schemaVersion":1,"equipmentStatBonuses":[{"characterId":2,"weaponId":14,"stat":"Spirit","amount":23}],"slots":{"weaponBuckets":[{"weaponId":2,"thresholds":{"first":13,"second":77,"third":133,"fourth":244}}]}}""");
            File.WriteAllText(Path.Combine(package, "mod.ini"), "[Mod]\nenabled=1\npriority=5\n");
            string additional = Path.Combine(mods, "Memoria", "additional-table-rules");
            string additionalTables = Directory.CreateDirectory(Path.Combine(additional, "tables")).FullName;
            File.WriteAllText(Path.Combine(additional, "mod.json"), """{"id":"additional-table-rules","package":"Test","name":"Additional tables","description":{"en":"Disjoint and competing table values."}}""");
            File.WriteAllText(Path.Combine(additionalTables, "scan-text.json"), """{"schemaVersion":1,"descriptions":[{"id":7,"text":"Lower priority"},{"id":8,"text":"Second scan"}]}""");
            File.WriteAllText(Path.Combine(additionalTables, "triple-triad-definitions.json"), """{"schemaVersion":1,"cards":[{"id":3,"top":2,"left":9},{"id":6,"bottom":10}]}""");
            File.WriteAllText(Path.Combine(additionalTables, "triple-triad-text.json"), """{"schemaVersion":1,"names":[{"id":4,"text":"Lower priority"},{"id":5,"text":"Second name"}],"descriptions":[{"id":18,"text":"Lower priority"},{"id":19,"text":"Second card"}]}""");
            File.WriteAllText(Path.Combine(additionalTables, "seed-salary.json"), """{"schemaVersion":1,"salaries":[{"rank":4,"gil":2720},{"rank":5,"gil":9320}]}""");
            string additionalEffects = Directory.CreateDirectory(Path.Combine(additionalTables, "effect-presentation")).FullName;
            File.WriteAllText(Path.Combine(additionalEffects, "lower-timing.json"), """{"schemaVersion":1,"effect":59,"operation":"recovery-counters","recoveryCounters":{"targetRelease":9,"contact":13}}""");
            File.WriteAllText(Path.Combine(additionalEffects, "surviving-camera.json"), """{"schemaVersion":1,"effect":54,"operation":"camera-resource","camera":"fire"}""");
            string additionalGameplay = Directory.CreateDirectory(Path.Combine(additional, "gameplay")).FullName;
            File.WriteAllText(Path.Combine(additionalGameplay, "rules.json"), """{"schemaVersion":1,"equipmentStatBonuses":[{"characterId":2,"weaponId":14,"stat":"Spirit","amount":12},{"characterId":2,"weaponId":14,"stat":"Speed","amount":7}],"slots":{"weaponBuckets":[{"weaponId":2,"thresholds":{"first":2,"second":3,"third":4,"fourth":5}},{"weaponId":3,"thresholds":{"first":3,"second":7,"third":11,"fourth":17}}],"levelOverrides":[{"weaponId":2,"belowLevel":17,"levelIndex":6}]}}""");
            ModDirectories locations = new(mods, [], mods, mods);
            using GameResourceHost host = new(gameDirectory!, applicationBaseDirectory: fixture.FullName, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(fixture.FullName, "empty-cache"));
            Assert.True(host.Mods.Catalog.Packages.Any(item => item.Id == "Memoria/independent-table-rules" && item.Status == ModEffectiveStatus.Active), string.Join(Environment.NewLine, host.Mods.Diagnostics));
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            NativeBattleScanTextResources scan = assets.ReadNativeScanTextResources();
            FF8Encoding encoding = NativeTextEncoding.Create(host.Resources.Source.Language);
            string ScanText(int id)
            {
                ReadOnlySpan<byte> row = scan.DescriptionBytes.AsSpan()[scan.DescriptionOffsets[id]..];
                return encoding.GetString(row[..row.IndexOf((byte)0)]);
            }
            Assert.Equal("Fixture scan", ScanText(7));
            Assert.Equal("Second scan", ScanText(8));
            NativeSalaryTable salary = assets.ReadNativeSalaryTable();
            Assert.Equal(7310, salary.Pay(4));
            Assert.Equal(9320, salary.Pay(5));
            LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(assets);
            Assert.Equal("Fixture name", menu.CardName(4));
            Assert.Equal("Fixture card", menu.CardDescription(18));
            Assert.Equal("Second name", menu.CardName(5));
            Assert.Equal("Second card", menu.CardDescription(19));
            TripleTriadCard card = menu.CardDefinition(3)!;
            Assert.Equal((10, 9, TripleTriadElement.Wind), (card.Top, card.Left, card.Element));
            Assert.Equal(10, menu.CardDefinition(6)!.Bottom);
            Assert.Equal(new GuardianForceGrowthRule(90, 3, 4), host.GuardianRules.GrowthBonus);
            NativeSlotsPolicy slots = Assert.IsType<NativeSlotsPolicy>(host.GameplayPolicy.Apply(new()).Slots);
            Assert.Equal([new NativeSlotsWeaponBuckets(2, new(13, 77, 133, 244)), new NativeSlotsWeaponBuckets(3, new(3, 7, 11, 17))], slots.WeaponBuckets.ToArray());
            Assert.Equal(new NativeSlotsLevelOverride(2, 17, 6), Assert.Single(slots.LevelOverrides));
            NativeEquipmentStatBonuses equipment = Assert.IsType<NativeEquipmentStatBonuses>(assets.ReadNewGameCharacterVitals().Definitions.EquipmentStatBonuses);
            Assert.Equal(23, equipment.Bonus(2, 14, NativeEquipmentBonusStat.Spirit));
            Assert.Equal(7, equipment.Bonus(2, 14, NativeEquipmentBonusStat.Speed));
            Assert.Equal(0, equipment.Bonus(2, 13, NativeEquipmentBonusStat.Spirit));
            Assert.Equal(new NativeBattleRecoveryCounters(11, 17), assets.ReadNativeRecoveryResources(59).Counters);
            Assert.Equal("fire-camera", assets.ReadNativeEffectCatalogForEffects([54]).Single(binding => binding.Effect == 54).PresentationVariant!.Camera!.Identity);
            using BattleAssets battle = new(gameDirectory!, host.Resources);
            NativeBattleDamagePreparation damageRules = Assert.IsType<NativeBattleDamagePreparation>(battle.NativeDamagePreparation);
            Assert.Equal(17, damageRules.ApplyPercentageResistance(68, 8, 256, enemy: true));
            Assert.Equal(68, damageRules.ApplyPercentageResistance(68, 7, 256, enemy: true));
            Assert.False(damageRules.BypassPercentageImmunity);
            Assert.True(damageRules.IgnoreCurativeShell);
            NativeBattleWeaponSetupPowerRule localPower = Assert.Single(Assert.IsType<NativeBattleWeaponDamageRules>(battle.NativeWeaponDamage).WeaponSetupPower!);
            Assert.Equal(new NativeBattleWeaponSelector(2, 14), localPower.Equipped);
            Assert.Equal<byte?>(17, localPower.CriticalHpPower);
            VerifyMenuRules(assets, host.GameplayPolicy.MenuRules, new(3, 3155, 21, [12]));
        }
        finally
        {
            fixture.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("Classic", "MEMORIA_FF8_GAME_DIR")]
    [InlineData("Remastered", "MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void InstalledCompanionSuppliesGameplayRulesUsingSelectedEditionResources(string edition, string installationVariable)
    {
        string? fixtureCatalog = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEST_FIXTURE_CATALOG");
        string? gameDirectory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(File.Exists(fixtureCatalog) && Directory.Exists(gameDirectory), "Configure the optional fixture catalog and corresponding installed game.");
        Dictionary<string, string> fixtures = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fixtureCatalog!))!;
        Assert.SkipUnless(fixtures.TryGetValue("junction-compatibility-destinations", out string? configured), "Configure the optional verified companion fixture.");
        string configuration = Path.GetFullPath(configured!, Path.GetDirectoryName(Path.GetFullPath(fixtureCatalog!))!);
        Fixture fixture = JsonSerializer.Deserialize<Fixture>(File.ReadAllText(configuration)) ?? throw new InvalidDataException("A verified companion fixture requires Mods and catalog directories.");
        string directory = Path.GetDirectoryName(configuration)!;
        string mods = Path.GetFullPath(fixture.Mods, directory);
        string cache = Path.GetFullPath(fixture.Catalog, directory);
        using TemporaryModRoot? temporary = fixture.VerifyLifecycle ? new(mods) : null;
        mods = temporary?.Mods ?? mods;
        ModDirectories locations = new(mods, [], mods, mods);
        string applicationBase = temporary?.Root ?? directory;
        using GameResourceHost host = new(gameDirectory!, applicationBaseDirectory: applicationBase, watch: false, modLocations: locations, compatibilityCatalogDirectory: cache);
        Assert.Equal(edition, host.Resources.Source.Edition.ToString());
        ModPackage? package = host.Mods.Catalog.Packages.SingleOrDefault(package => package.Id == fixture.PackageId);
        Assert.True(package?.Status == ModEffectiveStatus.Active, $"{edition} update {host.Mods.View.Outcome}\n" + string.Join("\n", host.Mods.Diagnostics.Where(diagnostic => diagnostic.Code is not ("Junction.InvalidFieldResource" or "Junction.DynamicFieldTextReference" or "Junction.ArchiveOnlyFieldModel")).Take(20)));
        Assert.Equal(CompatibilitySupport.Partial, package!.Compatibility!.Support);
        string[] active = package.Compatibility.Features.Where(entry => entry.EffectiveEnabled).Select(entry => entry.Id).ToArray();
        string[] missing = fixture.ActiveFeatures.Except(active, StringComparer.Ordinal).ToArray();
        string[] unexpected = active.Except(fixture.ActiveFeatures, StringComparer.Ordinal).ToArray();
        Assert.True(missing.Length == 0 && unexpected.Length == 0, $"Missing: {string.Join(", ", missing.Select(id => $"{id} ({package.Compatibility.Features.FirstOrDefault(entry => entry.Id == id)?.UnavailableReason ?? "absent"})"))}\nUnexpected: {string.Join(", ", unexpected)}");
        foreach ((string id, bool equivalent) in fixture.Notices ?? [])
        {
            CompatibilityFeatureState notice = Assert.Single(package.Compatibility.Features, entry => entry.Id == id);
            Assert.True(notice.IsNotice);
            Assert.False(notice.EffectiveEnabled);
            Assert.Equal(equivalent, notice.IsReviewedEquivalent);
            Assert.NotNull(notice.NoticeTranslations);
        }

        Assert.Contains(new CompelledCommandExclusion(NativeStatusId.Confuse, CompelledCommandKind.Magic), host.GameplayPolicy.CompelledCommandExclusions);
        if (fixture.ActionCost is { } cost)
        {
            Assert.Contains(cost, host.GameplayPolicy.PostActionHpCosts);
        }
        AngelWingWeaponPolicy weighted = Assert.IsType<AngelWingWeaponPolicy>(host.GameplayPolicy.AngelWingWeaponPolicy);
        if (fixture.AngelWing is { } reviewedRolls)
        {
            Assert.Equal(reviewedRolls.Keys.Order(), weighted.Tables.Select(table => table.WeaponId).Order());
            foreach (AngelWingWeaponTable table in weighted.Tables)
            {
                byte[] spells = Enumerable.Range(0, 256).Select(roll => table.Select((byte)roll)).ToArray();
                Assert.Equal(reviewedRolls[table.WeaponId], Convert.ToHexString(SHA256.HashData(spells)));
            }
        }
        if (fixture.ActiveFeatures.Contains("megalixir-animation-speed"))
        {
            using GameAssets presentation = new(gameDirectory!, resources: host.Resources);
            Assert.Equal(new NativeBattleRecoveryCounters(8, 12), presentation.ReadNativeRecoveryResources(59).Counters);
            if (fixture.ActiveFeatures.Contains("holy-war-animation-camera"))
            {
                var holyWar = presentation.ReadNativeEffectCatalogForEffects([310]).Single(binding => binding.Effect == 310);
                Assert.Equal("white-wind-camera", holyWar.PresentationVariant!.Camera!.Identity);
                Assert.Equal(300018u, holyWar.HeroResources!.StatusSound);
                Assert.True(holyWar.HeroResources.RetainCustomFanBasis);
            }
        }
        if (fixture.ActiveFeatures.Contains("guardian-force-once-per-battle"))
        {
            Assert.True(host.GuardianRules.OncePerBattle);
        }
        if (fixture.ActiveFeatures.Contains("guardian-force-compatibility-item"))
        {
            Assert.True(host.GuardianRules.PreserveOtherCompatibility);
        }
        if (fixture.ActiveFeatures.Contains("guardian-force-rapid-growth"))
        {
            Assert.Equal(new GuardianForceGrowthRule(91, 2, 2, 1, true), host.GuardianRules.GrowthBonus);
        }
        if (fixture.ActiveFeatures.Contains("freecast-stock"))
        {
            Assert.Equal(64u, host.GameplayPolicy.DrawPolicy?.StockPreservingPassiveMask);
        }
        GameplayTuning tuning = host.GameplayPolicy.Apply(new GameplayTuning());
        if (fixture.ActiveFeatures.Contains("rare-item-slots"))
        {
            Assert.Equal(new RareItemProbabilities { First = 34.375m, Second = 25.390625m, Third = 26.953125m, Fourth = 13.28125m }, tuning.RareItem);
        }
        if (fixture.ActiveFeatures.Contains("standard-scan"))
        {
            Assert.True(tuning.UseStandardScan);
        }
        if (fixture.ActiveFeatures.Contains("scan-affinity-pages"))
        {
            Assert.True(tuning.RevealScanAffinities);
        }
        if (fixture.ActiveFeatures.Contains("character-experience"))
        {
            Assert.True(tuning.UseSavedExperienceSetting);
            Assert.Equal((128u, 256u), (tuning.ExperienceBoostPassiveMask, tuning.ExperienceBlockPassiveMask));
            using GameAssets experienceAssets = new(gameDirectory!, resources: host.Resources);
            NativeBattleExperienceDefinition experience = experienceAssets.ReadNativeBattleExperienceDefinition();
            Assert.Equal((128u, 256u), (experience.CharacterAbilityFlags[65 - 58], experience.CharacterAbilityFlags[66 - 58]));
            Assert.Equal(0x0F80u, experienceAssets.ReadNewGameCharacterVitals().Definitions.SuppressedLevelUpBonusFlags);
        }
        if (fixture.ActiveFeatures.Contains("mug-guardian-and-character"))
        {
            Assert.Equal(8, tuning.MugRateGuardianForce);
            Assert.Equal(2, tuning.MugRateGuardianForceMultiplier);
            Assert.Equal(9, tuning.GuaranteedMugCharacter);
        }
        using BattleAssets battleAssets = new(gameDirectory!, host.Resources);
        if (fixture.ActiveFeatures.Contains("enemy-shared-experience"))
        {
            Assert.Equal(new NativeSharedExperienceRule(0x20000000, 4), tuning.SharedExperienceOnDefeat);
            AssertSharedEnemyExperience(host, battleAssets, gameDirectory!);
        }
        if (fixture.ActiveFeatures.Contains("weapon-conditional-physical-power"))
        {
            NativeBattleWeaponSetupPowerRule[] rules = Assert.IsType<NativeBattleWeaponDamageRules>(battleAssets.NativeWeaponDamage).WeaponSetupPower!;
            Assert.Equal(3, rules.Length);
            Assert.Contains(new NativeBattleWeaponSetupPowerRule(new(1, 8), null, 8, new(0x400, 8), null, null, null), rules);
            Assert.Contains(new NativeBattleWeaponSetupPowerRule(new(1, 10), null, null, null, 20, 0, null), rules);
            Assert.Contains(new NativeBattleWeaponSetupPowerRule(null, 8, null, null, null, null, new(10, 10)), rules);
            Assert.Equal(10, battleAssets.ReadWeaponSetupAttackTypes()[0]);
        }
        if (fixture.ActiveFeatures.Contains("enemy-gravity-diablos-resistance"))
        {
            NativeBattleDamagePreparation gravity = Assert.IsType<NativeBattleDamagePreparation>(battleAssets.NativeDamagePreparation);
            Assert.Equal(10, gravity.ApplyPercentageResistance(83, 8, 0x0C00, enemy: true));
            Assert.Equal(10, gravity.ApplyPercentageResistance(83, 20, 0x0C00, enemy: true));
            Assert.Equal(83, gravity.ApplyPercentageResistance(83, 20, 0x0C00, enemy: false));
            Assert.Equal(new byte[] { 39, 10, 1 }, battleAssets.ReadEnemyAi(11, 10).Scripts[0][..3]);
            if (fixture.ActiveFeatures.Contains("gravity-equipped-weapon-power"))
            {
                Assert.Contains(battleAssets.NativeActions, action => action is { Command: 2, ActionId: 13, AttackType: 8, Power: 4 });
                Assert.Contains(battleAssets.NativeActions, action => action is { Command: 4, ActionId: 28, AttackType: 8, Power: 5 });
                Assert.Contains(battleAssets.NativeActions, action => action is { KernelSection: 2, KernelIndex: 5, AttackType: 20, PowerModifier: 0, LevelModifier: 0 });
                Assert.Equal(new NativeBattlePreparedWeaponPower(new(4, 23), 4, 1), Assert.Single(gravity.MagicWeaponPower));
            }
        }
        if (fixture.ActiveFeatures.Contains("missing-hp-magic-formula"))
        {
            NativeBattleDamagePreparation magic = Assert.IsType<NativeBattleDamagePreparation>(battleAssets.NativeDamagePreparation);
            Assert.Equal(new NativeBattleMissingHpMagicRule(7, 1000, new(0, 6), 3000), magic.MissingHpMagic);
            Assert.Contains(battleAssets.NativeActions, action => action is { Command: 8, ActionId: 26, AttackType: 2, Power: 7 });
            Assert.Contains(battleAssets.NativeActions, action => action is { Command: 30, KernelSection: 10, KernelIndex: 4, AttackType: 22, Power: 7 });
            if (fixture.ActiveFeatures.Contains("equipped-weapon-percent-healing"))
            {
                Assert.Contains(battleAssets.NativeActions, action => action is { Command: 25, KernelSection: 10, KernelIndex: 2, AttackType: 32, Power: 4 });
                Assert.Contains(battleAssets.NativeActions, action => action is { Command: 32, KernelSection: 10, KernelIndex: 5, AttackType: 32, Power: 3 });
                Assert.Equal(2, magic.PercentageHealingWeapons.Length);
            }
        }
        if (fixture.ActiveFeatures.Contains("scan-enemy-types"))
        {
            Assert.True(tuning.UseExpandedEnemyTypes);
            (int Model, byte Flags, NativeEnemyType Type)[] expectedTypes =
            [
                (1, 0x80, NativeEnemyType.Mechanical), (9, 0x20, NativeEnemyType.Beast), (11, 0x10, NativeEnemyType.Demon),
                (24, 0x08, NativeEnemyType.Dragon), (64, 0x40, NativeEnemyType.Humanoid)
            ];
            BattleCombatantDefinition[] enemies = expectedTypes.Select(expected =>
            {
                NativeBattleStatusAllocation status = battleAssets.ReadEnemyNativeStatusData(expected.Model);
                Assert.Equal(expected.Flags, status.Information247);
                return new BattleCombatantDefinition { Id = $"model-{expected.Model}", Name = "Enemy", ModelId = expected.Model, NativeStatus0 = status.Saved, NativeStatus1 = status.Battle, Information247 = status.Information247 };
            }).ToArray();
            BattleSession typed = new(new BattleDefinition { Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, .. enemies], Tuning = tuning }, BattleAtbMode.Normal);
            Assert.Equal(expectedTypes.Select(expected => expected.Type), typed.Combatants.Where(actor => !actor.IsPlayer).Select(actor => actor.EnemyTypes));
            Assert.All(typed.Combatants.Where(actor => !actor.IsPlayer), actor => Assert.Equal(0u, actor.NativeStatus1 & 0xE0u));
        }
        if (fixture.ActiveFeatures.Contains("stopped-target-renzokuken"))
        {
            Assert.True(tuning.UseRegularRenzokukenAgainstStoppedTargets);
        }
        if (fixture.ActiveFeatures.Contains("shared-experience-hp-fraction"))
        {
            Assert.Equal(25000, tuning.SharedExperienceScaleLimit);
        }
        if (fixture.ActiveFeatures.Contains("slots-weapon-buckets"))
        {
            NativeSlotsPolicy slots = Assert.IsType<NativeSlotsPolicy>(tuning.Slots);
            Assert.Equal(new NativeSlotsBucketThresholds(19, 137, 175, 239), slots.DefaultThresholds);
            Assert.Equal([24, 25, 26], slots.WeaponBuckets.Select(rule => rule.WeaponId).ToArray());
            Assert.Equal(new NativeSlotsLevelOverride(27, 10, 10), Assert.Single(slots.LevelOverrides));
        }
        if (fixture.ActiveFeatures.Contains("duel-ehrgeiz-timer"))
        {
            Assert.Equal(10, tuning.DuelTimerWeapon);
            Assert.Equal(12, tuning.DuelTimerRawBonus);
            Assert.Equal((ushort)0x3B0, tuning.DuelManualLearnedMask);
        }
        if (fixture.ActiveFeatures.Contains("shot-exeter-timer"))
        {
            Assert.Equal(14, tuning.ShotTimerWeapon);
            Assert.Equal(20, tuning.ShotTimerRawBonus);
        }
        if (fixture.ActiveFeatures.Contains("eden-crisis-level"))
        {
            Assert.Equal(15, tuning.CrisisLevelOneGuardianForce);
        }
        if (fixture.ActiveFeatures.Contains("scan-hp-reveal"))
        {
            Assert.Equal((byte)126, tuning.ScanHiddenHpModel);
        }
        if (fixture.ActiveFeatures.Contains("weapon-equipment-hp"))
        {
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            NativeEquipmentStatBonuses equipment = Assert.IsType<NativeEquipmentStatBonuses>(assets.ReadNewGameCharacterVitals().Definitions.EquipmentStatBonuses);
            Assert.Equal(33, equipment.Entries.Length);
            Assert.Equal(200, equipment.Bonus(0, 2, NativeEquipmentBonusStat.HitPoints));
            Assert.Equal(450, equipment.Bonus(4, 22, NativeEquipmentBonusStat.HitPoints));
            Assert.Equal(50, equipment.Bonus(4, 23, NativeEquipmentBonusStat.Magic));
            Assert.Equal(20, equipment.Bonus(1, 10, NativeEquipmentBonusStat.Luck));
            Assert.Equal(0, equipment.Bonus(0, 2, NativeEquipmentBonusStat.Speed));
        }
        if (fixture.ActiveFeatures.Contains("card-red-scorpion-chance"))
        {
            Assert.Equal(new NativeCardRateRule(3, 17, 2), tuning.CardRate);
        }
        if (fixture.ActiveFeatures.Contains("devour-hp-chance"))
        {
            Assert.Equal(new NativeDevourHpRule(2, 4, 4, 10, 8), tuning.DevourHp);
            using GameAssets native = new(gameDirectory!, resources: host.Resources);
            Assert.Equal(0x01088881u, native.ReadNewGameWeaponRecipes().Bits);
        }
        if (fixture.ActiveFeatures.Contains("permanent-battle-stat-gain"))
        {
            Assert.Equal(5, tuning.PermanentStatIncrement);
        }
        if (fixture.ActiveFeatures.Contains("battle-minor-revival"))
        {
            Assert.Equal(4, tuning.BattleMinorRevivalDivisor);
            using GameAssets native = new(gameDirectory!, resources: host.Resources);
            NativeStatDefinitions field = native.ReadNewGameCharacterVitals().Definitions;
            Assert.Equal(4, field.FieldMagicRevivalDivisor);
            Assert.Equal(4, field.FieldItemRevivalDivisor);
        }
        if (fixture.ActiveFeatures.Contains("angelo-search-success-text"))
        {
            Assert.Equal((byte)125, tuning.AngeloSearchSuccessText);
            using BattleAssets original = new(gameDirectory!);
            Assert.Equal(original.ReadNativeGlobalBattleMessages()[64], battleAssets.ReadNativeGlobalBattleMessages()[125]);
        }
        if (fixture.ActiveFeatures.Contains("tonberry-death-resistance"))
        {
            Assert.Equal(14, tuning.DeathResistanceGuardianForce);
            Assert.Equal(50, tuning.DeathResistanceBonus);
        }
        weighted.ValidateBindings(battleAssets.WeaponDefinitions.Select(weapon => weapon.Id), battleAssets.NativeActions);
        AngelWingSingleDrawUsingSelectedKernel(weighted, battleAssets);
        if (fixture.DrawPoint is { } drawPoint)
        {
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            NativeDrawPointCatalog draws = assets.ReadNativeDrawPointCatalog();
            Assert.Equal(drawPoint.Record, draws.PointBytes[drawPoint.Index]);
            Assert.Equal(drawPoint.Spell, draws.MagicNames[drawPoint.Record & 0x3F]);
        }
        if (fixture.Tables is { } tables)
        {
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            NativeBattleScanTextResources scan = assets.ReadNativeScanTextResources();
            Assert.Equal(tables.ScanByteLength, scan.DescriptionBytes.Length);
            Assert.Equal(160, scan.DescriptionOffsets.Length);
            Assert.Equal((byte)0, scan.DescriptionBytes[^1]);
            NativeBattleScanTextResources restored = JsonSerializer.Deserialize<NativeBattleScanTextResources>(JsonSerializer.SerializeToUtf8Bytes(scan))!;
            uint address = restored.DescriptionPointer(159);
            Assert.Equal(scan.DescriptionPointer(159), address);
            Assert.Equal(scan.ReadDescriptionByte(address), restored.ReadDescriptionByte(address));
            Assert.Equal((byte)0, restored.ReadDescriptionByte(0x18875B4u + (uint)tables.ScanByteLength - 1));
            foreach (EncodedRowFixture expected in tables.ScanRows)
            {
                ReadOnlySpan<byte> row = restored.DescriptionBytes.AsSpan()[restored.DescriptionOffsets[expected.Id]..];
                Assert.Equal(expected.Bytes, row[..row.IndexOf((byte)0)].ToArray());
            }
            Assert.Equal(tables.Salary, assets.ReadNativeSalaryTable().Pay(tables.Rank));
            var cards = TripleTriadCatalog.Load(NativeMenuTables.Read(host.Resources));
            Assert.Equal(tables.Element, cards.Cards[tables.Card].Element);
            LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(assets);
            Assert.Equal(tables.Element, menu.CardDefinition(tables.Card)!.Element);
            if (tables.CardText is { } cardText)
            {
                FF8Encoding encoding = NativeTextEncoding.Create(host.Resources.Source.Language);
                string expectedName = encoding.GetString(cardText.Name.Bytes);
                Assert.Equal(expectedName, cards.Name(cardText.Name.Id));
                Assert.Equal(expectedName, menu.CardName(cardText.Name.Id));
                byte[] bank = Assert.IsType<byte[]>(host.Resources.ReadOptionalEncoded(NativeTableResources.CardDescriptions));
                Assert.Equal(cardText.Description.Bytes, JsonSerializer.Deserialize<byte[][]>(bank)![cardText.Description.Id]);
                Assert.Equal(LiveMenuCatalog.FormatText(encoding.GetString(cardText.Description.Bytes)), menu.CardDescription(cardText.Description.Id));
            }
        }
        if (fixture.Menu is { } menuFixture)
        {
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            VerifyMenuRules(assets, host.GameplayPolicy.MenuRules, menuFixture);
        }
        if (fixture.VerifyLifecycle)
        {
            VerifyParentLifecycle(host, fixture.PackageId, gameDirectory!, applicationBase, locations, cache);
        }
    }

    private static void AssertSharedEnemyExperience(GameResourceHost host, BattleAssets battleAssets, string gameDirectory)
    {
        const int formation = 928;
        const int model = 16;
        const uint status = 0x20000000;
        ushort original = battleAssets.ReadEnemyRewards(model).SharedExperience;
        Assert.Equal(20, original);
        using GameAssets assets = new(gameDirectory, resources: host.Resources);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld setup = new(session, gameDirectory, resources: host.Resources, sharedAssets: assets, readGameplayPolicy: () => host.GameplayPolicy);
        Assert.True(setup.EnsureField());
        setup.SynchronizeGameplayTuning();
        BattleSession fight = setup.PrepareBattleEntry(formation, 0, 0, BattleAtbMode.Normal).Battle;
        for (int callback = 0; callback < 1200 && (!fight.NativeEntryReady || fight.Combatants.Any(actor => !actor.IsPlayer && actor.IsActive && (actor.NativeStatus1 & status) == 0)); callback++)
        {
            fight.Tick();
        }
        Assert.True(fight.NativeEntryReady);
        BattleCombatant[] enemies = fight.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).ToArray();
        Assert.Equal(3, enemies.Length);
        Assert.All(enemies, enemy =>
        {
            Assert.Equal(model, enemy.ModelId);
            Assert.True((enemy.NativeStatus1 & status) != 0, $"The selected initialization did not publish the reward flag for model {enemy.ModelId} at callback {fight.NativeHostCallbacks}.");
            // Hold the opponents' regular turns while exercising normal attack contacts and reward settlement.
            enemy.NativeStatus1 |= 8;
            enemy.Atb = 0;
        });

        Defeat(fight, enemies[0].Id);
        NativeSharedExperienceBasis first = Assert.IsType<NativeSharedExperienceBasis>(Assert.Single(fight.EnemyDefeats).SharedExperience);
        Assert.Equal(80, first.Value);
        BattleSession fork = fight.ForkForContinuation();
        Defeat(fight, enemies[1].Id);
        Defeat(fork, enemies[1].Id);
        Assert.Equal(fight.EnemyDefeats.ToArray(), fork.EnemyDefeats.ToArray());
        Assert.Equal(new NativeSharedExperienceBasis(first.ResourceId, model, 320), fight.EnemyDefeats[1].SharedExperience);
        BattleCombatant third = fight.Combatants.Single(actor => actor.Id == enemies[2].Id);
        third.NativeStatus1 &= ~status;
        Defeat(fight, third.Id);
        Assert.Equal(fight.EnemyDefeats[1].SharedExperience, fight.EnemyDefeats[2].SharedExperience);
        Assert.Equal(first, fight.EnemyDefeats[0].SharedExperience);

        static void Defeat(BattleSession battle, string targetId)
        {
            int before = battle.EnemyDefeats.Count;
            BattleCombatant target = battle.Combatants.Single(actor => actor.Id == targetId);
            BattleCombatant caster = battle.Combatants.First(actor => actor.IsPlayer && actor.IsAlive);
            for (int callback = 0; callback < 600 && battle.ObserveDiagnosticDrainBlockers().Count != 0; callback++)
            {
                foreach (BattleCombatant enemy in battle.Combatants.Where(actor => !actor.IsPlayer))
                {
                    enemy.Atb = 0;
                }
                battle.Tick();
            }
            Assert.Empty(battle.ObserveDiagnosticDrainBlockers());
            battle.PrepareDiagnosticPlayerReadiness(caster.Id);
            Assert.Contains(caster, battle.ReadyPlayerCommandOrder);
            target.CurrentHp = 1;
            battle.SetGunbladeMode(BattleGunbladeMode.Automatic);
            battle.QueueAttack(caster.Id, target.Id);
            for (int callback = 0; callback < 600 && battle.EnemyDefeats.Count == before; callback++)
            {
                foreach (BattleCombatant enemy in battle.Combatants.Where(actor => !actor.IsPlayer))
                {
                    enemy.Atb = 0;
                }
                battle.Tick();
            }
            Assert.True(battle.EnemyDefeats.Count == before + 1, $"The queued Attack did not defeat {target.Id}. HP {target.CurrentHp}. Outcome {battle.Outcome}. Last events {string.Join(", ", battle.Events.TakeLast(8).Select(entry => entry.Kind))}.");
            Assert.Equal(target.Id, battle.EnemyDefeats[^1].AllocationId);
        }
    }

    [Theory]
    [InlineData("casual", "MEMORIA_FF8_GAME_DIR")]
    [InlineData("lionhard", "MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void InstalledCompanionFeatureSettingRoundTripsWithoutChangingTheSelectedKernel(string profile, string installationVariable)
    {
        string? fixtureCatalog = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEST_FIXTURE_CATALOG");
        string? gameDirectory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(File.Exists(fixtureCatalog) && Directory.Exists(gameDirectory), "Configure the optional fixture catalog and corresponding installed game.");
        Dictionary<string, string> fixtures = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fixtureCatalog!))!;
        Assert.SkipUnless(fixtures.TryGetValue($"junction-compatibility-option-{profile}", out string? configured), "Configure the optional profile setting fixture.");
        string configuration = Path.GetFullPath(configured!, Path.GetDirectoryName(Path.GetFullPath(fixtureCatalog!))!);
        FeatureSettingFixture fixture = JsonSerializer.Deserialize<FeatureSettingFixture>(File.ReadAllText(configuration)) ?? throw new InvalidDataException("A profile setting fixture requires Mods and catalog directories.");
        string directory = Path.GetDirectoryName(configuration)!;
        string cache = Path.GetFullPath(fixture.Catalog, directory);
        using TemporaryModRoot temporary = new(Path.GetFullPath(fixture.Mods, directory));
        string preferences = Path.Combine(temporary.Mods, "Junction", Path.GetFileName(fixture.PackageId) + ".ini");
        File.WriteAllText(preferences, $"enabled = 1\noption.Difficulty = {fixture.Difficulty}\n");
        ModDirectories locations = new(temporary.Mods, [], temporary.Mods, temporary.Mods);
        ResourceKey kernel = new("main/kernel.bin");
        const string featureId = "missing-hp-magic-formula";
        using (GameResourceHost enabled = OpenHost())
        {
            Verify(enabled, value: true);
            SetEnabled(enabled, value: false);
        }
        using (GameResourceHost disabled = OpenHost())
        {
            Verify(disabled, value: false);
            SetEnabled(disabled, value: true);
        }
        using (GameResourceHost enabled = OpenHost())
        {
            Verify(enabled, value: true);
        }

        GameResourceHost OpenHost()
        {
            return new(gameDirectory!, applicationBaseDirectory: temporary.Root, watch: false, modLocations: locations, compatibilityCatalogDirectory: cache);
        }

        void SetEnabled(GameResourceHost host, bool value)
        {
            ModOperationResult change = host.Mods.SetBehaviorSetting(fixture.PackageId, "compatibility", featureId, value ? 1 : 0);
            Assert.True(change.Success, change.Error);
        }

        void Verify(GameResourceHost host, bool value)
        {
            ModPackage package = Assert.Single(host.Mods.Catalog.Packages, package => package.Id == fixture.PackageId);
            Assert.True(package.Status == ModEffectiveStatus.Active, string.Join(Environment.NewLine, host.Mods.Diagnostics.Take(16)));
            CompatibilityFeatureState active = Assert.Single(package.Compatibility!.Features, feature => feature.Id == featureId);
            Assert.Equal(value, active.EffectiveEnabled);
            using BattleAssets assets = new(gameDirectory!, host.Resources);
            NativeBattleDamagePreparation rules = Assert.IsType<NativeBattleDamagePreparation>(assets.NativeDamagePreparation);
            Assert.Equal(value, rules.MissingHpMagic is not null);
            Assert.NotNull(rules.MagicBaseScale);
            Assert.Equal(fixture.KernelSha256, Convert.ToHexString(SHA256.HashData(host.Resources.Read(kernel))), ignoreCase: true);
        }
    }

    private sealed record FeatureSettingFixture(string Mods, string Catalog, string PackageId, int Difficulty, string KernelSha256);

    private static void VerifyParentLifecycle(GameResourceHost host, string packageId, string gameDirectory, string applicationBase, ModDirectories locations, string cache)
    {
        ResourceKey kernel = new("main/kernel.bin");
        byte[] selected = host.Resources.Read(kernel);
        Assert.True(host.Resources.HasEncodedReplacement(kernel));
        ModOperationResult change = host.Mods.SetBehaviorSetting(packageId, "compatibility", "confusion-magic", 0);
        Assert.True(change.Success, change.Error);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            if (host.Mods.PreparePending(force: true))
            {
                host.Mods.CommitPending();
            }
            return host.GameplayPolicy.CompelledCommandExclusions.IsEmpty;
        }, TimeSpan.FromSeconds(90)), string.Join(Environment.NewLine, host.Mods.Diagnostics.Take(16)));
        Assert.Equal(selected, host.Resources.Read(kernel));
        Assert.NotNull(host.GameplayPolicy.AngelWingWeaponPolicy);
        ModPackage active = Assert.Single(host.Mods.Catalog.Packages, package => package.Id == packageId);
        Assert.Equal(ModEffectiveStatus.Active, active.Status);
        Assert.False(Assert.Single(active.Compatibility!.Features, feature => feature.Id == "confusion-magic").EffectiveEnabled);
        Assert.True(Assert.Single(active.Compatibility.Features, feature => feature.Id == "weapon-angel-wing").EffectiveEnabled);

        ModOperationResult disable = host.Mods.SetEnabled(packageId, false);
        Assert.True(disable.Success, disable.Error);
        using GameResourceHost reopened = new(gameDirectory, applicationBaseDirectory: applicationBase, watch: false, modLocations: locations, compatibilityCatalogDirectory: cache);
        using GameAssets original = new(gameDirectory);
        byte[] baseline = original.ReadResource(kernel);
        Assert.False(selected.AsSpan().SequenceEqual(baseline));
        Assert.Equal(baseline, reopened.Resources.Read(kernel));
        Assert.False(reopened.Resources.HasEncodedReplacement(kernel));
        Assert.False(reopened.Resources.HasEncodedReplacement(NativeTableResources.ScanText));
        Assert.Empty(reopened.GameplayPolicy.CompelledCommandExclusions);
        Assert.Null(reopened.GameplayPolicy.AngelWingWeaponPolicy);
        Assert.False(reopened.GuardianRules.OncePerBattle);
        ModPackage disabled = Assert.Single(reopened.Mods.InstalledPackages, package => package.Id == packageId);
        Assert.False(disabled.RequestedEnabled);
        Assert.DoesNotContain(disabled.Compatibility!.Features, feature => feature.EffectiveEnabled);
    }

    private sealed class TemporaryModRoot : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("ff8-junction-lifecycle-").FullName;
        public string Mods => Path.Combine(Root, "Mods");

        public TemporaryModRoot(string source)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    string destination = Path.Combine(Mods, Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(file, destination);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    private static void VerifyMenuRules(GameAssets assets, NativeMenuRules rules, MenuFixture expected)
    {
        Assert.Equal(expected.LevelDivisor, rules.SeeDExamLevelDivisor);
        Assert.Equal(expected.PointCap, rules.SeeDRankPointCap);
        Assert.Equal(expected.WeaponPriceMultiplier, rules.WeaponRemodelPriceMultiplier);
        int characterLevel = expected.LevelDivisor * 3 - 1;
        NativeTutorialExamProgress progress = new(2, 1, characterLevel) { TestLevelDivisor = rules.SeeDExamLevelDivisor };
        Assert.False(progress.CanTakeTest(3));
        Assert.True((progress with { CharacterLevel = characterLevel + 1 }).CanTakeTest(3));
        Assert.True((progress with { SeeDRank = 31 }).CanTakeTest(3));
        Assert.True(progress.CanTakeTest(2, review: true));
        NativeSeeDState fromSave = JsonSerializer.Deserialize<NativeSeeDState>(JsonSerializer.Serialize(NativeSeeDState.CreateNewGame() with { RankPoints = 3100 }))!;
        Assert.Equal(expected.PointCap, fromSave.AddRankPoints(100, rules.SeeDRankPointCap).RankPoints);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().DeepCopy();
        NativeSalaryTable table = assets.ReadNativeSalaryTable();
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy();
        NativeSalaryResult capped = NativeSalaryCalculator.Sample(fromSave with { RankPoints = 3200 }, economy, vitals, 1, 0x10, table, rules.SeeDRankPointCap);
        Assert.Equal(expected.PointCap, capped.SeeD.RankPoints);
        NativeSalaryResult paid = NativeSalaryCalculator.Sample(fromSave with { RankPoints = 3200, SalaryMovementCounter = 24575 }, economy, vitals, 1, 0x10, table, rules.SeeDRankPointCap);
        Assert.Equal(expected.PointCap, paid.SeeD.RankPoints);
        Assert.Equal(economy.Gil + (uint)table.Pay(31), paid.Economy!.Gil);

        NativeShopHistory history = assets.ReadNewGameShopHistory();
        var savedShops = history.Bytes.ToBuilder();
        foreach (int id in expected.PresentDayShops)
        {
            savedShops[id * 20 + 16] = 0;
            savedShops[id * 20 + 17] = 0;
        }
        NativeShopHistory unvisited = history with { Bytes = savedShops.ToImmutable() };
        Assert.All(expected.PresentDayShops, id => Assert.DoesNotContain(id, NativeShopMenuAbilities.CallableCatalogs(unvisited, false, rules)));
        NativeShopDefinitions shops = assets.ReadNativeShopDefinitions();
        foreach (int id in expected.PresentDayShops)
        {
            unvisited = unvisited.Refresh(shops, id, 0);
            NativeShopHistory restored = JsonSerializer.Deserialize<NativeShopHistory>(JsonSerializer.Serialize(unvisited))!;
            Assert.Contains(id, NativeShopMenuAbilities.CallableCatalogs(restored, false, rules));
            Assert.DoesNotContain(id, NativeShopMenuAbilities.CallableCatalogs(restored, true, rules));
        }

        NativeWeaponShopDefinitions weapons = assets.ReadNativeWeaponShopDefinitions();
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes();
        int recipe = Enumerable.Range(0, 28).First(id => weapons.Recipes[id] is { Character: 0, CostBase: > 0 } && id != vitals.Records[0].Weapon);
        NativeItemStock[] materials = weapons.Recipes[recipe].Materials.Where(material => material.ItemId != 0).GroupBy(material => material.ItemId)
            .Select(group => new NativeItemStock(group.Key, checked((byte)group.Sum(material => material.Count)))).ToArray();
        foreach ((NativeItemStock material, int index) in materials.Select((material, index) => (material, index)))
        {
            economy.Items[index] = material;
        }
        uint fee = checked((uint)(weapons.Recipes[recipe].CostBase * expected.WeaponPriceMultiplier));
        foreach (bool haggle in new[] { false, true })
        {
            vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Flags = 1, LearnedBank = new(0, haggle ? 1UL << 28 : 0) };
            Assert.Equal(haggle, (vitals.ShopAbilityMask() & 1) != 0);
            var poor = NativeWeaponShopTransaction.Begin(null, weapons, economy with { Gil = fee - 1 }, vitals, recipes, menuRules: rules);
            poor.Shop.Remodel(recipe, poor.Vitals, poor.Recipes, out bool accepted);
            Assert.False(accepted);
            var funded = NativeWeaponShopTransaction.Begin(null, weapons, economy with { Gil = fee }, vitals, recipes, menuRules: rules);
            NativeWeaponShopTransaction restored = JsonSerializer.Deserialize<NativeWeaponShopTransaction>(JsonSerializer.Serialize(funded.Shop))!;
            Assert.Equal(fee, restored.Price(recipe));
            Assert.Equal((int)fee, NativeWeaponShopMenuProjection.Build(restored, funded.Vitals).Items.Single(item => item.Id == $"weapon-{recipe}").Price);
            var remodel = restored.Remodel(recipe, funded.Vitals, funded.Recipes, out accepted);
            Assert.True(accepted);
            Assert.Equal(0u, remodel.Shop.Gil);
            Assert.Equal(0u, remodel.Shop.Commit(funded.Economy).Gil);
        }
    }

    private static void AngelWingSingleDrawUsingSelectedKernel(AngelWingWeaponPolicy weighted, BattleAssets assets)
    {
        AngelWingWeaponTable table = weighted.Tables[0];
        BattleNativeAction[] native = assets.NativeActions.Where(action => action.Command == 2 && table.Spells.Any(spell => spell.SpellId == action.ActionId)).ToArray();
        BattleNativeAction selected = native.First(action => action.TargetFlags is byte flags && (flags & 0x72) == 0x40);
        NativeBattleRandomState? seed = Enumerable.Range(0, 256).Select(phase => NativeBattleRandomState.ForecastPhase((byte)phase)).FirstOrDefault(candidate =>
        {
            candidate.Draw(out byte roll);
            return table.Select(roll) == selected.ActionId;
        });
        Assert.NotNull(seed);
        BattleDefinition definition = new()
        {
            Combatants = [
                new() { Id = "caster", Name = "Caster", ModelId = 1, IsPlayer = true, CurrentHp = 100, MaximumHp = 100, InitialAtb = BattleSession.AtbMaximum, NativeStatus1 = 0x2000000, WeaponId = table.WeaponId },
                new() { Id = "enemy", Name = "Enemy", ModelId = 2, CurrentHp = 100, MaximumHp = 100 }],
            ActionDefinitions = assets.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic && native.Any(record => record.ActionId == action.Id)).ToArray(),
            NativeActions = native,
            InitialRandom = seed,
            NativeCommandSequences = ImmutableArray.CreateRange(new byte[39]),
            AngelWingWeaponPolicy = weighted
        };
        BattleSession session = new(definition, BattleAtbMode.TurnBased);
        typeof(BattleSession).GetMethod("DispatchNativeCompelledActors", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(session, null);
        BattleAttackCommand queued = Assert.Single(session.QueuedActions);
        Assert.Equal(selected.ActionId, queued.ActionId);
        Assert.True(queued.FreeNativeMagic);
        Assert.Null(queued.MagicReservationId);
        NativeBattleRandomState expected = seed.Draw(out _);
        NativeBattleRandomState actual = session.Capture().Random!;
        Assert.Equal(expected.Lane, actual.Lane);
        Assert.Equal(expected.Indexes.ToArray(), actual.Indexes.ToArray());
        BattleSession restored = session.ForkForContinuation();
        Assert.Equal(queued.ActionId, Assert.Single(restored.QueuedActions).ActionId);
        Assert.Equal(actual.Indexes.ToArray(), restored.Capture().Random!.Indexes.ToArray());
    }

    private sealed record DrawPointFixture(int Index, byte Record, string Spell);
    private sealed record EncodedRowFixture(int Id, byte[] Bytes);
    private sealed record CardTextFixture(EncodedRowFixture Name, EncodedRowFixture Description);
    private sealed record TableFixture(int ScanByteLength, int Rank, int Salary, int Card, TripleTriadElement Element, EncodedRowFixture[] ScanRows, CardTextFixture? CardText);
    private sealed record MenuFixture(int LevelDivisor, int PointCap, int WeaponPriceMultiplier, int[] PresentDayShops);
    private sealed record Fixture(string Mods, string Catalog, string PackageId, string[] ActiveFeatures, DrawPointFixture? DrawPoint, PostActionHpCost? ActionCost, TableFixture? Tables, MenuFixture? Menu, Dictionary<int, string>? AngelWing, Dictionary<string, bool>? Notices, bool VerifyLifecycle = false);
}
