using System.Buffers.Binary;
using System.Reflection;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverWorldReturnTests
{
    [Fact]
    public void World_victory_applies_field_initializer_to_the_post_battle_guest_and_can_retry()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(ff7 is not null && ff8 is not null, "Select both original installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using GameAssets game = new(ff8!);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        Ff7SessionSave field = initial.Capture();
        byte[] persistent = field.Vm.PersistentVariables.ToArray();
        persistent[0] = 152;
        using Ff7WorldRuntime world = new(installation, persistent, 1, persistent.AsSpan(265, 3).ToArray());
        world.Advance();
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, GameplaySaveSessionLoaderTests.Document(game, world: false));
        CombinedSessionSave saved = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = field with { Vm = field.Vm with { PersistentVariables = persistent }, World = world.Process },
            Ff8Payload = payload.ToArray(),
            Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec,
            Mappings = CharacterMappingAssociations.Assign([], 0, 0)
        };
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8!);
        scene.ConfigureCharacterIdentity(ff8!);
        scene.Continue(saved);
        Ff7Session session = scene.Session!;
        session.SetFullCombatEnabled(true);
        int formation = BinaryPrimitives.ReadUInt16LittleEndian(world.Resources.ReadRequired("enc_w.bin").AsSpan(2)) & 1023;
        Ff7WorldRuntime outgoing = session.World!;
        const int returnToField = 1 << 30;
        outgoing.Execute(new(outgoing.Process.Vm.NextRequestId, -1, -1, 0, new(WorldOperation.Battle, [formation | returnToField])));
        session.AdvanceTick(false);
        const BindingFlags privateMember = BindingFlags.Instance | BindingFlags.NonPublic;
        Action<Ff7BattleSession> admit = typeof(Ff7Scene).GetMethod("EnsureMixedBattle", privateMember)!.CreateDelegate<Action<Ff7BattleSession>>(scene);
        admit(session.Battle!);
        CombinedSessionSave entered = scene.Capture();
        Ff7BattleSnapshot battle = entered.Ff7!.Battle!;
        Ff7BattleGuestVitalsBinding guest = Assert.Single(battle.GetGuestSlotStates()).Binding;
        ushort injury = checked((ushort)(guest.InitialHp - 10));
        Ff7BattleActorState[] actors = battle.Actors.Select(actor => actor.Actor.Slot == guest.HostSlot
            ? actor with { Actor = actor.Actor with { HitPoints = injury } }
            : actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | 1 } } : actor).ToArray();
        scene.Continue(entered with { Ff7 = entered.Ff7 with { Battle = battle with { Actors = actors, Outcome = Ff7BattleOutcome.Victory, TerminalFrames = 30 } } });
        session = scene.Session!;
        admit(session.Battle!);
        Assert.NotNull(session.BeginGuestFieldEntry);
        bool reject = true;
        Action<ushort> initialize = _ =>
        {
            Assert.Equal(injury, session.GuestFieldVitals!.Read().Hp);
            session.Host.ExternalCommand!(new FieldHitPointCommand(0, 7, Subtract: true));
            Assert.Equal(injury - 7, session.GuestFieldVitals.Read().Hp);
            if (reject)
            {
                throw new IOException("Reject the destination after the guest edit.");
            }
        };
        typeof(Ff7Session).GetProperty("ValidateWorldFieldDestination", privateMember)!.SetValue(session, initialize);
        Func<Ff7BattleSession, bool> settle = typeof(Ff7Scene).GetMethod("TrySettleMixedBattle", privateMember)!.CreateDelegate<Func<Ff7BattleSession, bool>>(scene);
        Ff7BattleSession terminal = session.Battle!;
        for (int tick = 0; tick < 600 && !terminal.ResultReady; tick++)
        {
            session.AdvanceTick(false);
        }
        Assert.True(terminal.ResultReady);
        Assert.Throws<IOException>(() => settle(terminal));
        Assert.Same(terminal, session.Battle);
        Assert.Equal(entered.Ff8Payload, scene.Capture().Ff8Payload);
        reject = false;
        Assert.True(settle(terminal));
        CombinedSessionSave result = scene.Capture();
        Assert.Equal("yougan2", result.Ff7!.FieldName);
        Assert.Equal(injury, Assert.Single(result.GuestBattleSettlements!).SettledHp);
        Assert.Equal(injury - 7, CrossoverSaveAdapter.ReadFf8(result).Characters.Records[guest.OriginRow].HitPoints.Minimum);
        Assert.Single(result.Ff7.Progress.CompletedBattles);
    }
}
