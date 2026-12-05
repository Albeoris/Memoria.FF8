using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7GuardianForceDebugRoomTests
{
    [Theory]
    [InlineData("App.Tests.Ff7GuardianForceDebugRoom.1", true)]
    [InlineData("App.Tests.Ff7GuardianForceDebugRoom.2", false)]
    public void F2EditsTheSuspendedGuardianProgressAndReturnsToTheSameField(string fixture, bool playerMenuLocked)
    {
        string path = TestResources.FixturePath(fixture);
        string ff8 = TestResources.GameDirectory;
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Select an original FFVII installation.");

        using FileStream stream = File.OpenRead(path);
        CombinedSessionSave source = CombinedSessionCodec.Read(stream);
        GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8(source);
        GameplaySaveGuardianForce[] guardians = document.Characters.GuardianForces.ToArray();
        guardians[0] = guardians[0] with { Experience = 16000 };
        guardians[1] = guardians[1] with { Experience = 25000 };
        source = CrossoverSaveAdapter.WithFf8(source, document with { Characters = document.Characters with { GuardianForces = guardians } });
        Ff7Installation installation = Ff7Installation.Discover(ff7!);

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8);
        scene.ConfigureCharacterIdentity(ff8);
        string settings = Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N"));
        scene.ConfigureSharedDialogueDefaults(batch, ff8, settings);
        scene.Continue(source);

        Ff7Session session = scene.Session!;
        long tick = session.Host.Process.Tick;
        string field = session.Field.Name;
        Assert.False(session.HasPendingOrActiveBattle);
        Assert.Equal(playerMenuLocked, !session.CanUsePlayerMenu);

        Sample();
        Sample(Keys.F2);
        MenuController menu = Assert.IsType<MenuController>(scene.ActiveDebugRoom);
        Assert.Equal("debug-room", menu.ScreenId);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "debug-resources");
        Choose("debug-room", "debug-session");
        Choose("debug-session", MenuController.GuardianForceResetScreen);
        Choose(MenuController.GuardianForceResetScreen, "0");
        Choose(MenuController.GuardianForceResetScreen, "selected");
        Choose("debug-gf-reset-review", "cancel");
        Assert.Equal(16000u, CrossoverSaveAdapter.ReadFf8(scene.Capture()).Characters.GuardianForces[0].Experience);
        Choose(MenuController.GuardianForceResetScreen, "selected");
        Choose("debug-gf-reset-review", "reset");

        BackWithF2("debug-session");
        BackWithF2("debug-room");
        BackWithF2(null);
        Assert.Equal(field, session.Field.Name);
        Assert.Equal(tick, session.Host.Process.Tick);
        Assert.Null(scene.Error);
        CombinedSessionSave updated = scene.Capture();
        Assert.Equal(source.Ff7!.Progress.Party, updated.Ff7!.Progress.Party);
        Assert.Equal(source.Ff7.Progress.Gil, updated.Ff7.Progress.Gil);

        using MemoryStream encoded = new();
        CombinedSessionCodec.Write(encoded, updated);
        encoded.Position = 0;
        CombinedSessionSave restored = CombinedSessionCodec.Read(encoded);
        scene.Continue(restored);
        Assert.Equal((field, tick), (scene.Session!.Field.Name, scene.Session.Host.Process.Tick));
        GameplaySaveGuardianForce[] restoredGuardians = CrossoverSaveAdapter.ReadFf8(scene.Capture()).Characters.GuardianForces;
        Assert.Equal(JsonSerializer.Serialize(guardians[0] with { Experience = 0, HitPoints = restoredGuardians[0].HitPoints }), JsonSerializer.Serialize(restoredGuardians[0]));
        Assert.Equal(JsonSerializer.Serialize(guardians[1]), JsonSerializer.Serialize(restoredGuardians[1]));

        scene.Session.SetFullCombatEnabled(true);
        long battleRequest = scene.Session.Progress.NextEncounterRequestId;
        scene.Session.Host.StartEncounter(new(battleRequest, 0, 7, 0, new FieldBattleCommand(303)), 0);
        Assert.NotNull(scene.Session.Battle);
        Assert.True(scene.Session.HasPendingOrActiveBattle);

        Sample();
        Sample(Keys.F2);
        menu = Assert.IsType<MenuController>(scene.ActiveDebugRoom);
        Choose("debug-room", "debug-session");
        MenuEntry reset = Assert.Single(menu.Entries, entry => entry.Id == MenuController.GuardianForceResetScreen);
        Assert.False(reset.Enabled);
        Assert.Contains("between encounters", reset.DisabledReason);
        menu.Execute(reset.Action!);
        Assert.Equal("debug-session", menu.ScreenId);

        void Sample(params Keys[] keys) => scene.Update(new GameTime(), new KeyboardState(keys));

        void Choose(string screen, string id)
        {
            Assert.Equal(screen, menu.ScreenId);
            menu.SelectEntry(screen, id);
            menu.Navigate(MenuInput.Confirm);
            Assert.Null(scene.Error);
        }

        void BackWithF2(string? screen)
        {
            Sample();
            Sample(Keys.F2);
            Assert.Equal(screen, scene.ActiveDebugRoom?.ScreenId);
        }
    }
}
