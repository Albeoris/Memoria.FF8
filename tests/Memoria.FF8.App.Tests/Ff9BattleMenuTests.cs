using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9BattleMenuTests
{
    private const int Up = 0x10;
    private const int Right = 0x20;
    private const int Down = 0x40;
    private const int Left = 0x80;

    [Fact]
    public void EveryInstalledCommandPresetOpensItsListOrDirectTargetAndCancelsBack()
    {
        using Ff9Resources resources = Installed();
        PartyCatalog catalog = resources.Party;
        BattleResources encounter = resources.LoadBattle(915);
        int weapon = Array.FindIndex(catalog.Weapons, item => (item.Category & 4) != 0);
        Assert.True(weapon >= 0);
        for (int preset = 0; preset < catalog.Menus.Length; preset++)
        {
            CheckMenu(preset, trance: false);
            if (!catalog.Menus[preset].SequenceEqual(catalog.TranceMenus[preset].Take(catalog.Menus[preset].Length)))
            {
                CheckMenu(preset, trance: true);
            }
        }

        void CheckMenu(int preset, bool trance)
        {
            GameProgress progress = Party(resources);
            progress.Party.Slots = [1, -1, 0, -1];
            PartyMember actor = progress.Party.Members[0];
            actor.MenuType = preset;
            actor.Mp = actor.MaxMp = 999;
            actor.Abilities = catalog.Menus[preset].SelectMany(id => catalog.Commands[id].Abilities).ToArray();
            if (trance)
            {
                actor.Trance = 255;
                actor.Status = (int)BattleCondition.Trance;
            }
            progress.AddItem(weapon, 1);
            progress.AddItem(236, 1);
            Ff9Battle battle = Ready(resources, progress, encounter);
            int[] commands = trance ? catalog.TranceMenus[preset] : catalog.Menus[preset];
            Assert.Equal(1, battle.CommandRow(0));
            Assert.Equal(14, battle.CommandRow(3));
            for (int slot = 0; slot < catalog.Menus[preset].Length; slot++)
            {
                int command = commands[slot];
                Assert.Equal(command, battle.CommandRow(slot + 1));
                if (command == 0)
                {
                    continue;
                }
                Press(battle, Down);
                Assert.Equal(command, battle.SelectedCommand);
                bool list = catalog.Commands[command].Type is 1 or 3;
                Assert.Equal(list, battle.CommandHasList);
                Press(battle, Ff9Session.ConfirmButton);
                if (list)
                {
                    Assert.False(battle.SelectingCommand);
                    Assert.False(battle.ChoosingTarget);
                    Assert.Equal(command == 15 ? weapon : catalog.Commands[command].Abilities[0], battle.SelectedAbility);
                    Press(battle, Ff9Session.ConfirmButton);
                }
                Assert.True(battle.ChoosingTarget, $"Preset {preset}, command {command}, trance={trance}.");
                Assert.NotEqual(0, battle.SelectedMask);
                Press(battle, Ff9Session.CancelButton);
                Assert.Equal(!list, battle.SelectingCommand);
                if (list)
                {
                    Press(battle, Ff9Session.CancelButton);
                }
                Assert.Equal(command, battle.SelectedCommand);
                Assert.True(battle.SelectingCommand);
            }
            Assert.Empty(battle.Actions);
            Assert.Equal(1, battle.AvailableItemCount(weapon));
        }
    }

    [Fact]
    public void ResultReceiptsIdentifyFullStacksTheCardLimitAndActualGil()
    {
        using Ff9Resources resources = Installed();
        GameProgress progress = Party(resources);
        Ff9Battle battle = Ready(resources, progress);
        progress.Gil = 9_999_990;
        progress.AddItem(236, 98);
        progress.Cards = Enumerable.Range(0, 100).ToList();
        BattleRewards rewards = BattleRewards.Restore(battle.Resources.Scene, new BattleRewards.Snapshot(100, 8, 0, 1, [236, 236], []));
        rewards.Pay(progress, resources.Party, battle.Units, new byte[2048]);
        Assert.True(rewards.ItemOverflow);
        Assert.Null(rewards.AwardedCard);
        Assert.Equal(4, rewards.ExperienceShare);
        Assert.Equal(9_999_990, rewards.StartingGil);
        Assert.Equal(9, rewards.CreditedGil);
        Assert.Equal(99, progress.ItemCount(236));
        Assert.Equal(9_999_999, progress.Gil);
        Assert.Throws<InvalidOperationException>(() => rewards.Pay(progress, resources.Party, battle.Units, new byte[2048]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RightTriggerReplacesAnUnconfirmedSelectionWithNormalAttacks(bool gamepad)
    {
        using Ff9Resources resources = Installed();
        GameProgress progress = Party(resources);
        progress.AddItem(236, 1);
        Ff9Battle battle = Ready(resources, progress);
        Press(battle, Up, Ff9Session.ConfirmButton, Ff9Session.ConfirmButton);
        Assert.True(battle.ChoosingTarget);
        KeyboardInput keyboard = new() { RecoveryNavigationEnabled = true };
        Ff9GameInput controls = new();
        Sample(false);
        Sample(true);
        Assert.False(keyboard.SpeedToggleRequested);
        Assert.True(battle.AutoAttack);
        Assert.False(battle.ChoosingTarget);
        Assert.Empty(battle.Choices);
        progress.Ticks = battle.Frame;
        Ff9Battle.Snapshot saved = battle.Capture(false);
        battle = Ff9Battle.Restore(resources, progress, new byte[2048], saved, retainEffectGraphics: false);
        Sample(true);
        Assert.True(battle.AutoAttack);
        Ff9Battle.Command attack = Assert.Single(battle.Capture(false).Queue);
        Assert.Equal(BattleActionKind.Attack, attack.Kind);
        Assert.Equal(1, attack.Slot);
        Assert.Equal(battle.Units.First(unit => unit.Active && !unit.IsPlayer && unit.Alive && unit.Targetable).Mask, attack.TargetMask);
        Assert.Equal(1, battle.AvailableItemCount(236));
        Sample(false);
        Assert.Equal(2, battle.Capture(false).Queue.Length);
        Sample(true);
        Assert.False(battle.AutoAttack);

        void Sample(bool pressed)
        {
            KeyboardState keys = !gamepad && pressed ? new KeyboardState(Keys.F) : default;
            GamePadState pad = gamepad ? new GamePadState(Vector2.Zero, Vector2.Zero, 0, pressed ? 1 : 0, pressed ? Buttons.RightTrigger : Buttons.None) : default;
            controls.Sample(keyboard.Read(keys, pad, true), keyboard.HeldControlButtons);
            battle.Tick(controls.TakeBattle());
        }
    }

    [Fact]
    public void ShouldersPageThroughListsAndKeepTheEscapeChordSeparate()
    {
        using Ff9Resources resources = Installed();
        GameProgress progress = Party(resources);
        Ff9Battle battle = Ready(resources, progress);
        Press(battle, Down, Ff9Session.ConfirmButton);
        int first = battle.ChoiceIndex;
        int rows = resources.BattleAbilities.VisibleRows;
        Assert.Equal(5, rows);
        Press(battle, 0x800);
        Assert.Equal(first + 2 * rows - 1, battle.ChoiceIndex);
        Assert.Equal(rows, battle.ListStart);
        Press(battle, 0x400);
        Assert.Equal(first + rows - 1, battle.ChoiceIndex);
        Assert.Equal(0, battle.ListStart);
        Assert.Equal(29, battle.SelectedAbility);
        Tick(battle, 0xc00);
        Assert.Equal(29, battle.SelectedAbility);
        Assert.False(battle.AutoAttack);
        Tick(battle);
        Press(battle, Ff9Session.ConfirmButton);
        Assert.True(battle.ChoosingTarget);
        Assert.True(battle.CanGroup);
        Press(battle, 0x800);
        Assert.True(battle.GroupSelected);
        Assert.Equal(29, battle.SelectedAbility);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PartySwitchIsConfinedToCommandsAndRestoresPerActorCursor(bool memory)
    {
        using Ff9Resources resources = Installed();
        GameProgress progress = Party(resources);
        progress.AddItem(238, 1);
        progress.AddItem(236, 2);
        Ff9Battle battle = Ready(resources, progress);
        battle.Configuration.Settings = new PartySettings(CursorMemory: memory);
        Assert.Equal(0, battle.MenuSwitchTarget?.Slot);
        Press(battle, Up, Ff9Session.ConfirmButton);
        Assert.Equal(238, battle.SelectedAbility);
        Assert.Null(battle.MenuSwitchTarget);
        Press(battle, Ff9Session.MenuButton, Down, Ff9Session.ConfirmButton);
        Assert.Equal(1, battle.ReadySlot);
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(236, battle.SelectedAbility);
        Assert.Equal(2, battle.SelectedMask);
        Assert.Equal(1, battle.TargetDisplay);
        Press(battle, Ff9Session.MenuButton);
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(1, battle.ReadySlot);
        Press(battle, Up);
        Assert.Equal(1, battle.SelectedMask);
        Press(battle, Left);
        Assert.False(battle.Units.Single(unit => unit.Slot == battle.SelectedTarget).IsPlayer);
        Press(battle, Right);
        Assert.Equal(1, battle.SelectedMask);
        Press(battle, Ff9Session.CancelButton);
        Assert.Equal(236, battle.SelectedAbility);
        Assert.Equal(0, battle.TargetDisplay);
        Press(battle, Ff9Session.CancelButton, Ff9Session.MenuButton);
        Assert.Equal(0, battle.ReadySlot);
        Assert.Equal(1, battle.SelectedCommand);
        progress.Ticks = battle.Frame;
        Ff9Battle.Snapshot saved = battle.Capture(false);
        Ff9Battle resumed = Ff9Battle.Restore(resources, progress, new byte[2048], saved, retainEffectGraphics: false);
        resumed.Configuration = battle.Configuration;
        Press(resumed, Ff9Session.MenuButton);
        Assert.Equal(1, resumed.ReadySlot);
        Assert.Equal(memory ? 14 : 1, resumed.SelectedCommand);
        if (!memory)
        {
            Press(resumed, Up);
        }
        Press(resumed, Ff9Session.ConfirmButton);
        Assert.Equal(memory ? 236 : 238, resumed.SelectedAbility);
        Assert.Empty(resumed.Actions);
        Assert.Equal(2, resumed.AvailableItemCount(236));
    }

    [Fact]
    public void EmptyAndExhaustedItemListsStayOpenWithoutConsumingATurn()
    {
        using Ff9Resources resources = Installed();
        GameProgress progress = Party(resources);
        Ff9Battle battle = Ready(resources, progress);
        Press(battle, Up, Ff9Session.ConfirmButton);
        Assert.False(battle.SelectingCommand);
        Assert.Equal(14, battle.SelectedCommand);
        Assert.Equal(-1, battle.SelectedAbility);
        List<int> sounds = [];
        battle.Sound += cue =>
        {
            if (cue.Command == 0xd000)
            {
                sounds.Add(cue.Id);
            }
        };
        Press(battle, Ff9Session.ConfirmButton);
        Assert.Contains(102, sounds);
        Assert.False(battle.ChoosingTarget);
        progress.AddItem(238, 1);
        Tick(battle);
        Assert.Equal(238, battle.SelectedAbility);
        Press(battle, Ff9Session.ConfirmButton);
        Assert.Equal(2, battle.TargetDisplay);
        Assert.True(battle.ChoosingTarget);
        progress.RemoveItem(238, 1);
        Tick(battle);
        Assert.False(battle.ChoosingTarget);
        Assert.False(battle.SelectingCommand);
        Assert.Equal(-1, battle.SelectedAbility);
        Assert.Contains(101, sounds);
        Assert.Empty(battle.Actions);
        Press(battle, Ff9Session.CancelButton);
        Assert.True(battle.SelectingCommand);
        Assert.Equal(14, battle.SelectedCommand);
    }

    [Fact]
    public void LearnedMagicShowsMpAndSilenceRestrictionsAndCannotTargetWhileDisabled()
    {
        using Ff9Resources resources = Installed();
        GameProgress progress = Party(resources);
        Ff9Battle battle = Ready(resources, progress);
        BattleUnit mage = battle.Units[1];
        mage.Mp = 0;
        Press(battle, Down, Ff9Session.ConfirmButton);
        Assert.Equal(22, battle.SelectedCommand);
        Assert.Equal(25, battle.SelectedAbility);
        Assert.False(battle.ChoiceAvailable(battle.Choices[battle.ChoiceIndex]));
        Press(battle, Ff9Session.ConfirmButton);
        Assert.False(battle.ChoosingTarget);
        mage.Mp = 60;
        Assert.True(battle.ChoiceAvailable(battle.Choices[battle.ChoiceIndex]));
        Press(battle, Ff9Session.ConfirmButton);
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(3, battle.TargetCursor);
        int enemy = battle.SelectedMask;
        Press(battle, 0x400);
        Assert.True(battle.GroupSelected);
        Assert.Equal(battle.Units.Where(unit => !unit.IsPlayer && battle.IsSelectable(unit)).Sum(unit => unit.Mask), battle.SelectedMask);
        Press(battle, Right, Down);
        Assert.Equal(3, battle.SelectedMask);
        Press(battle, Left, 0x800);
        Assert.False(battle.GroupSelected);
        Assert.Equal(enemy, battle.SelectedMask);
        mage.Status |= (uint)BattleCondition.Silence;
        Tick(battle);
        Assert.False(battle.ChoosingTarget);
        Assert.Equal(25, battle.SelectedAbility);
        Assert.False(battle.ChoiceAvailable(battle.Choices[battle.ChoiceIndex]));
        Press(battle, Down);
        Assert.Equal(-1, battle.SelectedAbility);
        Assert.False(battle.ChoiceAvailable(battle.Choices[battle.ChoiceIndex]));
        Press(battle, Ff9Session.ConfirmButton);
        Assert.False(battle.ChoosingTarget);
        Assert.Empty(battle.Actions);
    }

    [Fact]
    public void DoubleCastBacktracksOneStepAndReservesMpWithoutSpendingIt()
    {
        using Ff9Resources resources = Installed();
        GameProgress progress = Party(resources);
        PartyMember caster = progress.Party.Members[1];
        caster.Status = 1 << 14;
        caster.Trance = 255;
        Ff9Battle battle = Ready(resources, progress);
        Assert.True(battle.TranceMenu);
        Press(battle, Down, Ff9Session.ConfirmButton);
        Assert.Equal(23, battle.SelectedCommand);
        Press(battle, Ff9Session.ConfirmButton, Ff9Session.ConfirmButton);
        Assert.True(battle.SecondCast);
        Assert.False(battle.ChoosingTarget);
        Assert.False(battle.SelectingCommand);
        Assert.Equal(25, battle.SelectedAbility);
        Assert.Equal(60, battle.Units[1].Mp);
        battle.Units[1].Mp = resources.Party.Abilities[25].MpCost;
        Assert.False(battle.ChoiceAvailable(battle.Choices[battle.ChoiceIndex]));
        battle.Units[1].Mp = 60;
        Press(battle, Ff9Session.ConfirmButton, Ff9Session.CancelButton);
        Assert.True(battle.SecondCast);
        Press(battle, Ff9Session.CancelButton);
        Assert.False(battle.SecondCast);
        Assert.False(battle.SelectingCommand);
        Assert.Equal(25, battle.SelectedAbility);
        Press(battle, Ff9Session.CancelButton);
        Assert.True(battle.SelectingCommand);
        Assert.Equal(23, battle.SelectedCommand);
        Assert.Empty(battle.Actions);
        Assert.Equal(60, battle.Units[1].Mp);
    }

    [Fact]
    public void HudHelpAndHeldDirectionsKeepTheActiveMenu()
    {
        using Ff9Resources resources = Installed();
        GameProgress progress = Party(resources);
        Ff9Battle battle = Ready(resources, progress);
        Assert.NotEmpty(resources.CommandHelp[battle.SelectedCommand]);
        Assert.NotEmpty(resources.BattleItemHelp[236]);
        Assert.NotEqual(resources.ItemHelp[236], resources.BattleItemHelp[236]);
        Assert.NotEmpty(resources.Catalog.BattleDebuffIcons);
        Assert.NotEmpty(resources.Catalog.BattleBuffIcons);
        for (int display = 1; display <= 4; display++)
        {
            BattleTargetPanel panel = resources.TargetPanel(display);
            Assert.NotEmpty(panel.Caption.Caption!);
            Assert.Equal(4, panel.Rows.Length);
            Assert.All(panel.Rows, row => Assert.Equal(display < 3 ? 3 : 8, display < 3 ? row.Values.Length : row.Icons.Length));
        }
        Press(battle, Ff9Session.SelectButton);
        Assert.True(battle.HelpVisible);
        Tick(battle, Down);
        Assert.Equal(22, battle.SelectedCommand);
        Tick(battle, Down);
        Assert.Equal(22, battle.SelectedCommand);
        battle.Tick(new FieldInput(Down) { BattleMenu = true, MenuDirections = Down });
        Assert.Equal(13, battle.SelectedCommand);
        Tick(battle, Ff9Session.SpecialButton | Ff9Session.ConfirmButton);
        Assert.True(battle.HudHidden);
        Assert.True(battle.SelectingCommand);
        Tick(battle);
        Assert.False(battle.HudHidden);
        Assert.Equal(13, battle.SelectedCommand);
        Press(battle, Ff9Session.ConfirmButton);
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(13, battle.TargetCursor);
        Assert.Equal(2, battle.SelectedMask);
        Press(battle, Ff9Session.SelectButton);
        Assert.False(battle.HelpVisible);
        Assert.True(battle.ChoosingTarget);
    }

    private static Ff9Resources Installed()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        return new Ff9Resources(path);
    }

    private static GameProgress Party(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 915 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, 1, -1];
        PartyMember caster = progress.Party.Members[1];
        caster.Abilities = [25, 29];
        caster.Mp = caster.MaxMp = 60;
        progress.Inventory.Clear();
        return progress;
    }

    private static Ff9Battle Ready(Ff9Resources resources, GameProgress progress, BattleResources? encounter = null)
    {
        byte[] globals = new byte[2048];
        globals[16] = 1;
        Ff9Battle battle = new(encounter ?? resources.LoadBattle(progress.LastBattle), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        IBattleEventHost host = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            host.WriteMember(unit.Slot, 40, 0);
        }
        while (battle.Frame < 6)
        {
            Tick(battle);
        }
        host.WriteMember(1, 40, ushort.MaxValue);
        Tick(battle);
        host.WriteMember(0, 40, ushort.MaxValue);
        Tick(battle);
        Assert.Equal(1, battle.ReadySlot);
        return battle;
    }

    private static void Tick(Ff9Battle battle, int buttons = 0)
    {
        battle.Tick(new FieldInput(buttons) { BattleMenu = true });
    }

    private static void Press(Ff9Battle battle, params int[] buttons)
    {
        foreach (int button in buttons)
        {
            Tick(battle, button);
            Tick(battle);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DownKeepsStealSelectedAndItemRequiresAChoiceAndTarget(bool gamepad)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        progress.Party.Members[0].MenuType = 8;
        progress.Inventory.Clear();
        progress.AddItem(236, 2);
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, new byte[2048], seed: 0, retainEffectGraphics: false);
        Ff9GameInput controls = new();
        KeyboardInput keyboard = new() { RecoveryNavigationEnabled = true };
        for (int tick = 0; tick < 1000 && battle.ReadySlot == null; tick++)
        {
            battle.Tick(controls.TakeBattle());
        }
        Assert.Equal(0, battle.ReadySlot);
        Assert.Equal(1, battle.SelectedCommand);
        List<int> sounds = [];
        battle.Sound += cue =>
        {
            if (cue.Command == 0xd000 && cue.Id is 101 or 102 or 103)
            {
                sounds.Add(cue.Id);
            }
        };
        Sample(Keys.None, Buttons.None);
        Sample(Keys.Down, Buttons.DPadDown);
        Assert.Equal(2, battle.SelectedCommand);
        Sample(Keys.Down, Buttons.DPadDown);
        Assert.Equal(2, battle.SelectedCommand);
        Sample(Keys.None, Buttons.None);
        Assert.Equal(2, battle.SelectedCommand);
        Assert.Equal(103, Assert.Single(sounds));
        Press(Keys.Enter, Buttons.A);
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(16, battle.SelectedMask);
        Press(Keys.Escape, Buttons.B);
        Assert.True(battle.SelectingCommand);
        Assert.Equal(2, battle.SelectedCommand);
        Press(Keys.Right, Buttons.DPadRight);
        Assert.Equal(4, battle.SelectedCommand);
        Assert.Equal(2, battle.SelectedCommandRow);
        Press(Keys.Left, Buttons.DPadLeft);
        Assert.Equal(2, battle.SelectedCommand);
        Press(Keys.Left, Buttons.DPadLeft);
        Assert.Equal(7, battle.SelectedCommand);
        Assert.Equal(2, battle.SelectedCommandRow);
        Press(Keys.Escape, Buttons.B);
        Assert.Equal(2, battle.SelectedCommand);
        Press(Keys.Down, Buttons.DPadDown);
        Assert.Equal(14, battle.SelectedCommand);
        Assert.True(battle.SelectingCommand);
        Press(Keys.Enter, Buttons.A);
        Assert.False(battle.SelectingCommand);
        Assert.False(battle.ChoosingTarget);
        Assert.Equal(236, battle.SelectedAbility);
        Assert.Equal(0, battle.SelectedMask);
        Press(Keys.Enter, Buttons.A);
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(1, battle.SelectedMask);
        Press(Keys.Right, Buttons.DPadRight);
        Assert.NotEqual(1, battle.SelectedMask);
        Press(Keys.Escape, Buttons.B);
        Assert.False(battle.ChoosingTarget);
        Assert.False(battle.SelectingCommand);
        Press(Keys.Escape, Buttons.B);
        Assert.True(battle.SelectingCommand);
        Assert.Equal(14, battle.SelectedCommand);
        Assert.Equal(2, battle.AvailableItemCount(236));
        Press(Keys.Enter, Buttons.A);
        Press(Keys.Enter, Buttons.A);
        Assert.Equal(2, battle.AvailableItemCount(236));
        Assert.Equal(1, battle.SelectedMask);
        Press(Keys.Enter, Buttons.A);
        Assert.Equal(1, battle.AvailableItemCount(236));

        void Sample(Keys key, Buttons button)
        {
            KeyboardState keys = gamepad || key == Keys.None ? default : new KeyboardState(key);
            GamePadState pad = gamepad ? new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, button) : default;
            controls.Sample(keyboard.Read(keys, pad, true), keyboard.HeldControlButtons);
            battle.Tick(controls.TakeBattle());
        }

        void Press(Keys key, Buttons button)
        {
            sounds.Clear();
            Sample(key, button);
            Sample(key, button);
            Sample(Keys.None, Buttons.None);
            Assert.Equal(key == Keys.Escape ? 101 : 103, Assert.Single(sounds));
        }
    }
}
