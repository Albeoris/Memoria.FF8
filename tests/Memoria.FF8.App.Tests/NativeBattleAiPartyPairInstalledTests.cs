using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class NativeBattleAiPartyPairInstalledTests
{
    private const int EnemyModel = 92;

    [Fact]
    public void InstalledPartyPairRunsTheOriginalEncounterTurnsAndContinuesFromTheirSnapshots()
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_NATIVE_AI_PARTY_PAIR_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure the installed compatibility profile for the enemy party-pair AI.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: new(mods, [], mods, mods), compatibilityCatalogDirectory: Path.Combine(profile!, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        GameSession session = host.CreateColdSession();
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host, readSceneMods: () => host.SceneMods, readGameplayPolicy: () => host.GameplayPolicy, applyEncounterMods: host.ApplyEncounterMods);
        Assert.True(world.EnsureField());
        BattleAssets battleAssets = world.BattleResources;
        int[] formations = Enumerable.Range(0, battleAssets.FormationCount).Where(formation => battleAssets.LoadEncounter(formation).Enemies.Any(enemy => enemy.ModelId == EnemyModel)).ToArray();
        Assert.Equal(new[] { 9, 10, 13, 26, 27, 28 }, formations);
        Dictionary<int, ushort> authoredFlags = ReadChaseBattleFlags(assets, formations);
        Assert.Equal(formations, authoredFlags.Keys.Order());
        Assert.Equal((ushort)0x16, authoredFlags[26]);

        NativeCharacterVitals vitals = (session.State.CharacterVitals! with { CombatParty = [0, 4, 1] }).Rest();
        session.SetCharacterVitals(vitals);

        foreach (int formation in formations)
        {
            BattleSession battle = world.PrepareBattleEntry(formation, authoredFlags[formation], 0, BattleAtbMode.Normal).Battle;
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.ModelId == EnemyModel);
            NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(caster.NativeAi);
            foreach (int offset in new[] { 32, 81, 715, 734 })
            {
                Assert.Equal(new byte[] { 4, 229, 12, 3 }, ai.Scripts[1].AsSpan(offset, 4).ToArray());
            }
            for (int band = 0; band < 3; band++)
            {
                NativeBattleAiAbility ability = ai.Abilities[16 * band + 3];
                Assert.Equal(((byte)8, (byte)15, (ushort)14), (ability.Command, ability.Sequence, ability.Id));
            }

            TickUntil(battle, () => battle.NativeEntryReady && IsIdle(battle), "ready with initialization retired");
            BattleCombatant[] party = battle.Combatants.Where(actor => actor.IsPlayer).OrderBy(actor => actor.NativeActorIndex).ToArray();
            Assert.Equal(new int?[] { 0, 1, 2 }, party.Select(actor => actor.NativeActorIndex));
            Assert.Equal(new int?[] { 0, 4, 1 }, party.Select(actor => actor.MagicRecordId));
            Assert.All(party, actor => Assert.True(actor.IsAlive));
            Assert.Equal(0, caster.AiTurnCount);
            caster.NativeAtb = caster.NativeAtb! with { Current = caster.NativeAtb!.Maximum };

            BattleSession restored = battle.ForkForContinuation();
            List<PairAction> dispatched = RunTurn(battle, caster.Id);
            List<PairAction> recovered = RunTurn(restored, caster.Id);
            Assert.Equal(battle.NativeHostCallbacks, restored.NativeHostCallbacks);
            Assert.Equal(battle.Events, restored.Events);
            Assert.Equal(dispatched, recovered);
            Assert.Equal(battle.PersistentAiVariables, restored.PersistentAiVariables);
            Assert.Equal(battle.Combatants.Select(ReadActor), restored.Combatants.Select(ReadActor));
            BattleSnapshot state = battle.Capture();
            BattleSnapshot recoveredState = restored.Capture();
            Assert.Equal(state.NativeCrtRandom, recoveredState.NativeCrtRandom);
            Assert.Equal(state.Random?.Lane, recoveredState.Random?.Lane);
            Assert.Equal(state.Random?.Indexes.ToArray(), recoveredState.Random?.Indexes.ToArray());

            if (formation is 13 or 26)
            {
                PairAction selected = Assert.Single(dispatched);
                Assert.Equal((byte)15, selected.Sequence);
                Assert.Equal((ushort)0x0005, selected.TargetMask);
                Assert.Equal(string.Join(",", party[0].Id, party[2].Id), selected.Recipients);
            }
        }
    }

    private static Dictionary<int, ushort> ReadChaseBattleFlags(GameAssets assets, int[] formations)
    {
        Dictionary<int, ushort> flags = [];
        foreach (int field in new[] { 308, 321, 322, 324, 327, 328, 332, 333, 342 })
        {
            IReadOnlyList<JsmOperation> operations = JsmProgram.Read(assets.ReadFieldProgram(field)).Operations;
            for (int index = 2; index < operations.Count; index++)
            {
                JsmOperation formation = operations[index - 2];
                JsmOperation operand = operations[index - 1];
                if (operations[index].Opcode == Jsm.Opcode.BATTLE && formation.Opcode == Jsm.Opcode.PSHN_L && formations.Contains(formation.Parameter) && operand.Opcode == Jsm.Opcode.PSHN_L)
                {
                    flags.TryAdd(formation.Parameter, unchecked((ushort)operand.Parameter));
                }
            }
        }
        return flags;
    }

    private sealed record PairAction(byte Sequence, ushort? TargetMask, string Recipients);

    private static List<PairAction> RunTurn(BattleSession battle, string casterId)
    {
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.Id == casterId);
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleEnemyActorModel source = new(new(caster.Id));
        List<PairAction> dispatched = [];
        BattleActionHeaderReference? previous = null;
        TickUntil(battle, () => caster.AiTurnCount > 0 && IsIdle(battle), "first enemy turn retirement", ObserveAction);
        Assert.Equal(1, caster.AiTurnCount);
        return dispatched;

        void ObserveAction()
        {
            if (presentation.Graphics.ActionGraphics is not { } graphics || graphics.Header == previous)
            {
                return;
            }
            previous = graphics.Header;
            NativeBattleActionPacketsState packets = presentation.NativeActionPackets;
            NativeBattleActionHeaderSlot header = packets.ReadHeader(graphics.Header);
            if (header.Command == 8 && header.Action == 14 && header.Source == source)
            {
                ushort? mask = packets.ModelAliases.EncodeTargetMask(graphics.ResolveTargets(presentation.Graphics));
                string recipients = string.Join(",", packets.ReadHeaderContacts(graphics.Header).Select(packet => Assert.IsType<BattlePartyActorModel>(packet.Primary.Recipient).Actor.ActorId));
                dispatched.Add(new(header.Sequence, mask, recipients));
            }
        }
    }

    private static (string Id, int HitPoints, int Atb, byte TurnCount) ReadActor(BattleCombatant actor)
    {
        return (actor.Id, actor.CurrentHp, actor.Atb, actor.AiTurnCount);
    }

    private static bool IsIdle(BattleSession battle)
    {
        return battle.ActiveAction is null && battle.QueuedActions.Count == 0;
    }

    private static void TickUntil(BattleSession battle, Func<bool> complete, string boundary, Action? observe = null)
    {
        for (int tick = 0; tick < 1600 && !complete(); tick++)
        {
            battle.Tick();
            observe?.Invoke();
        }
        Assert.True(complete(), $"Formation {battle.EncounterId} did not reach {boundary} at frame {battle.Frame}, callback {battle.NativeHostCallbacks} ({battle.Outcome}). Active action {battle.ActiveAction}; queued actions {battle.QueuedActions.Count}; recent events {string.Join(", ", battle.Events.TakeLast(5))}.");
    }
}
