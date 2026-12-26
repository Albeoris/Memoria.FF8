using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    private static bool CheckSummonLayers(byte attack, Action<Ff7BattleSession> observe)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine($"SKIP installed FFVII summon {attack:X2} because MEMORIA_FF7_GAME_DIR is unset.");
            return false;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        Ff7BattleSummonModelResources models = Ff7PcExecutableData.LoadSummonModels(installation);
        var cameras = Ff7PcExecutableData.LoadBattleActorModelResources(installation).SummonCameras!;
        using Ff7Session original = Ff7Session.NewGame(installation);
        RunCast(installation, original, models, cameras, attack, observe);
        return true;
    }
}
