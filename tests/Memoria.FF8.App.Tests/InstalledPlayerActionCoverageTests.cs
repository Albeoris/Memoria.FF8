using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledPlayerActionCoverageTests(ITestOutputHelper output)
{
    [Fact]
    public void StockMagicOneThroughFiftyCompletesThroughTheInstalledHud()
    {
        using PreparedBattle fixture = new();
        List<string> failures = [];
        for (int id = 1; id <= 50; id++)
        {
            int row = id <= 25 ? 0 : 1;
            Check($"Magic {id:D2}", failures, () =>
            {
                string actorId = $"party-{row}";
                BattleSession battle = fixture.CreateReady(actorId);
                BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == actorId);
                BattleActionDefinition action = Assert.IsType<BattleActionDefinition>(battle.GetActionDefinition(BattleAbility.Magic, id));
                Assert.True(action.Available);
                Assert.True(battle.SupportsExpandedAction(action));
                Assert.Equal(2, Stock(caster, id));
                BattleHudController hud = Hud(battle, actorId, BattleAbility.Magic);
                Pick(hud, id);
                Resolve(battle, caster, hud, action.Name);
                Assert.Equal(1, Stock(caster, id));
            });
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void AllJunctionableGuardianForcesCompleteThroughTheInstalledHud()
    {
        using PreparedBattle fixture = new();
        List<string> failures = [];
        for (int id = 0; id < 16; id++)
        {
            Check($"Guardian Force {id:D2}", failures, () =>
            {
                BattleSession battle = fixture.CreateReady("party-0");
                BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party-0");
                BattleActionDefinition action = Assert.IsType<BattleActionDefinition>(battle.GetActionDefinition(BattleAbility.GuardianForce, id));
                Assert.True(battle.CanSelectExpandedGuardianForce(caster.Id, id));
                BattleHudController hud = Hud(battle, caster.Id, BattleAbility.GuardianForce);
                Pick(hud, id);
                Resolve(battle, caster, hud, action.Name);
                Assert.Contains(battle.Events, item => item.Kind == "GuardianForceReady" && item.ActorId == caster.Id);
                Assert.Empty(battle.GuardianForceCasts);
            });
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EachInstalledPartyModelCompletesItsOrdinaryAttackThroughTheHud()
    {
        using PreparedBattle fixture = new(includeAllPartyModels: true);
        Assert.Equal(Enumerable.Range(0, 11), fixture.Battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => actor.ModelId));
        List<string> failures = [];
        for (int row = 0; row < 11; row++)
        {
            string actorId = $"party-{row}";
            Check(actorId, failures, () =>
            {
                BattleSession battle = fixture.CreateReady(actorId);
                BattleCombatant actor = battle.Combatants.Single(entry => entry.Id == actorId);
                Assert.NotNull(battle.GetCombatantDefinition(actorId).NativeAttack);
                BattleHudController hud = Hud(battle, actorId, BattleAbility.Attack);
                Resolve(battle, actor, hud, "Attack");
                Assert.Single(battle.Events, entry => entry is { Kind: "EffectContact", Ability: BattleAbility.Attack, TargetId: not null } && entry.ActorId == actorId);
            });
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawStockAndDrawCastUseTheInstalledDonorAndHud(bool cast)
    {
        using PreparedBattle fixture = new();
        BattleSession battle = fixture.CreateReady("party-0");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party-0");
        BattleHudController hud = Hud(battle, caster.Id, BattleAbility.Draw);
        Assert.True(hud.ShowingDrawList);
        hud.ChangeDrawPage(cast);
        Assert.Equal(cast, hud.DrawCast);
        const int fire = 1;
        int before = Stock(caster, fire);
        Pick(hud, fire);
        Assert.Equal([cast ? (ushort)2 : (ushort)15], Resolve(battle, caster, hud, cast ? "Draw Cast Fire" : "Draw Stock Fire"));
        BattleEvent draw = Assert.Single(battle.Events, entry => entry.Kind == "Draw" && entry.ActorId == caster.Id);
        BattleCombatant donor = Assert.IsType<BattleCombatant>(battle.Combatants.SingleOrDefault(actor => actor.Id == draw.TargetId));
        Assert.Contains(donor.NativeDrawSlots, slot => slot.Id == fire);
        Assert.Equal(cast ? before : before + draw.Amount, Stock(caster, fire));
        if (!cast)
        {
            Assert.True(draw.Amount > 0);
        }
    }

    private void Check(string identity, List<string> failures, Action check)
    {
        try
        {
            check();
        }
        catch (Exception error)
        {
            output.WriteLine($"{identity}: {error.Message}");
            failures.Add($"{identity}: {error}");
        }
    }

    private static int Stock(BattleCombatant caster, int id) => caster.MagicStocks.FirstOrDefault(stock => stock.Id == id)?.Count ?? 0;

    private static BattleHudController Hud(BattleSession battle, string actor, BattleAbility ability)
    {
        BattleHudController hud = new(battle, (attacker, target) => GameWorld.ExecuteBattleCommand(battle, new(BattleInputKind.Attack, ActorId: attacker, TargetId: target, Mode: battle.Mode) { ForcePhysical = true }), () => Assert.Fail("Unexpected debug selection."), () => battle.AdvanceTurn(), execute: input => GameWorld.ExecuteBattleCommand(battle, input));
        hud.SelectParty(actor);
        Assert.Equal(actor, hud.SelectedActor?.Id);
        int command = hud.Commands.ToList().IndexOf(ability);
        Assert.InRange(command, 0, hud.Commands.Count - 1);
        hud.Choose(command);
        return hud;
    }

    private static void Pick(BattleHudController hud, int id)
    {
        int choice = hud.ActionChoices.ToList().FindIndex(action => action.Id == id);
        Assert.InRange(choice, 0, hud.ActionChoices.Count - 1);
        hud.Choose(choice);
    }

    private ushort[] Resolve(BattleSession battle, BattleCombatant actor, BattleHudController hud, string name)
    {
        int before = battle.Events.Count;
        long firstFrame = battle.Frame;
        if (hud.SelectingTarget)
        {
            BattleCombatant target = Assert.IsType<BattleCombatant>(hud.Targets.LastOrDefault());
            hud.SelectTarget(target.Id, false);
            hud.Navigate(MenuInput.Confirm);
        }
        Assert.True(actor.IsBusy, $"{name} did not queue a command.");
        HashSet<ushort> descriptors = [];
        int callback = 0;
        for (; callback < 4096 && (actor.IsBusy || battle.Presentation!.HasActiveAction); callback++)
        {
            if (battle.CanQueueNativeScanInput)
            {
                battle.QueueNativeScanInput(BattleScanButton.Confirm);
            }
            battle.Tick();
            if (battle.Presentation!.Graphics.OriginalEffect is { ReturnedDescriptor: > 0 } effect)
            {
                descriptors.Add(effect.RequestedEffect);
            }
        }
        Assert.False(actor.IsBusy, $"{name} still owned its invocation after {callback} callbacks.");
        Assert.False(battle.Presentation!.HasActiveAction, $"{name} retained its active presentation.");
        BattleEvent[] events = battle.Events.Skip(before).Where(item => item.ActorId == actor.Id).ToArray();
        Assert.Single(events, item => item.Kind == "ActionComplete");
        ushort[] requestedEffects = descriptors.Order().ToArray();
        output.WriteLine($"{actor.Id} {name} entered at {firstFrame}, completed in {callback} callbacks; native descriptors [{string.Join(", ", requestedEffects)}]; contacts {events.Count(item => item.Kind == "EffectContact")}.");
        return requestedEffects;
    }

    private sealed class PreparedBattle : IDisposable
    {
        private readonly GameWorld world;
        internal BattleSession Battle { get; }

        internal PreparedBattle(bool includeAllPartyModels = false)
        {
            string directory = TestResources.GameDirectory;
            GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory);
            world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, ExpandedBattleInstalledEntry.Formation, requireMaximumParty: false, nativeSeed: ExpandedBattleInstalledEntry.Seed, prepareVitals: vitals => Prepare(vitals, reviveTarget: !includeAllPartyModels), allies: includeAllPartyModels ? 11 : 3, additionalEnemies: 0);
            Battle = Assert.IsType<BattleSession>(world.Battle);
            Battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
            Battle.SetMode(BattleAtbMode.Normal);
            ExpandedBattleInstalledEntry.WaitForEntry(world, Battle);
        }

        internal BattleSession CreateReady(string actorId)
        {
            BattleSession fork = Battle.ForkForContinuation();
            fork.Combatants.Single(actor => actor.Id == actorId).Atb = BattleSession.AtbMaximum;
            for (int callback = 0; callback < 1200 && !fork.CanChoosePlayerCommand(actorId); callback++)
            {
                fork.Tick();
            }
            Assert.True(fork.CanChoosePlayerCommand(actorId));
            return fork;
        }

        private static NativeCharacterVitals Prepare(NativeCharacterVitals vitals, bool reviveTarget)
        {
            for (int id = 0; id < 16; id++)
            {
                vitals = vitals.AcquireGuardianForce(id);
                if (!vitals.Records[0].Junction.GuardianForceAssignments.Contains(id))
                {
                    vitals = vitals.ToggleGuardianForceJunction(0, id);
                }
            }
            NativeCharacterVital[] records = vitals.Records.ToArray();
            uint Command(byte id)
            {
                int index = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf(id);
                Assert.True(index >= 0);
                return (uint)(20 + index);
            }
            for (int row = 0; row < 2; row++)
            {
                NativeCharacterVital caster = records[row];
                int first = row * 25 + 1;
                NativeMagicStock[] magic = Enumerable.Range(0, caster.MagicInventory.Length).Select(index => index < 25 ? new NativeMagicStock((byte)(first + index), 2) : new NativeMagicStock(0, 0)).ToArray();
                uint commands = row == 0 ? Command(2) | (Command(3) << 8) | (Command(6) << 16) : Command(2);
                records[row] = caster with { Junction = caster.Junction with { Commands = commands }, MagicInventory = magic, GuardianForceCompatibility = Enumerable.Repeat((ushort)1000, 16).ToArray() };
            }
            if (reviveTarget)
            {
                records[2] = records[2] with { HitPoints = new(0, 0), Status = 1 };
            }
            return vitals with { Records = records };
        }

        public void Dispose() => world.Dispose();
    }
}
