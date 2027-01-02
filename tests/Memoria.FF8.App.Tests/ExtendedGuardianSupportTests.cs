using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ExtendedGuardianSupportTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RemovedGuardianIsAbsentFromIguionDrawSlots(bool removed)
    {
        const int carbuncle = 6;
        string directory = TestResources.GameDirectory;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory);
        GuardianDefinition entry = new() { Id = "tests/carbuncle", NativeId = carbuncle, Removed = true };
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, 147, prepareVitals: vitals => removed ? vitals.WithGuardianRoster([entry]) : vitals);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
        BattleSession resumed = battle.ForkForContinuation();
        resumed.Tick();
        BattleCombatant[] iguions = resumed.Combatants.Where(actor => !actor.IsPlayer && actor.ModelId == 93 && actor.IsActive).ToArray();
        Assert.NotEmpty(iguions);
        Assert.All(iguions, actor => Assert.Equal(!removed, actor.NativeDrawSlots.Any(slot => slot.Id == 64 + carbuncle)));
    }

    [Theory]
    [InlineData(GuardianAutoSummon.Phoenix, true, true)]
    [InlineData(GuardianAutoSummon.Phoenix, false, true)]
    [InlineData(GuardianAutoSummon.Phoenix, true, false)]
    [InlineData(GuardianAutoSummon.Angelo, true, false)]
    public void PartyPassiveGatesRecoveryAndPeriodicSupport(GuardianAutoSummon kind, bool acquired, bool guaranteed)
    {
        bool phoenix = kind == GuardianAutoSummon.Phoenix;
        GuardianDefinition entry = new()
        {
            Id = "tests/party",
            Name = "Support",
            AutoSummon = kind,
            Unlock = phoenix ? GuardianUnlock.Phoenix : GuardianUnlock.Angelo,
            Character = phoenix ? null : 4,
            Effects = [new(phoenix ? GuardianEffectKind.Phoenix : GuardianEffectKind.Angelo)]
        };
        string directory = TestResources.GameDirectory;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory);
        using GameAssets game = new(directory);
        NativeSavedBattleFlags flags = field.SavedBattleFlags ?? game.ReadNewGameSavedBattleFlags();
        field = field with
        {
            SavedBattleFlags = flags with { Value = (byte)((flags.Value & ~0x1E) | (phoenix && acquired ? 4 : 0)) },
            LimitProgress = field.LimitProgress! with { AngeloFlags = 8 },
            GameplayPreferences = field.GameplayPreferences with { BattleAssist = guaranteed ? BattleAssistMode.ImmortalPhoenix : BattleAssistMode.Off }
        };
        BattleNativePlayerReaction reaction = phoenix ? BattleNativePlayerReaction.AutomaticGuardian : BattleNativePlayerReaction.AngeloPeriodic;
        bool[] cases = acquired ? [true, false] : [true];
        foreach (bool enabled in cases)
        {
            using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, 71, prepareVitals: vitals =>
            {
                vitals = vitals.WithGuardianRoster([entry]).ReconcileGuardianUnlocks(field);
                Assert.Equal(acquired, vitals.AllowsAutomaticSummon(kind));
                return enabled ? vitals : vitals.SetGuardianForcePassiveAbilityEnabled(16, entry.PassiveAbility, false);
            });
            ExpandedBattleInstalledEntry.WaitForEntry(world, world.Battle!);
            // Exercise the first support callback after entry with a known successful roll (6).
            BattleSnapshot entered = world.Battle!.CaptureForContinuation();
            BattleSnapshot ready = entered with { Random = NativeBattleRandomState.Initialize(7), NativeSupport = entered.NativeSupport! with { Cooldown = 0 } };
            BattleSession battle = BattleSession.Restore(ready);
            battle.AttachRestoredPresentation(ready.PresentationContinuation!.Resources, ready);
            if (phoenix)
            {
                foreach (BattleCombatant member in battle.Combatants.Where(actor => actor.IsPlayer))
                {
                    member.Atb = 0;
                    member.CurrentHp = 0;
                    member.NativeStatus0 |= 1;
                }
            }
            battle.SetMode(BattleAtbMode.Normal);
            bool summoned = false;
            for (int tick = 0; tick < 12 && battle.Outcome == BattleOutcome.Active; tick++)
            {
                battle.Tick();
                if (battle.QueuedActions.Any(command => command.NativePlayerReaction == reaction) || battle.ActiveAction?.NativePlayerReaction == reaction)
                {
                    summoned = true;
                    break;
                }
            }
            Assert.Equal(enabled, summoned);
        }
    }

    [Theory]
    [InlineData(GuardianAutoSummon.Odin)]
    [InlineData(GuardianAutoSummon.Gilgamesh)]
    public void AutomaticZantetsukenUsesInstalledInstantDeathAndHonorsPassive(GuardianAutoSummon kind)
    {
        const int id = 16;
        bool odin = kind == GuardianAutoSummon.Odin;
        int action = odin ? 0 : 10;
        GuardianDefinition entry = new()
        {
            Id = "tests/automatic",
            Name = "Auto",
            AutoSummon = kind,
            Unlock = odin ? GuardianUnlock.Odin : GuardianUnlock.Gilgamesh,
            Effects = [new(odin ? GuardianEffectKind.Odin : GuardianEffectKind.Gilgamesh, action)],
            DamagePower = 90
        };
        string directory = TestResources.GameDirectory;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory);
        using GameAssets game = new(directory);
        NativeSavedBattleFlags flags = field.SavedBattleFlags ?? game.ReadNewGameSavedBattleFlags();
        field = field with
        {
            SavedBattleFlags = flags with { Value = (byte)((flags.Value & ~0x0A) | (odin ? 2 : 8)) },
            GameplayPreferences = field.GameplayPreferences with { Tuning = field.GameplayPreferences.Tuning with { MaximumDamage = 8 } }
        };
        byte[] seeds = odin ? [14, 31, 3, 15] : [129, 144, 55];
        foreach (byte seed in seeds)
        {
            using GameWorld world = Start(seed, true);
            BattleSession battle = world.Battle!;
            BattleAttackCommand? queued = battle.QueuedActions.FirstOrDefault(command => command.NativePlayerReaction == BattleNativePlayerReaction.AutomaticGuardian);
            if (queued?.NativeAction?.ActionId != action)
            {
                continue;
            }
            BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable).ToArray();
            Assert.True(enemies.Length >= 2);
            Assert.All(enemies, enemy => Assert.True(enemy.CurrentHp > 8));
            BattlePresentationProcess process = battle.Presentation!;
            NativeBattleContactHalf[] contacts = [];
            NativeBattleActionPresentationData? presentation = null;
            int start = battle.Events.Count;
            for (int tick = 0; tick < 3000 && !battle.Events.Skip(start).Any(entry => entry.ActorId == queued.ActorId && entry.Kind == "ActionComplete"); tick++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
                if (presentation is null)
                {
                    foreach (var header in process.ActionPackets.PublishedHeaders())
                    {
                        if (header.Slot.Command == 245 && header.Slot.Action == action)
                        {
                            presentation = header.Slot.PresentationData;
                            contacts = process.ActionPackets.ReadHeaderContacts(header.Reference).Select(packet => packet.Primary).ToArray();
                        }
                    }
                }
            }
            Assert.Single(battle.Events.Skip(start), entry => entry.ActorId == queued.ActorId && entry.Kind == "ActionComplete");
            Assert.False(presentation?.SplitOnDefeat);
            Assert.Equal(enemies.Length, contacts.Length);
            Assert.All(enemies, enemy => Assert.False(enemy.IsAlive));
            Assert.All(contacts, contact =>
            {
                Assert.True(presentation!.ShouldSplit(contact));
                Assert.False(contact.SplitOnImpact);
                Assert.Equal(0, contact.PresentedAmount);
            });
            using GameWorld disabled = Start(seed, false);
            Assert.DoesNotContain(disabled.Battle!.QueuedActions, command => command.NativePlayerReaction == BattleNativePlayerReaction.AutomaticGuardian);
            if (odin)
            {
                using GameWorld resisted = Start(seed, true, resistant: true);
                Assert.DoesNotContain(resisted.Battle!.QueuedActions, command => command.NativePlayerReaction == BattleNativePlayerReaction.AutomaticGuardian);
            }
            return;
        }
        Assert.Fail("No entry seed selected Zantetsuken.");

        GameWorld Start(byte seed, bool enabled, bool resistant = false)
        {
            GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, 71, nativeSeed: seed, prepareVitals: vitals =>
            {
                vitals = vitals.WithGuardianRoster([entry]).ReconcileGuardianUnlocks(field);
                Assert.True(vitals.AllowsAutomaticSummon(kind));
                return enabled ? vitals : vitals.SetGuardianForcePassiveAbilityEnabled(id, entry.PassiveAbility, false);
            });
            if (resistant)
            {
                BattleSession battle = world.Battle!;
                BattleCombatant immune = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
                Assert.NotNull(battle.FindOdinEffectForPreparation());
                immune.MutableNativeStatusResistances[24] = 200;
                Assert.Null(battle.FindOdinEffectForPreparation());
            }
            ExpandedBattleInstalledEntry.WaitForEntry(world, world.Battle!);
            return world;
        }
    }
}
