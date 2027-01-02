using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed partial class NativePcSaveConverterTests
{
    [Fact]
    public void OriginalProjectionRetainsSixteenGuardianRecordsWithoutMutatingTheModdedSave()
    {
        GameState defaults = Defaults();
        NativeCharacterVitals original = defaults.CharacterVitals!;
        GuardianDefinition extra = new() { Id = "tests/extra", Name = "Extra", Effects = [new(GuardianEffectKind.Native)] };
        NativeCharacterVitals installed = original.WithGuardianRoster([extra]);
        NativeCharacterVitals active = installed.AcquireGuardianForce(16);
        active.Records[0] = active.Records[0] with { Junction = active.Records[0].Junction with { GuardianForces = 0x10001 } };
        active.Records[0].GuardianForceCompatibility![0] = 2600;
        active.Records[0].GuardianForceCompatibility![16] = 3500;
        active.GuardianForces[16] = active.GuardianForces[16] with { Experience = 670, HitPoints = 30 };
        GameState source = defaults with { CharacterVitals = active };

        Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Export(source));
        Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Export(source, original));
        NativeGuardianForceLegacyExportPlan plan = NativeGuardianForceLegacyCompatibility.Analyze(source, installed);
        Assert.Contains(plan.Losses, loss => loss.Kind == "Roster");
        byte[] file = NativePcSaveConverter.Export(source, installed, allowGuardianForceLoss: true);
        NativeCharacterVitals imported = NativePcSaveConverter.Import(file, defaults, _ => "fixture", "en").CharacterVitals!;
        Assert.Equal(16, imported.GuardianForces.Length);
        Assert.Equal(1u, imported.Records[0].Junction.GuardianForces);
        Assert.Equal(2600, imported.Records[0].GuardianForceCompatibility![0]);
        Assert.Equal(16, imported.Records[0].GuardianForceCompatibility!.Length);
        NativeCharacterVitals modded = NativePcSaveConverter.Import(file, defaults with { CharacterVitals = installed }, _ => "fixture", "en").CharacterVitals!;
        Assert.Equal(17, modded.GuardianForces.Length);
        Assert.Equal(1u, modded.Records[0].Junction.GuardianForces);
        Assert.Equal(3000, modded.Records[0].GuardianForceCompatibility![16]);
        Assert.Equal(0u, modded.GuardianForces[16].Experience);
        Assert.Equal(0x10001u, active.Records[0].Junction.GuardianForces);
        Assert.Equal(670u, active.GuardianForces[16].Experience);
        Assert.Equal(3500, active.Records[0].GuardianForceCompatibility![16]);
    }
}
