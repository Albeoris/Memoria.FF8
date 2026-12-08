using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class ChocoboWorldPresentationPackageTests
{
    [Fact]
    public void Presentation_paths_resolve_to_portable_resource_keys()
    {
        const string frame = "DIRECT\\CHOCOBO-WORLD\\FRAMES\\55.MONO32";
        const string sound = "direct/chocobo-world/sounds/110.wav";
        const string music = "direct/chocobo-world/music/travel.ogg";
        Assert.Equal(ChocoboWorldPresentationResource.FrameKey(55), JunctionEncodedResources.Address(frame));
        Assert.Equal(ChocoboWorldPresentationResource.WaveKey(110), JunctionEncodedResources.Address(sound));
        Assert.Equal(ChocoboWorldPresentationResource.TravelMusicKey, JunctionEncodedResources.Address(music));
        Assert.True(JunctionEncodedResources.IsRemasteredJunctionResource(frame));
        Assert.True(JunctionEncodedResources.IsRemasteredJunctionResource(sound));
        Assert.True(JunctionEncodedResources.IsRemasteredJunctionResource(music));
        Assert.Null(JunctionEncodedResources.Address("chocobo-world/music/other.ogg"));
        Assert.Null(JunctionEncodedResources.Address("chocobo-world/frames/../55.mono32"));
    }

    [Fact]
    public void Music_uses_the_package_address_and_rejects_non_vorbis_payloads()
    {
        const string name = "direct/chocobo-world/music/battle.ogg";
        byte[] header = new byte[58];
        "OggS"u8.CopyTo(header);
        header[26] = 1;
        header[27] = 30;
        "\u0001vorbis"u8.CopyTo(header.AsSpan(28));
        ModFile song = new("song", ModFormat.Junction, name, 1, () => header);
        Assert.True(JunctionEncodedResources.TryPrepare(new(1, [], [song]), out var resources, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.Equal(ChocoboWorldPresentationResource.BattleMusicKey, Assert.Single(resources).Key);

        byte[] nonVorbis = (byte[])header.Clone();
        nonVorbis[28] = 0;
        ModFile invalid = new("song", ModFormat.Junction, name, 2, () => nonVorbis);
        Assert.False(JunctionEncodedResources.TryPrepare(new(2, [], [invalid]), out _, out diagnostics));
        Assert.Equal(name, Assert.Single(diagnostics).RelativePath);
    }

    [Fact]
    public void Effective_package_contribution_is_selected_and_invalid_replacements_report_the_owner()
    {
        const string name = "direct/chocobo-world/frames/55.mono32";
        byte[] authored = new byte[ChocoboWorldPresentationResource.FrameBytes];
        ModFile first = new("first", ModFormat.Junction, name, 1, () => authored);
        ModFile second = new("second", ModFormat.Junction, name, 2, () => throw new IOException("Shadowed resource was read."));
        Assert.True(JunctionEncodedResources.TryPrepare(new(1, [], [first, second]), out var resources, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.Equal("first:" + name, Assert.Single(resources).Content.Provenance);
        ModFile invalid = new("bad", ModFormat.Junction, name, 3, () => new byte[127]);
        Assert.False(JunctionEncodedResources.TryPrepare(new(2, [], [invalid, first]), out _, out diagnostics));
        ModDiagnostic failure = Assert.Single(diagnostics);
        Assert.Equal("bad", failure.PackageId);
        Assert.Equal(name, failure.RelativePath);
    }
}
