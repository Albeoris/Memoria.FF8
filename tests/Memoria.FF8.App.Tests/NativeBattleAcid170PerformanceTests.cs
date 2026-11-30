using System.Text.Json;
using Memoria.FF8.Assets;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeBattleAcid170PerformanceTests
{
    [Fact]
    public void Original_Acid_at_60_FPS()
    {
        Measure(60);
    }

    [Fact]
    public void Original_Acid_at_120_FPS()
    {
        Measure(120);
    }

    private static void Measure(int fps)
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_ACID_PERFORMANCE_OUTPUT");
        Assert.SkipUnless(output is not null && Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_HOST_PERFORMANCE") == "1" && Environment.GetEnvironmentVariable("MEMORIA_DIAGNOSTIC_PACING") == "1", "Select an Acid timing output directory and enable battle host performance and diagnostic pacing.");
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        object cast = NativeBattleEnemyAbilityHostTiming.MeasureCast(assets, directory, 0, new(71, 36, 35, 15, 170, null, fps, false, 0));
        Directory.CreateDirectory(output!);
        File.WriteAllText(Path.Combine(output!, $"acid170-{fps}.json"), JsonSerializer.Serialize(new { Backend = GraphicsHostReadiness.Backend, Cast = cast }));
    }
}
