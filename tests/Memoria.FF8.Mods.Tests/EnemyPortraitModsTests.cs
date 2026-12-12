namespace Memoria.FF8.Mods.Tests;

public sealed class EnemyPortraitModsTests
{
    [Fact]
    public void Portrait_path_uses_the_original_monster_model_number()
    {
        Assert.Equal("battle/portraits/c0m000.png", EnemyPortraitMods.PathFor(0));
        Assert.Equal("battle/portraits/c0m012.png", EnemyPortraitMods.PathFor(12));
        Assert.Equal("battle/portraits/c0m143.png", EnemyPortraitMods.PathFor(143));
        Assert.Throws<ArgumentOutOfRangeException>(() => EnemyPortraitMods.PathFor(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => EnemyPortraitMods.PathFor(1000));
    }

    [Theory]
    [InlineData("battle/portraits/c0m012.png", true)]
    [InlineData("Battle/Portraits/C0M012.PNG", true)]
    [InlineData("battle/portraits/c0m12.png", false)]
    [InlineData("battle/portraits/c0m0123.png", false)]
    [InlineData("battle/portraits/c0mabc.png", false)]
    [InlineData("battle/portraits/c0m012.dds", false)]
    [InlineData("battle/portraits/notes.txt", false)]
    [InlineData("battle/c0m012.png", false)]
    public void Only_model_numbered_pngs_are_portrait_inputs(string path, bool expected)
    {
        Assert.Equal(expected, EnemyPortraitMods.IsInput(path));
    }

    [Fact]
    public void Highest_priority_native_package_supplies_the_portrait()
    {
        ModFile preferred = PortraitFile("Memoria/Preferred", ModFormat.Memoria, "battle/portraits/c0m012.png");
        ModFile lower = PortraitFile("Memoria/Lower", ModFormat.Memoria, "battle/portraits/c0m012.png");
        ModFile otherFormat = PortraitFile("Junction/Other", ModFormat.Junction, "battle/portraits/c0m013.png");
        ModCatalogSnapshot catalog = new(1, [], [preferred, lower, otherFormat]);

        Assert.Same(preferred, EnemyPortraitMods.Find(catalog, 12));
        // Portraits come from native Memoria packages only.
        Assert.Null(EnemyPortraitMods.Find(catalog, 13));
        Assert.Null(EnemyPortraitMods.Find(catalog, 14));
        Assert.Null(EnemyPortraitMods.Find(catalog, -1));
        Assert.Null(EnemyPortraitMods.Find(catalog, 1000));
    }

    [Fact]
    public void Portrait_only_package_counts_as_presentation_content()
    {
        Assert.Equal(PresentationPackageKind.Texture, TexturePackageCompatibility.Classify(["battle/portraits/c0m012.png", "battle/portraits/c0m013.png"], hasLocalization: false));
    }

    private static ModFile PortraitFile(string package, ModFormat format, string path) => new(package, format, path, 1, () => []);
}
