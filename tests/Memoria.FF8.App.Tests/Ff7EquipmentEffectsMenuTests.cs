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
public sealed class Ff7EquipmentEffectsMenuTests
{
    [Fact]
    public void EnemySkillCountsFollowEachCopyThroughMateriaStatusAndEquip()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        Ff7SessionSave initial = ReadFieldSave(installation);
        Ff7CharacterState[] members = initial.Progress.Characters.ToArray();
        byte[] record = members[0].NativeRecord.ToArray();
        record[28] = 3;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0xFFFFFF0E);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 44);
        members[0] = members[0] with { NativeRecord = record };
        Ff7Progress progress = initial.Progress with { Party = [0, 255, 255], Inventory = [new(128, 1)], Characters = members, Materia = [new(44, 0x400, 7), new(49, 100, 8)] };
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = initial with { Progress = progress } };
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        MenuController menu = Ff7ProfileTestResources.OpenFieldMenu(scene, batch, ff8Root!, source);
        Choose("main", "materia");
        Choose("ff7-materia", "ff7-character/0");
        Assert.EndsWith("0/24", Assert.Single(menu.Entries, entry => entry.Id == "2").Help);
        menu.SelectEntry("ff7-materia-slots", "2");
        Assert.Contains(installation.KernelText.MateriaDescriptions[44], Labels(menu.BuildView().Root));
        Choose("ff7-materia-slots", "2");
        Assert.EndsWith("1/24", Assert.Single(menu.Entries, entry => entry.Id == "7").Help);
        Assert.Equal("AP 100", Assert.Single(menu.Entries, entry => entry.Id == "8").Help);
        menu.SelectEntry("ff7-materia-stock", "8");
        Assert.Contains(installation.KernelText.MateriaDescriptions[49], Labels(menu.BuildView().Root));
        Assert.Contains("AP 100", Labels(menu.BuildView().Root));
        Choose("ff7-materia-stock", "7");
        Assert.Equal("ff7-materia-slots", menu.ScreenId);
        Assert.Equal(0x400u, Assert.Single(scene.Session!.EquippedMateria(0), slot => slot.Slot == 2).AbilityPoints);
        Assert.EndsWith("1/24", Assert.Single(menu.Entries, entry => entry.Id == "2").Help);
        Assert.Contains(Labels(menu.BuildView().Root), text => text.EndsWith("1/24", StringComparison.Ordinal));
        menu.Back();
        menu.Back();
        Choose("main", "status");
        menu.SelectEntry("ff7-status", "ff7-character/0");
        string[] status = Labels(menu.BuildView().Root).ToArray();
        Assert.Contains(installation.KernelText.SpellNames[0x52], status);
        Assert.Contains(Ff7BattleCommandResources.Load(installation).Name((byte)Ff7BattleCommand.Flash), status);
        menu.Back();
        Choose("main", "equip");
        Choose("ff7-equip", "ff7-character/0");
        Choose("ff7-equip-character", "Weapon");
        Choose("ff7-equip-choice", "128");
        Assert.Contains(Labels(menu.BuildView().Root), text => text.Contains("1/24", StringComparison.Ordinal));

        void Choose(string screen, string id)
        {
            menu.SelectEntry(screen, id);
            menu.Navigate(MenuInput.Confirm);
            Assert.Null(scene.Error);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StatusAndEquipShowNativeDefensesAndKeepGuestJunctionsSeparate(bool mixedParty)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        IReadOnlyDictionary<int, string> names = Ff7KernelTextResources.Load(installation).ItemNames;
        int dragonArmlet = Item("Dragon Armlet");
        int fireArmlet = Item("Fire Armlet");
        int fireRing = Item("Fire Ring");
        int whiteCape = Item("White Cape");
        int reflectRing = Item("Reflect Ring");
        int catsBell = Item("Cat's Bell");
        int glove = Item("Sneak Glove");
        int crown = Item("HypnoCrown");
        const int resident = 1;

        Ff7SessionSave initial = ReadFieldSave(installation);
        Ff7CharacterState native = initial.Progress.Characters.Single(character => character.Id == resident);
        byte[] record = native.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0xFFFFFF0D);
        Ff7Progress progress = initial.Progress with
        {
            Party = [0, resident, 255],
            Inventory = [new(dragonArmlet, 1), new(fireArmlet, 1), new(fireRing, 1), new(whiteCape, 1), new(reflectRing, 1), new(catsBell, 1), new(glove, 1), new(crown, 1)],
            Characters = initial.Progress.Characters.Select(character => character.Id == resident ? native with { NativeRecord = record } : character).ToArray()
        };
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = initial with { Progress = progress } };
        int guestFireDefense = 0;
        if (mixedParty)
        {
            using GameAssets assets = new(ff8Root!);
            GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
            NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
            const int fire = 1;
            vitals = vitals.ChangeMagicStock(0, fire, 100 - vitals.GetMagicCount(0, fire), MagicOperationReason.ScriptReward, out _);
            NativeCharacterVital guest = vitals.Records[0];
            byte[] junctions = guest.Junction.MagicJunctions.ToArray();
            junctions[11] = fire;
            vitals.Records[0] = guest with { Junction = guest.Junction with { MagicJunctions = junctions } };
            LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
            BattleNativePlayerStatRules rules = catalog.ReadStatRules(vitals, 0, vitals.GetBattleWeapon(0));
            guestFireDefense = LiveMenuData.JunctionEffects(rules, vitals.Records[0], vitals.GetMagicInventory(0)).Elements[0].Defense;
            Assert.True(guestFireDefense > 0);

            Ff7CharacterState dormant = progress.Characters.Single(character => character.Id == 0);
            byte[] dormantRecord = dormant.NativeRecord.ToArray();
            dormantRecord[29] = 28;
            dormantRecord[30] = checked((byte)(fireRing - 288));
            progress = progress with { Characters = progress.Characters.Select(character => character.Id == 0 ? dormant with { NativeRecord = dormantRecord } : character).ToArray() };
            source = CrossoverSaveAdapter.WithFf8(source with
            {
                Ff7 = initial with { Progress = progress },
                Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)],
                MixedCombat = new(0)
            }, document with { Characters = GameplaySaveCharacters.Capture(vitals) });
        }

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        MenuController menu = Ff7ProfileTestResources.OpenFieldMenu(scene, batch, ff8Root!, source);

        if (mixedParty)
        {
            Choose("main", "status");
            menu.SelectEntry("ff7-status", "ff7-character/0");
            string[] guest = Labels(menu.BuildView().Root).ToArray();
            Assert.Contains("Elemental junctions", guest);
            Assert.Contains("Fire", guest);
            Assert.Contains($"Defense {guestFireDefense}%", guest);
            Assert.DoesNotContain("Nullifies damage", guest);
            Assert.DoesNotContain("Equipment effects", guest);
            menu.Back();
        }

        Choose("main", "equip");
        Choose("ff7-equip", $"ff7-character/{resident}");
        CheckPreview(Ff7EquipmentSlot.Armor, dragonArmlet, "Normal damage", "Halves damage");
        CheckPreview(Ff7EquipmentSlot.Armor, fireArmlet, "Normal damage", "Absorbs damage");
        CheckPreview(Ff7EquipmentSlot.Accessory, whiteCape, "Protects against", "Frog, Small");
        CheckPreview(Ff7EquipmentSlot.Accessory, reflectRing, "Reflect");
        CheckPreview(Ff7EquipmentSlot.Accessory, catsBell, "Restores HP while walking");
        CheckPreview(Ff7EquipmentSlot.Accessory, glove, "Improves stealing");
        CheckPreview(Ff7EquipmentSlot.Accessory, crown, "Improves control of susceptible enemies");
        Choose("ff7-equip-character", "Accessory");
        Choose("ff7-equip-choice", Id(fireRing));
        string[] review = Labels(menu.BuildView().Root).ToArray();
        Assert.Contains("Before", review);
        Assert.Contains("After", review);
        Assert.Contains("Fire", review);
        Assert.Contains("Normal damage", review);
        Assert.Contains("Nullifies damage", review);
        Assert.Equal(1, Assert.Single(scene.Session!.Progress.Inventory, item => item.ItemId == fireRing).Quantity);
        Choose("ff7-equip-review", "equip");

        menu.Back();
        menu.Back();
        Choose("main", "status");
        menu.SelectEntry("ff7-status", $"ff7-character/{resident}");
        string[] status = Labels(menu.BuildView().Root).ToArray();
        Assert.Contains("Equipment effects", status);
        Assert.Contains("Equipment reactions", status);
        Assert.Contains(status, label => label.Contains("when hit (100%)", StringComparison.Ordinal));
        Assert.Contains("Fire", status);
        Assert.Contains("Nullifies damage", status);
        Assert.Equal(source.Ff8Payload, scene.Capture().Ff8Payload);

        int Item(string name) => names.Single(item => item.Value == name).Key;

        void CheckPreview(Ff7EquipmentSlot slot, int item, params string[] expected)
        {
            Choose("ff7-equip-character", slot.ToString());
            Choose("ff7-equip-choice", Id(item));
            string[] labels = Labels(menu.BuildView().Root).ToArray();
            Assert.All(expected, value => Assert.Contains(value, labels));
            menu.Back();
            menu.Back();
        }

        void Choose(string screen, string id)
        {
            menu.SelectEntry(screen, id);
            menu.Navigate(MenuInput.Confirm);
            Assert.Null(scene.Error);
        }
    }

    private static string Id(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static IEnumerable<string> Labels(UiElement element)
    {
        if (element is UiLabel label)
        {
            yield return label.Text;
        }
        foreach (UiElement child in element.Children)
        {
            foreach (string text in Labels(child))
            {
                yield return text;
            }
        }
    }

    private static Ff7SessionSave ReadFieldSave(Ff7Installation installation)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_MENU_TEST_SAVE");
        if (!string.IsNullOrWhiteSpace(path))
        {
            using Stream file = File.OpenRead(path);
            return CombinedSessionCodec.Read(file).Ff7 ?? throw new InvalidDataException("The selected menu fixture has no FFVII field state.");
        }
        using Ff7Session original = Ff7Session.NewGame(installation);
        return original.Capture();
    }
}
