using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF8.Assets;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestAbilityCatalogTests
{
    [Fact]
    public void Cached_catalog_reuses_choices_and_refreshes_native_inputs()
    {
        NativeCharacterVitals vitals = (NativeCharacterVitals)RuntimeHelpers.GetUninitializedObject(typeof(NativeCharacterVitals));
        CrossoverFf8BattleKit kit = Kit(3, 15);
        GameplaySaveLimitProgress limits = new(1, 0, 0, 0, ImmutableArray.CreateRange(new byte[8]), 0, 0, 0);
        BattleNativeAction[] actions = [Action(15, 0, 1), Action(15, 0, 2), Action(15, 1, 2)];
        int builds = 0;
        CrossoverGuestAbilityCatalogCache cache = new((working, currentKit, progress, crisis) =>
        {
            builds++;
            return CrossoverGuestAbilityCatalog.Read(actions, [], Binding, working, currentKit, progress, crisis);
        });
        IReadOnlyList<CrossoverGuestAbility> first = cache.Read(vitals, kit, limits, 1);
        for (int query = 0; query < 1000; query++)
        {
            Assert.Same(first, cache.Read(vitals, kit, limits, 1));
        }
        Assert.Equal(1, builds);
        Assert.Equal((byte)1, Assert.Single(first).NativeAction!.CrisisLevel);
        Assert.Equal((byte)2, Assert.Single(cache.Read(vitals, kit, limits, 2)).NativeAction!.CrisisLevel);
        limits = limits with { BlueMagicFlags = 3 };
        Assert.Equal(2, cache.Read(vitals, kit, limits, 2).Count);
        vitals = vitals with { };
        Assert.Equal(2, cache.Read(vitals, kit, limits, 2).Count);
        kit = kit with { };
        Assert.Equal(2, cache.Read(vitals, kit, limits, 2).Count);
        Assert.Empty(cache.Read(vitals, kit, limits, 0));
        Assert.Equal(6, builds);
    }

    [Fact]
    public void Blue_magic_uses_only_learned_spells_and_the_retained_crisis_record()
    {
        BattleNativeAction[] actions = [Action(15, 0, 1), Action(15, 0, 2), Action(15, 1, 2), Action(15, 2, 2)];
        GameplaySaveLimitProgress limits = new(5, 0, 0, 0, ImmutableArray.CreateRange(new byte[8]), 0, 0, 0);
        CrossoverFf8BattleKit kit = Kit(3, 15);
        NativeCharacterVitals unusedVitals = (NativeCharacterVitals)RuntimeHelpers.GetUninitializedObject(typeof(NativeCharacterVitals));
        IReadOnlyList<CrossoverGuestAbility> choices = CrossoverGuestAbilityCatalog.Read(actions, [], Binding, unusedVitals, kit, limits, 2);
        Assert.Equal(new ushort[] { 0x0F00, 0x0F02 }, choices.Select(choice => choice.Key));
        Assert.All(choices, choice =>
        {
            Assert.Equal("Blue Magic", choice.Category);
            Assert.Equal((byte)2, choice.NativeAction!.CrisisLevel);
            Assert.Null(choice.RuleUnsupportedReason);
        });
        Assert.Empty(CrossoverGuestAbilityCatalog.Read(actions, [], Binding, unusedVitals, kit, limits, 0));
    }

    [Theory]
    [InlineData(16, GuardianEffectKind.Native, 6, 254, 70, 11, 0x50A9A0)]
    [InlineData(6, GuardianEffectKind.Native, 0, 254, 64, 14, 0x50B2A0)]
    [InlineData(0, GuardianEffectKind.Odin, 0, 245, 0, 0, 0x50B830)]
    [InlineData(16, GuardianEffectKind.Gilgamesh, 7, 245, 7, 0, 0x50B830)]
    [InlineData(16, GuardianEffectKind.Gilgamesh, 8, 245, 8, 0, 0x50B830)]
    [InlineData(16, GuardianEffectKind.Gilgamesh, 9, 245, 9, 0, 0x50B830)]
    [InlineData(16, GuardianEffectKind.Gilgamesh, 10, 245, 10, 0, 0x50B830)]
    [InlineData(16, GuardianEffectKind.Phoenix, 0, 245, 1, 0, 0x50B830)]
    [InlineData(6, GuardianEffectKind.Boko, 0, 244, 2, 14, 0x50B2A0)]
    [InlineData(16, GuardianEffectKind.Moomba, 0, 244, 15, 11, 0x50A9A0)]
    public void A_guest_guardian_owns_its_charge_while_the_installed_attack_owns_the_cast(int slot, GuardianEffectKind kind, int variant, byte command, ushort argument, byte sequence, uint callback)
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        GuardianDefinition configured = new() { Id = "tests/echo", Name = "Echo", NativeId = slot < 16 ? slot : null, Effects = [new(kind, variant)] };
        NativeCharacterVitals vitals = GuardianForceAbilityEditorTests.Source().WithGuardianRoster([configured]);
        if (slot >= 16)
        {
            vitals = vitals.AcquireGuardianForce(slot);
        }
        vitals.GuardianForces[slot] = vitals.GuardianForces[slot] with { HitPoints = 9 };
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 1u << slot } };
        CrossoverGuestAbility choice = Assert.Single(CrossoverGuestAbilityCatalog.Read(assets, vitals, Kit(0, 5) with { Commands = [3] }, null, 0));
        Assert.Null(choice.RuleUnsupportedReason);
        Assert.Equal(0xFE40 + slot, choice.Key);
        BattleNativeAction attack = choice.NativeAction!;
        Assert.Equal(254, attack.Command);
        Assert.Equal(64 + slot, attack.ActionId);
        Assert.Equal(configured.Effects[0], attack.SummonEffect);
        Assert.Null(CrossoverBattleAbilityRules.UnsupportedReason(attack));
        Assert.Equal(kind == GuardianEffectKind.Odin || kind == GuardianEffectKind.Gilgamesh && variant == 10, CrossoverBattleAbilityRules.IsGuardianEjection(attack));
        BattleNativeAction source = Assert.Single(assets.NativeActions, item => item.Command == command && item.ActionId == argument);
        Assert.Equal(source.ReadPresentationInvocation(), attack.ReadPresentationInvocation());
        NativeBattleActionHeaderSlot header = CrossoverNativeMagicPresentation.CastHeader(attack, new BattlePartyActorModel(new("guest")), 1, []);
        Assert.Equal(command, header.Command);
        Assert.Equal(argument, header.Action);
        Assert.Equal(sequence, header.Sequence);
        Assert.Equal(source.MagicId, header.Effect);
        Assert.Equal(callback, NativeBattleActionGraphics.SelectService(header).Callback);
    }

    [Theory]
    [InlineData(GuardianEffectKind.Angelo, 19, 0, 19)]
    [InlineData(GuardianEffectKind.MiniMog, 240, 6, 38)]
    public void A_guardian_binds_the_original_effect_without_requiring_its_other_command(GuardianEffectKind kind, byte command, ushort argument, byte presentationCommand)
    {
        GuardianDefinition extra = new() { Id = "tests/echo", Name = "Echo", Effects = [new(kind)] };
        NativeCharacterVitals vitals = GuardianForceAbilityEditorTests.Source().WithGuardianRoster([extra]).AcquireGuardianForce(16);
        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { HitPoints = 9 };
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 1u << 16 } };
        BattleNativeAction source = Action(command, argument, 0) with { CrisisLevel = null };
        CrossoverGuestAbility choice = Assert.Single(CrossoverGuestAbilityCatalog.Read([source], [], Binding, vitals, Kit(0, 5) with { Commands = [3] }, null, 0));
        Assert.Null(choice.RuleUnsupportedReason);
        BattleNativeAction attack = Assert.Single(choice.GuardianSummon!.Attacks);
        Assert.Equal(254, attack.Command);
        Assert.Equal(presentationCommand, attack.ReadPresentationInvocation().Command);
    }

    [Theory]
    [InlineData(GuardianEffectMode.Random)]
    [InlineData(GuardianEffectMode.Sequential)]
    public void Guest_guardians_keep_the_complete_attack_list_under_one_command(GuardianEffectMode mode)
    {
        GuardianDefinition extra = new() { Id = "tests/echo", Name = "Echo", Mode = mode, Effects = [new(GuardianEffectKind.Native), new(GuardianEffectKind.Native, 1)] };
        NativeCharacterVitals vitals = GuardianForceAbilityEditorTests.Source().WithGuardianRoster([extra]).AcquireGuardianForce(16);
        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { HitPoints = 9 };
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 1u << 16 } };
        CrossoverFf8BattleKit kit = Kit(0, 5) with { Commands = [3] };
        BattleNativeAction source = Action(254, 64, 0) with { CrisisLevel = null, KernelSection = 2, TargetFlags = 0x40 };
        CrossoverGuestAbility choice = Assert.Single(CrossoverGuestAbilityCatalog.Read([source, source with { ActionId = 65 }], [], Binding, vitals, kit, null, 0));
        Assert.Null(choice.RuleUnsupportedReason);
        Assert.Equal(mode, choice.GuardianSummon!.Mode);
        Assert.Equal(extra.Effects.ToArray(), choice.GuardianSummon.Attacks.Select(attack => attack.SummonEffect).ToArray());
        Assert.All(choice.GuardianSummon.Attacks, attack => Assert.Equal(choice.Key, CrossoverGuestAbilityCatalog.Key(attack.Command, attack.ActionId)));
    }

    [Fact]
    public void A_guardian_draws_only_for_a_random_list_and_never_rerolls_a_saved_choice()
    {
        BattleNativeAction attack = Action(254, 64, 0);
        BattleGuardianSummon random = new(GuardianEffectMode.Random, [attack, attack, attack, attack]);
        Assert.Equal(0, random.SelectAttackIndex(0, () => 0));
        Assert.Equal(1, random.SelectAttackIndex(0, () => 64));
        Assert.Equal(3, random.SelectAttackIndex(0, () => 255));
        Assert.False(random.CanContinue(1));
        Assert.Throws<InvalidDataException>(() => random.SelectAttackIndex(1, () => 0));
        BattleGuardianSummon single = random with { Attacks = [attack] };
        Assert.Equal(0, single.SelectAttackIndex(0, () => throw new InvalidOperationException()));
        BattleGuardianSummon sequence = random with { Mode = GuardianEffectMode.Sequential };
        Assert.Equal(2, sequence.SelectAttackIndex(2, () => throw new InvalidOperationException()));
        Assert.True(sequence.CanContinue(3));
        Assert.False(sequence.CanContinue(4));
        Assert.Throws<InvalidDataException>(() => sequence.SelectAttackIndex(4, () => 0));
    }

    [Fact]
    public void Guest_automatic_support_uses_current_guardian_hp_and_the_saved_passive()
    {
        GuardianDefinition extra = new() { Id = "tests/echo", Name = "Echo", AutoSummon = GuardianAutoSummon.Odin, Effects = [new(GuardianEffectKind.Odin)] };
        NativeCharacterVitals vitals = GuardianForceAbilityEditorTests.Source().WithGuardianRoster([extra]).AcquireGuardianForce(16);
        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { HitPoints = 9 };
        CrossoverGuestGuardianProgress progress = CrossoverGuestGuardianProgress.Empty;
        Assert.True(progress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Odin));
        progress = progress.WithGuardianHp(vitals, 16, 0);
        Assert.False(progress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Odin));
        Assert.True(progress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Gilgamesh));
        progress = progress.WithGuardianHp(vitals, 16, 1);
        Assert.True(progress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Odin));
        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { AutoSummonDisabled = true };
        Assert.False(progress.AllowsAutomaticSummon(vitals, GuardianAutoSummon.Odin));
    }

    [Fact]
    public void A_managed_guardian_retains_its_own_guest_command_and_settlement_records()
    {
        NativeCharacterVitals original = GuardianForceAbilityEditorTests.Source();
        GuardianDefinition extra = new() { Id = "tests/echo", Name = "Echo", Effects = [new(GuardianEffectKind.Native)] };
        NativeCharacterVitals vitals = original.WithGuardianRoster([extra]).AcquireGuardianForce(16);
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 1u << 16 } };
        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { HitPoints = 9 };
        CrossoverFf8BattleKit kit = Kit(0, 5) with { Commands = [3] };
        BattleNativeAction source = Action(254, 64, 0) with { CrisisLevel = null, KernelSection = 2, TargetFlags = 0x40 };
        CrossoverGuestAbility choice = Assert.Single(CrossoverGuestAbilityCatalog.Read([source], [], Binding, vitals, kit, null, 0));
        Assert.Equal((ushort)0xFE50, choice.Key);
        Assert.Equal("Echo", choice.Name);
        Assert.Equal(9, choice.Stock);
        Assert.Null(choice.RuleUnsupportedReason);

        ushort[] before = vitals.Records[0].GuardianForceCompatibility!;
        ushort[] after = before.ToArray();
        NativeBattleGuardianForceRules.ApplyAffinity(choice.NativeAction!, after, [16]);
        CrossoverGuestGuardianProgress changes = new([new(0, before, after)], [new(16, 9, 7)], [new(16, 0, 1, 0, 0)], 1u << 16);
        NativeCharacterVitals settled = changes.Apply(vitals, [0]);
        NativeCharacterVitals resumed = GameplaySaveCharacters.Capture(settled).Restore(original);
        Assert.Equal(7, resumed.GuardianForces[16].HitPoints);
        Assert.Equal((ushort?)1, resumed.GuardianForces[16].KillCount);
        Assert.Equal(2900, resumed.Records[0].GuardianForceCompatibility![16]);
        Assert.Equal(before[0], resumed.Records[0].GuardianForceCompatibility![0]);
        Assert.Equal(vitals.GuardianForces[0].HitPoints, resumed.GuardianForces[0].HitPoints);
    }

    [Fact]
    public void Guardian_choices_retain_knocked_out_junctions_as_unavailable()
    {
        NativeCharacterVitals vitals = (NativeCharacterVitals)RuntimeHelpers.GetUninitializedObject(typeof(NativeCharacterVitals));
        vitals = vitals with
        {
            Records = [new(0, new(1, 1), 0, new(7, 0, 0, new byte[19]), 0, 0, 0, new byte[6], [], 0, 0)],
            GuardianForces = [new(100, 1, 20, new(0, 1ul << 19), 100, [], 0, 0), new(0, 0, 20, new(0, 0), 100, [], 0, 0), new(0, 1, 0, new(0, 0), 100, [], 0, 0)],
            Definitions = new([], [], [], [new(10, 0, 0, 1, 0), new(10, 0, 0, 1, 0), new(10, 0, 0, 1, 0)], [new(0, 0, 20), .. Enumerable.Range(0, 8).Select(_ => new NativeStatModifier(0, 0, 0))])
        };
        BattleActionDefinition[] definitions = Enumerable.Range(0, 3).Select(id => new BattleActionDefinition(BattleAbility.GuardianForce, id, $"GF {id}", BattleActionEffect.Native, 0, false) { NativeAction = Action(254, (ushort)(64 + id), 0) }).ToArray();
        CrossoverFf8BattleKit kit = Kit(0, 5) with { Commands = [3] };
        IReadOnlyList<CrossoverGuestAbility> choices = CrossoverGuestAbilityCatalog.Read([], definitions, Binding, vitals, kit, null, 0);
        Assert.Equal(new ushort[] { 0xFE40, 0xFE42 }, choices.Select(choice => choice.Key));
        CrossoverGuestAbility choice = choices[0];
        Assert.Equal((ushort)0xFE40, choice.Key);
        Assert.Equal("GF", choice.Category);
        Assert.Equal("GF 0", choice.Name);
        Assert.Equal(20, choice.Stock);
        Assert.Equal(2, choice.AbilityLevel);
        Assert.Equal(20, choice.DamagePercent);
        Assert.Equal(0, choices[1].Stock);
        Assert.Equal("This Guardian Force is knocked out.", choices[1].RuleUnsupportedReason);
        CrossoverGuardianDamageLimits limits = new(12_345, ImmutableDictionary<int, int>.Empty.Add(83, 24_321));
        IReadOnlyList<CrossoverGuestAbility> capped = CrossoverGuestAbilityCatalog.Read([], definitions, Binding, vitals, kit, null, 0, guardianDamageLimits: limits);
        Assert.Equal(24_321, capped[0].GuardianForceDamageLimit);
        Assert.Equal(12_345, capped[1].GuardianForceDamageLimit);
        Assert.Empty(CrossoverGuestAbilityCatalog.Read([], definitions, Binding, vitals, kit with { Commands = [] }, null, 0));
        vitals = vitals with { Records = [vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 0 } }] };
        Assert.Empty(CrossoverGuestAbilityCatalog.Read([], definitions, Binding, vitals, kit, null, 0));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(11)]
    [InlineData(14)]
    [InlineData(16)]
    [InlineData(19)]
    public void Process_driven_limits_expose_the_invocation_without_inventing_a_selected_action(byte command)
    {
        NativeCharacterVitals unusedVitals = (NativeCharacterVitals)RuntimeHelpers.GetUninitializedObject(typeof(NativeCharacterVitals));
        CrossoverGuestAbility choice = Assert.Single(CrossoverGuestAbilityCatalog.Read([], [], Binding, unusedVitals, Kit(0, command), null, 4));
        Assert.Equal(command, choice.Command);
        Assert.Equal("Limit", choice.Category);
        Assert.Null(choice.NativeAction);
        if (command == 5)
        {
            Assert.False(string.IsNullOrWhiteSpace(choice.RuleUnsupportedReason));
        }
        else
        {
            Assert.Null(choice.RuleUnsupportedReason);
        }
    }

    [Fact]
    public void Limit_readiness_consumes_one_native_byte_only_when_selection_is_allowed()
    {
        CrossoverFf8BattleKit kit = Kit(3, 15);
        Ff7BattleAiActor source = new(0, 0, 0, 10, 10, 1, 100);
        NativeBattleRandomState random = NativeBattleRandomState.Initialize(7);
        NativeBattleRandomState expected = random.Draw(out byte roll);
        byte crisis = CrossoverGuestAbilityCatalog.SelectLimitLevel(kit, source, 2, false, random, out NativeBattleRandomState next);
        Assert.Equal(NativeBattleLimitRules.CrisisLevel(kit.Limit, 1, 100, 0, 0, 2, roll), crisis);
        Assert.Equal(expected.Indexes.ToArray(), next.Indexes.ToArray());
        Assert.Equal(expected.Lane, next.Lane);
        Assert.Equal((byte)0, CrossoverGuestAbilityCatalog.SelectLimitLevel(kit, source, 2, true, random, out next));
        Assert.Same(random, next);
        kit = kit with { Statuses = new(0, 0x200, []) };
        Assert.Equal((byte)0, CrossoverGuestAbilityCatalog.SelectLimitLevel(kit, source, 2, false, random, out next));
        Assert.Same(random, next);
    }

    [Fact]
    public void All_owned_magic_is_listed_without_requiring_an_effect_implementation()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select the installed original FFVIII resources.");
        using GameAssets game = new(root!);
        using BattleAssets assets = new(root!);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = vitals.FindPhysicalRow(0);
        int magicAbility = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        vitals.Records[row] = vitals.Records[row] with { Junction = vitals.Records[row].Junction with { Commands = (uint)magicAbility } };
        vitals = vitals with { MagicSystem = vitals.MagicSystem with { SharedMagicStock = true } };
        ushort[] spells = assets.NativeActions.Where(action => action.Command == 2 && action.ActionId > 0 && action.ActionId < vitals.MagicSystem.SharedBattleMasks.Length).Select(action => action.ActionId).Reverse().ToArray();
        foreach (ushort spell in spells)
        {
            vitals = vitals.ChangeMagicStock(row, spell, 4, MagicOperationReason.ScriptReward, out _);
        }
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(vitals, assets, 0);
        IReadOnlyList<CrossoverGuestAbility> choices = CrossoverGuestAbilityCatalog.Read(assets, vitals, kit, null, 0);
        Assert.Equal(spells, choices.Where(choice => choice.Category == "Magic").Select(choice => choice.Key));
        foreach (ushort spell in spells)
        {
            CrossoverGuestAbility choice = Assert.Single(choices, choice => choice.Key == spell);
            Assert.Equal("Magic", choice.Category);
            Assert.Equal(MagicCastingService.Quote(vitals, row, spell, MagicCastContext.Battle).Available, choice.Stock);
            Assert.Null(choice.RuleUnsupportedReason);
        }
        CrossoverGuestAbilityCatalogCache cache = new((working, currentKit, limits, crisis) => CrossoverGuestAbilityCatalog.Read(assets, working, currentKit, limits, crisis));
        IReadOnlyList<CrossoverGuestAbility> before = cache.Read(vitals, kit, null, 0);
        Assert.Same(before, cache.Read(vitals, kit, null, 0));
        ushort consumed = spells[0];
        NativeCharacterVitals exhausted = vitals.ChangeMagicStock(row, consumed, -4, MagicOperationReason.ScriptReward, out _);
        IReadOnlyList<CrossoverGuestAbility> after = cache.Read(exhausted, kit, null, 0);
        Assert.DoesNotContain(after, choice => choice.Command == 2 && choice.Key == consumed);
        Assert.Contains(before, choice => choice.Command == 2 && choice.Key == consumed && choice.Stock == 4);
    }

    [Fact]
    public void Suspended_configuration_migrates_stock_once_and_shares_infinite_casts_between_guests()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select the installed original FFVIII resources.");
        using GameAssets game = new(root!);
        using BattleAssets assets = new(root!);
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        NativeCharacterVitals origin = installed.DeepCopy();
        int squall = origin.FindPhysicalRow(0);
        int zell = origin.FindPhysicalRow(1);
        int magicAbility = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        foreach (int row in new[] { squall, zell })
        {
            origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)magicAbility } };
        }
        origin = origin.ChangeMagicStock(zell, 1, 24, MagicOperationReason.ScriptReward, out _);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        GameplayPreferences requested = document.Progression!.Rules.Preferences with { SharedMagicStock = true, InfiniteMagic = true };
        Assert.True(CrossoverGuestGameplayPreferences.NeedsMagicPreview(document, requested));
        MagicModePreview preview = CrossoverGuestGameplayPreferences.Preview(document, installed, requested);
        Assert.Contains(new MagicStockMove(zell, 1, 24), preview.Moves);
        GameplaySaveComponentDocument updated = CrossoverGuestGameplayPreferences.Apply(document, installed, requested);
        Assert.Equal(requested, updated.Progression!.Rules.Preferences);
        Assert.False(CrossoverGuestGameplayPreferences.NeedsMagicPreview(updated, requested));
        Assert.Same(updated.Characters, CrossoverGuestGameplayPreferences.Apply(updated, installed, requested).Characters);

        NativeCharacterVitals working = MagicCastingService.BeginEncounter(updated.RestoreCharacterVitals(installed), "shared-guest-test");
        Assert.Equal(24, working.GetMagicCount(squall, 1));
        CrossoverFf8BattleKit first = CrossoverFf8BattleKit.Read(working, assets, 0);
        CrossoverFf8BattleKit second = CrossoverFf8BattleKit.Read(working, assets, 1);
        Assert.Contains(CrossoverGuestAbilityCatalog.Read(assets, working, first, null, 0), choice => choice.Command == 2 && choice.Key == 1 && choice.Stock == 1 && choice.MagicStockCapacity == 1);
        Assert.Contains(CrossoverGuestAbilityCatalog.Read(assets, working, second, null, 0), choice => choice.Command == 2 && choice.Key == 1 && choice.Stock == 1 && choice.MagicStockCapacity == 1);
        working = MagicCastingService.Commit(MagicCastingService.Reserve(working, squall, 1, MagicCastContext.Battle, "shared-use"), "shared-use");
        CrossoverGuestAbility exhausted = Assert.Single(CrossoverGuestAbilityCatalog.Read(assets, working, second, null, 0), choice => choice.Command == 2 && choice.Key == 1);
        Assert.Equal(0, exhausted.Stock);
        Assert.Equal(1, exhausted.MagicStockCapacity);
        Assert.NotNull(exhausted.RuleUnsupportedReason);
        Assert.Equal(24, working.GetMagicCount(zell, 1));
        Assert.True(MagicCastingService.Quote(working, zell, 1, MagicCastContext.Field).Allowed);
    }

    [Fact]
    public void Native_keys_keep_magic_ids_and_separate_other_command_namespaces()
    {
        Assert.Equal((ushort)1, CrossoverGuestAbilityCatalog.Key(2, 1));
        Assert.Equal((ushort)0xFE40, CrossoverGuestAbilityCatalog.Key(254, 64));
        Assert.Equal((ushort)0x0F01, CrossoverGuestAbilityCatalog.Key(15, 1));
        Assert.Throws<NotSupportedException>(() => CrossoverGuestAbilityCatalog.Key(15, 256));
    }

    private static CrossoverFf8BattleKit Kit(byte character, byte command)
    {
        return new(0, 1, 100, 1, 0, null!, new(0, 0, []), null!, new(character, command, 0, 10, ImmutableArray.CreateRange(new byte[32])), 0, [], []) { CharacterId = character };
    }

    private static BattleNativeCommandBinding Binding(byte command)
    {
        return new(command, $"Native command {command}", 0, 0);
    }

    private static BattleNativeAction Action(byte command, ushort id, byte crisis)
    {
        return new(command, id, 19, id)
        {
            Name = $"Native spell {id}", CrisisLevel = crisis, MagicId = id, AttackType = 0, Power = 0, HitCount = 1, TargetFlags = 0, AttackFlags = 0, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
    }
}
