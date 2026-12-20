using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestBalanceTests
{
    private static Ff7GuestBalance ReadBalance()
    {
        ModFile file = new(ModRuntime.Ff7EnemyIntegrationPackageId, ModFormat.Memoria, Ff7EnemyExtensionMods.GuestBalancePath, 1, () => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "BundledMods", ModRuntime.Ff7EnemyIntegrationPackageId, Ff7EnemyExtensionMods.GuestBalancePath)));
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [file]), out _, out Ff7GuestBalance? balance, out _));
        return Assert.IsType<Ff7GuestBalance>(balance);
    }

    [Fact]
    public void RequiredBraceletRulesSurviveACatalogRefreshDuringFirstPublication()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine("BundledMods", ModRuntime.Ff7EnemyIntegrationPackageId, Ff7EnemyExtensionMods.GuestBalancePath);
            string destination = Path.Combine(directory.FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(AppContext.BaseDirectory, path), destination);
            int preparations = 0;
            int publications = 0;
            ModRuntime? runtime = null;
            using ModRuntime mods = new(directory.FullName, watch: false, prepare: candidate =>
            {
                Assert.True(Ff7EnemyExtensionMods.TryPrepare(candidate, out _, out Ff7GuestBalance? balance, out _));
                Assert.NotNull(balance);
                preparations++;
                if (preparations == 1)
                {
                    runtime!.RequestRefresh();
                }
                return new(true, Commit: () => publications++);
            });
            runtime = mods;
            mods.SetFf7BridgeEnemyIntegration(true);
            Ff7Scene.PublishEnemyIntegration(mods, needRules: true);
            Assert.Equal(2, preparations);
            Assert.Equal(1, publications);
            Assert.False(mods.IsReloadPending);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(null, 0, 0, 0, 0, 0, 0)]
    [InlineData(256, 0, 0, 0, 0, 0, 0)]
    [InlineData(260, 15, 108, 9, 7, 1, 1)]
    [InlineData(261, 25, 300, 17, 12, 1, 1)]
    [InlineData(262, 35, 588, 26, 17, 2, 1)]
    [InlineData(269, 45, 972, 36, 22, 2, 1)]
    [InlineData(281, 55, 1452, 47, 27, 2, 2)]
    [InlineData(278, 70, 2352, 64, 35, 2, 2)]
    [InlineData(285, 85, 3468, 81, 42, 3, 3)]
    [InlineData(284, 100, 4800, 100, 50, 4, 4)]
    public void ArmorControlsMaximumContributions(int? armor, int rank, int hp, int offensive, int speed, int elements, int statuses)
    {
        NativeCharacterStatPolicy policy = CrossoverGuestBalance.CreatePolicy(ReadBalance(), 0, armor, 48);
        Assert.Equal(49, policy.LevelCap);
        Assert.Equal(50, policy.OffensiveBonusPercent);
        Assert.Equal(rank, policy.JunctionRank);
        Assert.Equal(rank, policy.WeaponUpgradePercent);
        Assert.Equal(elements, policy.ElementDefenseSlots);
        Assert.Equal(statuses, policy.StatusDefenseSlots);
        int[] maxima = [6000, 100, 82, 100, 95, 70, 60, 150, 60];
        int[] expected = [hp, offensive, 82 * rank / 100, offensive, 80 * rank / 100, speed, 15 * rank / 100, 30 * rank / 100, 30 * rank / 100];
        Assert.Equal(expected, policy.JunctionScales.Select((scale, index) => (int)(maxima[index] * scale.Numerator / scale.Denominator)));
    }

    [Fact]
    public void FractionalOffensiveCurveRoundsOnlyAfterStockIsApplied()
    {
        NativeCharacterStatPolicy policy = CrossoverGuestBalance.CreatePolicy(ReadBalance(), 0, 261, 23);
        NativeStatDefinitions definitions = new([], [], [], [], []) { StatPolicies = [policy] };
        foreach (int slot in new[] { 1, 3 })
        {
            Assert.Equal(15, definitions.ProjectStatJunctionBonus(0, slot, 100, 90, 100));
            Assert.Equal(16, definitions.ProjectStatJunctionBonus(0, slot, 100, 91, 100));
            Assert.Equal(17, definitions.ProjectStatJunctionBonus(0, slot, 100, 100, 100));
            Assert.Equal(91, definitions.ProjectStatJunctionBonus(1, slot, 100, 91, 100));
        }
    }

    [Fact]
    public void OnlyVictoriesForLivingMappedSlotsAdvanceTheReferenceCurve()
    {
        Ff7BattleReceipt[] victories = [new(1, 5, 11, new(0, 2000, 0, [])), new(2, 5, 11, new(0, 500, 0, []))];
        Ff7GuestBattleSettlementReceipt receipt = new(Guid.NewGuid(), 2, 5, 11, 0, 4, "", "", 100, "")
        {
            AdditionalGuests = [new(2, 1, 100, ""), new(1, 0, 0, "")]
        };
        Assert.Equal([500L, 0, 500, 0, 0, 0, 0, 0, 0], CrossoverGuestBalance.EarnedExperience(victories, [receipt]));
        Assert.All(CrossoverGuestBalance.EarnedExperience(victories, [receipt with { Outcome = Ff7BattleOutcome.Defeat }]), value => Assert.Equal(0, value));
        Assert.All(CrossoverGuestBalance.EarnedExperience(victories, null), value => Assert.Equal(0, value));
    }

    [Fact]
    public void ReferenceCurveAdvancesWithoutChangingTheDormantRecordOrRandomStream()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(root), "Select installed FFVII resources.");
        using Ff7Session session = Ff7Session.NewGame(Ff7Installation.Discover(root!));
        Ff7CharacterState cloud = session.Progress.Characters.Single(character => character.Id == 0);
        byte[] resident = cloud.NativeRecord.ToArray();
        Ff7BattleRngState? random = session.Progress.BattleRng;
        Assert.Equal(6, session.GuestReferenceLevel(cloud, 0));
        Assert.Equal(29, session.GuestReferenceLevel(cloud, 62437 - cloud.Experience));
        Assert.Equal(30, session.GuestReferenceLevel(cloud, 62438 - cloud.Experience));
        Assert.Equal(99, session.GuestReferenceLevel(cloud, 5000000));
        Ff7GuestBalance rules = ReadBalance();
        Ff7GuestBattleSettlementReceipt[]? receipts = null;
        CrossoverGuestBalance balance = new(session, () => rules, () => receipts);
        Ff7MixedCombatBinding[] bindings = [new(0, 0)];
        Ff7Progress victory = session.Progress with { CompletedBattles = [new(1, 5, 11, new(0, 62438 - cloud.Experience, 0, []))] };
        Assert.Equal(7, Assert.Single(balance.Resolve(bindings, victory)).LevelCap);
        receipts = [new(Guid.NewGuid(), 1, 5, 11, 0, 0, "", "", 100, "")];
        Assert.Equal(31, Assert.Single(balance.Resolve(bindings, victory)).LevelCap);
        Assert.Equal(7, Assert.Single(balance.Resolve(bindings)).LevelCap);
        Assert.Equal(resident, cloud.NativeRecord);
        Assert.Same(random, session.Progress.BattleRng);
    }

    [Fact]
    public void JunctionPreviewDashboardAndBattleConsumeTheSameEquippedPolicy()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Select installed FFVIII resources.");
        using GameAssets game = new(directory);
        using BattleAssets battle = new(directory);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(game);
        NativeCharacterVitals original = game.ReadNewGameCharacterVitals().AcquireGuardianForce(0).ToggleGuardianForceJunction(0, 0).TeachGuardianForceAbility(0, 1).TeachGuardianForceAbility(0, 2).TeachGuardianForceAbility(0, 4);
        NativeCharacterVital character = original.Records[0];
        NativeMagicStock[] stock = character.MagicInventory.ToArray();
        stock[0] = new(1, 100);
        stock[1] = new(19, 100);
        original.Records[0] = character with { Experience = 99000, MagicInventory = stock, Weapon = 6 };
        original = original.SetJunctionMagic(0, 0, 1);
        Ff7GuestBalance balance = ReadBalance();
        NativeCharacterVitals Project(int armor)
        {
            NativeCharacterStatPolicy policy = CrossoverGuestBalance.CreatePolicy(balance, 0, armor, 28);
            return original with { Definitions = original.Definitions with { StatPolicies = [policy] } };
        }
        NativeCharacterVitals party = Project(263);
        GameState state = new() { Scene = SceneKind.Field, CharacterVitals = party };
        MenuData data = LiveMenuData.Build(state, catalog: catalog);
        MenuCharacter actor = data.Characters.Single(member => member.NativeId == 0);
        Assert.Equal(29, actor.Level);
        Assert.Equal(45, actor.JunctionRank);
        Assert.Equal(100, party.CharacterLevel(party.Records[0]));
        Assert.Equal(actor.Stats["Str"] + 36, actor.JunctionPreview!("Str", "magic-0-19")["Str"]);
        var preview = actor.JunctionPreview!("Str", "magic-0-1");
        MenuJunctionPlan plan = data.JunctionPlanner!.Plan(new("junction-magic", "magic-0-1", "character-0", "Str"));
        Assert.Null(plan.UnavailableReason);
        Assert.True(plan.HasChanges);
        Assert.False(new MenuJunctionPlanner(state with { CharacterVitals = Project(256) }, catalog: catalog).IsCurrent(plan));
        NativeCharacterVitals committed = party.SetJunctionMagic(0, 1, 1);
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(committed, battle, 0);
        Assert.Equal(29, kit.Level);
        Assert.Equal(28, CrossoverGuestHostActions.Projection(kit).Level);
        Assert.Equal(36 + (preview["Str"] - 17) * 219 / 238, CrossoverGunbladeHostAttack.ProjectPhysicalSource(kit).Attack);
        Assert.Equal(preview["Str"], kit.Stats.Strength);
        Assert.Equal(preview["HP"], kit.MaximumHitPoints);
        Assert.Equal(preview["Str"], plan.After.Characters.Single(member => member.NativeId == 0).Stats["Str"]);
        Assert.True(kit.MaximumHitPoints < actor.MaximumHp);
        Assert.Equal(kit.Stats.Strength, kit.Reproject(committed, battle).Stats.Strength);
        var magicPreview = actor.JunctionPreview!("Mag", "magic-0-19");
        Assert.Equal(actor.Stats["Mag"] + 36, magicPreview["Mag"]);
        MenuJunctionPlan magicPlan = data.JunctionPlanner.Plan(new("junction-magic", "magic-0-19", "character-0", "Mag"));
        Assert.Null(magicPlan.UnavailableReason);
        Assert.Equal(magicPreview["Mag"], magicPlan.After.Characters.Single(member => member.NativeId == 0).Stats["Mag"]);
        NativeCharacterVitals mage = party.SetJunctionMagic(0, 3, 19);
        CrossoverFf8BattleKit magicKit = CrossoverFf8BattleKit.Read(mage, battle, 0);
        Assert.Equal(magicPreview["Mag"], magicKit.Stats.Magic);
        BattleNativeAction fire = Assert.Single(magicKit.Spells, action => action.ActionId == 1);
        Assert.Equal(CrossoverBattleAbilityRules.ProjectMagic(magicPreview["Mag"]), CrossoverBattleAbilityRules.Describe(magicKit, fire).Source.Magic);
        Assert.Equal(magicKit.Stats.Magic, magicKit.Reproject(mage, battle).Stats.Magic);
        Assert.Equal(1, original.Records[0].Junction.MagicJunctions[0]);
        Assert.Equal(100, CrossoverFf8BattleKit.Read(original, battle, 0).Level);
    }
}
