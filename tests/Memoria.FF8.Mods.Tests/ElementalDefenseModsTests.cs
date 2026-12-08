namespace Memoria.FF8.Mods.Tests;

public sealed class ElementalDefenseModsTests
{
    [Fact]
    public void SignedTablesPreserveRowsAndSelectTheHighestQualifiedGuardianTier()
    {
        var table = ElementalDefenseMods.ReadTable("""
            # Elemental defense
            97;-7;0;0;0;0;0;0;100  # a signed spell row
            GF1@25;4;4;4;4;4;4;4;4
            CH2;0;0;0;0;-5;0;0;0
            GF1@3;1;2;3;4;5;6;7;8
            """u8);
        Assert.Equal(-7, table.FindSpell(97)!.Percentages[0]);
        Assert.Equal(-5, table.FindCharacter(2)!.Percentages[4]);
        Assert.Null(table.FindGuardianForce(1, 2));
        Assert.Equal(8, table.FindGuardianForce(1, 24)!.Percentages[7]);
        Assert.Equal(4, table.FindGuardianForce(1, 25)!.Percentages[7]);
        Assert.Null(table.FindGuardianForce(0, 100));
    }

    [Theory]
    [InlineData("")]
    [InlineData("GF0@0;1;0;0;0;0;0;0;0")]
    [InlineData("GF16@1;1;0;0;0;0;0;0;0")]
    [InlineData("CH8;1;0;0;0;0;0;0;0")]
    [InlineData("8;1;0;0;0;0;0;0")]
    [InlineData("8;32768;0;0;0;0;0;0;0")]
    [InlineData("8;1;0;0;0;0;0;0;0\n8;0;0;0;0;0;0;0;0")]
    public void MalformedTablesFailClosed(string text)
    {
        Assert.Throws<InvalidDataException>(() => ElementalDefenseMods.ReadTable(System.Text.Encoding.UTF8.GetBytes(text)));
    }
}
