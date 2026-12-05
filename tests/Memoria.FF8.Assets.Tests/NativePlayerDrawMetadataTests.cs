using Memoria.FF8.Runtime;
using System.Text.Json;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativePlayerDrawMetadataTests
{
    private const int CallbackBudget = 3500;

    [Fact]
    public void EveryInstalledSpellSupportsDrawCastWithASeparateRecipientAcrossPrivateContinuation()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed battle resources are required.");
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        BattleActionDefinition[] spells = assets.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic).ToArray();
        Assert.Equal(56, spells.Length);
        List<string> failures = [];
        foreach (BattleActionDefinition spell in spells)
        {
            try
            {
                BattleSession battle = NativeOrdinaryCommandTests.StartInstalled(game, assets, CreateDefinition(game, assets, spell));
                battle.SetMode(BattleAtbMode.Normal);
                string target = spell.NativeAction!.AttackType is 5 or 6 ? "ko" : spell.Allies ? "ally" : "enemy-target";
                List<BattleDiagnosticEffectDispatch> dispatches = [];
                battle.DiagnosticEffectDispatched += dispatches.Add;
                int firstEvent = battle.Events.Count;
                battle.QueueAction("caster", "source", BattleAbility.Draw, spell.Id, true, drawCastTargetId: target);
                ReachDrawPacket(battle);
                Assert.True(battle.KnownMagic!.Contains(spell.Id));
                Assert.Equal(target, battle.ActiveAction!.DrawCastTargetId);
                Assert.False(battle.ActiveAction.NativeDraw!.Failed);
                BattleSession restored = battle.ForkForContinuation();
                CompleteDraw(battle, restored);
                Assert.Empty(battle.Combatants[0].MagicStocks);
                Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
                Assert.Contains(dispatches, dispatch => dispatch.ActorId == "caster" && dispatch.NativeCommand == 6 && dispatch.ActionId == spell.Id && dispatch.RequestedEffect == spell.NativeAction.MagicId && dispatch.ExecutedEffect == spell.NativeAction.MagicId);
                Assert.Contains(battle.Events.Skip(firstEvent), item => item.Kind == "NativeText");
                Assert.Single(battle.Events.Skip(firstEvent), item => item is { Kind: "ActionComplete", ActorId: "caster" });
            }
            catch (Exception error)
            {
                failures.Add($"Draw Cast{spell.Id} {spell.Name}: {error.GetType().Name}: {error.Message}");
            }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(65, false)]
    public void InstalledStockAndFailurePublishTheOriginalFactualPacketExactlyOnceAcrossRestore(int selection, bool failed)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed battle resources are required.");
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        BattleActionDefinition spell = assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == 1);
        BattleDefinition definition = CreateDefinition(game, assets, spell);
        BattleCombatantDefinition[] actors = definition.Combatants.ToArray();
        actors[0] = actors[0] with { GuardianForceCompatibility = Enumerable.Repeat((ushort)4000, 16).ToArray() };
        actors[3] = actors[3] with { DrawSpells = [], NativeDrawSlots = [new(checked((byte)selection), failed ? (byte)255 : (byte)0), new(0, 0), new(0, 0), new(0, 0)] };
        BattleSession battle = NativeOrdinaryCommandTests.StartInstalled(game, assets, definition with { Combatants = actors[..4], GuardianForces = [new(1, 1000, 100, false)] });
        battle.SetMode(BattleAtbMode.Normal);
        int[] hp = battle.Combatants.Select(actor => actor.CurrentHp).ToArray();
        int firstEvent = battle.Events.Count;
        battle.QueueAction("caster", "source", BattleAbility.Draw, selection);
        ReachDrawPacket(battle);
        long dispatchedAt = battle.Frame;
        BattleNativeDrawContext result = Assert.IsType<BattleNativeDrawContext>(battle.ActiveAction!.NativeDraw);
        Assert.Equal(failed, result.Failed);
        Assert.Equal((byte)1, battle.Presentation!.NativeActionPackets.ActionCount);
        Assert.Equal(failed ? 0 : 1, battle.Presentation!.NativeActionPackets.ContactCount);
        BattleActionHeaderReference reference = new(0);
        NativeBattleActionHeaderSlot header = battle.Presentation!.NativeActionPackets.ReadHeader(reference);
        Assert.Equal(failed ? (byte)0 : (byte)6, header.Command);
        Assert.Equal(failed ? (byte)10 : game.ReadNativeBattleCommandSequences()[10], header.Sequence);
        Assert.Equal(failed ? (ushort)9 : checked((ushort)selection), header.Action);
        Assert.Equal(failed ? (ushort)0 : (ushort)15, header.Effect);
        Assert.Equal(failed ? (byte)0 : (byte)1, header.ReadContactCount());
        Assert.Equal(0x47EBD0u, header.Data!.ProducerAddress);
        Assert.Equal((ushort)6, header.Data.Argument);
        if (!failed)
        {
            NativeBattleContactHalf contact = battle.Presentation!.NativeActionPackets.ReadContact(new BattleContactOccurrence(0)).Primary;
            Assert.Equal(battle.Presentation!.NativeActionPackets.ModelAliases.DecodeLiteral(3), contact.Recipient);
            Assert.Equal((ushort)0, contact.Amount6);
        }
        else
        {
            Assert.IsType<BattleTargetSelection.None>(battle.ActiveAction!.TargetRequest.Selection);
        }
        Assert.Equal(hp, battle.Combatants.Select(actor => actor.CurrentHp));
        Assert.Equal(Enumerable.Repeat((ushort)4000, 16), battle.Capture().Combatants[0].GuardianForceCompatibility);
        Assert.DoesNotContain(battle.Events.Skip(firstEvent), item => item.Kind == "NativeText");
        int stock = battle.Combatants[0].MagicStocks.Sum(stock => stock.Count);
        Assert.Equal(selection < 64 ? result.Added : 0, stock);
        Assert.Equal(selection >= 64, Assert.Single(battle.GuardianForces).Acquired);
        BattleSession restored = battle.ForkForContinuation();
        CompleteDraw(battle, restored, compareEveryCallback: true);
        BattleEvent message = Assert.Single(battle.Events.Skip(firstEvent), item => item.Kind == "NativeText");
        Assert.True(message.Frame > dispatchedAt);
        Assert.Single(battle.Events.Skip(firstEvent), item => item is { Kind: "ActionComplete", ActorId: "caster" });
        Assert.Equal(stock, battle.Combatants[0].MagicStocks.Sum(stock => stock.Count));
        Assert.Equal(hp, battle.Combatants.Select(actor => actor.CurrentHp));
    }

    [Fact]
    public void OriginalIfritDrawTablePreservesFourPhysicalPairsAndAllThreeLevelBands()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed battle resources are required.");
        using BattleAssets assets = new(directory);
        NativeBattleEnemyTemplate template = assets.ReadEnemyTemplate(61, 6);
        Assert.Equal(3, template.NativeDrawTables!.Length);
        foreach (int level in new[] { 1, 20, 40, 100 })
        {
            NativeBattleDrawSlot[] expected = assets.ReadEnemyDrawSlots(61, level);
            Assert.Equal(4, expected.Length);
            Assert.Equal(expected, template.NativeDrawTables[template.Levels[level].AiLevelBand]);
            Assert.Equal(assets.ReadEnemyDrawSpells(61, level), expected.Where(slot => slot.Id is > 0 and < 64).Select(slot => new BattleDrawSpell(slot.Id, slot.Resistance)));
        }
    }

    private static void ReachDrawPacket(BattleSession battle)
    {
        for (int frame = 0; frame < CallbackBudget; frame++)
        {
            battle.Tick();
            if (battle.ActiveAction?.NativeDraw is not null && battle.Presentation!.NativeActionPackets.ActionCount != 0)
            {
                return;
            }
        }
        Assert.Fail("The installed Draw command did not publish its action packet.");
    }

    private static void CompleteDraw(BattleSession battle, BattleSession restored, bool compareEveryCallback = false)
    {
        for (int frame = 0; frame < CallbackBudget && (battle.ActiveAction is not null || battle.Combatants[0].IsBusy); frame++)
        {
            Advance(battle);
            Advance(restored);
            if (compareEveryCallback)
            {
                Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
            }
        }
        Assert.False(battle.Combatants[0].IsBusy);
        Assert.False(restored.Combatants[0].IsBusy);
        Assert.Null(battle.ActiveAction);
        Assert.Null(restored.ActiveAction);

        static void Advance(BattleSession owner)
        {
            if (owner.CanQueueNativeScanInput)
            {
                owner.QueueNativeScanInput(BattleScanButton.Confirm);
            }
            owner.Tick();
        }
    }

    private static BattleDefinition CreateDefinition(GameAssets game, BattleAssets assets, BattleActionDefinition spell)
    {
        int enemyModel = assets.LoadEncounter(7).Enemies.First(enemy => enemy.Enabled).ModelId;
        return new()
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeFieldBattleRules = 0,
            NativeRetainedMemory = game.ReadColdProcessNativeBattleMemory(),
            Name = "Installed Draw Cast component",
            NativeActions = assets.NativeActions.ToArray(), ActionDefinitions = assets.ActionDefinitions.ToArray(),
            NativeKnownMagic = game.ReadNewGameKnownMagic(), NativeScannedModels = game.ReadNewGameScannedModels(), NativeScanAlwaysShow = false,
            NativeSavedBattleFlags = 0, NativeSavedBattleFlagsKnownMask = 255, NativeStatusRules = assets.ReadNativeStatusRules(0), NativeMessageSpeed = 0,
            NativeGlobalMessages = assets.ReadNativeGlobalBattleMessages(), NativeCommandNames = assets.ReadNativeCommandNames(),
            Combatants =
            [
                new() { Id = "caster", Name = "Caster", IsPlayer = true, Level = 100, Magic = 255, MaximumHp = 10000, CurrentHp = 10000, Speed = 1, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Draw], NativeDeathCount = 0, NativeStatusResistances = new byte[40] },
                new() { Id = "ally", Name = "Ally", ModelId = 1, IsPlayer = true, MaximumHp = 10000, CurrentHp = 1000, Speed = 1, NativeDeathCount = 0, NativeStatusResistances = new byte[40] },
                new() { Id = "ko", Name = "KO", ModelId = 2, IsPlayer = true, MaximumHp = 1000, CurrentHp = 0, Speed = 1, NativeStatus0 = 1, NativeDeathCount = 0, NativeStatusResistances = new byte[40] },
                new() { Id = "source", Name = "Source", ModelId = enemyModel, MaximumHp = 1000000, CurrentHp = 1000000, Speed = 1, DrawSpells = [new(spell.Id, 0)], NativeStatusResistances = new byte[40] },
                new() { Id = "enemy-target", Name = "Target", ModelId = enemyModel, MaximumHp = 1000000, CurrentHp = 1000000, Speed = 1, NativeStatusResistances = new byte[40] }
            ]
        };
    }
}
