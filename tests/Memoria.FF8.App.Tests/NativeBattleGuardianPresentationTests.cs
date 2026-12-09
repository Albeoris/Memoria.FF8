using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleGuardianPresentationTests
{
    [Fact]
    public void Installed_Quezacotl_runs_through_phase318_with_corrected_samples_and_private_continuation()
    {
        using GameAssets game = new(Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition definition = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 0, 116, out NativeBattleGraphicsDefinition graphicsResources);
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphicsResources);
        for (int callback = 0; callback < 400 && (!battle.NativeEntryReady || !battle.Combatants.Single(actor => actor.Id == "party").IsReady); callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        BattleSnapshot before = battle.CaptureForContinuation();
        Assert.NotNull(before.NativeClock);
        NativeBattleLogicalResolvedCommand[] entryCommands = before.ReadFixturePresentation().NativeGraphics!.PrimitiveFrame!.LastCommands.ToArray();
        NativeBattleLogicalResolvedCommand[] shadowModes = entryCommands.Where(command => command.Command.Opcode == 0xE1 && command.Command.Words[0] is 0xE1000620 or 0xE1000640).ToArray();
        foreach (NativeBattleLogicalResolvedCommand command in shadowModes)
        {
            Assert.Equal((ushort)0, command.Command.Flags20);
            Assert.Equal(new[] { 0, 0, 0, 0 }, command.Command.VertexPayload4.ToArray());
        }
        if (entryCommands.Any(command => command.Command.OrderingBucket == 4121 && command.Command.Opcode == 0x32))
        {
            Assert.NotEmpty(shadowModes);
        }
        NativeBattleGraphicsModel[] visibleModels = ReadOriginalModelCells(before.ReadFixturePresentation().NativeGraphics!).Where(model => (model.Flags0 & 6) == 2 && (model.Flags2 & 0x84) == 0).ToArray();
        Assert.All(visibleModels, model => Assert.NotNull(model.GeometryBounds52));
        Console.WriteLine($"Native entry: visiblemodels{visibleModels.Length}, shadowdrawmodes{shadowModes.Length}; zero modes is permitted when the actual camera culls every shadow.");
        Assert.True(battle.Combatants.Single(actor => actor.Id == "party").IsReady);
        battle.QueueAction("party", "enemy", BattleAbility.GuardianForce, 0);

        List<(ushort Phase, uint Sound, int? Sample)> cues = [];
        HashSet<ushort> restoredStreamPhases = [];
        bool restoredGroundImpacts = false;
        int[]? animationGauges = null;
        bool sawGeometry = false;
        bool sawNativeFlash = false;
        bool released = false;
        for (int callback = 0; callback < 1200; callback++)
        {
            ushort? phase = battle.StrategicAutoPlayQuezacotlPhase;
            int eventsBefore = battle.Events.Count;
            byte? rotation = battle.Presentation!.NativeGlobalSoundProcess!.Rotation;
            bool forkAtGroundImpact = phase == 240 && !restoredGroundImpacts;
            bool forkAtStream = phase is 69 or 212 or 318 && !restoredStreamPhases.Contains(phase.Value);
            BattleSession? restored = forkAtGroundImpact || forkAtStream ? battle.ForkForContinuation() : null;
            battle.Tick();
            if (battle.StrategicAutoPlayQuezacotlPhase is > 0 and <= 318)
            {
                int[] gauges = battle.Combatants.Select(actor => actor.Atb).ToArray();
                animationGauges ??= gauges;
                Assert.Equal(animationGauges, gauges);
            }

            NativeBattleLogicalResolvedCommand[] commands = battle.Presentation!.Graphics.PrimitiveFrame!.LastCommands.ToArray();
            sawGeometry |= commands.Any(command => command.Pass > 0 && command.Command.Packet.Bank == "20DFAB8");
            sawNativeFlash |= commands.Any(command => command.Command.Packet.Bank == "20DFAB8" && command.Command.Opcode == 0x2A && command.Command.OrderingBucket == 8 && command.Command.Flags20 == 1);

            NativeBattleModuleSound[] newSounds = ReadNewCues(battle, eventsBefore);
            if (restored is not null && phase != battle.StrategicAutoPlayQuezacotlPhase)
            {
                restored.Tick();
                Assert.Equal(newSounds, ReadNewCues(restored, eventsBefore));
                Assert.Equal(battle.StrategicAutoPlayQuezacotlPhase, restored.StrategicAutoPlayQuezacotlPhase);
                Assert.Equal(battle.Presentation.Graphics.Callback, restored.Presentation!.Graphics.Callback);
                if (forkAtGroundImpact)
                {
                    var impacts = ReadGroundImpacts(battle);
                    Assert.NotEmpty(impacts);
                    Assert.Equal(impacts, ReadGroundImpacts(restored));
                    restoredGroundImpacts = true;
                }
                else
                {
                    restoredStreamPhases.Add(phase!.Value);
                }
            }
            foreach (NativeBattleModuleSound cue in newSounds)
            {
                Assert.Equal(127u, cue.Volume);
                NativeGlobalSoundProcess soundProcess = battle.Presentation.NativeGlobalSoundProcess!;
                NativeGlobalSoundAllocation allocation = Assert.IsType<NativeGlobalSoundAllocation>(cue.Allocation);
                Assert.Equal(rotation, allocation.BeforeRotation);
                Assert.Equal(soundProcess.Rotation, allocation.AfterRotation);
                Assert.Equal(cue.Sound, soundProcess.OriginalEffectIds[cue.ReadCommittedVoice()]);
                if (cue.Flags == 0)
                {
                    Assert.Equal(128u, cue.RawPan);
                    NativeBattleSummonStreamState stream = battle.Presentation.Memory.SummonStream!;
                    Assert.Equal(unchecked((uint)stream.Number!.Value), cue.Sound);
                    Assert.Equal(0x2108954u, stream.SourceAddress);
                }
                else
                {
                    Assert.Equal(1u, cue.Flags);
                    Assert.Equal((byte)128, cue.Pan);
                }
                cues.Add((phase.GetValueOrDefault(), cue.Sound, cue.PlaybackSampleIndex));
            }
            if (cues.Any(cue => cue.Sound == 690120) && battle.ActiveAction is null && battle.GuardianForceCasts.Count == 0)
            {
                released = true;
                break;
            }
        }

        Assert.True(released);
        Assert.True(sawGeometry);
        Assert.True(sawNativeFlash);
        Assert.Equal([(0, 240066, 400), (65, 240069, 403), (69, 690118, null), (209, 240072, 406), (212, 690119, null), (277, 240039, null), (318, 690120, null)], cues);
        Assert.Equal(new ushort[] { 69, 212, 318 }, restoredStreamPhases.Order().ToArray());
        Assert.True(restoredGroundImpacts);
        BattleEvent damage = Assert.Single(battle.Events, entry => entry.Kind == "Damage" && entry.Ability == BattleAbility.GuardianForce);
        Assert.Equal("party", damage.ActorId);
        Assert.Equal("enemy", damage.TargetId);
        Assert.True(damage.Amount > 0);
    }

    private static NativeBattleModuleSound[] ReadNewCues(BattleSession battle, int eventsBefore)
    {
        return battle.Events.Skip(eventsBefore).Select(entry => entry.NativeModuleSound).OfType<NativeBattleModuleSound>()
            .Where(cue => cue.Sound is 240066 or 240069 or 240072 or 240039 or (>= 690118 and <= 690122)).ToArray();
    }

    private static (ushort X, ushort Y, ushort Z, ushort Age)[] ReadGroundImpacts(BattleSession battle)
    {
        NativeBattleEffectTaskPool pool = battle.Presentation!.Graphics.OriginalEffect!.Pools.Single(candidate => candidate.DescriptorAddress == NativeBattleQuezacotlGroundImpact.Descriptor);
        return pool.Slots.Where(task => (task.Flags & 1) != 0).Select(task => (task.ReadWord(12), task.ReadWord(14), task.ReadWord(16), task.ReadWord(18))).ToArray();
    }
}
