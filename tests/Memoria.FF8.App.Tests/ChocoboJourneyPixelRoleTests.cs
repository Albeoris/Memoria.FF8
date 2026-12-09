using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyPixelRoleTests
{
    [Fact]
    public void Native_travel_tags_the_actor_interior_and_leaves_clear_halo_as_sky()
    {
        ChocoboJourneyNativeDisplay display = Open();
        ChocoboWorldPlayState play = Play(1);
        ReadOnlySpan<uint> rows = display.Compose(play);

        Assert.Equal(0u, (rows[19] >> 17) & 1);
        Assert.Equal(ChocoboPixelRole.Chocobo, display.PixelRoles[19 * 32 + 17]);
        Assert.Equal(ChocoboPixelRole.Sky, display.PixelRoles[8 * 32 + 11]);
        Assert.Equal(ChocoboPixelRole.Ground, display.PixelRoles[31 * 32]);
        Assert.Equal(1u << 24, display.SunRows[0] & (1u << 24));
        Assert.Equal(ChocoboPixelRole.Sun, display.PixelRoles[24]);
        Assert.Equal(0u, display.SunRows[8]);

        ChocoboPixelRole[] roles = display.PixelRoles.ToArray();
        uint[] sun = display.SunRows.ToArray();
        display.ComposeRouteMap(play);
        Assert.Equal(roles, display.PixelRoles.ToArray());
        Assert.True(display.SunRows.SequenceEqual(sun));
    }

    [Theory]
    [InlineData(5, 2)]
    [InlineData(6, 2)]
    public void Native_encounters_keep_the_actor_separate_from_dialogue(byte kind, byte scene)
    {
        ChocoboJourneyNativeDisplay display = Open();
        ChocoboWorldPlayState play = Play(2);
        play = play with { World = play.World.SetItem(48, kind).SetItem(52, 1).SetItem(55, scene) };

        display.Compose(play);

        Assert.Equal(ChocoboPixelRole.Interface, display.PixelRoles[0]);
        Assert.Contains(kind == 5 ? ChocoboPixelRole.Moomba : ChocoboPixelRole.Cactuar, display.PixelRoles.ToArray());
        Assert.DoesNotContain(ChocoboPixelRole.Chocobo, display.PixelRoles.ToArray());
        Assert.Equal(ChocoboPixelRole.Sky, display.PixelRoles[19 * 32]);
    }

    [Fact]
    public void Native_battle_keeps_the_two_actors_separate_from_the_hud()
    {
        ChocoboJourneyNativeDisplay display = Open();
        ChocoboWorldPlayState play = Play(3);
        play = play with { World = play.World.SetItem(52, 2).SetItem(54, 8).SetItem(56, 255) };

        display.Compose(play);

        Assert.Equal(ChocoboPixelRole.Enemy, display.PixelRoles[13 * 32]);
        Assert.Equal(ChocoboPixelRole.Chocobo, display.PixelRoles[12 * 32 + 28]);
        Assert.Equal(ChocoboPixelRole.Interface, display.PixelRoles[28 * 32 + 16]);
        Assert.Equal(ChocoboPixelRole.Background, display.PixelRoles[0]);
        Assert.All(display.SunRows.ToArray(), row => Assert.Equal(0u, row));
    }

    [Fact]
    public void Fallback_travel_tags_the_actor_and_outdoors_without_changing_map_ownership()
    {
        ChocoboJourneyLcd display = new();
        ChocoboWorldPlayState play = Play(1);

        display.Compose(play, null);

        Assert.Equal(ChocoboPixelRole.Sky, display.PixelRoles[0]);
        Assert.Equal(ChocoboPixelRole.Ground, display.PixelRoles[31 * 32]);
        Assert.Contains(ChocoboPixelRole.Chocobo, display.PixelRoles.ToArray());
        Assert.All(display.SunRows.ToArray(), row => Assert.Equal(0u, row));

        ChocoboPixelRole[] roles = display.PixelRoles.ToArray();
        display.ComposeRouteMap(play);
        Assert.Equal(roles, display.PixelRoles.ToArray());

        display.Compose(Play(4), null);
        Assert.Equal(ChocoboPixelRole.Background, display.PixelRoles[0]);
        Assert.DoesNotContain(ChocoboPixelRole.Sky, display.PixelRoles.ToArray());
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Fallback_adds_a_separate_event_actor_in_custom_color(byte kind)
    {
        ChocoboJourneyLcd display = new();
        ChocoboWorldPlayState play = Play(2);
        play = play with { World = play.World.SetItem(48, kind).SetItem(52, 1).SetItem(55, 1) };
        ChocoboPixelRole actor = kind == 5 ? ChocoboPixelRole.Moomba : ChocoboPixelRole.Cactuar;

        uint[] classic = display.Compose(play, null).ToArray();
        ChocoboPixelRole[] classicRoles = display.PixelRoles.ToArray();
        Assert.DoesNotContain(actor, classicRoles);

        uint[] custom = display.Compose(play, null, showColorActors: true).ToArray();
        Assert.False(classic.AsSpan().SequenceEqual(custom));
        Assert.Contains(actor, display.PixelRoles.ToArray());
        Assert.Contains(ChocoboPixelRole.Chocobo, display.PixelRoles.ToArray());
        Assert.Contains(ChocoboPixelRole.Interface, display.PixelRoles.ToArray());
        for (int pixel = 0; pixel < classicRoles.Length; pixel++)
        {
            ChocoboPixelRole role = classicRoles[pixel];
            if (role is ChocoboPixelRole.Chocobo or ChocoboPixelRole.Interface)
            {
                Assert.Equal(role, display.PixelRoles[pixel]);
            }
            if (role == ChocoboPixelRole.Interface)
            {
                int row = pixel / ChocoboJourneyLcd.Side;
                uint bit = 1u << (pixel % ChocoboJourneyLcd.Side);
                Assert.Equal(classic[row] & bit, custom[row] & bit);
            }
        }
    }

    [Theory]
    [InlineData(169, 7, 14)]
    [InlineData(173, 9, 8)]
    public void Native_victory_separates_koko_dialogue_and_the_defeat_flash(int frame, int x, int y)
    {
        ChocoboWorldPresentationAssets assets = OpenAssets();
        ChocoboWorldPlayState play = Play(21);
        byte[] image = play.World.ToArray();
        Span<byte> channels = image.AsSpan(128, 128);
        NativeChocoboWorldExportProjection.InitializeChannels(image, channels);
        Span<byte> firstChannel = channels[..16];
        uint bank = BinaryPrimitives.ReadUInt32LittleEndian(firstChannel);
        ReadOnlySpan<byte> clips = assets.DisplayData!.Bank(bank);
        for (int tick = 0; tick < 166 && BinaryPrimitives.ReadUInt16LittleEndian(firstChannel[4..]) != frame; tick++)
        {
            Assert.True(NativeChocoboWorldAnimationState.AdvanceChannel(firstChannel, clips));
        }
        Assert.Equal(frame, BinaryPrimitives.ReadUInt16LittleEndian(firstChannel[4..]));

        ChocoboJourneyNativeDisplay display = new(assets);
        ReadOnlySpan<uint> rows = display.Compose(play with { World = image.ToImmutableArray() });

        Assert.NotEqual(0u, rows[y] & (1u << x));
        Assert.Equal(frame == 173 ? ChocoboPixelRole.Chocobo : ChocoboPixelRole.Interface, display.PixelRoles[y * 32 + x]);
        if (frame == 173)
        {
            Assert.Equal(ChocoboPixelRole.Interface, display.PixelRoles[0]);
        }
    }

    private static ChocoboJourneyNativeDisplay Open() => new(OpenAssets());

    private static ChocoboWorldPresentationAssets OpenAssets()
    {
        string directory = PlayerLoadPresentationTests.InstalledDirectory(GameDataEdition.Classic);
        ChocoboWorldPresentationAssets? assets = NativeChocoboWorldPresentationReader.TryRead(Path.Combine(directory, "Chocobo_EN.exe"));
        Assert.SkipUnless(assets is not null, "A recognized Classic companion is required.");
        return assets;
    }

    private static ChocoboWorldPlayState Play(byte phase)
    {
        byte[] image = new byte[512];
        image[0] = 3;
        image[1] = 1;
        image[2] = 6;
        image[3] = 6;
        image[47] = phase;
        return new() { World = image.ToImmutableArray(), RandomSeed = 17 };
    }
}
