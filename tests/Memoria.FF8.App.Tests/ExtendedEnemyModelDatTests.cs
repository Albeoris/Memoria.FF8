using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class ExtendedEnemyModelDatTests
{
    [Fact]
    public void InstalledExtendedEnemiesPrepareTheirOwnDatWithoutChangingRetailFileSelections()
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_TABLE_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure a verified extended battle model profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: new(mods, [], mods, mods), compatibilityCatalogDirectory: Path.Combine(profile, "Official"));
        using BattleAssets assets = new(directory, host.Resources, host);
        Assert.Equal("d0c001.dat", assets.ReadNativeBattleFile(311).Name);
        Assert.Equal("d0w000.dat", assets.ReadNativeBattleFile(312).Name);
        Assert.Throws<NotSupportedException>(() => assets.ReadNativeModelDatSource(216, false, 0));

        BattleEncounter formation = assets.LoadEncounter(0);
        foreach (BattleEnemyPlacement placement in formation.Enemies.Where(enemy => enemy.ModelId is >= 144 and <= 199))
        {
            byte combatModel = checked((byte)placement.NativeModelId);
            NativeBattleModelDatSource source = assets.ReadNativeModelDatSource(combatModel, false, 0);
            Assert.Equal($"c0m{placement.ModelId:000}.dat", source.Name);
            Assert.Equal(1117 + placement.ModelId - 144, source.FileId);
            Assert.Equal(52, source.Section(0));
            NativeBattleGraphicsResource graphics = assets.ReadEnemyNativeGraphicsResource(placement.ModelId);
            Assert.Equal(graphics.BodyTexturePack!.Data.ToArray(), source.TexturePack(0x507120).Data.ToArray());
        }
        Assert.Equal(2, formation.Enemies.Count(enemy => enemy.ModelId is >= 144 and <= 199));

        using GameAssets game = new(directory, resources: host.Resources, modelOverrides: host);
        GameSession session = GameWorld.CreateColdProcess(game);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: game, modelOverrides: host);
        world.EnsureField();
        BattleSession battle = world.PrepareBattleEntry(33, 0, 0, BattleAtbMode.Normal).Battle;
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        for (int tick = 0; tick < 1400 && !battle.NativeEntryReady; tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleCombatant[] clones = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive && actor.ModelId == 145).ToArray();
        Assert.Equal(3, clones.Length);
        int[] rows = clones.Select(actor => presentation.Graphics.ActorModels.Get(battle.ReadPresentationModelOwner(actor.Id)).TextureResourceIndex!.Value).ToArray();
        Assert.Equal(3, rows.Distinct().Count());
        int? texture = Assert.Single(rows.Select(row => presentation.ModelTextureCache.Rows[row].EnemyTextureAllocationId).Distinct());
        Assert.NotNull(texture);
        Assert.Single(rows.Select(row => presentation.ModelCpuResources.Rows[row].Require(32)).Distinct());
    }
}
