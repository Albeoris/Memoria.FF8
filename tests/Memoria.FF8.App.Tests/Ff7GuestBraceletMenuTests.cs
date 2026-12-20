using System.Buffers.Binary;
using System.Globalization;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7GuestBraceletMenuTests
{
    [Fact]
    public void BraceletPreviewAndConfirmationUseGuestStatsAndHostInventory()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        Ff7CharacterState host = initial.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = host.NativeRecord.ToArray();
        record[29] = 28;
        record.AsSpan(96, 32).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(96), 0x12345635);
        Ff7Progress progress = initial.Progress with
        {
            Party = [0, 255, 255],
            Inventory = [new(129, 1), new(256, 1), new(298, 1)],
            Materia = [],
            Characters = initial.Progress.Characters.Select(character => character.Id == 0 ? host with { NativeRecord = record } : character).ToArray()
        };
        using GameAssets assets = new(ff8Root!);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        const int cure = 21;
        const int fire = 1;
        const int ultima = 19;
        vitals = vitals.ChangeMagicStock(0, cure, 100 - vitals.GetMagicCount(0, cure), MagicOperationReason.ScriptReward, out _);
        vitals = vitals.ChangeMagicStock(0, fire, 100 - vitals.GetMagicCount(0, fire), MagicOperationReason.ScriptReward, out _);
        vitals = vitals.ChangeMagicStock(0, ultima, 100 - vitals.GetMagicCount(0, ultima), MagicOperationReason.ScriptReward, out _);
        NativeCharacterVital guest = vitals.Records[0] with { Weapon = 3 };
        byte[] junctions = guest.Junction.MagicJunctions.ToArray();
        junctions[0] = cure;
        junctions[1] = fire;
        junctions[3] = ultima;
        vitals.Records[0] = guest with { Junction = guest.Junction with { MagicJunctions = junctions } };
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            EnemyIntegration = new(Ff7EnemyIntegrationPreference.Disabled),
            Ff7 = initial with { Progress = progress },
            Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)],
            MixedCombat = new(0)
        }, document with { Characters = GameplaySaveCharacters.Capture(vitals) });

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        MenuController menu = Ff7ProfileTestResources.OpenFieldMenu(scene, batch, ff8Root!, source);
        Ff7Session session = scene.Session!;
        IFf7GuestFieldVitals guests = session.GuestFieldVitals!;
        guests.Recover(clearStatuses: true);
        menu.InvalidateLiveData();
        Ff7GuestFieldVitalsView before = guests.Read();
        Assert.Equal(before.MaximumHp, before.Hp);
        Assert.Null(session.ReadMenuCharacterStats(0));
        Assert.Null(session.PreviewMenuEquipment(0, Ff7EquipmentSlot.Armor, 256));
        Assert.False(session.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 129));
        Assert.False(session.TryEquipMenuItem(0, Ff7EquipmentSlot.Accessory, 298));
        Assert.False(session.TryEquipMenuItem(0, Ff7EquipmentSlot.Armor, null));
        Assert.False(session.EquipMateria(0, 8, null));
        Ff7Progress unchanged = session.Progress;

        Choose("main", "equip");
        Choose("ff7-equip", "ff7-character/0");
        UiElement equipped = menu.BuildView().Root;
        Assert.Equal("100", Assert.Single(Row(equipped, "Bracelet rank")));
        Assert.Equal((host.Level + 1).ToString(CultureInfo.CurrentCulture), Assert.Single(Row(equipped, "Effective level")));
        string originalStrength = Assert.Single(Row(equipped, "Strength"));
        string originalMagic = Assert.Single(Row(equipped, "Magic"));
        Choose("ff7-equip-character", "Armor");
        Assert.Equal("256", Assert.Single(menu.Entries).Id);
        Assert.StartsWith("Bracelet rank 0.", menu.Entries[0].Help);
        Choose("ff7-equip-choice", "256");
        UiElement review = menu.BuildView().Root;
        Assert.Equal(new[] { "100", "0" }, Row(review, "Bracelet rank"));
        Assert.Equal(new[] { "4", "0" }, Row(review, "Elemental defense slots"));
        Assert.Equal(new[] { "4", "0" }, Row(review, "Status defense slots"));
        string[] hp = Row(review, "Max HP");
        Assert.Equal(hp, Row(review, "Current HP"));
        Assert.Equal(before.MaximumHp.ToString(CultureInfo.CurrentCulture), hp[0]);
        int nextMaximum = int.Parse(hp[1], CultureInfo.CurrentCulture);
        Assert.True(nextMaximum < before.MaximumHp);
        string[] strength = Row(review, "Strength");
        Assert.Equal(originalStrength, strength[0]);
        int nextStrength = int.Parse(strength[1], CultureInfo.CurrentCulture);
        Assert.True(nextStrength < int.Parse(strength[0], CultureInfo.CurrentCulture));
        string[] magic = Row(review, "Magic");
        Assert.Equal(originalMagic, magic[0]);
        int nextMagic = int.Parse(magic[1], CultureInfo.CurrentCulture);
        Assert.Equal(100, int.Parse(originalMagic, CultureInfo.CurrentCulture) - nextMagic);
        Assert.Contains(Descendants(review).OfType<UiLabel>(), label => label.Text.Contains("Returns ", StringComparison.Ordinal));
        menu.Navigate(MenuInput.Cancel);
        Assert.Same(unchanged, session.Progress);
        Assert.Equal(before, guests.Read());

        Choose("ff7-equip-choice", "256");
        Choose("ff7-equip-review", "equip");
        Assert.Equal("ff7-equip-character", menu.ScreenId);
        Ff7GuestFieldVitalsView after = guests.Read();
        Assert.Equal(nextMaximum, after.MaximumHp);
        Assert.Equal(after.MaximumHp, after.Hp);
        Assert.Equal(after.Hp, menu.Data.Characters.Single(member => member.InParty).CurrentHp);
        Assert.DoesNotContain(session.Progress.Inventory, item => item.ItemId == 256);
        Assert.Equal(1, Assert.Single(session.Progress.Inventory, item => item.ItemId == 284).Quantity);
        Assert.Equal(new Ff7MateriaState(0x35, 0x123456, 0), Assert.Single(session.Progress.Materia));
        byte[] expected = record.ToArray();
        expected[29] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(96), uint.MaxValue);
        Assert.Equal(expected, Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 0)!.NativeRecord);

        menu.Back();
        menu.Back();
        Choose("main", "status");
        UiElement status = menu.BuildView().Root;
        Assert.Equal("0", Assert.Single(Row(status, "Bracelet rank")));
        Assert.Equal(hp[1], Assert.Single(Row(status, "Max HP")));
        Assert.Equal(hp[1], Assert.Single(Row(status, "Current HP")));
        Assert.Equal(strength[1], Assert.Single(Row(status, "Strength")));
        Assert.Equal(magic[1], Assert.Single(Row(status, "Magic")));
        Assert.DoesNotContain(Descendants(status).OfType<UiLabel>(), label => label.Text is "Equipment effects" or "Materia grants");
        CombinedSessionSave saved = scene.Capture();
        NativeCharacterVital savedGuest = CrossoverSaveAdapter.ReadFf8(saved).Characters.Records[0];
        Assert.Equal(after.Hp, savedGuest.HitPoints.Minimum);
        Assert.Equal(guest.Experience, savedGuest.Experience);
        Assert.Equal(guest.Weapon, savedGuest.Weapon);
        Assert.Equal(junctions, savedGuest.Junction.MagicJunctions);

        menu.Back();
        Choose("main", "switch-party-menu");
        MenuController guestMenu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        MenuCharacter selected = Assert.Single(guestMenu.Data.Characters, member => member.InParty);
        Assert.Equal(nextMaximum, selected.CurrentHp);
        Assert.Equal(nextMaximum, selected.MaximumHp);
        Assert.Equal(nextMaximum, selected.Stats["HP"]);
        Assert.Equal(nextStrength, selected.Stats["Str"]);
        Assert.Equal(nextMagic, selected.Stats["Mag"]);
        Assert.Equal(after.Level, selected.Level);
        Assert.Equal(0, selected.JunctionRank);
        MenuController junction = new(() => guestMenu.Data, _ => throw new InvalidOperationException()) { Presentation = MenuPresentation.Classic };
        junction.ConnectPreferences(() => new UiPreferences { CustomJunctionLayout = JunctionMenuLayout.Classic });
        junction.Open("junction");
        Assert.Contains(Descendants(junction.BuildView().Root).OfType<UiLabel>(), label => label.Text == "Bracelet rank");
        junction.Presentation = MenuPresentation.Vector;
        Assert.Equal("junction-dashboard", junction.ScreenId);
        Assert.Contains(Descendants(junction.BuildView().Root).OfType<UiLabel>(), label => label.Text == "Bracelet rank 0");
        guestMenu.SelectEntry("main", "switch-party-menu");
        guestMenu.Navigate(MenuInput.Confirm);
        Assert.Same(menu, scene.ActivePlayerMenu);
        Choose("main", "equip");
        Choose("ff7-equip", "ff7-character/0");
        Choose("ff7-equip-character", "Armor");
        Assert.StartsWith("Bracelet rank 100.", Assert.Single(menu.Entries).Help);
        Choose("ff7-equip-choice", "284");
        Choose("ff7-equip-review", "equip");
        Assert.Equal(after.Hp, guests.Read().Hp);
        Assert.Equal(before.MaximumHp, guests.Read().MaximumHp);
        Assert.Equal(originalStrength, Assert.Single(Row(menu.BuildView().Root, "Strength")));
        Assert.Equal(originalMagic, Assert.Single(Row(menu.BuildView().Root, "Magic")));
        Assert.Equal(new Ff7MateriaState(0x35, 0x123456, 0), Assert.Single(session.Progress.Materia));

        // Simulate arriving in Bronze with more saved HP than the bracelet allows.
        GameplaySaveComponentDocument carried = CrossoverSaveAdapter.ReadFf8(saved);
        carried.Characters.Records[0] = savedGuest with { HitPoints = new(before.MaximumHp, before.MaximumHp) };
        scene.Continue(CrossoverSaveAdapter.WithFf8(saved, carried));
        Ff7Session restored = scene.Session!;
        Assert.Equal(after, restored.GuestFieldVitals!.Read());
        Assert.True(restored.TryEquipMenuItem(0, Ff7EquipmentSlot.Armor, 284));
        Assert.Equal(before.MaximumHp, restored.GuestFieldVitals.Read().MaximumHp);
        Assert.Equal(after.Hp, restored.GuestFieldVitals.Read().Hp);

        scene.Continue(CrossoverSaveAdapter.WithFf8(saved, carried));
        IFf7GuestFieldVitals capped = scene.Session!.GuestFieldVitals!;
        capped.SubtractHitPoints(0, 1);
        Assert.Equal(after.Hp - 1, capped.Read().Hp);

        void Choose(string screen, string id)
        {
            menu.SelectEntry(screen, id);
            menu.Navigate(MenuInput.Confirm);
            Assert.Null(scene.Error);
        }
    }

    private static string[] Row(UiElement root, string caption)
    {
        UiGrid grid = Assert.Single(Descendants(root).OfType<UiGrid>(), table => table.Children.OfType<UiLabel>().Any(cell => cell.Text == caption));
        int row = Assert.Single(grid.Children.OfType<UiLabel>(), cell => cell.Text == caption).GridRow;
        return grid.Children.OfType<UiLabel>().Where(cell => cell.GridRow == row && cell.GridColumn > 0).OrderBy(cell => cell.GridColumn).Select(cell => cell.Text).ToArray();
    }

    private static IEnumerable<UiElement> Descendants(UiElement root)
    {
        yield return root;
        foreach (UiElement child in root.Children)
        {
            foreach (UiElement element in Descendants(child))
            {
                yield return element;
            }
        }
    }
}
