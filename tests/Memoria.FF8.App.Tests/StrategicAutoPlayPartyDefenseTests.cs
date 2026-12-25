using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Tests;

public sealed partial class StrategicAutoPlayPartyTests
{
    [Fact]
    public void SmallPartyRetainsStrongDefenseWhenAutoWouldMoveItsSpellToMagicPower()
    {
        NativeCharacterVitals source = DefensiveParty(2);
        source = source with { GuardianForces = source.GuardianForces.Select(gf => gf with { LearnedBank = gf.LearnedBank with { Low = gf.LearnedBank.Low | 1UL << 4 } }).ToArray() };
        byte[] kernel = DefensiveKernel();
        kernel[228 + 3 * 60 + 0x1A] = 50;
        kernel[228 + 1 * 60 + 0x1A] = 10;
        NativeCharacterVitals automatic = StrategicAutoPlayParty.Prepare(source, 3, kernel, false);
        Assert.Equal(3, automatic.Records[0].Junction.MagicJunctions[3]);

        NativeCharacterVitals party = automatic;
        for (int pass = 0; pass < 2; pass++)
        {
            party = StrategicAutoPlayParty.Prepare(party, 3, kernel, false, canEquip: _ => true, readRules: (current, row, _) => DefenseRules(current, row, kernel));
            Assert.Equal(187, DefenseRules(party, 0, kernel).ProjectStatusResistances(party.GetMagicInventory(0))[(int)NativeStatusId.Petrify]);
            Assert.Equal(1, party.Records[0].Junction.MagicJunctions[3]);
            Assert.Equal(2, party.Records[0].Junction.MagicJunctions[1]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SmallPartyCanBuildMissingPetrifyDefenseFromAvailableReserve(bool available)
    {
        NativeCharacterVitals source = CreateParty() with { CombatParty = [1, 0, 255] };
        source = source with
        {
            GuardianForces = source.GuardianForces.Select((gf, id) => id switch
            {
                0 or 1 => gf,
                2 => gf with { LearnedBank = gf.LearnedBank with { Low = gf.LearnedBank.Low | 1UL << 16 } },
                _ => gf with { Flags = 0 }
            }).ToArray()
        };
        source = source.ToggleGuardianForceJunction(0, 0).ToggleGuardianForceJunction(1, 1).ToggleGuardianForceJunction(2, 2);
        source = source.ChangeMagicStock(0, 3, 71, MagicOperationReason.ScriptReward, out _).ChangeMagicStock(0, 4, 76, MagicOperationReason.ScriptReward, out _);
        source = source.ChangeMagicStock(1, 4, 55, MagicOperationReason.ScriptReward, out _);
        source = source.ChangeMagicStock(2, 3, 77, MagicOperationReason.ScriptReward, out _).ChangeMagicStock(2, 4, 100, MagicOperationReason.ScriptReward, out _);
        source = source.SetJunctionMagic(2, 15, 4).SetJunctionMagic(2, 16, 3);
        byte[] kernel = DefensiveKernel();
        NativeCharacterVitals Prepare(NativeCharacterVitals party) => StrategicAutoPlayParty.Prepare(party, 3, kernel, false, canEquip: row => row < 2 || row == 2 && available, readRules: (current, row, _) => DefenseRules(current, row, kernel));

        NativeCharacterVitals prepared = Prepare(source);
        foreach (NativeCharacterVitals actual in new[] { prepared, Prepare(prepared) })
        {
            Assert.Equal(available ? 190 : 100, DefenseRules(actual, 0, kernel).ProjectStatusResistances(actual.GetMagicInventory(0))[(int)NativeStatusId.Petrify]);
            Assert.Equal(available ? 5u : 1u, actual.Records[0].Junction.GuardianForces);
            Assert.Equal(available ? 0u : 4u, actual.Records[2].Junction.GuardianForces);
            Assert.Equal(available ? 100 : 71, actual.GetMagicCount(0, 3));
            Assert.Equal(available ? 100 : 76, actual.GetMagicCount(0, 4));
            Assert.Equal(available ? 48 : 77, actual.GetMagicCount(2, 3));
            Assert.Equal(available ? 76 : 100, actual.GetMagicCount(2, 4));
            Assert.Equal(55, actual.GetMagicCount(1, 4));
            Assert.Equal(2, actual.Records[0].Junction.MagicJunctions[1]);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void PreparationKeepsStrongerFocusedDefenseWithoutChangingStockOrOffensiveAssignments(int members)
    {
        NativeCharacterVitals source = DefensiveParty(members);
        byte[] kernel = DefensiveKernel();
        NativeCharacterVitals automatic = StrategicAutoPlayParty.Prepare(source, 3, kernel, false);
        NativeCharacterVitals actual = StrategicAutoPlayParty.Prepare(source, 3, kernel, false, canEquip: _ => true, readRules: (party, row, _) => DefenseRules(party, row, kernel));

        Assert.Equal(187, DefenseRules(actual, 0, kernel).ProjectStatusResistances(actual.GetMagicInventory(0))[(int)NativeStatusId.Petrify]);
        Assert.Contains((byte)3, actual.Records[0].Junction.MagicJunctions[15..19]);
        for (int row = 0; row < source.Records.Length; row++)
        {
            Assert.Equal(source.GetMagicInventory(row), actual.GetMagicInventory(row));
            Assert.Equal(automatic.Records[row].Junction.GuardianForces, actual.Records[row].Junction.GuardianForces);
            Assert.Equal(automatic.Records[row].Junction.Commands, actual.Records[row].Junction.Commands);
            Assert.Equal(automatic.Records[row].Junction.MagicJunctions[..15], actual.Records[row].Junction.MagicJunctions[..15]);
        }
        NativeCharacterVitals restored = GameSession.ReadSnapshotProjection<NativeCharacterVitals>(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(actual))));
        NativeCharacterVitals next = StrategicAutoPlayParty.Prepare(restored, 3, kernel, false, canEquip: _ => true, readRules: (party, row, _) => DefenseRules(party, row, kernel));
        Assert.Equal(187, DefenseRules(next, 0, kernel).ProjectStatusResistances(next.GetMagicInventory(0))[(int)NativeStatusId.Petrify]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FocusUsesNativeMaskAndStockProjectionInsteadOfAssumingPetrifyOrFullStock(bool fullStockRule)
    {
        NativeCharacterVitals source = DefensiveParty(2);
        byte[] kernel = DefensiveKernel();
        BinaryPrimitives.WriteUInt16LittleEndian(kernel.AsSpan(228 + 3 * 60 + 40), 1 << 6);
        BinaryPrimitives.WriteUInt16LittleEndian(kernel.AsSpan(228 + 4 * 60 + 40), (1 << 6) | 3);
        if (fullStockRule)
        {
            source = source with { Definitions = source.Definitions with { JunctionFullStockAt = 90 } };
        }
        NativeCharacterVitals actual = StrategicAutoPlayParty.Prepare(source, 3, kernel, false, canEquip: _ => true, readRules: (party, row, _) => DefenseRules(party, row, kernel));
        Assert.Equal(fullStockRule ? 190 : 187, DefenseRules(actual, 0, kernel).ProjectStatusResistances(actual.GetMagicInventory(0))[(int)NativeStatusId.Zombie]);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("tie")]
    [InlineData("unavailable")]
    [InlineData("offensive")]
    [InlineData("immune")]
    [InlineData("partial-immune")]
    [InlineData("no-stock")]
    public void AutomaticAssignmentsRemainWhenNoUsefulUnboundPreferenceCanBeHonored(string boundary)
    {
        NativeCharacterVitals source = DefensiveParty(2);
        byte[] kernel = DefensiveKernel();
        if (boundary == "empty")
        {
            source = source.SetJunctionMagic(0, 15, 0).SetJunctionMagic(0, 16, 0);
        }
        if (boundary == "tie")
        {
            source = source.SetJunctionMagic(0, 15, 5);
        }
        if (boundary == "offensive")
        {
            kernel[228 + 3 * 60 + 0x18] = 100;
        }
        if (boundary == "partial-immune")
        {
            BinaryPrimitives.WriteUInt16LittleEndian(kernel.AsSpan(228 + 3 * 60 + 40), 1 << 8);
        }
        if (boundary == "no-stock")
        {
            source = source.ChangeMagicStock(0, 3, -96, MagicOperationReason.OrdinaryCast, out _);
        }
        NativeCharacterVitals automatic = StrategicAutoPlayParty.Prepare(source, 3, kernel, false);
        NativeCharacterVitals actual = StrategicAutoPlayParty.Prepare(source, 3, kernel, false, canEquip: row => boundary != "unavailable" || row != 0,
            readRules: (party, row, _) => DefenseRules(party, row, kernel) with { NativeStatusPassiveFlags = boundary == "immune" ? 0x80000u : boundary == "partial-immune" ? 0x8000u : 0 });
        Assert.Equal(automatic.Records[0].Junction.MagicJunctions, actual.Records[0].Junction.MagicJunctions);
        if (boundary == "offensive")
        {
            Assert.Equal(3, actual.Records[0].Junction.MagicJunctions[1]);
        }
    }

    [Fact]
    public void LostGfSlotsDoNotRecreateAnUnavailableBindingOrDuplicateSpell()
    {
        NativeCharacterVitals source = DefensiveParty(2);
        NativeCharacterVitals prepared = source.SetJunctionMagic(0, 16, 0).SetJunctionMagic(0, 15, 4);
        NativeGuardianForceVital[] guardians = prepared.GuardianForces.ToArray();
        guardians[0] = guardians[0] with { LearnedBank = guardians[0].LearnedBank with { Low = guardians[0].LearnedBank.Low & ~(1UL << 16) } };
        prepared = prepared with { GuardianForces = guardians };
        byte[] kernel = DefensiveKernel();
        prepared = PreserveDefense(source, prepared, kernel);
        Assert.False(prepared.JunctionMagicSlotAvailable(0, 16));
        Assert.Equal(0, prepared.Records[0].Junction.MagicJunctions[16]);
        Assert.Equal(3, prepared.Records[0].Junction.MagicJunctions[15]);
        Assert.Equal(1, prepared.Records[0].Junction.MagicJunctions.Count(spell => spell == 3));
    }

    [Fact]
    public void EmptyAndUnchangedDefensesDoNotReadRules()
    {
        NativeCharacterVitals source = DefensiveParty(2);
        NativeCharacterVitals empty = source.SetJunctionMagic(0, 15, 0).SetJunctionMagic(0, 16, 0);
        Assert.Same(source, PreserveDefense(source, source, DefensiveKernel(), failRules: true));
        Assert.Same(source, PreserveDefense(empty, source, DefensiveKernel(), failRules: true));
    }

    [Fact]
    public void CompetingFocusDoesNotReplaceOrWeakenTheDesignatedHealerDefense()
    {
        NativeCharacterVitals source = DefensiveParty(3);
        byte[] kernel = DefensiveKernel();
        BinaryPrimitives.WriteUInt16LittleEndian(kernel.AsSpan(228 + 3 * 60 + 40), 1 << 6);
        NativeCharacterVitals prepared = source.SetJunctionMagic(0, 15, 4).SetJunctionMagic(0, 16, 5);
        NativeCharacterVitals actual = PreserveDefense(source, prepared, kernel, defender: (0, 4));
        Assert.Same(prepared, actual);
        Assert.Equal(136, DefenseRules(actual, 0, kernel).ProjectStatusResistances(actual.GetMagicInventory(0))[(int)NativeStatusId.Petrify]);
    }

    [Fact]
    public void DuplicateIncomingSpellDoesNotCreateDuplicateOrArtificialImmunity()
    {
        NativeCharacterVitals source = DefensiveParty(2);
        source.Records[0].Junction.MagicJunctions[16] = 3;
        NativeCharacterVitals prepared = DefensiveParty(2).SetJunctionMagic(0, 15, 4).SetJunctionMagic(0, 16, 5);
        NativeCharacterVitals actual = PreserveDefense(source, prepared, DefensiveKernel());
        Assert.Equal(1, actual.Records[0].Junction.MagicJunctions.Count(spell => spell == 3));
        Assert.Equal(187, DefenseRules(actual, 0, DefensiveKernel()).ProjectStatusResistances(actual.GetMagicInventory(0))[(int)NativeStatusId.Petrify]);
    }

    [Fact]
    public void UnchangedFocusedProfileHasAnAllocationFreePreservationCheck()
    {
        var preserve = typeof(StrategicAutoPlayParty).GetMethod("PreserveFocusedStatusDefenses", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<NativeCharacterVitals, NativeCharacterVitals, byte[], Func<NativeCharacterVitals, int, int?, BattleNativePlayerStatRules>, Func<int, bool>, (int Row, int Spell)?, NativeCharacterVitals>>();
        NativeCharacterVitals source = DefensiveParty(2);
        byte[] active = [0, 1];
        Func<NativeCharacterVitals, int, int?, BattleNativePlayerStatRules> rules = (_, _, _) => throw new InvalidOperationException("Rules must stay lazy.");
        Func<int, bool> canEquip = _ => throw new InvalidOperationException("Unchanged inputs need no availability query.");
        for (int index = 0; index < 64; index++)
        {
            _ = preserve(source, source, active, rules, canEquip, null);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 10_000; index++)
        {
            _ = preserve(source, source, active, rules, canEquip, null);
        }
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64);
    }

    private static NativeCharacterVitals PreserveDefense(NativeCharacterVitals source, NativeCharacterVitals prepared, byte[] kernel, bool failRules = false, (int Row, int Spell)? defender = null)
    {
        Func<NativeCharacterVitals, int, int?, BattleNativePlayerStatRules> readRules = (party, row, _) => failRules ? throw new InvalidOperationException("Rules must stay lazy.") : DefenseRules(party, row, kernel);
        return (NativeCharacterVitals)typeof(StrategicAutoPlayParty).GetMethod("PreserveFocusedStatusDefenses", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [source, prepared, new byte[] { 0, 1 }, readRules, (Func<int, bool>)(_ => true), defender])!;
    }

    private static NativeCharacterVitals DefensiveParty(int members)
    {
        NativeCharacterVitals party = CreateParty() with { CombatParty = members == 2 ? [0, 1, 255] : [0, 1, 2] };
        party = party with { GuardianForces = party.GuardianForces.Select(gf => gf with { LearnedBank = gf.LearnedBank with { Low = gf.LearnedBank.Low | 1UL << 13 | 1UL << 16 } }).ToArray() };
        party = party.ToggleGuardianForceJunction(0, 0);
        party = party.ChangeMagicStock(0, 3, 96, MagicOperationReason.ScriptReward, out _).ChangeMagicStock(0, 4, 100, MagicOperationReason.ScriptReward, out _).ChangeMagicStock(0, 5, 54, MagicOperationReason.ScriptReward, out _);
        return party.SetJunctionMagic(0, 15, 3).SetJunctionMagic(0, 16, 4);
    }

    private static byte[] DefensiveKernel()
    {
        byte[] kernel = CreateKernel();
        Set(3, 70, 4);
        Set(4, 20, 0x3FE);
        Set(5, 30, 0x1FFF);
        return kernel;

        void Set(int spell, byte value, ushort mask)
        {
            kernel[228 + spell * 60 + 37] = value;
            BinaryPrimitives.WriteUInt16LittleEndian(kernel.AsSpan(228 + spell * 60 + 40), mask);
        }
    }

    private static BattleNativePlayerStatRules DefenseRules(NativeCharacterVitals party, int row, byte[] kernel)
    {
        return new(party.Records[row].CharacterId, 1, new byte[36].ToImmutableArray(), new byte[12].ToImmutableArray(),
            Enumerable.Range(0, 57).Select(spell => kernel.AsSpan(228 + spell * 60, 60).ToArray().ToImmutableArray()).ToImmutableArray(),
            Enumerable.Range(0, 19).Select(_ => new byte[8].ToImmutableArray()).ToImmutableArray(), party.Records[row].Junction.MagicJunctions.ToImmutableArray(), 0, party.Definitions) { NativeStatusPassiveFlags = 0 };
    }
}
