using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9CardAlbumTests
{
    [Fact]
    public void CollectorCountsUniqueIdsAndArrowPatternsButEveryAdvancedType()
    {
        QuadMistPiece card = new(0, 0, 0, 0, 0, 0);
        Assert.Equal((0, 0, 0), PartyMenu.CardStatistics([]));
        Assert.Equal((2, 33, 0), PartyMenu.CardStatistics([card, card with { Type = 1 }, card with { Type = 2, Id = 1 }, card with { Type = 3, Arrows = 255 }]));
        QuadMistPiece[] complete = Enumerable.Range(0, 100).Select(i => card with { Id = (byte)i, Arrows = (byte)i, Type = 3 }).ToArray();
        Assert.Equal((100, 1700, 31), PartyMenu.CardStatistics(complete));
        complete[0] = card;
        Assert.Equal((100, 1698, 30), PartyMenu.CardStatistics(complete));
        complete[1] = complete[1] with { Type = 2 };
        Assert.Equal((100, 1697, 29), PartyMenu.CardStatistics(complete));
    }

    [Fact]
    public void AlbumPreservesCopySelectionAndDiscardsOnlyAfterConfirmation()
    {
        using Ff9Resources resources = Installed("US");
        Ff9Session session = OpenMenu(resources);
        List<FieldSound> sounds = [];
        session.Sound += sounds.Add;
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal([103, 102], sounds.Select(sound => sound.Id));
        Assert.False(session.State.Menu!.ConfirmCardDiscard);
        Assert.Empty(session.Progress.Cards);
        Press(Ff9Session.CancelButton);
        Assert.Equal(PartyPage.Main, session.State.Menu.Page);

        session.Progress.AddItem(512, 1);
        session.Progress.AddItem(522, 1);
        session.Progress.AddItem(512, 1);
        session.Progress.AddItem(513, 1);
        session = Ff9Session.Restore(resources, session.Capture());
        session.Sound += sounds.Add;
        Press(Ff9Session.ConfirmButton);
        PartyMenu menu = session.State.Menu!;
        Assert.Equal(PartyPage.Card, menu.Page);
        Assert.Equal(4, session.Progress.CardCollection.Pieces.Count);
        ulong random = session.Progress.CardCollection.Random.State;
        QuadMistPiece[] original = session.Progress.CardCollection.Pieces.ToArray();
        Press(0x800);
        Assert.Equal(new FieldSound(0xd000, 1047, 0x800000, 128, 127), sounds[^1]);
        Assert.Equal(2, menu.CardIndex(session.Progress));
        Press(0x20);
        Assert.Equal(10, menu.Cursor);
        Assert.Equal(1, QuadMistCollection.GridIndex(menu.Cursor));
        Press(0x80);
        Press(0x40);
        Assert.Equal(1, menu.Cursor);
        Assert.Equal(10, QuadMistCollection.GridIndex(menu.Cursor));
        Press(0x10);
        Assert.Equal(2, menu.CardIndex(session.Progress));
        Press(Ff9Session.ConfirmButton);
        Assert.True(menu.ConfirmCardDiscard);
        Assert.False(menu.DiscardCard);
        Press(Ff9Session.ConfirmButton);
        Assert.False(menu.ConfirmCardDiscard);
        Assert.Equal(101, sounds[^1].Id);
        Press(Ff9Session.ConfirmButton);
        Press(0x40);
        Press(Ff9Session.CancelButton);
        Assert.Equal(original, session.Progress.CardCollection.Pieces);

        Press(Ff9Session.ConfirmButton);
        Press(0x10);
        session = Ff9Session.Restore(resources, session.Capture());
        session.Sound += sounds.Add;
        Assert.True(session.State.Menu!.DiscardCard);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(103, sounds[^1].Id);
        Assert.Equal([0, 10, 1], session.Progress.Cards);
        Assert.Equal([original[0], original[1], original[3]], session.Progress.CardCollection.Pieces);
        Assert.Equal(0, session.State.Menu.CardIndex(session.Progress));
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(random, session.Progress.CardCollection.Random.State);
        session.State.Menu.CardOffsets[0] = 1;
        Assert.Throws<InvalidDataException>(() => Ff9Session.Restore(resources, session.Capture()));

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }
    }

    [Theory]
    [InlineData("US")]
    [InlineData("UK")]
    [InlineData("FR")]
    [InlineData("GR")]
    [InlineData("IT")]
    [InlineData("ES")]
    [InlineData("JP")]
    public void LocalizedAlbumRendersCardDetailsHelpAndDiscardChoiceWithoutChangingStock(string language)
    {
        using Ff9Resources resources = Installed(language);
        Assert.True(resources.CardLevelNames.Count >= 32);
        Assert.All(resources.CardLevelNames.Take(32), name => Assert.False(string.IsNullOrWhiteSpace(name)));
        Ff9Session session = OpenMenu(resources);
        session.Progress.AddItem(512, 5);
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        session.Tick();
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 672);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Color[] first = Draw();
        session.Tick(new FieldInput(0x400));
        Assert.Equal(4, session.State.Menu!.CardIndex(session.Progress));
        Assert.False(Region(first, 620, 334, 245, 180).SequenceEqual(Region(Draw(), 620, 334, 245, 180)));
        session.Tick(new FieldInput(Ff9Session.SelectButton));
        Assert.False(Region(first, 100, 608, 760, 60).SequenceEqual(Region(Draw(), 100, 608, 760, 60)));
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Color[] prompt = Draw();
        session.Tick(new FieldInput(0x10));
        Assert.False(Region(prompt, 320, 350, 320, 100).SequenceEqual(Region(Draw(), 320, 350, 320, 100)));

        Color[] Draw()
        {
            byte[] snapshot = session.Capture();
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            Color[] pixels = GpuTestDevice.Read(target);
            Assert.True(snapshot.AsSpan().SequenceEqual(session.Capture()));
            return pixels;
        }

        IEnumerable<Color> Region(Color[] pixels, int x, int y, int width, int height)
        {
            return Enumerable.Range(y, height).SelectMany(row => pixels[(row * target.Width + x)..(row * target.Width + x + width)]);
        }
    }

    private static Ff9Resources Installed(string language)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        return new Ff9Resources(path, language);
    }

    private static Ff9Session OpenMenu(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [0, -1, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu { Action = PartyAction.Card };
        return session;
    }
}
