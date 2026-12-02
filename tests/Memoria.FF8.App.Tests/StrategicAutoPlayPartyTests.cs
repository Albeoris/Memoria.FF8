using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Tests;

public sealed class StrategicAutoPlayPartyTests
{
    [Fact]
    public void AttackJunctionCanFavorALearnedAndStockedStatusWithoutReplacingStrength()
    {
        NativeCharacterVitals party = CreateParty(withStatusAttack: true).ToggleGuardianForceJunction(0, 0);
        party.Records[0].MagicInventory[2] = new(3, 70);
        byte[] kernel = CreateKernel();
        const int silence = 228 + 60;
        const int blind = 228 + 3 * 60;
        kernel[silence + 0x24] = 100;
        kernel[silence + 0x26] = 16;
        kernel[blind + 0x24] = 100;
        kernel[blind + 0x26] = 8;
        NativeCharacterVitals baseline = NativeTutorialCatalog.AutoJunctionAttack(party, 0, kernel, reservedSpell: 50);
        NativeCharacterVitals prepared = NativeTutorialCatalog.AutoJunctionAttack(party, 0, kernel, reservedSpell: 50, preferredStatusAttack: 8);
        Assert.Equal(1, baseline.Records[0].Junction.MagicJunctions[10]);
        Assert.Equal(3, prepared.Records[0].Junction.MagicJunctions[10]);
        Assert.Equal(2, prepared.Records[0].Junction.MagicJunctions[1]);
    }

