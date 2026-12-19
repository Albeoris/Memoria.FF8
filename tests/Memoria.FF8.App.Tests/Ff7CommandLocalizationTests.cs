using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7CommandLocalizationTests
{
    [Fact]
    public void PartyCommandsUseTheCurrentMenuLanguageWithoutChangingTheirActions()
    {
        MenuController menu = new(() => new MenuData());
        string language = "ru";
        menu.ConnectLocalizationText((_, original) => original, () => language);
        byte[] record = new byte[132];
        record[14] = 2;
        record[15] = 128;
        Ff7CharacterState character = new(0, "Cloud", 6, 0, 314, 54, record);
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = [character], Party = [0, 255, 255], Inventory = [], Materia = [] };
        MenuCharacter member = new() { Id = "ff7-character/0", Name = "Cloud", InParty = true };

        MenuEntry row = Assert.Single(Ff7Scene.ReadNativeOrderEntries([member], progress, 0, menu.SystemText));
        Assert.Equal("Cloud   Задний", row.Label);
        Assert.Equal("Переместите персонажа в другой ряд.", row.Help);
        Assert.Equal(new MenuAction("ff7-order-apply", member.Id), row.Action);
        MenuEntry limit = Ff7Scene.ReadNativeLimit(menu, character)[0];
        Assert.Equal("Выбрать", limit.Label);
        Assert.Equal("Уровень 2   Шкала 50%. Выберите активный уровень.", limit.Help);
        Assert.Equal("ff7-limit-set", limit.Destination);

        language = "de";
        MenuEntry german = Ff7Scene.ReadNativeLimit(menu, character)[0];
        Assert.Equal("Festlegen", german.Label);
        Assert.Equal(limit.Destination, german.Destination);
        Assert.Equal(128, record[15]);
    }

    [Theory]
    [InlineData("ff7.menu.items.help", "Просмотрите инвентарь и используйте лечебные предметы.")]
    [InlineData("ff7.menu.phs.unavailable", "Здесь нельзя пользоваться телефоном.")]
    [InlineData("ff7.magic.insufficient", "Недостаточно ОМ.")]
    [InlineData("ff7.materia.remove", "Снять материю")]
    [InlineData("ff7.shop.sell", "Продать")]
    [InlineData("ff7.guest-limit.fire", "Огонь")]
    public void RussianCommandTextComesFromTheMenuCatalog(string id, string expected)
    {
        MenuController menu = new(() => new MenuData());
        menu.ConnectLocalizationText((_, original) => original, () => "ru");
        Assert.Equal(expected, menu.SystemText(id, "untranslated"));
    }
}
