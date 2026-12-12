using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyNativeDisplayTests
{
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2000, 1, 1, 7, 34, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static ChocoboJourneyNativeDisplay Open()
    {
        string directory = PlayerLoadPresentationTests.InstalledDirectory(GameDataEdition.Classic);
        ChocoboWorldPresentationAssets? assets = NativeChocoboWorldPresentationReader.TryRead(Path.Combine(directory, "Chocobo_EN.exe"));
        Assert.SkipUnless(assets is not null, "A recognized Classic companion is required.");
        return new(assets, new FixedClock());
    }

    private static byte[] World(byte phase)
    {
        byte[] image = new byte[512];
        image[0] = 3;
        image[1] = 1;
        image[2] = 6;
        image[3] = 6;
        image[47] = phase;
        return image;
    }

    [Fact]
    public void Journey_initializes_an_event_from_the_selected_scene_and_clip_tables()
    {
        string directory = PlayerLoadPresentationTests.InstalledDirectory(GameDataEdition.Classic);
        byte[]? executable = NativeChocoboWorldPresentationReader.TryReadRecognizedExecutable(Path.Combine(directory, "Chocobo_EN.exe"));
        Assert.SkipUnless(executable is not null, "Select a recognized Classic companion.");
        using PEReader headers = new(new MemoryStream(executable!));
        Span<byte> DataAt(int rva)
        {
            SectionHeader section = headers.PEHeaders.SectionHeaders.Single(item => rva >= item.VirtualAddress && rva < item.VirtualAddress + item.SizeOfRawData);
            return executable.AsSpan(section.PointerToRawData + rva - section.VirtualAddress);
        }

        int eventScript = BinaryPrimitives.ReadInt32LittleEndian(DataAt(0xF380)) - (int)headers.PEHeaders.PEHeader!.ImageBase;
        Span<byte> instruction = DataAt(eventScript);
        BinaryPrimitives.WriteUInt16LittleEndian(instruction, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(instruction[2..], 2);
        Span<byte> eventBank = DataAt(0x16CC4);
        int clip = 2 * BinaryPrimitives.ReadUInt16LittleEndian(eventBank[4..]);
        BinaryPrimitives.WriteUInt16LittleEndian(eventBank[(clip + 2)..], 0x6050);
        using PEReader modified = new(new MemoryStream(executable!));
        ChocoboWorldPresentationAssets selected = new(ImmutableDictionary<int, ChocoboWorldBitmap>.Empty, ImmutableDictionary<int, ImmutableArray<byte>>.Empty) { DisplayData = new(modified) };
        ChocoboJourneyNativeDisplay display = new(selected);
        ChocoboWorldPlayState travel = new() { World = World(1).ToImmutableArray(), RandomSeed = 1 };
        byte[] scene = World(2);
        scene[52] = 1;
        scene[55] = 1;
        var after = display.Advance(travel, travel with { World = scene.ToImmutableArray() });
        ReadOnlySpan<byte> channels = after.Channels.AsSpan();
        Assert.Equal(1, channels[11]);
        Assert.Equal(2, channels[16 + 11]);
        Assert.Equal(0x50, BinaryPrimitives.ReadUInt16LittleEndian(channels[4..]));
        Assert.Equal(6, channels[10]);
    }

    [Theory]
    [InlineData(0, 0, 17)]
    [InlineData(1, 17, 0)]
    [InlineData(2, 8, 8)]
    [InlineData(3, 17, 17)]
    public void Live_route_map_matches_the_status_map_for_this_position_and_heading(byte facing, int x, int y)
    {
        ChocoboJourneyNativeDisplay display = Open();
        byte[] image = World(1);
        image[15] = facing;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16), (ushort)(x << 10));
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(18), (ushort)(y << 10));
        ChocoboWorldPlayState travel = new() { World = image.ToImmutableArray(), RandomSeed = 17 };
        uint[] boko = display.Compose(travel).ToArray();
        uint[] route = display.ComposeRouteMap(travel).ToArray();
        Assert.Equal(boko, display.Compose(travel).ToArray());

        image[47] = 4;
        image[52] = 3;
        image[55] = 2;
        var status = travel with { World = image.ToImmutableArray() };
        Assert.Equal(Open().Compose(status).ToArray(), route);
        Assert.NotEqual(0u, route[y + 1] & (1u << (x + 2)));
        var turned = travel with { World = travel.World.SetItem(15, (byte)((facing + 1) % 4)) };
        Assert.False(display.ComposeRouteMap(turned).SequenceEqual(route));

        // With an event under Boko, its cell must still blink to identify the player.
        var overlap = travel.World.SetItem(24, (byte)x).SetItem(25, (byte)y);
        Assert.NotEqual(0u, display.ComposeRouteMap(travel with { World = overlap })[y + 1] & (1u << (x + 2)));
        var hidden = travel with { World = overlap.SetItem(8, 4) };
        Assert.Equal(0u, display.ComposeRouteMap(hidden)[y + 1] & (1u << (x + 2)));
    }

    [Theory]
    [InlineData(0, 0, "348024dfaf34166b3199d98a7d11c51f3388d78510eeb2e0a6e9f46dd9d4e9a2")]
    [InlineData(0, 2, "100d4335e154329ae143d973a40562f73eb5e1209ec8dc0293a5c0c9e19eb511")]
    [InlineData(1, 0, "54b763dd6339ebaa2cf48632d9368b8c5da0feee431d8f4a0f98b76ee0827622")]
    [InlineData(1, 16, "9bb98d274c8fdfc6b98732c60faf25f798e8fdaef24b09413d293f3788895276")]
    [InlineData(2, 0, "717fd358e908456916c1511837e75ec0041c403d4e4a0274a9bcde364530b9c5")]
    [InlineData(2, 4, "7c0ff13db21b5a62ccff78fffcde429259f87b953091d5987623e699888c37a7")]
    [InlineData(3, 0, "bc2ff50ef3f5cec528743e5098eaac74c622ac017589c6f0f5089128aba9ffe0")]
    [InlineData(3, 8, "0cc340b6378d3255d878cccdffeea3a6834c1b7272ae4315b2e8435cba927c2b")]
    public void Walking_and_running_match_sixteen_consecutive_original_lcd_frames(byte facing, byte held, string expected)
    {
        byte[] image = World(1);
        image[15] = facing;
        image[53] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16), 0x1200);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(18), 0x1200);
        ChocoboWorldPlayState play = new() { World = image.ToImmutableArray(), RandomSeed = 1 };
        Assert.Equal(expected, FrameSequence(play, (ChocoboWorldButtons)held, 16));
    }

    [Fact]
    public void Inactive_travel_uses_the_companion_idle_animation()
    {
        byte[] image = World(1);
        image[53] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16), 0x1200);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(18), 0x1200);
        ChocoboWorldPlayState play = new() { World = image.ToImmutableArray(), RandomSeed = 1, IdleTicks = 900 };
        Assert.Equal("0e1440e4fda1dcc3017c5e13375f3ea0dc240545b8c714f7198ee4831ca1868f", FrameSequence(play, ChocoboWorldButtons.None, 8));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Remastered_uses_the_original_walking_frames_and_route_map(bool local)
    {
        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(PlayerLoadPresentationTests.InstalledDirectory(GameDataEdition.Remastered)));
        string sibling = Path.Combine(Directory.GetParent(directory)!.FullName, "FINAL FANTASY VIII");
        string source = local ? directory : sibling;
        if (local)
        {
            Assert.SkipUnless(!File.Exists(Path.Combine(sibling, "Chocobo_EN.exe")), "Select an isolated Remastered installation.");
        }
        else
        {
            Assert.SkipUnless(!File.Exists(Path.Combine(directory, "Chocobo_EN.exe")), "Select Remastered without a local companion to test the adjacent Classic installation.");
        }
        Assert.SkipUnless(File.Exists(Path.Combine(source, "Chocobo_EN.exe")), "Select Remastered with a local or adjacent Classic companion, as requested by this case.");
        using GameAssets assets = new(directory + Path.DirectorySeparatorChar);
        Assert.Equal(GameDataEdition.Remastered, assets.Resources.Source.Edition);
        ChocoboWorldPresentationAssets? resources = assets.ReadChocoboWorldPresentationAssets(configuredExecutable: null);
        Assert.NotNull(resources?.DisplayData);
        Assert.Equal(source, resources.CompanionDirectory);
        ChocoboJourneyNativeDisplay CreateDisplay() => new(resources!, new FixedClock());
        byte[] image = World(1);
        image[15] = 2;
        image[53] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16), 0x1200);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(18), 0x1200);
        ChocoboWorldPlayState play = new() { World = image.ToImmutableArray(), RandomSeed = 1 };
        Assert.Equal(Open().ComposeRouteMap(play).ToArray(), CreateDisplay().ComposeRouteMap(play).ToArray());
        Assert.Equal("717fd358e908456916c1511837e75ec0041c403d4e4a0274a9bcde364530b9c5", FrameSequence(play, ChocoboWorldButtons.None, 16, CreateDisplay));
    }

    [Theory]
    [InlineData(160, 0x66, 0x66, 0, 0, "9f89b97b1e702264e17c46185e14f042bfc543d5df1bfc39fb37046e20c14d01")]
    [InlineData(53, 6, 1, 1024, 10239, "95fbda025dff1fd0414f1515bb607c223095ff19a8967b09026e04ae9a27bb1a")]
    [InlineData(42, 1, 6, 10239, 1024, "ee4be5157db5d9665324538cbc92f9ad6dbdbe5906ab5110a4f1fb7bcb6e3589")]
    public void Battle_matches_the_original_through_attacks_and_results(int frames, byte bokoHp, byte enemyHp, int bokoGauge, int enemyGauge, string expected)
    {
        byte[] image = World(3);
        image[2] = bokoHp;
        image[3] = bokoHp;
        image[54] = 8;
        image[500] = bokoHp;
        image[508] = enemyHp;
        foreach (int combatant in new[] { 496, 504 })
        {
            image[combatant + 2] = 0x11;
            image[combatant + 3] = 0x11;
        }
        if (bokoGauge > 0)
        {
            image[52] = 2;
            image[53] = 4;
            image[56] = 255;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(502), (ushort)bokoGauge);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(510), (ushort)enemyGauge);
        }
        ChocoboWorldPlayState play = new() { World = image.ToImmutableArray(), RandomSeed = 1 };
        Assert.Equal(expected, FrameSequence(play, ChocoboWorldButtons.None, frames));
    }

    private static string FrameSequence(ChocoboWorldPlayState play, ChocoboWorldButtons held, int count, Func<ChocoboJourneyNativeDisplay>? createDisplay = null)
    {
        createDisplay ??= Open;
        ChocoboJourneyNativeDisplay display = createDisplay();
        using MemoryStream frames = new();
        for (int tick = 0; tick < count; tick++)
        {
            ChocoboWorldPlayState next = ChocoboWorldSimulation.Advance(play, held, 0);
            ChocoboWorldDisplayFrame presentation = display.Advance(play, next);
            frames.Write(MemoryMarshal.AsBytes(display.Compose(next)));
            byte[] image = next.World.ToArray();
            presentation.Channels.CopyTo(image, 128);
            play = next with { World = image.ToImmutableArray(), ScrollingGround = presentation.Ground, GroundScrollParity = presentation.GroundScrollParity, DamageDisplayAge = presentation.DamageDisplayAge };
            if (tick == count / 2)
            {
                display = createDisplay();
            }
        }
        return Convert.ToHexStringLower(SHA256.HashData(frames.ToArray()));
    }

    [Theory]
    [InlineData("departure", 7, "79c04bbc30f8568b8d332cdf17c027da3fb8f5a1ee6bd613dfed56da70c516fd")]
    [InlineData("battle", 3, "37662ba18c8a96e6cf1d7aff659a270e105a0796218ed7b0232807975e4e57e0")]
    [InlineData("map", 4, "6bd7fdb412d3d92f8bc6b7f06948e36d1a8dab6bf4406b98231763682343f4a3")]
    [InlineData("status", 4, "e8e772cea5b15ef57cb9f0d59f7f1ada26af06a1d39f83a0e667b2b35b48662e")]
    [InlineData("treasure", 4, "1ea8335cad72bd930ce693bc307b0d8897142e395ab80df42c5f6dbbc79fa2bc")]
    [InlineData("duel", 20, "8e2f84e45b1932f346525d6899cc6c353560005594baf7614181f71e26e73381")]
    [InlineData("medal", 17, "32d8a8314e7a3ab2f1cf0d1eb19e635568aad33fa7c002bd0cdba4811f582eb5")]
    [InlineData("rest", 8, "4df52141e01ee9165d88f64c3aceed854af05258dc647adeb5ed3befb6038de8")]
    [InlineData("event", 2, "df7c3bf636d0e431422f82707f371048b77eebae4a5f1e13ce94017dc55f9ae8")]
    [InlineData("victory", 21, "eab6fbde063992f40fcefa723692d941c0d19fa7ab9aabe1b658b3bfe4e16229")]
    public void Scene_matches_the_original_lcd(string scene, byte phase, string expected)
    {
        ChocoboJourneyNativeDisplay display = Open();
        byte[] image = World(phase);
        image[4] = 0x21;
        image[5] = 0x43;
        image[12] = 0x23;
        image[13] = 1;
        switch (scene)
        {
            case "departure":
                image[52] = 24;
                break;
            case "map":
            case "status":
            case "treasure":
                image[52] = 3;
                image[54] = scene == "map" ? (byte)0 : scene == "status" ? (byte)1 : (byte)2;
                break;
            case "duel":
                image[53] = 255;
                image[504] = 0x56;
                image[505] = 4;
                break;
            case "battle":
                image[52] = 2;
                image[53] = 4;
                image[54] = 8;
                image[56] = 255;
                image[500] = 6;
                image[508] = 3;
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(502), 0x27FF);
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(510), 0x27FF);
                break;
            case "medal":
                image[50] = 1;
                image[52] = 1;
                image[53] = 1;
                image[54] = 8;
                image[55] = 2;
                break;
        }
        ChocoboWorldPlayState play = new() { World = image.ToImmutableArray(), RandomSeed = 1 };
        Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(display.Compose(play)))));
    }
}