    [Fact]
    public void InstalledDreamPartyStartsAvailableStrengthJunctionLearningAndUsesTheResult()
    {
        string directory = TestResources.GameDirectory;
        GameState saved = GameSession.Load(TestResources.FixturePath("App.Tests.StrategicStrength.1"));
        NativeCharacterVitals source = Assert.IsType<NativeCharacterVitals>(saved.CharacterVitals);
        Assert.True(source.DreamEnabled);
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-strategic-strength-");
        try
        {
            string isolated = temporary.FullName;
            using GameResourceHost host = new(directory, watch: false, modLocations: new(isolated, [isolated], isolated, isolated));
            using GameAssets game = new(directory, resources: host.Resources, modelOverrides: host);
            byte[] kernel = game.ReadResource(new ResourceKey("main/kernel.bin"));
            LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(game);
            Assert.DoesNotContain(saved.Economy!.Items, stock => stock.Count > 0 && catalog.ItemDefinition(stock.ItemId)?.NativeUse is { Type: 17, Power: 2 });
            NativeGuardianForceAbility shivaStrength = Assert.Single(source.GuardianForceAbilities(1), ability => ability.Ability == 2);
            Assert.False(shivaStrength.Learned);
            Assert.NotEqual((byte)2, source.GuardianForces[1].Learning);
            Assert.DoesNotContain(source.GuardianForceAbilities(0), ability => ability.Ability == 2);
            Assert.DoesNotContain(source.GuardianForceAbilities(3), ability => ability.Ability == 2);

            NativeCharacterVitals prepared = StrategicAutoPlayParty.Prepare(source, 3, kernel, seedScan: false);
            Assert.Equal((byte)2, prepared.GuardianForces[1].Learning);
            Assert.Equal(source.GuardianForces[1].AbilityProgress, prepared.GuardianForces[1].AbilityProgress);
            Assert.False(prepared.GuardianForces[1].HasLearnedAbility(2));
            Assert.Equal(source.GuardianForces.Select((guardian, id) => id == 1 ? (byte)2 : guardian.Learning), prepared.GuardianForces.Select(guardian => guardian.Learning));
            int laguna = Array.FindIndex(prepared.Records, record => record.CharacterId == 8);
            Assert.Equal((byte)1, prepared.Records[laguna].Junction.MagicJunctions[1]);

            NativeCharacterVitals awarded = prepared.AwardGuardianForceAbilityPoints(1, checked((ushort)(shivaStrength.RequiredPoints - shivaStrength.Progress)));
            NativeCharacterVitals next = StrategicAutoPlayParty.Prepare(awarded, 3, kernel, seedScan: false);
            Assert.True(next.GuardianForces[1].HasLearnedAbility(2));
            Assert.Equal(new[] { 0, 1, 2, 3 }, next.Records.SelectMany(row => row.Junction.GuardianForceAssignments).Order());
            foreach (byte row in next.GetBattlePartyRows(3))
            {
                byte[] junctions = next.Records[row].Junction.MagicJunctions;
                Assert.Equal(next.JunctionMagicSlotAvailable(row, 1), junctions[1] != 0);
                Assert.Equal((byte)0, junctions[9]);
                Assert.All(junctions[11..15], spell => Assert.Equal((byte)0, spell));
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public void SeedsPersonalStockOnceAndBalancesAcquiredGuardiansAcrossAvailableRecords()
    {
        NativeCharacterVitals party = CreateParty();
        NativeCharacterVitals prepared = StrategicAutoPlayParty.Prepare(party, 3, CreateKernel(), seedScan: true);

        Assert.All(Enumerable.Range(0, prepared.Records.Length), row => Assert.Equal(100, prepared.GetMagicCount(row, StrategicAutoPlayParty.ScanSpell)));
        Assert.Equal(0, party.GetMagicCount(0, StrategicAutoPlayParty.ScanSpell));
        Assert.Equal(new[] { 2, 1, 1, 1, 0, 0, 0, 0 }, prepared.Records.Select(row => row.Junction.GuardianForceAssignments.Count()));
        Assert.Equal(Enumerable.Range(0, 5), prepared.Records.SelectMany(row => row.Junction.GuardianForceAssignments).Order());
        Assert.All(prepared.Records.Take(4), row => Assert.Equal((byte)2, row.Junction.MagicJunctions[1]));
        Assert.All(prepared.Records, row =>
        {
            Assert.Equal((byte)0, row.Junction.MagicJunctions[9]);
            Assert.All(row.Junction.MagicJunctions[11..15], spell => Assert.Equal((byte)0, spell));
            Assert.DoesNotContain((byte)StrategicAutoPlayParty.ScanSpell, row.Junction.MagicJunctions);
        });
        Assert.All(prepared.Records.Take(3), row =>
        {
            Assert.Equal(20, (byte)row.Junction.Commands);
            Assert.Equal(23, (byte)(row.Junction.Commands >> 8));
        });
        Assert.False(prepared.GuardianForcePassiveAbilityEnabled(0, 81));
        Assert.True(party.GuardianForcePassiveAbilityEnabled(0, 81));
        Assert.Equal(70, prepared.GetMagicCount(0, 2));

        NativeCharacterVitals next = prepared.ChangeMagicStock(0, StrategicAutoPlayParty.ScanSpell, -1, MagicOperationReason.OrdinaryCast, out _);
        next = next.SetGuardianForcePassiveAbilityEnabled(0, 81, enabled: true);
        next = StrategicAutoPlayParty.Prepare(next with { CombatParty = [3, 1, 2] }, 3, CreateKernel(), seedScan: false);

        Assert.Equal(99, next.GetMagicCount(0, StrategicAutoPlayParty.ScanSpell));
        Assert.Equal(new[] { 1, 1, 1, 2, 0, 0, 0, 0 }, next.Records.Select(row => row.Junction.GuardianForceAssignments.Count()));
        Assert.False(next.GuardianForcePassiveAbilityEnabled(0, 81));
        Assert.Same(next, StrategicAutoPlayParty.Prepare(next, 3, CreateKernel(), seedScan: false));
    }

    [Fact]
    public void RotatesUnusedLearnedCommandsWithoutLosingCollectionOrPartyCoverage()
    {
        NativeCharacterVitals party = CreateParty(withTechniqueCommands: true);
        byte[] kernel = CreateKernel();
        NativeCharacterVitals first = StrategicAutoPlayParty.Prepare(party, 3, kernel, seedScan: true);
        Assert.Equal(25, (byte)(first.Records[0].Junction.Commands >> 16));
        HashSet<int> used = [BattleSession.StrategicAutoPlayActionKey(BattleAbility.NativeCommand, 26 << 16)];
        NativeCharacterVitals second = StrategicAutoPlayParty.Prepare(first, 3, kernel, seedScan: false, usedActions: used, completedBattles: 1);

        Assert.Equal(24, (byte)(second.Records[0].Junction.Commands >> 16));
        Assert.Equal(22, (byte)(second.Records[1].Junction.Commands >> 16));
        Assert.Equal(21, (byte)(second.Records[2].Junction.Commands >> 16));
        Assert.All(second.Records.Take(3), row =>
        {
            Assert.Equal(20, (byte)row.Junction.Commands);
            Assert.Equal(23, (byte)(row.Junction.Commands >> 8));
        });
        Assert.Same(second, StrategicAutoPlayParty.Prepare(second, 3, kernel, seedScan: false, usedActions: used, completedBattles: 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoActiveSummonersKeepCollectionAndItemWhileRespectingReserveAvailability(bool reserveAvailable)
    {
        NativeCharacterVitals party = CreateParty() with { CombatParty = [0, 1, 255] };
        party = party.ToggleGuardianForceJunction(0, 1).ToggleGuardianForceJunction(1, 2).ToggleGuardianForceJunction(2, 0);
        party = party.SetJunctionAbility(0, 0, 20, command: true).SetJunctionAbility(0, 1, 23, command: true).SetJunctionAbility(0, 2, 21, command: true);
        party = party.SetJunctionAbility(1, 0, 20, command: true).SetJunctionAbility(1, 1, 23, command: true).SetJunctionAbility(1, 2, 22, command: true);
        BattleActionDefinition[] actions = [Summon(0, 100, 4), Summon(1, 80, 2), Summon(2, 60, 1)];
        byte[] kernel = CreateKernel();
        bool CanEquip(int row) => row < 2 || row == 2 && reserveAvailable;

        NativeCharacterVitals prepared = StrategicAutoPlayParty.Prepare(party, 3, kernel, seedScan: true, readActions: () => actions, canEquip: CanEquip);

        Assert.Equal(new[] { 1 }, prepared.Records[0].Junction.GuardianForceAssignments);
        Assert.Equal(reserveAvailable ? new[] { 0, 2 } : new[] { 2 }, prepared.Records[1].Junction.GuardianForceAssignments);
        Assert.Equal(reserveAvailable ? Array.Empty<int>() : new[] { 0 }, prepared.Records[2].Junction.GuardianForceAssignments);
        Assert.Equal(20u | 23u << 8 | 21u << 16, prepared.Records[0].Junction.Commands);
        Assert.Equal(20u | 21u << 8 | 22u << 16, prepared.Records[1].Junction.Commands);
        Assert.Same(prepared, StrategicAutoPlayParty.Prepare(prepared, 3, kernel, seedScan: false, readActions: () => actions, canEquip: CanEquip));

        static BattleActionDefinition Summon(int id, byte power, byte element)
        {
            return new(BattleAbility.GuardianForce, id, $"Guardian {id}", BattleActionEffect.Damage, power, false, AllTargets: true, Element: element)
            {
                NativeAction = new(254, (ushort)(64 + id), 2, id)
                {
                    MagicId = (ushort)(64 + id), AttackType = 11, Power = power, HitCount = 1, TargetFlags = 0x60, AttackFlags = 0,
                    DamagePresentation = 0, Element = element, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0,
                    Hit = null, Critical = null, PowerModifier = 0, LevelModifier = 0, RawRecord = [], SupplementalRecord = []
                }
            };
        }
    }

    private static NativeCharacterVitals CreateParty(bool withTechniqueCommands = false, bool withStatusAttack = false)
    {
        NativeStatCurve curve = new(100, 0, 1, 10, 10);
        NativeStatModifier modifier = new(0, 0, 0);
        const ulong learnedLow = (1UL << 2) | (1UL << 10) | (1UL << 12) | (1UL << 20) | (1UL << 21) | (1UL << 22) | (1UL << 23);
        ulong techniques = withTechniqueCommands ? (1UL << 24) | (1UL << 25) : 0;
        NativeGuardianForceLearnedBank learned = new(learnedLow | techniques | (withStatusAttack ? 1UL << 11 : 0), 1UL << (81 - 64));
        return new NativeCharacterVitals
        {
            Version = 1,
            Rule = NativeCharacterVitals.InitializationRule,
            InitOutSha256 = new string('0', 64),
            KernelSha256 = new string('0', 64),
            Records = Enumerable.Range(0, 8).Select(row =>
            {
                byte[] junctions = new byte[20];
                junctions[9] = 1;
                junctions[11] = 1;
                return new NativeCharacterVital((byte)row, new NativeHpWord(10, 10), 0, new NativeCharacterJunction(0, 0, 0, junctions), 0, 0, 0, new byte[6], [new(1, 100), new(2, 70), .. Enumerable.Repeat(new NativeMagicStock(0, 0), 30)], (ushort)(row < 4 ? 1 : 0), 0);
            }).ToArray(),
            CombatParty = [0, 1, 2],
            DreamEnabled = false,
            GuardianForces = Enumerable.Range(0, 16).Select(id => new NativeGuardianForceVital(0, (byte)(id < 5 ? 1 : 0), 10, learned, 10, new byte[21].ToImmutableArray(), 0, 0)).ToArray(),
            Definitions = new NativeStatDefinitions(Enumerable.Repeat(curve, 11).ToImmutableArray(), new byte[57].ToImmutableArray(), Enumerable.Repeat(modifier, 19).ToImmutableArray(), Enumerable.Repeat(curve, 16).ToImmutableArray(), Enumerable.Repeat(modifier, 9).ToImmutableArray()),
            MenuDefinitions = new NativeGuardianForceMenuDefinitions(Enumerable.Range(0, 16).Select(_ => Enumerable.Repeat(new NativeGuardianForceLearningRule(0, 255, 0), 21).ToImmutableArray()).ToImmutableArray(), new byte[116].ToImmutableArray(), [2, 3, 4, 6, withTechniqueCommands ? (byte)29 : (byte)0, withTechniqueCommands ? (byte)26 : (byte)0, .. Enumerable.Repeat((byte)0, 13)], new byte[5].ToImmutableArray()),
            DreamWeapons = new byte[3],
            JunctionPartyBackup = new byte[6]
        };
    }

    private static byte[] CreateKernel()
    {
        const int start = 228;
        const int recordSize = 60;
        byte[] kernel = new byte[start + 57 * recordSize];
        BinaryPrimitives.WriteInt32LittleEndian(kernel, 56);
        BinaryPrimitives.WriteInt32LittleEndian(kernel.AsSpan(8), start);
        BinaryPrimitives.WriteInt32LittleEndian(kernel.AsSpan(12), kernel.Length);
        kernel[start + recordSize + 0x18] = 2;
        kernel[start + recordSize * 2 + 0x18] = 4;
        kernel[start + recordSize + 0x20] = 1;
        kernel[start + recordSize + 0x21] = 20;
        kernel[start + recordSize + 0x22] = 1;
        kernel[start + recordSize + 0x23] = 20;
        return kernel;
    }
}
