using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeDamageStageResourceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(127)]
    public void VarianceAloneSelectsTheRangeForEveryByte(int radius)
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Classic, []));
        ResourceService resources = new(source);
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes($$"""{"schemaVersion":1,"stage":"DamageVarianceRadius","value":{{radius}}}""");
        ResourceKey key = NativeActionFormulaResources.ValidateDamageStage(bytes, out string? capability);
        Assert.Equal(NativeActionFormulaResources.DamageVarianceCapability, capability);
        resources.Prepare(null, encodedResources: [new EncodedResource(key, "json", 1, "fixture", bytes)]).Commit();
        NativeBattleDamageStages selected = Assert.IsType<NativeBattleDamageStages>(NativeActionFormulaResources.ReadDamageStages(resources));
        selected.Validate();
        Assert.Equal(radius, selected.DamageVarianceRadius);
        for (int roll = 0; roll < 256; roll++)
        {
            int numerator = 256 - radius + roll % (2 * radius + 1);
            Assert.Equal(numerator, NativeBattleDamage.Cure(16, 16, roll, selected.DamageVarianceRadius));
            Assert.Equal(240 + roll % 33, NativeBattleDamage.Cure(16, 16, roll));
        }
    }

    [Fact]
    public void BarrierLimitsComposePerStatusAndValidateOperands()
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Classic, []));
        ResourceService resources = new(source);
        byte[] protect = """{"schemaVersion":1,"stage":"ProtectCharges","value":255}"""u8.ToArray();
        byte[] shell = """{"schemaVersion":1,"stage":"ShellCharges","value":0}"""u8.ToArray();
        resources.Prepare(null, encodedResources: new[] { protect, shell }.Select(bytes => new EncodedResource(NativeActionFormulaResources.ValidateDamageStage(bytes), "json", 1, "fixture", bytes))).Commit();
        Assert.Equal(new NativeBattleBarrierLimits(255, 0, null), NativeActionFormulaResources.ReadDamageStages(resources)!.BarrierLimits);
        _ = NativeActionFormulaResources.ValidateDamageStage(protect, out string? requiredCapability);
        Assert.Equal(NativeActionFormulaResources.BarrierChargesCapability, requiredCapability);
        Assert.Throws<InvalidDataException>(() => NativeActionFormulaResources.ValidateDamageStage("""{"schemaVersion":1,"stage":"ReflectCharges","value":256}"""u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => NativeActionFormulaResources.ValidateDamageStage("""{"schemaVersion":1,"stage":"ShellCharges","value":-1}"""u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => new NativeBattleStatusBarrier(6, 28, 39, 2, 5120, 24, 362) { ImpactOnBreakOnly = true }.Validate());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(128)]
    public void InvalidVarianceIsRejectedAtSelectionAndRestore(int radius)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes($$"""{"schemaVersion":1,"stage":"DamageVarianceRadius","value":{{radius}}}""");
        Assert.Throws<InvalidDataException>(() => NativeActionFormulaResources.ValidateDamageStage(bytes));
        NativeBattleDamageStages invalid = new(null, null, null, null) { DamageVarianceRadius = radius };
        Assert.Throws<InvalidDataException>(invalid.Validate);
    }
}
