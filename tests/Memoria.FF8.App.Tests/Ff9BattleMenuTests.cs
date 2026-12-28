using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9BattleMenuTests
{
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
