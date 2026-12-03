using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverGuestConfigTests
{
    [Fact]
    public void MappedGuestsUseTheSavedHardcoreConfigAndKeepNewGamePlusAfterEditingAndReloading()
    {
        string path = TestResources.FixturePath("App.Tests.CrossoverGuestConfig.1");
        string ff8Root = TestResources.GameDirectory;
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root), "Select an original FFVII installation.");
        using FileStream stream = File.OpenRead(path);
        CombinedSessionSave source = CombinedSessionCodec.Read(stream);
        GameplaySaveComponentDocument origin = CrossoverSaveAdapter.ReadFf8(source);
        Assert.Equal(BattleDifficulty.Hardcore, origin.Progression!.Rules.Preferences.Difficulty);
        Assert.NotNull(origin.NewGamePlus);

        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root);
        scene.ConfigureCharacterIdentity(ff8Root);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root, TestResources.ArtifactDirectory);
        scene.Continue(source);
        Ff7Session session = scene.Session!;
        Assert.Equal(new[] { (0, 0), (1, 6) }, source.Mappings.Select(mapping => (mapping.StoryCharacter, mapping.AppearanceCharacter)));

        for (int tick = 0; tick < 1200 && !session.CanUsePlayerMenu; tick++)
        {
            foreach (Ff7Dialogue dialogue in session.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed && session.Host.CanConfirmDialogue(dialogue.RequestId)))
            {
                session.Host.CompleteDialogue(dialogue.RequestId, dialogue.FirstChoice ?? 0);
            }
            session.AdvanceTick();
        }
        Assert.True(session.CanUsePlayerMenu, $"{session.Field.Name} at tick {session.Host.Process.Tick}");
        scene.Update(new GameTime(), default);
        scene.Update(new GameTime(), new KeyboardState(Keys.V));
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Choose("main", "config");
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "config-triple-triad");
        Choose("config", "config-gameplay");
        Assert.Contains(menu.Entries, entry => entry.Id == "config-magic");
        Assert.Contains(menu.Entries, entry => entry.Id == "config-exploration");
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "config-chocobo");
        Choose("config-gameplay", "config-magic");
        foreach (string key in new[] { "Shared magic stock", "Infinite magic", "Draw once per spell" })
        {
            Assert.Equal("On", menu.Data.Settings[key]);
            Assert.False(Assert.Single(menu.Entries, entry => entry.Id == key).Enabled);
        }
        menu.Open("config-combat");
        Assert.Equal("Hardcore", menu.Data.Settings["Difficulty"]);
        Assert.False(Assert.Single(menu.Entries, entry => entry.Id == "Difficulty").Enabled);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id is "Battle roster size" or "Additional enemies");
        Assert.Contains(menu.Entries, entry => entry.Id == "Invincibility once per battle" && !entry.Enabled);
        Choose("config-combat", "Gunblade trigger");
        Assert.NotEqual(origin.Progression.Rules.Preferences.GunbladeMode.ToString(), menu.Data.Settings["Gunblade trigger"]);

        CombinedSessionSave current = scene.Capture();
        using MemoryStream roundTrip = new();
        CombinedSessionCodec.Write(roundTrip, current);
        roundTrip.Position = 0;
        CombinedSessionSave reloaded = CombinedSessionCodec.Read(roundTrip);
        scene.Continue(reloaded);
        GameplaySaveComponentDocument updated = CrossoverSaveAdapter.ReadFf8ForResume(scene.Capture());
        Assert.Equal(JsonSerializer.Serialize(origin.NewGamePlus), JsonSerializer.Serialize(updated.NewGamePlus));
        Assert.Equal(JsonSerializer.Serialize(origin.Progression.Rules.Preferences with { GunbladeMode = updated.Progression!.Rules.Preferences.GunbladeMode }), JsonSerializer.Serialize(updated.Progression.Rules.Preferences));
        using GameAssets assets = new(ff8Root);
        NativeCharacterVitals vitals = updated.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        Assert.True(vitals.MagicSystem.SharedMagicStock);
        Assert.True(vitals.MagicSystem.InfiniteMagic);
        Assert.Equal(vitals.GetMagicInventory(vitals.FindPhysicalRow(0)), vitals.GetMagicInventory(vitals.FindPhysicalRow(6)));

        GameplaySaveProgression progress = updated.Progression;
        GameplaySaveRules normal = progress.Rules with { Preferences = progress.Rules.Preferences with { Difficulty = BattleDifficulty.Normal } };
        scene.Continue(CrossoverSaveAdapter.WithFf8(reloaded, updated with { Progression = progress with { Rules = normal } }));
        scene.Update(new GameTime(), default);
        scene.Update(new GameTime(), new KeyboardState(Keys.V));
        menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Choose("main", "config");
        Choose("config", "config-gameplay");
        Choose("config-gameplay", "config-magic");
        Choose("config-magic", "Shared magic stock");
        Assert.Equal("mode-review", menu.ScreenId);
        Choose("mode-review", "cancel");
        Assert.True(CrossoverSaveAdapter.ReadFf8(scene.Capture()).Characters.Magic.SharedMagicStock);
        Choose("config-magic", "Shared magic stock");
        Choose("mode-review", "apply");
        GameplaySaveComponentDocument converted = CrossoverSaveAdapter.ReadFf8(scene.Capture());
        Assert.False(converted.Progression!.Rules.Preferences.SharedMagicStock);
        Assert.False(converted.Characters.Magic.SharedMagicStock);
        Assert.Equal(JsonSerializer.Serialize(origin.NewGamePlus), JsonSerializer.Serialize(converted.NewGamePlus));

        void Choose(string screen, string id)
        {
            menu.SelectEntry(screen, id);
            menu.Navigate(MenuInput.Confirm);
            Assert.Null(scene.Error);
        }
    }
}
