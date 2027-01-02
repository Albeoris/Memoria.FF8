using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeCharacterStatPolicyTests
{
    [Fact]
    public void NativeAutoSkipsZeroBonusesAndReservesSpellsInInactiveDefenseSlots()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "Data", "lang-en", "menu.fs")), "Installed original tutorial resources are required.");
        using GameAssets assets = new(directory);
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        NativeCharacterVitals party = catalog.CreateIsolatedParty(1);
        NativeMagicStock[] inventory = Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray();
        for (byte spell = 1; spell <= 4; spell++)
        {
            inventory[spell - 1] = new(spell, 100);
        }
        byte[] assignments = new byte[20];
        assignments[12] = 1;
        party.Records[0] = party.Records[0] with { Weapon = 0, MagicInventory = inventory, Junction = new(1, 0, 0, assignments) };
        party.GuardianForces[0] = party.GuardianForces[0] with { Flags = 1, LearnedBank = new((1UL << 2) | (1UL << 15), 0) };
        NativeCharacterStatPolicy policy = new(0, 1, [.. Enumerable.Repeat(new NativeJunctionScale(0, 1), 9)], 50, 1, 0);
        NativeCharacterVitals projected = party with { Definitions = party.Definitions with { StatPolicies = [policy] } };
        BattleNativePlayerStatRules rules = catalog.ReadStatRules(projected, 0);
        Assert.True(rules.InitialWeaponRecord.AsSpan().SequenceEqual(rules.WeaponRecord.AsSpan()));
        Assert.Equal(1, rules.EffectiveLevel);
        byte[] result = catalog.AutoJunction(projected, 0, 0).Records[0].Junction.MagicJunctions;
        Assert.Equal(0, result[1]);
        Assert.InRange(result[11], (byte)2, (byte)4);
        Assert.Equal(1, result[12]);
        Assert.Equal(0, result[13]);
        Assert.Equal(0, result[14]);
        Assert.Equal(0, assignments[11]);
        Assert.Equal(1, assignments[12]);
        Assert.NotEqual((byte)0, catalog.AutoJunction(party, 0, 0).Records[0].Junction.MagicJunctions[1]);
    }
}
