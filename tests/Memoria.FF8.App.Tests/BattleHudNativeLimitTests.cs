using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class BattleHudNativeLimitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "GameplayRegression")]
    public void DamageCallbackPreservesSelectedLimitAndItsTarget(bool targeting)
    {
        BattleSession battle = Create(twoPlayers: true);
        BattleHudController hud = Hud(battle);
        List<MenuSound> sounds = [];
        hud.SoundRequested += sounds.Add;
        hud.AdvancePresentation(TimeSpan.Zero);
        hud.Navigate(MenuInput.Right);
        if (targeting)
        {
            hud.Navigate(MenuInput.Confirm);
        }
        string? target = hud.SelectedTarget?.Id;
        byte crisis = battle.GetNativeLimitLevel("squall");
        BattleCombatant actor = battle.Combatants.Single(actor => actor.Id == "squall");
        typeof(BattleSession).GetMethod("QueueExpandedAiCallback", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(battle, [actor, 2, null]);

        hud.AdvancePresentation(TimeSpan.Zero);
        hud.BuildView();

        Assert.Equal("squall", hud.SelectedActor?.Id);
        Assert.Equal(BattleAbility.LimitBreak, hud.SelectedCommand);
        Assert.Equal(targeting, hud.SelectingTarget);
        Assert.Equal(target, hud.SelectedTarget?.Id);
        Assert.Equal(crisis, battle.GetNativeLimitLevel("squall"));
        Assert.Single(sounds, sound => sound == MenuSound.BattleLimitCursor);
        hud.CycleCommandActor();
        Assert.Equal("quistis", hud.SelectedActor?.Id);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        Assert.False(hud.SelectingTarget);
    }

    [Fact]
    public void One_incompatible_family_can_be_inspected_with_reason_without_readiness_or_resource_changes()
    {
        BattleSnapshot snapshot = Create().Capture();
        BattleCombatantDefinition actor = snapshot.Definition.Combatants[0];
        BattleDefinition definition = snapshot.Definition with { Combatants = [actor with { NativeLimitFamilies = [new(BattleLimitFamily.Renzokuken, actor.NativeLimit!)], WeaponProfile = new(0, 8, 0, BattleWeaponCapabilities.MachineGun, 0) }, snapshot.Definition.Combatants[1]] };
        BattleSession battle = BattleSession.Restore(snapshot with { Definition = definition });
        BattleHudController hud = Hud(battle);
        string before = JsonSerializer.Serialize(battle.Capture());

        Assert.False(hud.NativeLimitAvailable);
        hud.Navigate(MenuInput.Right);
        Assert.Equal(BattleAbility.LimitBreak, hud.SelectedCommand);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingNativeLimitFamilies);
        Assert.Contains("Requires a gunblade", Assert.Single(hud.ChoiceLabels));
        Assert.False(Assert.Single(hud.ActionChoices).Available);
        hud.Navigate(MenuInput.Confirm);
        Assert.False(hud.SelectingTarget);
        hud.Navigate(MenuInput.Cancel);
        Assert.False(hud.SelectingAction);
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Fact]
    public void Explicit_zero_families_cannot_reveal_a_native_fallback_command()
    {
        BattleSnapshot snapshot = Create().Capture();
        BattleCombatantDefinition actor = snapshot.Definition.Combatants[0];
        BattleDefinition definition = snapshot.Definition with { Combatants = [actor with { NativeLimitFamilies = [] }, snapshot.Definition.Combatants[1]] };
        BattleSession battle = BattleSession.Restore(snapshot with { Definition = definition, NativeLimits = [] });
        BattleHudController hud = Hud(battle);
        string before = JsonSerializer.Serialize(battle.Capture());

        hud.Navigate(MenuInput.Right);

        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        Assert.False(hud.NativeLimitAvailable);
        Assert.False(hud.SelectingNativeLimitFamilies);
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Fact]
    public void Five_family_selector_scrolls_enters_native_flow_and_cancels_without_crisis_roll()
    {
        BattleSnapshot snapshot = Create().Capture();
        BattleCombatantDefinition actor = snapshot.Definition.Combatants[0];
        BattleNativeLimitDefinition original = actor.NativeLimit!;
        BattleNativeLimitFamilyDefinition[] families =
        [
            new(BattleLimitFamily.Renzokuken, original),
            new(BattleLimitFamily.Duel, original with { CharacterId = 1, Command = 11, InvocationChoices = [new(11, "Duel", 0x50, 0)] }),
            new(BattleLimitFamily.BlueMagic, original with { CharacterId = 3, Command = 15 }),
            new(BattleLimitFamily.Slot, original with { CharacterId = 5, Command = 16 }),
            new(BattleLimitFamily.AngelWing, original with { CharacterId = 4, Command = 19 })
        ];
        BattleDefinition definition = snapshot.Definition with { Combatants = [actor with { NativeLimitFamilies = families, WeaponProfile = new(0, 0, 0, BattleWeaponCapabilities.Gunblade, 1) }, snapshot.Definition.Combatants[1]] };
        BattleSession battle = BattleSession.Restore(snapshot with { Definition = definition });
        BattleHudController hud = Hud(battle);
        string random = JsonSerializer.Serialize(battle.Capture().Random);
        byte crisis = battle.GetNativeLimitLevel("squall");

        hud.Navigate(MenuInput.Right);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingNativeLimitFamilies);
        Assert.Equal(5, hud.ChoiceLabels.Count);
        for (int index = 0; index < 4; index++)
        {
            hud.Navigate(MenuInput.Down);
        }
        Assert.True(hud.ChoiceStart > 0);
        for (int index = 0; index < 3; index++)
        {
            hud.Navigate(MenuInput.Up);
        }
        hud.Navigate(MenuInput.Confirm);
        Assert.False(hud.SelectingNativeLimitFamilies);
        Assert.True(hud.SelectingTarget);
        Assert.Equal((byte)11, hud.SelectedActor!.NativeLimit!.Command);
        hud.Navigate(MenuInput.Cancel);
        Assert.True(hud.SelectingNativeLimitFamilies);
        hud.Navigate(MenuInput.Cancel);
        Assert.False(hud.SelectingAction);
        Assert.Equal(crisis, battle.GetNativeLimitLevel("squall"));
        Assert.Equal(random, JsonSerializer.Serialize(battle.Capture().Random));
    }

    [Fact]
    public void Limit_arrow_uses_native_artwork_and_blinks_without_advancing_battle_or_rerolling()
    {
        BattleSession battle = Create();
        BattleHudController hud = Hud(battle);
        string before = JsonSerializer.Serialize(battle.Capture());
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        BattleUiTests.TestCanvas first = new();
        view.Draw(first, new UiTheme());
        var arrow = Assert.Single(first.Images, image => image.Source.Id == 6);
        Assert.Equal(new UiImageSource(UiImageKind.Icon, 6, 5), arrow.Source);
        Assert.DoesNotContain(first.Texts, text => text.Contains('>'));
        Assert.Equal("Attack", hud.ChoiceLabels[0]);
        hud.AdvancePresentation(TimeSpan.FromSeconds(2.125 / BattlePresentationTiming.CallbacksPerSecond));
        BattleUiTests.TestCanvas next = new();
        view.Draw(next, new UiTheme());
        Assert.Equal(new UiImageSource(UiImageKind.Icon, 6, 0), Assert.Single(next.Images).Source);
        Assert.Equal(arrow.Bounds, Assert.Single(next.Images).Bounds);
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
        hud.Navigate(MenuInput.Right);
        BattleUiTests.TestCanvas selected = new();
        view.Draw(selected, new UiTheme());
        Assert.Empty(selected.Images);
        Assert.Equal("Renzokuken", hud.ChoiceLabels[0]);
    }

    [Fact]
    public void Right_returns_from_scan_before_a_fresh_press_can_reveal_a_limit()
    {
        BattleHudController hud = Hud(Create());
        Assert.True(hud.NativeLimitAvailable);
        hud.Navigate(MenuInput.Left);
        Assert.True(hud.ShowingScanCommandPage);

        hud.SetNativeCommandButtons(0x2000);
        hud.Navigate(MenuInput.Right);
        Assert.False(hud.ShowingScanCommandPage);
        hud.SetNativeCommandButtons(0x2000);
        hud.Navigate(MenuInput.Right);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);

        hud.SetNativeCommandButtons(0);
        hud.SetNativeCommandButtons(0x2000);
        Assert.Equal(BattleAbility.LimitBreak, hud.SelectedCommand);
    }

    [Fact]
    public void Named_standalone_continues_command_selection_and_restores_without_an_extra_draw()
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_LIMIT_SELECTION_SNAPSHOT");
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_LIMIT_SELECTION_OUTPUT");
        Assert.SkipUnless(source is not null && File.Exists(source) && output is not null, "An optional standalone battle and distinct output directory are required.");
        Assert.False(Directory.Exists(output), "Preserve previous standalone checkpoints by choosing a new output directory.");
        Directory.CreateDirectory(output!);
        BattleSession battle = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(File.ReadAllText(source!))!);
        File.WriteAllText(Path.Combine(output!, "loaded.battle.json"), JsonSerializer.Serialize(battle.Capture()));
        BattleCombatant actor = battle.ReadyPlayerCommandOrder.First(candidate => candidate.NativeLimit is not null);
        battle.SelectPlayerCommandActor(actor.Id);
        string selected = JsonSerializer.Serialize(battle.Capture());
        File.WriteAllText(Path.Combine(output!, "selected.battle.json"), selected);
        BattleSession restored = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(selected)!);
        BattleHudController hud = Hud(restored);
        hud.BuildView();
        hud.BuildView();
        Assert.Equal(selected, JsonSerializer.Serialize(restored.Capture()));

        hud.CycleCommandActor();
        Hud(battle).CycleCommandActor();
        string continued = JsonSerializer.Serialize(battle.Capture());
        Assert.Equal(continued, JsonSerializer.Serialize(restored.Capture()));
        File.WriteAllText(Path.Combine(output!, "reselected.battle.json"), continued);
    }

    [Fact]
    public void Terminal_HUD_does_not_select_or_reroll_a_ready_native_character()
    {
        BattleSession battle = Create(terminal: true);
        string before = JsonSerializer.Serialize(battle.Capture());
        BattleHudController hud = Hud(battle);
        hud.BuildView();
        hud.CycleCommandActor();
        Assert.Empty(hud.Commands);
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Fact]
    public void Fresh_HUD_selects_before_the_first_input_and_repeated_rendering_cannot_reroll()
    {
        BattleSession battle = Create();
        battle = BattleSession.Restore(battle.Capture() with { NativeLimits = [] });
        NativeBattleRandomState expected = battle.Capture().Random!.Draw(out _);
        BattleHudController hud = Hud(battle);
        Assert.True(battle.HasNativeLimitSelection("squall"));
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
        string before = JsonSerializer.Serialize(battle.Capture());
        hud.BuildView();
        hud.BuildView();
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Fact]
    public void Solo_Menu_closes_the_previous_target_selection_before_rerolling()
    {
        BattleHudController hud = Hud(Create());
        hud.Navigate(MenuInput.Right);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingTarget);
        hud.CycleCommandActor();
        Assert.False(hud.SelectingAction);
        Assert.False(hud.SelectingTarget);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
    }

    [Fact]
    public void Right_replaces_first_command_with_native_Limit_name_and_release_restores_it()
    {
        BattleSession battle = Create();
        BattleHudController hud = Hud(battle);
        string before = JsonSerializer.Serialize(battle.Capture());

        Assert.Equal(new[] { BattleAbility.Attack, BattleAbility.Magic, BattleAbility.Item, BattleAbility.Draw }, hud.Commands);
        Assert.True(hud.NativeLimitAvailable);
        hud.SetNativeCommandButtons(0x2000);
        Assert.Equal(BattleAbility.LimitBreak, hud.SelectedCommand);
        Assert.Equal("Renzokuken", hud.ChoiceLabels[0]);
        Assert.Equal(4, hud.Commands.Count);
        hud.BuildView();
        hud.BuildView();
        hud.SetNativeCommandButtons(0);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(3f)]
    public void Command_panel_fits_the_revealed_limit_name_up_to_its_width_limit(float textScale)
    {
        const string limitName = "Неудержимый комбоудар";
        BattleHudController hud = Hud(Create(limitName: limitName));
        hud.TextScale = textScale;
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        UiTheme theme = new();
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, theme);
        float attackWidth = Assert.Single(canvas.TextDraws, draw => draw.Text == "Attack").Bounds.Width;

        hud.SetNativeCommandButtons(0x2000);
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(120));
        canvas = new();
        view.Draw(canvas, theme);
        UiRect revealed = Assert.Single(canvas.TextDraws, draw => draw.Text == limitName).Bounds;
        float fullWidth = canvas.MeasureText(limitName, 20 * textScale, float.PositiveInfinity).Width;
        Assert.Equal(60, revealed.X);
        Assert.Equal(Math.Min(fullWidth, 402), revealed.Width);
        Assert.True(revealed.Width > attackWidth);

        hud.SetNativeCommandButtons(0);
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(60));
        canvas = new();
        view.Draw(canvas, theme);
        UiRect closing = Assert.Single(canvas.TextDraws, draw => draw.Text == limitName).Bounds;
        Assert.True(closing.X > revealed.X);
        Assert.Equal(Math.Min(fullWidth, 380), closing.Width);
        Assert.Contains(canvas.Clips, clip => clip.X == closing.X && clip.Right < closing.Right);

        hud.AdvancePresentation(TimeSpan.FromMilliseconds(60));
        canvas = new();
        view.Draw(canvas, theme);
        Assert.DoesNotContain(limitName, canvas.Texts);
        Assert.Equal(attackWidth, Assert.Single(canvas.TextDraws, draw => draw.Text == "Attack").Bounds.Width);
    }

    [Fact]
    public void Moving_off_first_row_drops_the_replacement_and_Right_does_not_cycle_actors()
    {
        BattleSession battle = Create(twoPlayers: true);
        BattleHudController hud = Hud(battle);
        hud.Navigate(MenuInput.Right);
        Assert.Equal(BattleAbility.LimitBreak, hud.SelectedCommand);
        hud.Navigate(MenuInput.Down);
        Assert.Equal(BattleAbility.Magic, hud.SelectedCommand);
        hud.Navigate(MenuInput.Right);
        Assert.Equal("squall", hud.SelectedActor!.Id);
        Assert.DoesNotContain(BattleAbility.LimitBreak, hud.Commands);
        hud.Navigate(MenuInput.Up);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "GameplayRegression")]
    public void ClassicAtbKeepsRightHeldThroughLimitSelection(bool analog)
    {
        BattleDefinition definition = Create(twoPlayers: true).ReadDefinition();
        BattleCombatantDefinition actor = definition.Combatants[0];
        BattleNativeLimitDefinition original = actor.NativeLimit!;
        BattleNativeLimitFamilyDefinition[] families =
        [
            new(BattleLimitFamily.Renzokuken, original),
            new(BattleLimitFamily.Duel, original with { CharacterId = 1, Command = 11, InvocationChoices = [new(11, "Duel", 0x50, 0)] })
        ];
        BattleSession battle = new(definition with { Combatants = [actor with { NativeLimitFamilies = families, WeaponProfile = new(0, 0, 0, BattleWeaponCapabilities.Gunblade, 1) }, .. definition.Combatants.Skip(1)] }, BattleAtbMode.Normal);
        BattleHudController hud = Hud(battle);
        KeyboardInput input = new();
        input.Read(default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.None), true, TimeSpan.Zero);
        string random = JsonSerializer.Serialize(battle.Capture().Random);
        void HoldRight(int milliseconds, bool confirm = false)
        {
            Buttons buttons = analog ? Buttons.None : Buttons.DPadRight;
            GamePadState pad = new(analog ? Vector2.UnitX : Vector2.Zero, Vector2.Zero, 0, 0, buttons | (confirm ? Buttons.A : Buttons.None));
            InputFrame frame = input.Read(default, pad, true, TimeSpan.FromMilliseconds(milliseconds));
            Assert.False(input.GameMenuRequested);
            Assert.Equal(0, input.UiCharacterPage);
            hud.SetNativeCommandButtons(input.HeldBattleCommandButtons);
            if (frame.MenuHorizontal > 0)
            {
                hud.Navigate(MenuInput.Right);
            }
            if (frame.Confirm)
            {
                hud.Navigate(MenuInput.Confirm);
            }
        }

        HoldRight(10);
        HoldRight(60);
        Assert.Equal(BattleAbility.LimitBreak, hud.SelectedCommand);
        HoldRight(100, confirm: true);
        Assert.True(hud.SelectingNativeLimitFamilies);
        HoldRight(380);
        Assert.Equal("squall", hud.SelectedActor!.Id);
        Assert.True(hud.SelectingNativeLimitFamilies);
        Assert.Equal(random, JsonSerializer.Serialize(battle.Capture().Random));
        hud.CycleCommandActor();
        Assert.Equal("quistis", hud.SelectedActor!.Id);
        Assert.False(hud.SelectingNativeLimitFamilies);
    }

    [Theory]
    [InlineData(BattleDifficulty.Normal, false, true)]
    [InlineData(BattleDifficulty.Normal, true, false)]
    [InlineData(BattleDifficulty.Hardcore, false, false)]
    [Trait("Category", "GameplayRegression")]
    public void ClassicAtbSoloMenuUsesOneRollPerPressWhenAllowed(BattleDifficulty difficulty, bool once, bool reroll)
    {
        GameplayPreferences preferences = new GameplayPreferences { Difficulty = difficulty, LimitOncePerTurn = once }.NormalizeForDifficulty();
        BattleSession initial = new(Create().ReadDefinition() with { LimitOncePerTurn = preferences.LimitOncePerTurn }, BattleAtbMode.Normal);
        NativeBattleRandomState seed = new([5, 0, 0, 0, 0, 0, 0, 0], 0);
        BattleSession battle = BattleSession.Restore(initial.Capture() with { Random = seed });
        BattleHudController hud = Hud(battle);
        KeyboardInput input = new();
        Assert.False(hud.NativeLimitAvailable);
        NativeBattleRandomState expected = battle.Capture().Random!;
        byte crisis = battle.GetNativeLimitLevel("squall");
        foreach (Buttons buttons in new[] { Buttons.None, Buttons.Y, Buttons.Y, Buttons.None, Buttons.Y })
        {
            input.Read(default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, buttons), true);
            if (input.GameMenuRequested)
            {
                hud.CycleCommandActor();
            }
            hud.BuildView();
        }
        if (reroll)
        {
            expected = expected.Draw(out _).Draw(out byte roll);
            crisis = NativeBattleLimitRules.CrisisLevel(battle.Combatants[0].NativeLimit!, 10, 100, 0, 0, 0, roll);
        }
        Assert.Equal(reroll, hud.NativeLimitAvailable);
        Assert.Equal(crisis, battle.GetNativeLimitLevel("squall"));
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
    }

    [Fact]
    public void Menu_cycles_and_rerolls_each_actor_without_a_render_between_inputs()
    {
        BattleSession battle = Create(twoPlayers: true);
        BattleHudController hud = Hud(battle);
        NativeBattleRandomState expected = battle.Capture().Random!;
        foreach (string actorId in new[] { "quistis", "squall", "quistis" })
        {
            expected = expected.Draw(out _);
            hud.CycleCommandActor();
            Assert.Equal(actorId, hud.SelectedActor!.Id);
            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
        }
        string before = JsonSerializer.Serialize(battle.Capture());
        hud.BuildView();
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Fact]
    public void Solo_Menu_rerolls_and_refreshes_before_the_next_input()
    {
        BattleSession battle = Create();
        BattleHudController hud = Hud(battle);
        NativeBattleRandomState expected = battle.Capture().Random!.Draw(out byte roll);
        hud.Navigate(MenuInput.Right);
        hud.CycleCommandActor();

        Assert.Equal("squall", hud.SelectedActor!.Id);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        Assert.Equal(NativeBattleLimitRules.CrisisLevel(battle.Combatants[0].NativeLimit!, 10, 100, 0, 0, 0, roll), battle.GetNativeLimitLevel("squall"));
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
    }

    [Fact]
    public void Confirm_locks_selected_Limit_through_release_target_cancel_and_host_dispatch()
    {
        BattleSession battle = Create();
        List<BattleInput> inputs = [];
        BattleHudController hud = Hud(battle, inputs.Add);
        hud.SetNativeCommandButtons(0x2000);
        hud.Navigate(MenuInput.Confirm);
        hud.SetNativeCommandButtons(0);
        Assert.True(hud.SelectingAction);
        Assert.Equal(BattleAbility.LimitBreak, hud.SelectedCommand);
        Assert.True(hud.SelectingTarget);
        hud.Navigate(MenuInput.Cancel);
        Assert.False(hud.SelectingTarget);
        Assert.False(hud.SelectingAction);
        hud.SetNativeCommandButtons(0x2000);
        hud.Navigate(MenuInput.Confirm);
        hud.Navigate(MenuInput.Confirm);

        BattleInput input = Assert.Single(inputs);
        Assert.Equal(BattleAbility.LimitBreak, input.Ability);
        Assert.Equal(5 << 16, input.ActionId);
        Assert.Equal("enemy", input.TargetId);
    }

    [Fact]
    public void Simultaneous_Up_and_Right_cannot_reveal_the_Limit_on_the_newly_selected_first_row()
    {
        BattleHudController hud = Hud(Create());
        hud.Navigate(MenuInput.Down);
        hud.SetNativeCommandButtons(0x3000);
        hud.Navigate(MenuInput.Up);
        hud.Navigate(MenuInput.Right);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        hud.SetNativeCommandButtons(0x2000);
        Assert.Equal(BattleAbility.LimitBreak, hud.SelectedCommand);
    }

    [Fact]
    public void Losing_the_selected_actor_closes_its_Limit_targeting_before_selecting_the_next_actor()
    {
        BattleSession battle = Create(twoPlayers: true);
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, execute: _ => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.Navigate(MenuInput.Right);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingTarget);
        battle.QueueAttack("squall", "enemy");

        hud.BuildView();

        Assert.Equal("quistis", hud.SelectedActor!.Id);
        Assert.False(hud.SelectingAction);
        Assert.False(hud.SelectingTarget);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
    }

    [Fact]
    public void Zero_crisis_cannot_replace_Attack_or_consume_random_from_navigation()
    {
        BattleSession battle = Create(crisis: 0);
        BattleHudController hud = Hud(battle);
        string before = JsonSerializer.Serialize(battle.Capture());
        hud.Navigate(MenuInput.Right);
        hud.SetNativeCommandButtons(0x2000);
        Assert.False(hud.NativeLimitAvailable);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    private static BattleHudController Hud(BattleSession battle, Action<BattleInput>? execute = null)
    {
        return new(battle, (_, _) => { }, () => { }, () => { }, execute: execute, readPresentationUi: BattleHudTestPresentation.Visible);
    }

    private static BattleSession Create(bool twoPlayers = false, byte crisis = 4, bool terminal = false, string limitName = "Renzokuken")
    {
        ImmutableArray<byte> weights = Enumerable.Repeat((byte)0, 32).ToImmutableArray();
        BattleNativeLimitDefinition limit = new(0, 5, 0, 250, weights) { InvocationChoices = [new(5, limitName, 0x50, 0)] };
        List<BattleCombatantDefinition> actors = [new() { Id = "squall", Name = "Squall", IsPlayer = true, MaximumHp = 100, CurrentHp = 10, InitialAtb = BattleSession.AtbMaximum, NativeLimit = limit, Abilities = [BattleAbility.Attack, BattleAbility.Magic, BattleAbility.Item, BattleAbility.Draw] }];
        if (twoPlayers)
        {
            actors.Add(new() { Id = "quistis", Name = "Quistis", IsPlayer = true, ModelId = 3, MaximumHp = 100, CurrentHp = 10, InitialAtb = BattleSession.AtbMaximum, NativeLimit = new(3, 15, 0, 250, weights) });
        }
        actors.Add(new() { Id = "enemy", Name = "Enemy" });
        BattleDefinition definition = new() { NativeLimitsDisabled = false, Combatants = actors.ToArray() };
        BattleSession battle = terminal ? BattleHudTestPresentation.Victory(definition, BattleAtbMode.TurnBased) : new(definition, BattleAtbMode.TurnBased);
        return BattleSession.Restore(battle.Capture() with { NativeLimits = [new("squall", crisis)] });
    }
}
