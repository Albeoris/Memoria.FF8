namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7ResourceCompatibilityTests
{
    [Theory]
    [InlineData(false, "ClassicPc", "SteamWorkingDirectory")]
    [InlineData(true, "SteamWorkingDirectory", "ClassicPc")]
    public void ResourceLoaderPreservesOpaqueHistoricalSaveKeys(bool current, string identity, string incompatible)
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-resource-identity-");
        try
        {
            Ff7Installation first = Create(temporary.FullName, current);
            Ff7Installation second = Ff7Installation.Discover(temporary.FullName);
            Assert.Equal(identity, first.ResourceCompatibilityIdentity);
            Assert.Equal(first.ResourceCompatibilityIdentity, second.ResourceCompatibilityIdentity);
            first.RequireSaveCompatibility(identity, "en");
            Assert.Throws<InvalidDataException>(() => first.RequireSaveCompatibility(incompatible, "en"));
            Assert.Throws<InvalidDataException>(() => first.RequireSaveCompatibility(identity, "ja"));
            Assert.Throws<InvalidDataException>(() => first.RequireSaveCompatibility("unknown", "en"));
            Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.LoadForPlay(first));
            Assert.Throws<NotSupportedException>(() => first.RequireDiscMedia(0));
            Assert.Throws<NotSupportedException>(() => first.RequireDiscMedia(4));
            Assert.Throws<InvalidDataException>(() => first.RequireDiscMedia(1));
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public void ResourceOnlyClassicInspectionDoesNotAdvertiseAGameplayCompatibilityContract()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-resource-only-");
        try
        {
            Ff7Installation installation = Create(temporary.FullName, current: false);
            File.Delete(Path.Combine(temporary.FullName, "ff7_en.exe"));
            installation = Ff7Installation.Discover(temporary.FullName);
            Assert.NotNull(installation.GetRequired(Ff7ResourceRole.FieldArchive));
            Assert.Throws<InvalidDataException>(() => installation.ResourceCompatibilityIdentity);
            Assert.Throws<InvalidDataException>(() => installation.RequireSaveCompatibility("ClassicPc", "en"));
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    private static Ff7Installation Create(string root, bool current)
    {
        string data = current ? Path.Combine(root, "ff7", "workingdir", "data") : Path.Combine(root, "data");
        string field = Directory.CreateDirectory(Path.Combine(data, "field")).FullName;
        File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
        File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
        if (!current)
        {
            File.WriteAllBytes(Path.Combine(root, "ff7_en.exe"), []);
        }
        return Ff7Installation.Discover(root);
    }
}
