using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9ShopWindowTests
{
    [Theory]
    [InlineData("US", 1720, 720)]
    [InlineData("FR", 960, 672)]
    [InlineData("JP", 800, 600)]
    public void ItemHelpStaysInsideTheInfoColumnAndQuantityChangesOnlyTheDialog(string language, int width, int height)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        using Ff9Resources resources = new(path, language);
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(width, height);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        Ff9Session session = Ff9Session.NewGame(resources);
        KeyboardInput keyboard = new();
        ShopMenu menu = new() { Shop = 25 };
        session.State.Shop = menu;
        session.Progress.Gil = 547;
        session.Progress.Inventory.Clear();
        session.Progress.AddItem(236, 6);
        session.Progress.AddItem(240, 6);
        int side = Math.Max(0, (width - (int)Math.Ceiling(height * 1543d / 1080)) / 2);
        Rectangle info = new(width / 2 + height / 5, height / 3, width / 2 - side - height / 5, height / 2);
        Rectangle controls = new(0, height * 7 / 8, width, height / 8);
        Color[] potion = Draw();
        Press(0x40);
        Color[] phoenix = Draw();
        Assert.False(Same(potion, phoenix, info));
        Assert.True(Same(potion, phoenix, controls));
        Assert.True(Same(potion, phoenix, new Rectangle(0, 0, side, height)));
        Assert.True(Same(potion, phoenix, new Rectangle(width - side, 0, side, height)));
        Press(0x10);
        CheckQuantity();
        Press(0x20);
        Assert.True(menu.Selling);
        Color[] selling = Draw();
        Assert.False(Same(potion, selling, new Rectangle(side, 0, width - 2 * side, height / 8)));
        CheckQuantity();
        session.Progress.Inventory.Clear();
        Color[] empty = Draw();
        Assert.False(Same(selling, empty, info));
        session.State.Shop = new ShopMenu { Shop = resources.Party.Shops.Length };
        Assert.False(Same(empty, Draw(), info));

        void CheckQuantity()
        {
            Press(Ff9Session.ConfirmButton);
            Assert.Equal(1, menu.Quantity);
            Color[] one = Draw();
            Press(0x20);
            Assert.Equal(2, menu.Quantity);
            Color[] two = Draw();
            Rectangle dialog = new(width / 2 - height / 3, height / 4, height * 2 / 3, height / 2);
            Assert.False(Same(one, two, dialog));
            Assert.True(Same(one, two, controls));
            Press(Ff9Session.CancelButton);
            Assert.Equal(0, menu.Quantity);
        }

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }

        bool Same(Color[] left, Color[] right, Rectangle area)
        {
            for (int y = area.Top; y < area.Bottom; y++)
            {
                int start = y * width + area.Left;
                if (!left.AsSpan(start, area.Width).SequenceEqual(right.AsSpan(start, area.Width)))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
