using System.Globalization;

namespace Memoria.FF8.Platform;

/// <summary>Verified storefront metadata used only while discovering an installed game.</summary>
public sealed class GameStorefrontProduct
{
    private GameStorefrontProduct(uint steamAppId, string displayLabel, OriginalSaveDirectory originalSaves)
    {
        SteamAppId = steamAppId;
        DisplayLabel = displayLabel;
        OriginalSaves = originalSaves;
    }

    public uint SteamAppId { get; }
    public string DisplayLabel { get; }
    public OriginalSaveDirectory OriginalSaves { get; }
    public string ProductId => SteamAppId.ToString(CultureInfo.InvariantCulture);

    public static IReadOnlyList<GameStorefrontProduct> Ff7Steam { get; } = Array.AsReadOnly(new GameStorefrontProduct[]
    {
        new(3837340, "Steam (current)", new(Environment.SpecialFolder.LocalApplicationData, "FINAL FANTASY VII Steam Edition", "")),
        new(39140, "Steam (2013, English)", new(Environment.SpecialFolder.MyDocuments, Path.Combine("Square Enix", "FINAL FANTASY VII Steam"), "user_"))
    });

    public static GameStorefrontProduct RequireSteam(string productId)
    {
        return Ff7Steam.SingleOrDefault(product => product.ProductId == productId) ?? throw new ArgumentException("No verified Steam platform identity exists for this product.", nameof(productId));
    }
}

public sealed record OriginalSaveDirectory(Environment.SpecialFolder BaseDirectory, string RelativePath, string ProfilePrefix)
{
    public IReadOnlyList<string> FindCandidates(string? documentsDirectory = null, string? localApplicationDataDirectory = null)
    {
        string directory = BaseDirectory switch
        {
            Environment.SpecialFolder.MyDocuments => documentsDirectory ?? Environment.GetFolderPath(BaseDirectory),
            Environment.SpecialFolder.LocalApplicationData => localApplicationDataDirectory ?? Environment.GetFolderPath(BaseDirectory),
            _ => throw new InvalidOperationException("Unsupported original-save base directory.")
        };
        if (string.IsNullOrWhiteSpace(directory))
        {
            return [];
        }
        string root = Path.Combine(directory, RelativePath);
        if (!Directory.Exists(root))
        {
            return [];
        }
        return Directory.EnumerateDirectories(root)
            .Where(path => IsProfile(Path.GetFileName(path)) && Enumerable.Range(0, 10).Any(bank => File.Exists(Path.Combine(path, $"save{bank:00}.ff7"))))
            .Select(Path.GetFullPath)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private bool IsProfile(string name)
    {
        return ProfilePrefix.Length == 0 ? name.Length != 0 && name.All(value => value is >= '0' and <= '9') : name.Length > ProfilePrefix.Length && name.StartsWith(ProfilePrefix, StringComparison.OrdinalIgnoreCase);
    }
}
