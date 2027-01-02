using System.Buffers.Binary;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7MateriaDisplayTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic, "ff7-materia-slots")]
    [InlineData(MenuPresentation.Vector, "ff7-materia-slots")]
    [InlineData(MenuPresentation.Classic, "ff7-materia-stock")]
    [InlineData(MenuPresentation.Vector, "ff7-materia-stock")]
    [InlineData(MenuPresentation.Classic, "ff7-equip-review")]
    [InlineData(MenuPresentation.Vector, "ff7-equip-review")]
    [InlineData(MenuPresentation.Classic, "ff7-status")]
    [InlineData(MenuPresentation.Vector, "ff7-status")]
    public void SocketColorsFollowClassAcrossEquipmentAndMateriaPages(MenuPresentation presentation, string screen)
    {
        MenuCharacter member = new() { Name = "Member", CurrentHp = 90, MaximumHp = 120 };
        Ff7EquippedMateriaSlot[] slots =
        [
            new(0, true, 1, 0) { MateriaClass = Ff7MateriaClass.Magic },
            new(1, true, 2, 0) { MateriaClass = Ff7MateriaClass.Support },
            new(2, false, 3, 0) { MateriaClass = Ff7MateriaClass.Summon },
            new(3, false, 4, 0) { MateriaClass = Ff7MateriaClass.Command },
            new(4, false, 5, 0) { MateriaClass = Ff7MateriaClass.Independent },
            new(5, false, byte.MaxValue, 0)
        ];
        Ff7CharacterSheet sheet = new(member, [new("equipment", "Equipment", [new("weapon", "Weapon", "Blade")])]) { MateriaSlots = slots };
        Ff7CharacterSheet preview = new(member, [new("equipment", "Equipment", [new("weapon", "Weapon", "Sword")])]) { MateriaSlots = slots[..2] };
        MenuController menu = new() { Presentation = presentation };
        menu.Register(new()
        {
            Id = screen,
            Title = "Materia",
            Help = "Select",
            BuildContent = (controller, panel) => panel.Children.Add(screen switch
            {
                "ff7-equip-review" => controller.BuildFf7CharacterSheet(sheet, true, preview),
                "ff7-status" => controller.BuildFf7CharacterSheet(sheet),
                _ => controller.BuildFf7Materia(member, "Blade", "Armor", slots, 0, "Info")
            })
        });
        menu.Open(screen);
        BattleUiTests.TestCanvas canvas = new();
        menu.BuildView().Draw(canvas, menu.CreateTheme());
        UiColor[] colors = [new(59, 216, 118), new(67, 151, 255), new(243, 67, 72), new(255, 214, 55), new(189, 101, 240)];
        foreach (UiColor color in colors)
        {
            Assert.Contains(canvas.Fills, fill => fill.Color == color);
        }
    }

    [Fact]
    public void OriginalMateriaTypesResolveThroughTheNativeClassTable()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        Ff7SessionSave save = initial.Capture();
        byte[] record = save.Progress.Characters.Single(character => character.Id == 0).NativeRecord.ToArray();
        record[28] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0x35);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 0x17);
        Ff7Progress progress = save.Progress with
        {
            Party = [0, 255, 255],
            Characters = save.Progress.Characters.Select(character => character.Id == 0 ? character with { NativeRecord = record } : character).ToArray()
        };
        using Ff7Session session = Ff7Session.Restore(installation, save with { Progress = progress });
        IReadOnlyList<Ff7EquippedMateriaSlot> slots = session.EquippedMateria(0);
        Assert.Equal(Ff7MateriaClass.Magic, slots.Single(slot => slot.Slot == 0).MateriaClass);
        Assert.Equal(Ff7MateriaClass.Support, slots.Single(slot => slot.Slot == 1).MateriaClass);
    }
}
