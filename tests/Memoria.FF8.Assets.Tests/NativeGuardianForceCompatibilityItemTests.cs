using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeGuardianForceCompatibilityItemTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void Compatibility_item_keeps_its_benefit_and_item_debit_without_penalizing_other_guardians(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using GameAssets assets = new(directory!);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0).AcquireGuardianForce(1);
        ushort[] compatibility = Enumerable.Repeat((ushort)3100, 16).ToArray();
        vitals.Records[0] = vitals.Records[0] with { GuardianForceCompatibility = compatibility };
        NativeEconomy economy = assets.ReadNewGameEconomy().AddItem(3, 1, out _);
        NativeFieldItem item = new(16, 0x83, 0, 20);
        var original = item.Use(vitals, economy, 3, 0);
        var reviewed = item.Use(vitals, economy, 3, 0, context: new(false, 0) { PreserveOtherGuardianCompatibility = true });
        Assert.True(original.Changed && reviewed.Changed);
        Assert.Equal(3080, original.Vitals.Records[0].GuardianForceCompatibility![0]);
        Assert.Equal(3080, reviewed.Vitals.Records[0].GuardianForceCompatibility![0]);
        Assert.Equal(3110, original.Vitals.Records[0].GuardianForceCompatibility![1]);
        Assert.Equal(3100, reviewed.Vitals.Records[0].GuardianForceCompatibility![1]);
        Assert.Equal(original.Economy.Items, reviewed.Economy.Items);
        Assert.Equal(3100, vitals.Records[0].GuardianForceCompatibility![0]);
    }
}
