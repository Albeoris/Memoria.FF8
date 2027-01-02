using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Platform;

public sealed record LauncherSettings(string? LastGameDirectory = null, bool AchievementsLocalOnly = false, string? ResourceLanguage = null, string? ModelSourceDirectory = null, bool CloseAfterLaunch = false, string? Ff7GameDirectory = null, string Appearance = "System")
{
    public ModInstallationLocation ModLocation { get; init; }
    public string? CustomModsDirectory { get; init; }
    public string[]? PreviousCustomModsDirectories { get; init; }
    public GameLanguageChoice? LanguageChoice { get; init; }
    public bool LanguageOfferDeclined { get; init; }
    public string? InterfaceLanguage { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ff7ResourceLanguage { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ff9GameDirectory { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ff9ResourceLanguage { get; init; }

    public GameLanguageChoice? LanguageChoiceFor(string installationDirectory)
    {
        return LanguageChoice is { } choice && ApplicationInstallation.ModPathComparer.Equals(choice.InstallationDirectory ?? LastGameDirectory, installationDirectory) ? choice : null;
    }

    public string? LegacyResourceLanguageFor(string installationDirectory)
    {
        return LanguageChoice is null && ApplicationInstallation.ModPathComparer.Equals(LastGameDirectory, installationDirectory) ? ResourceLanguage : null;
    }

    public LauncherSettings WithLanguageChoice(GameLanguageChoice choice, string? installationDirectory = null)
    {
        return this with { LanguageChoice = choice with { InstallationDirectory = installationDirectory ?? LastGameDirectory }, ResourceLanguage = choice.Profile.ResourceLanguage };
    }

    public static string DefaultPath => ApplicationPaths.Current.LauncherSettings;

    public LauncherSettings WithModLocation(ModInstallationLocation location, string? customDirectory)
    {
        if (location == ModInstallationLocation.Custom)
        {
            customDirectory = ApplicationInstallation.NormalizeCustomModsDirectory(customDirectory);
        }
        else
        {
            customDirectory = CustomModsDirectory;
        }
        return this with
        {
            ModLocation = location,
            CustomModsDirectory = customDirectory,
            PreviousCustomModsDirectories = (CustomModsDirectory is null ? PreviousCustomModsDirectories ?? [] : (PreviousCustomModsDirectories ?? []).Prepend(CustomModsDirectory))
                .Where(path => !ApplicationInstallation.ModPathComparer.Equals(path, customDirectory))
                .Distinct(ApplicationInstallation.ModPathComparer).ToArray()
        };
    }

    public static LauncherSettings Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path)) ?? new LauncherSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new LauncherSettings();
        }
    }

    public void Save(string path)
    {
        AtomicFile.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(this));
    }
}
