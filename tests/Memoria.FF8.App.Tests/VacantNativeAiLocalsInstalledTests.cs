using System.Security.Cryptography;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class VacantNativeAiLocalsInstalledTests
{
    [Fact]
    public void Installed759LocalSelectorReadsVacantRowAndRestoresBeforeTheTurn()
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_ENEMY_PHYSICAL_ITEM_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure an authenticated installed enemy AI profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: new(mods, [], mods, mods), compatibilityCatalogDirectory: Path.Combine(profile!, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        BattleSession battle = world.PrepareBattleEntry(759, 0x33, 0, BattleAtbMode.Normal).Battle;
        for (int tick = 0; tick < 1600 && (!battle.NativeEntryReady || battle.ActiveAction is not null || battle.QueuedActions.Count != 0); tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.ModelId == 146);
        byte[] source = caster.NativeAi!.Scripts[1];
        Assert.Equal("891378f7eb1cb886ba816c91ce2828f448ef9d91cc281413b26d79633f5d8a57", Convert.ToHexStringLower(SHA256.HashData(source)));
        Assert.Equal(new byte[] { 2, 224, 222, 0, 253, 0, 6, 0 }, source.AsSpan(105, 8).ToArray());
        Assert.DoesNotContain(battle.Combatants, actor => actor.NativeActorIndex == 6);
        Assert.Equal(0u, battle.Capture().NativeAiLocals!.Rows[6][4]);
        Assert.Equal(255u, caster.AiVariables[4]);

        caster.NativeAtb = caster.NativeAtb! with { Current = caster.NativeAtb!.Maximum };
        BattleSession fork = battle.ForkForContinuation();
        int turns = caster.AiTurnCount;
        int maximumTicks = 400;
        AdvanceThroughTurn(battle);
        AdvanceThroughTurn(fork);
        BattleCombatant restored = Assert.Single(fork.Combatants, actor => actor.Id == caster.Id);
        Assert.Equal(7u, caster.AiVariables[2]);
        Assert.Equal(0u, caster.AiVariables[1]);
        Assert.Equal(caster.AiVariables, restored.AiVariables);
        NativeBattleRandomState actualRandom = battle.Capture().Random!;
        NativeBattleRandomState restoredRandom = fork.Capture().Random!;
        Assert.Equal(actualRandom.Lane, restoredRandom.Lane);
        Assert.Equal(actualRandom.Indexes.ToArray(), restoredRandom.Indexes.ToArray());
        Assert.Equal(battle.Events, fork.Events);

        void AdvanceThroughTurn(BattleSession selected)
        {
            BattleCombatant current = Assert.Single(selected.Combatants, actor => actor.Id == caster.Id);
            for (int tick = 0; tick < maximumTicks && current.AiTurnCount == turns; tick++)
            {
                selected.Tick();
            }
            Assert.Equal(turns + 1, current.AiTurnCount);
        }
    }
}
