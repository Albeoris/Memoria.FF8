using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record NativeStockIdentityResources([property: JsonRequired] int SchemaVersion, SavedStockIdentity? Items, SavedStockIdentity? Spells)
{
    public const string Contract = "saved-stock-identities-v1";
    public const string DocumentPath = "tables/saved-stock-identities.json";
    public static ResourceKey Key { get; } = new("tables/saved-stock-identities");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    public static NativeStockIdentityResources? Read(ResourceService resources)
    {
        return resources.ReadOptionalEncoded(Key) is { } bytes ? ReadDocument(bytes) : null;
    }

    public static NativeStockIdentityResources ReadDocument(byte[] bytes)
    {
        NativeStockIdentityResources? document = bytes.Length <= 64 * 1024 ? JsonSerializer.Deserialize<NativeStockIdentityResources>(bytes, Json) : null;
        if (document is not { SchemaVersion: 1 } || document.Items is null && document.Spells is null)
        {
            throw new InvalidDataException("A version 1 stock identity document requires at least one item or spell slot.");
        }
        document.Items?.Validate(byte.MaxValue);
        document.Spells?.Validate(NativeMagicStock.MaximumSpellId);
        return document;
    }

    public static byte[] Compose(IEnumerable<NativeStockIdentityResources> documents)
    {
        var items = ImmutableSortedDictionary.CreateBuilder<byte, string>();
        var spells = ImmutableSortedDictionary.CreateBuilder<byte, string>();
        foreach (NativeStockIdentityResources doc in documents)
        {
            Merge(items, doc.Items);
            Merge(spells, doc.Spells);
        }
        var result = new NativeStockIdentityResources(1, items.Count == 0 ? null : new(items.ToImmutable()), spells.Count == 0 ? null : new(spells.ToImmutable()));
        result.Items?.Validate(byte.MaxValue);
        result.Spells?.Validate(NativeMagicStock.MaximumSpellId);
        return JsonSerializer.SerializeToUtf8Bytes(result, Json);

        static void Merge(ImmutableSortedDictionary<byte, string>.Builder target, SavedStockIdentity? table)
        {
            if (table is null)
            {
                return;
            }
            foreach ((byte slot, string identity) in table.Slots)
            {
                target.TryAdd(slot, identity);
            }
        }
    }
}
