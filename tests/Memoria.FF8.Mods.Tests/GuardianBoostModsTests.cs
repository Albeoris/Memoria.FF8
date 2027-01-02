namespace Memoria.FF8.Mods.Tests;

public sealed class GuardianBoostModsTests
{
    [Fact]
    public void FineClockReadsGlobalAndTierWarningsAndSupportsDisablingTheWarning()
    {
        var profile = GuardianBoostMods.ReadTable("""
            warn;9
            fade;1
            tier;160;50;50;0
            tier;40;60;85;12
            tier;75;45;50
            """u8, 30);
        Assert.Equal(30, profile.StepsPerSecond);
        Assert.True(profile.FadeWarning);
        Assert.Equal((byte)9, profile.WarningSteps);
        Assert.Equal(new byte?[] { 12, null, 0 }, profile.Tiers.Select(tier => tier.WarningSteps).ToArray());
        Assert.Equal((byte)10, GuardianBoostMods.ReadTable(""u8, 30).WarningSteps);
        Assert.Equal((byte)0, GuardianBoostMods.ReadTable(""u8).WarningSteps);
        Assert.Equal(15, GuardianBoostMods.ReadTable(""u8).StepsPerSecond);
        Assert.Throws<InvalidDataException>(() => GuardianBoostMods.ReadTable("warn;256"u8, 30));
        Assert.Throws<InvalidDataException>(() => GuardianBoostMods.ReadTable("fade;2"u8, 30));
        Assert.Throws<InvalidDataException>(() => GuardianBoostMods.ReadTable("tier;160;50;50;-1"u8, 30));
        Assert.Throws<InvalidDataException>(() => GuardianBoostMods.ReadTable("tier;160;50;50;8;9"u8, 30));
        Assert.Throws<InvalidDataException>(() => GuardianBoostMods.ReadTable(""u8, 60));
    }

    [Fact]
    public void ReadsBoostPercentagesAndOrdersThresholdsIndependentlyOfCsvOrder()
    {
        var profile = GuardianBoostMods.ReadTable("""
            start;40
            reset;40
            max;250
            unused;100
            show_base;1
            min_safe;4
            min_x;6
            log_rolls;0
            tier;100;30;30
            tier;40;60;90
            """u8);
        Assert.Equal((byte)40, profile.Start);
        Assert.Equal((byte)40, profile.Reset);
        Assert.Equal((byte)250, profile.Maximum);
        Assert.Equal((byte)100, profile.Unused);
        Assert.True(profile.ShowBase);
        Assert.Equal((short)4, profile.MinimumSafe);
        Assert.Equal((short)6, profile.MinimumRed);
        Assert.Equal(new byte[] { 40, 100 }, profile.Tiers.Select(tier => tier.Threshold).ToArray());
    }

    [Fact]
    public void RejectsUnsupportedOrDuplicateSettingsAndKeepsOmittedVanillaDefaults()
    {
        Assert.Throws<InvalidDataException>(() => GuardianBoostMods.ReadTable("tier;40;0;90"u8));
        Assert.Throws<InvalidDataException>(() => GuardianBoostMods.ReadTable("tier;40;60;90\ntier;40;60;90"u8));
        Assert.Throws<InvalidDataException>(() => GuardianBoostMods.ReadTable("log_rolls;1"u8));
        var profile = GuardianBoostMods.ReadTable("max;50"u8);
        Assert.Equal((byte)50, profile.Start);
        Assert.Equal((byte)50, profile.Reset);
        Assert.Equal((byte)100, profile.Unused);
        Assert.False(profile.ShowBase);
        Assert.Empty(profile.Tiers);
    }
}
