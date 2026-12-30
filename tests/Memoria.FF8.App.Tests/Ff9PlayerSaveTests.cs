using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using InputFrame = Memoria.FF8.Runtime.InputFrame;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9PlayerSaveTests
{
    [Theory]
    [InlineData(22, 8, 1)]
    [InlineData(21, 8, 0)]
    [InlineData(30, null, 1)]
    [InlineData(60, 30, 3)]
    public void SlotTimeCombinesFieldAndBattleFractionsBeforeRounding(int ticks, int? battle, int expected)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            PlayerSaveStore store = Store(directory.FullName, "");
            Dictionary<string, int> progress = new() { ["Gil"] = 42, ["Ticks"] = ticks };
            if (battle is int count)
            {
                progress["BattleTicks"] = count;
            }
            File.WriteAllText(store.GetPath(1), JsonSerializer.Serialize(new { Language = "US", Field = new { Map = 70 }, Progress = progress }));
            PlayerSaveEntry entry = store.ReadEntries(includeQuick: false)[0];
            Assert.True(entry.CanLoad, entry.Details);
            Assert.Equal(TimeSpan.FromSeconds(expected), entry.PlayTime);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void OriginalBanksAddressAllTenGroupsWithoutSharingTheQuickSave()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        PlayerSaveStore store = Store(directory, "");
        PlayerSaveMenu menu = new(store);
        menu.Open(PlayerSaveMenuMode.Save);
        Assert.True(menu.IsFf9);
        Assert.Equal(100, menu.Entries.Count);
        Assert.NotEqual(store.GetPath(0), store.GetPath(1));
        Assert.True(menu.SelectBank(1));
        Assert.Equal(75, menu.Entries.Count);
        Assert.Contains("01, Slot 01", menu.Entries.First().Label);
        Assert.Contains("05, Slot 15", menu.Entries.Last().Label);
        Assert.True(menu.SelectBank(2));
        Assert.Equal(75, menu.Entries.Count);
        Assert.Contains("06, Slot 01", menu.Entries.First().Label);
        Assert.Contains("10, Slot 15", menu.Entries.Last().Label);
        Assert.Equal(store.GetPath(101), store.GetPath(250));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.GetPath(251));
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void MooglePromptAndContinueUseTheSamePlayerSlotsAndNeverWriteOnCancel()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            PlayerSaveStore store = Store(directory, path);
            using Ff9GameStart start = new(path, "US", store.GetPath(0));
            Ff9Session session = Ff9Session.NewGame(start.Resources);
            PlayerSaveMenu menu = new(store);
            InputFrame confirm = new() { Confirm = true };
            session.Progress.Gil = 557;
            session.State.SavePrompt = true;
            Assert.True(Ff9Game.OpenSavePrompt(session, menu));
            Assert.False(session.State.SavePrompt);
            Assert.True(menu.IsSaving);
            Assert.True(menu.IsOpen);
            Assert.False(Ff9Game.OpenSavePrompt(session, menu));
            Assert.Equal(1, menu.SelectedSlot);
            using GpuTestDevice device = new();
            using RenderTarget2D target = device.CreateTarget(1720, 720);
            using PcmAudioOutput output = new(new PcmMixer());
            using Ff9Scene scene = new(device.Device, output, start.Resources, "", new UiPreferences(), false);
            Color[] empty = Render();
            Update(new InputFrame { Cancel = true });
            Assert.False(menu.IsOpen);
            Assert.Empty(Directory.GetFiles(directory));

            session.State.SavePrompt = true;
            Assert.True(Ff9Game.OpenSavePrompt(session, menu));
            menu.SelectSlot(14);
            Update(confirm);
            Assert.False(menu.IsOpen, menu.Message);
            Assert.True(File.Exists(store.GetPath(14)));
            Assert.False(File.Exists(store.GetPath(0)));
            start.OpenContinue += () => menu.Open(PlayerSaveMenuMode.Load);
            Assert.Null(start.UpdateTitle(new InputFrame { MenuVertical = 1 }));
            Assert.Null(start.UpdateTitle(confirm));
            Assert.True(menu.IsOpen);
            Assert.False(menu.IsSaving);
            menu.SelectSlot(14);
            Assert.True(menu.Entries[menu.Selection].CanLoad, menu.Entries[menu.Selection].Details);
            Assert.False(empty.SequenceEqual(Render()));
            session.Progress.Gil = 0;
            Update(confirm);
            Assert.False(menu.IsOpen, menu.Message);
            Assert.Equal(557, session.Progress.Gil);
            Assert.False(session.State.SavePrompt);
            session.Tick();

            menu.Open(PlayerSaveMenuMode.Load);
            menu.SelectSlot(14);
            menu.RequestTransfer();
            Update(default);
            Assert.True(menu.IsTransferring, menu.Message);
            Assert.True(menu.SelectBank(2));
            menu.SelectSlot(250);
            Update(confirm);
            Assert.False(menu.IsTransferring, menu.Message);
            Assert.True(menu.SelectBank(2));
            menu.SelectSlot(250);
            Assert.True(menu.Entries[menu.Selection].CanLoad);
            Assert.False(empty.SequenceEqual(Render()));
            session.Progress.Gil = 1;
            Update(confirm);
            Assert.Equal(557, session.Progress.Gil);
            session.Tick();

            menu.Open(PlayerSaveMenuMode.Save);
            menu.SelectBank(2);
            menu.SelectSlot(250);
            session.Progress.Gil = 156;
            Update(confirm);
            Assert.True(menu.ConfirmOverwrite);
            Assert.False(File.Exists(store.GetPath(250) + ".bak"));
            Update(confirm);
            Assert.False(menu.IsOpen, menu.Message);
            Assert.True(File.Exists(store.GetPath(250) + ".bak"));
            store.TransferFf9(250, 13, start.Resources);
            Assert.Equal(156, start.LoadSlot(store, 13).Progress.Gil);
            File.WriteAllText(Path.Combine(directory, "SavedData_ww_Memoria_9_14.dat"), "{}");
            Assert.Throws<InvalidOperationException>(() => store.SaveFf9(250, session, null));
            Assert.False(File.Exists(store.GetPath(0)));

            void Update(InputFrame input)
            {
                menu.Update(input, slot => store.SaveFf9(slot, session, null), slot => session = start.LoadSlot(store, slot), (source, destination) => store.TransferFf9(source, destination, start.Resources));
            }

            Color[] Render()
            {
                device.Device.SetRenderTarget(target);
                UiView view = PlayerSaveView.Build(menu, "Transfer", "Bank", "OK", "Back", 1);
                scene.DrawPlayerSaveView(view, target.Bounds, TimeSpan.Zero);
                Color[] pixels = GpuTestDevice.Read(target);
                Assert.Contains(pixels, pixel => pixel.R > 190);
                return pixels;
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static PlayerSaveStore Store(string directory, string game)
    {
        return new PlayerSaveStore(Path.Combine(directory, "quick.ffsave"), directory, discoverOriginalSaves: false, gameDirectory: game, game: SessionGame.Ff9)
        {
            Ff9NativePath = Path.Combine(directory, "SavedData_ww.dat")
        };
    }
}
