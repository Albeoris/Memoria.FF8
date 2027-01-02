namespace Memoria.FF8.Mods;

/// <summary>7th Heaven's default subscriptions share the FFVII mod ID namespace.</summary>
public static class SeventhHeavenCatalog
{
    public const string SourceId = "7th-heaven";
    public static Uri QhimmFeed { get; } = new("https://github.com/tsunamods-codes/7th-Heaven-Catalogs/releases/download/canary/qhimm.xml");
    public static Uri SegaFeed { get; } = new("https://github.com/tsunamods-codes/7th-Heaven-Catalogs/releases/download/canary/sega.xml");

    public static IReadOnlyList<RemoteModEntry> Parse(byte[] data) => RemoteModCatalogAdapter.Parse(data, SourceId, out _, null);
}
