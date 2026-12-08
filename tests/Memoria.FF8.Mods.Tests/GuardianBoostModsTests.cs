namespace Memoria.FF8.Mods.Tests;

public sealed class GuardianBoostModsTests
{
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
