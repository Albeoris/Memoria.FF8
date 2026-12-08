using System.Text.Json;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public static class NativeTableResources
{
    public static ResourceKey BattleActorSounds { get; } = new(NativeDataResourceFiles.BattleActorSoundsPath);
    public static ResourceKey BattleScanCameras { get; } = new(NativeDataResourceFiles.BattleScanCamerasPath);
    public static ResourceKey ScanText { get; } = new("text/enemy-scan");
    public static ResourceKey CardDefinitions { get; } = new("tables/triple-triad-definitions");
    public static ResourceKey CardNames { get; } = new("text/card-names");
    public static ResourceKey CardDescriptions { get; } = new("text/card-descriptions");
    public static ResourceKey Salary { get; } = new("tables/seed-salary");
    public const int IndexedCardDescriptions = 77;

    public static byte[] ReadCardNames(ResourceService resources)
    {
        return resources.ReadOptionalEncoded(CardNames) ??
            (resources.Source.Edition == GameDataEdition.Remastered ? resources.Read(CardNames) : GameDataResources.ReadNativeMemory(resources).Read(0xC75074, 1200));
    }

    public static void ApplyCardDescriptions(ResourceService resources, string[] descriptions)
    {
        if (resources.ReadOptionalEncoded(CardDescriptions) is not { } selected)
        {
            return;
        }
        byte[]?[]? data = JsonSerializer.Deserialize<byte[]?[]>(selected);
        if (data is not { Length: IndexedCardDescriptions } || descriptions.Length < data.Length)
        {
            throw new InvalidDataException("A native card description bank requires all lower-card records.");
        }
        FF8Encoding encoding = NativeTextEncoding.Create(resources.Source.Language);
        for (int id = 0; id < data.Length; id++)
        {
            if (data[id] is { } row)
            {
                descriptions[id] = encoding.GetString(row);
            }
        }
    }
}
