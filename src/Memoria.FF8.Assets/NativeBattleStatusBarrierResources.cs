using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleStatusBarrierResources
{
    public const string Contract = "native-battle-status-barriers-v1";
    public const string Directory = "tables/battle-status-barriers/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] NativeBattleStatusBarrier Barrier);

    public static ResourceKey Validate(byte[] bytes)
    {
        return Key(ReadDocument(bytes).BattleStatusBit);
    }

    internal static ImmutableArray<NativeBattleStatusBarrier> Read(ResourceService resources)
    {
        var barriers = ImmutableArray.CreateBuilder<NativeBattleStatusBarrier>();
        for (byte bit = 0; bit < 32; bit++)
        {
            if (resources.ReadOptionalEncoded(Key(bit)) is { } bytes)
            {
                NativeBattleStatusBarrier rule = ReadDocument(bytes);
                if (rule.BattleStatusBit != bit)
                {
                    throw new InvalidDataException("The selected barrier does not match its battle status.");
                }
                barriers.Add(rule);
            }
        }
        return barriers.ToImmutable();
    }

    private static ResourceKey Key(byte bit) => new($"{Directory}{bit}");

    private static NativeBattleStatusBarrier ReadDocument(byte[] bytes)
    {
        Document? document = bytes.Length <= 4096 ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
        if (document is not { SchemaVersion: 1, Barrier: not null })
        {
            throw new InvalidDataException("A battle status barrier requires a schema version 1 document.");
        }
        document.Barrier.Validate();
        return document.Barrier;
    }
}
