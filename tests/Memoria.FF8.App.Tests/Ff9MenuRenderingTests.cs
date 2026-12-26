using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9MenuRenderingTests
{
    [Fact]
    public void VictoryPoseAndRewardPagesDoNotReplayTheBattleOrPayout()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources for the victory presentation.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [0, 1, 2, -1];
        session.Progress.Party.Members[2].Hp = 0;
        Ff9Battle battle = new(resources.LoadBattle(305), session.Progress, resources.Party, new byte[2048], 26);
        for (int i = 0; i < 3000 && !battle.Finished; i++)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        Assert.True(battle.Rewards.Paid && battle.VictoryPose);
        byte[] paid = session.Capture();
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        scene.ShowResult(battle, session.Progress);
        Color[] victory = Draw();
        for (int i = 0; i < 65; i++)
        {
            scene.AdvanceResult(default, false);
        }
        Color[] rewards = Draw();
        Assert.True(scene.ShowingResult);
        Assert.False(victory.AsSpan().SequenceEqual(rewards));
        Assert.True(rewards.AsSpan().SequenceEqual(Draw()));
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.False(scene.ShowingResult);
        Assert.True(paid.AsSpan().SequenceEqual(session.Capture()));
        scene.ShowResult(battle, session.Progress);
        for (int i = 0; i < 120; i++)
        {
            scene.AdvanceResult(default, true);
        }
        Assert.False(scene.ShowingResult);
        Assert.True(paid.AsSpan().SequenceEqual(session.Capture()));

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void BattleListAndTargetsUseTheSameCommandSelection()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? entry = Environment.GetEnvironmentVariable("MEMORIA_FF9_BATTLE_ENTRY");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path) && File.Exists(entry), "Select installed FFIX resources and a standalone field save before the first encounter.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.Restore(resources, File.ReadAllBytes(entry));
        Ff9AutoPlayController driver = new(session);
        for (int i = 0; i < 1200 && session.Battle == null; i++)
        {
            session.Tick(driver.NextInput());
        }
        Ff9Battle battle = Assert.IsType<Ff9Battle>(session.Battle);
        Assert.Equal(336, battle.Resources.Id);

        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        for (int i = 0; i < 600 && scene.AdvanceBattleOpening(battle); i++)
        {
            Assert.True(i < 599);
        }
        for (int i = 0; i < 600 && (battle.ReadySlot == null || battle.Message != null); i++)
        {
            session.Tick(battle.Message == null ? default : driver.NextInput());
        }

        Assert.NotNull(battle.ReadySlot);
        Color[] shortcut = Draw();
        Press(Ff9Session.MenuButton);
        Color[] menu = Draw();
        Assert.True(battle.Choices.Count > 2);
        Assert.Equal(0, battle.SelectedMask);
        Assert.True(Changed(shortcut, menu, 0, 360, 470, 650) > 4000);
        Press(Ff9Session.ConfirmButton);
        Color[] aim = Draw();
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(16, battle.SelectedMask);
        Assert.True(Changed(menu, aim, 0, 360, 470, 650) > 4000);
        Assert.True(aim.AsSpan().SequenceEqual(Draw()));

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }

        void Press(int buttons)
        {
            session.Tick(new FieldInput(buttons));
            session.Tick();
        }

        int Changed(Color[] a, Color[] b, int left, int top, int right, int bottom)
        {
            int changed = 0;
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    if (a[y * target.Width + x] != b[y * target.Width + x])
                    {
                        changed++;
                    }
                }
            }
            return changed;
        }
    }
}
