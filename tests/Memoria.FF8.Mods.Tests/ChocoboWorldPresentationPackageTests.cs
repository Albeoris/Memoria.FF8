using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class ChocoboWorldPresentationPackageTests
{
    [Fact]
    public void Presentation_paths_resolve_to_portable_resource_keys()
    {
        const string frame = "DIRECT\\CHOCOBO-WORLD\\FRAMES\\55.MONO32";
        const string sound = "direct/chocobo-world/sounds/110.wav";
        Assert.Equal(ChocoboWorldPresentationResource.FrameKey(55), JunctionEncodedResources.Address(frame));
        Assert.Equal(ChocoboWorldPresentationResource.WaveKey(110), JunctionEncodedResources.Address(sound));
        Assert.True(JunctionEncodedResources.IsRemasteredJunctionResource(frame));
        Assert.True(JunctionEncodedResources.IsRemasteredJunctionResource(sound));
        Assert.Null(JunctionEncodedResources.Address("chocobo-world/frames/../55.mono32"));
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
