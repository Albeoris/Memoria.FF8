using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Mods;

namespace Memoria.FF8.Tests;

internal static class NativeGameplayFixture
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private static readonly NativeModDescriptor Descriptor = ReadDescriptor();

    public static ModPackage Package(string name, ModEffectiveStatus status)
    {
        return new($"Memoria/{name}", name, ModFormat.Memoria, true, true, status, string.Empty) { Descriptor = Descriptor };
    }

    public static ModFile Rules(ModPackage package, IReadOnlyList<NativeStartupRule>? startup = null, IReadOnlyList<NativeGameplayOverride>? tuning = null)
    {
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, startup, tuning }, Json);
        return new(package.Id, package.Format, NativeGameplayRules.PayloadPath, 0, () => content);
    }

    private static NativeModDescriptor ReadDescriptor()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"id":"fixture-policy","name":"Rules fixture","package":"Gameplay","description":{"en":"Synthetic native selector."}}""");
            return NativeModDescriptor.Read(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
