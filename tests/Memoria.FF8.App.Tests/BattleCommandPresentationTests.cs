using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleCommandPresentationTests
{
    private const int EnemyModel = 0;
    private const int EnemyLevel = 4;

    [Fact]
    public void PlainCommandLabelsSkipTheNameMapAndLocalizedTagsUseLiveNames()
    {
        BattleSession battle = CreateBattle([new(1, "Attack", 0x40, 0)]);
        string guardianName = "Wind";
        int reads = 0;
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, guardianForceName: _ =>
        {
            reads++;
            return guardianName;
        }, readPresentationUi: BattleHudTestPresentation.Visible);
        Assert.Equal("Attack", Assert.Single(hud.ChoiceLabels));
        Assert.Equal(0, reads);

        using InMemoryResourceSource source = new(new("test", GameDataEdition.Classic, [], "en"));
        ResourceService resources = new(source);
        hud.ConfigureLocalization(new(resources));
        string key = LocalizationSourceExporter.IndexedKey("en", "kernel_battlecommands_name", 1);
        resources.Prepare(null, localization: new(new Dictionary<string, LocalizationValue>
        {
            [key] = new("Call {Name Quetzacotl}", "test", "test")
        })).Commit();
        Assert.Equal("Call Wind", Assert.Single(hud.ChoiceLabels));
        guardianName = "Storm";
        BattleUiTests.TestCanvas canvas = new();
        hud.BuildView().Draw(canvas, new UiTheme());
        Assert.Contains("Call Storm", canvas.Texts);

        resources.Prepare(null, localization: new(new Dictionary<string, LocalizationValue>
        {
            [key] = new("{Char Squall} attacks", "test", "test")
        })).Commit();
        Assert.Equal("Party attacks", Assert.Single(hud.ChoiceLabels));
    }

    [Fact]
    public void Native_player_sequence_uses_the_original_command_table_and_special_command_rules()
    {
        ImmutableArray<byte> sequences = Enumerable.Range(0, 39).Select(value => (byte)value).ToImmutableArray();
        Assert.Equal((byte)2, NativeBattleActionGraphics.ResolvePlayerSequence(2, 0, 5, sequences));
        Assert.Equal((byte)14, NativeBattleActionGraphics.ResolvePlayerSequence(254, 0, 64, sequences));
        Assert.Equal((byte)11, NativeBattleActionGraphics.ResolvePlayerSequence(254, 0, 70, sequences));
        Assert.Equal((byte)0, NativeBattleActionGraphics.ResolvePlayerSequence(240, 0, 4, sequences));
        Assert.Equal((byte)9, NativeBattleActionGraphics.ResolvePlayerSequence(255, 9, 5, sequences));
        Assert.Throws<InvalidDataException>(() => NativeBattleActionGraphics.ResolvePlayerSequence(2, 0, 5, []));
    }

    [Theory]
    [InlineData(1, "Attack")]
    [InlineData(12, "Mug")]
    public void Smart_physical_caption_uses_its_command_identity_without_changing_the_preview(byte command, string name)
    {
        BattleSession battle = CreateBattle([new(command, name, 0x40, 0)]);
        using InMemoryResourceSource source = new(new("test", GameDataEdition.Classic, [], "en"));
        ResourceService resources = new(source);
        List<BattleInput> submitted = [];
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, execute: submitted.Add, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.ConfigureLocalization(new(resources));
        hud.Attack();
        BattleSmartAttackPreview preview = hud.TargetActionPreview!;
        Assert.Equal(name, hud.TargetActionCaption);
        string key = LocalizationSourceExporter.IndexedKey("en", "kernel_battlecommands_name", command);
        resources.Prepare(null, localization: new(new Dictionary<string, LocalizationValue> { [key] = new("Localized " + name, "test", "test") })).Commit();
        Assert.Equal("Localized " + name, hud.TargetActionCaption);
        Assert.Equal(preview, hud.TargetActionPreview);
        hud.Attack();
        Assert.Equal(preview, Assert.Single(submitted).SmartAttackPreview);
        Assert.Contains("Localized " + name, hud.Message);
    }

    [Theory]
    [InlineData(1, 33, "LV Down")]
    [InlineData(3, 34, "LV Up")]
    public void Cursor_memory_reopens_native_command_targeting_after_dispatch_and_actor_reselection(int row, byte command, string name)
    {
        BattleSession battle = CreateBattle([new(1, "Attack", 0x40, 0), new(33, "LV Down", 0x50, 0), new(2, "Magic", 0x40, 0), new(34, "LV Up", 0x50, 0)], secondActor: true);
        List<BattleInput> submitted = [];
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, execute: submitted.Add, readPresentationUi: BattleHudTestPresentation.Visible) { CursorMemory = true };
        hud.Choose(row);
        Assert.True(hud.SelectingTarget);
        hud.Attack();
        Assert.Equal(command << 16, Assert.Single(submitted).ActionId);
        hud.SelectParty("second");
        hud.SelectParty("party");
        Assert.Equal(row, hud.ChoiceIndex);
        Assert.Equal(name, hud.ChoiceLabels[hud.ChoiceIndex]);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingTarget);
        Assert.False(hud.SelectingAction);
        Assert.Equal("enemy", hud.SelectedTarget?.Id);
        Assert.Equal(command, Assert.Single(hud.ActionChoices).NativeAction!.Command);
        Assert.Single(submitted);
    }

    [Fact]
    public void Installed_command_catalog_preserves_names_localization_and_ordinary_command_targeting()
    {
        Assert.SkipUnless(Directory.Exists(TestResources.GameDirectory), "Installed battle resources are required.");
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(TestResources.GameDirectory);
        using InMemoryResourceSource source = new(new("test", GameDataEdition.Classic, [], "en"));
        ResourceService resources = new(source);
        LocalizationBattlePresentation presentation = new(resources);
        BattleNativeAction nativeAttack = assets.ReadPlayerNativeAttackData(game.ReadNewGameCharacterVitals(), 1);
        BattleNativeAction[] nativeActions = assets.NativeActions.ToArray();
        NativePocketStationState pocketStation = game.ReadNewGamePocketStation();
        NativeSavedBattleFlags battleFlags = game.ReadNewGameSavedBattleFlags();
        NativeEconomy economy = game.ReadNewGameEconomy();
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        BattleNativeEnemySpecial special = assets.ReadNativeEnemySpecial(EnemyModel);
        NativeBattleAiDefinition ai = assets.ReadEnemyAi(EnemyModel, EnemyLevel);
        BattleSession CreateInstalledBattle(BattleNativeCommandBinding[] bindings)
        {
            BattleDefinition definition = CreateDefinition(bindings, nativeActions, secondActor: false);
            definition.Combatants[0] = definition.Combatants[0] with { ModelId = nativeAttack.CharacterId!.Value, NativeAttack = nativeAttack };
            definition.Combatants[1] = definition.Combatants[1] with { NativeSpecial = special, NativeAi = ai };
            return new BattleSession(definition with
            {
                NativeCards = cards,
                NativePocketStation = pocketStation,
                NativeSavedBattleFlags = battleFlags.Value,
                NativeSavedBattleFlagsKnownMask = battleFlags.EffectiveKnownMask,
                NativeGil = new(economy.Gil, economy.PastGil)
            }, BattleAtbMode.TurnBased);
        }

        byte[] commands = [1, 2, 3, 4, 6, 7, 12, .. Enumerable.Range(23, 12).Select(command => (byte)command), 38];
        foreach (byte command in commands)
        {
            BattleNativeCommandBinding binding = assets.ReadNativeCommand(command);
            BattleSession battle = CreateInstalledBattle([binding]);
            BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
            hud.ConfigureLocalization(presentation);
            string before = JsonSerializer.Serialize(battle.Capture());
            Assert.Equal(new[] { binding.Name }, hud.ChoiceLabels);
            string key = LocalizationSourceExporter.IndexedKey("en", "kernel_battlecommands_name", command);
            resources.Prepare(null, localization: new(new Dictionary<string, LocalizationValue> { [key] = new("命令 " + command, "test", "test") })).Commit();
            Assert.Equal("命令 " + command, Assert.Single(hud.ChoiceLabels));
            resources.Prepare(null, localization: LocalizationCatalog.Empty).Commit();
            Assert.Equal(binding.Name, Assert.Single(hud.ChoiceLabels));
            if (BattleCommandPresentation.AbilityFor(command) == BattleAbility.NativeCommand)
            {
                hud.Choose(0);
                Assert.True(hud.SelectingTarget);
                Assert.False(hud.SelectingAction);
                Assert.Equal(command, Assert.Single(hud.ActionChoices).NativeAction!.Command);
                hud.Navigate(MenuInput.Cancel);
                Assert.False(hud.SelectingTarget);
                Assert.False(hud.SelectingAction);
                Assert.Equal(binding.Name, Assert.Single(hud.ChoiceLabels));
            }
            Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
        }
        BattleNativeCommandBinding down = assets.ReadNativeCommand(33);
        BattleNativeCommandBinding up = assets.ReadNativeCommand(34);
        BattleSession combined = CreateInstalledBattle([assets.ReadNativeCommand(1), down, assets.ReadNativeCommand(2), up]);
        BattleHudController combinedHud = new(combined, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        Assert.Equal(new[] { assets.ReadNativeCommand(1).Name, down.Name, assets.ReadNativeCommand(2).Name, up.Name }, combinedHud.ChoiceLabels);
        foreach (int row in new[] { 1, 3 })
        {
            combinedHud.Choose(row);
            BattleActionDefinition action = Assert.Single(combinedHud.ActionChoices);
            BattleNativeCommandBinding expected = row == 1 ? down : up;
            Assert.Equal(expected.Command, action.NativeAction!.Command);
            Assert.Equal((ushort)expected.ActionId, action.NativeAction.ActionId);
            combinedHud.Navigate(MenuInput.Cancel);
        }
    }

    [Theory]
    [InlineData(1, 33)]
    [InlineData(3, 34)]
    public void Native_command_rows_retain_slot_order_and_dispatch_only_the_selected_command(int row, byte command)
    {
        BattleSession battle = CreateBattle([new(1, "Attack", 0x40, 0), new(33, "LV Down", 0x50, 0), new(2, "Magic", 0x40, 0), new(34, "LV Up", 0x50, 0)]);
        List<BattleInput> submitted = [];
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, execute: input =>
        {
            GameWorld.ExecuteBattleCommand(battle, input);
            submitted.Add(input);
        }, readPresentationUi: BattleHudTestPresentation.Visible);

        Assert.Equal(new[] { "Attack", "LV Down", "Magic", "LV Up" }, hud.ChoiceLabels);
        Assert.Equal(new[] { BattleAbility.Attack, BattleAbility.NativeCommand, BattleAbility.Magic, BattleAbility.NativeCommand }, hud.Commands);
        hud.Choose(row);

        BattleActionDefinition action = Assert.Single(hud.ActionChoices);
        Assert.Equal(command, action.NativeAction!.Command);
        Assert.DoesNotContain("NativeCommand", hud.Message);
        Assert.True(hud.SelectingTarget);
        Assert.False(hud.SelectingAction);
        Assert.Empty(submitted);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal("enemy", hud.SelectedTarget?.Id);
        hud.SelectTarget("enemy", confirm: true);

        BattleInput input = Assert.Single(submitted);
        Assert.Equal(BattleAbility.NativeCommand, input.Ability);
        Assert.Equal(command << 16, input.ActionId);
        Assert.Equal("enemy", input.TargetId);
        BattleAttackCommand queued = Assert.Single(battle.QueuedActions);
        Assert.Equal(command, queued.NativeQueuedCommand);
        Assert.Equal(input.ActionId, queued.ActionId);
        Assert.Equal(input.TargetId, queued.TargetId);
    }

    [Fact]
    public void Restored_collapsed_abilities_recover_distinct_rows_without_mutating_saved_state()
    {
        BattleSession original = CreateBattle([new(12, "Mug", 0x40, 0), new(33, "LV Down", 0x50, 0), new(2, "Magic", 0x40, 0), new(34, "LV Up", 0x50, 0)]);
        BattleSession battle = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(original.Capture()))!);
        string before = JsonSerializer.Serialize(battle.Capture());
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);

        Assert.Equal(new[] { "Mug", "LV Down", "Magic", "LV Up" }, hud.ChoiceLabels);
        Assert.Equal(new[] { 12, 33, 2, 34 }, BattleCommandPresentation.Read(battle.Combatants[0]).Select(command => command.Command));
        hud.BuildView().Draw(new BattleUiTests.TestCanvas(), new Memoria.FF8.Ui.UiTheme());

        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Theory]
    [InlineData(1, "Attack")]
    [InlineData(2, "Magic")]
    [InlineData(3, "GF")]
    [InlineData(4, "Item")]
    [InlineData(6, "Draw")]
    [InlineData(12, "Mug")]
    [InlineData(33, "LV Down")]
    [InlineData(34, "LV Up")]
    public void Command_names_follow_numeric_localization_identity_and_hot_reload_with_native_fallback(byte command, string name)
    {
        using InMemoryResourceSource source = new(new("test", GameDataEdition.Classic, [], "en"));
        ResourceService resources = new(source);
        LocalizationBattlePresentation presentation = new(resources);
        BattleSession battle = CreateBattle([new(command, name, command is 33 or 34 ? (byte)0x50 : (byte)0x40, 0)]);
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.ConfigureLocalization(presentation);
        string before = JsonSerializer.Serialize(battle.Capture());
        string key = LocalizationSourceExporter.IndexedKey("en", "kernel_battlecommands_name", command);
        Assert.Equal(name, Assert.Single(hud.ChoiceLabels));

        resources.Prepare(null, localization: new(new Dictionary<string, LocalizationValue> { [key] = new("å‘½ä»¤ " + command, "test", "test") })).Commit();
        Assert.Equal("å‘½ä»¤ " + command, Assert.Single(hud.ChoiceLabels));
        resources.Prepare(null, localization: new(new Dictionary<string, LocalizationValue> { [key] = new("ÐšÐ¾Ð¼Ð°Ð½Ð´Ð° " + command, "test", "test") })).Commit();
        Assert.Equal("ÐšÐ¾Ð¼Ð°Ð½Ð´Ð° " + command, Assert.Single(hud.ChoiceLabels));
        resources.Prepare(null, localization: LocalizationCatalog.Empty).Commit();
        Assert.Equal(name, Assert.Single(hud.ChoiceLabels));
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    private static BattleSession CreateBattle(BattleNativeCommandBinding[] commands, bool secondActor = false)
    {
        return new BattleSession(CreateDefinition(commands, [LevelCommand(33, "LV Down", 13, 4), LevelCommand(34, "LV Up", 16, 16)], secondActor), BattleAtbMode.TurnBased);
    }

    private static BattleDefinition CreateDefinition(BattleNativeCommandBinding[] commands, BattleNativeAction[] nativeActions, bool secondActor)
    {
        ImmutableArray<NativeBattleDrawSlot> drawBand = [.. Enumerable.Repeat(new NativeBattleDrawSlot(0, 0), 4)];
        ExpandedEnemyLevel enemyLevel = new(100, [10, 10, 10, 10, 10, 10], 0);
        ExpandedEnemyLevelProfile enemyLevels = new([.. Enumerable.Repeat(enemyLevel, GameplayLevelRules.DefaultMaximumLevel)], [drawBand, drawBand, drawBand]);
        return new BattleDefinition
        {
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = commands.Select(command => BattleCommandPresentation.AbilityFor(command.Command)).Distinct().ToArray(), NativeCommands = [.. commands], NativeCommandSlots = [.. commands.Select(command => command.Command).Concat(new byte[4]).Take(4)] },
                .. (secondActor ? new BattleCombatantDefinition[] { new() { Id = "second", Name = "Second", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum } } : []),
                new() { Id = "enemy", Name = "Enemy", ModelId = EnemyModel, Level = EnemyLevel }
            ],
            NativeActions = nativeActions,
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            ExpandedEnemyLevels = ImmutableSortedDictionary<int, ExpandedEnemyLevelProfile>.Empty.Add(EnemyModel, enemyLevels)
        };
    }

    private static BattleNativeAction LevelCommand(byte command, string name, byte attackType, byte power)
    {
        return new(command, 0, 10, command)
        {
            Name = name,
            MagicId = 0,
            AttackType = attackType,
            Power = power,
            HitCount = 1,
            TargetFlags = 0x50,
            AttackFlags = 0,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = 255,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [],
            SupplementalRecord = []
        };
    }
}
