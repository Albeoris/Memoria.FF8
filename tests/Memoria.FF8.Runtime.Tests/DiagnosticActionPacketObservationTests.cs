using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class DiagnosticActionPacketObservationTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static string RandomOwners(BattleSession battle) => JsonSerializer.Serialize(new[] { "random", "nativeCrtRandom", "nativeGlobalRandom", "nativeBattleUiRandom" }.ToDictionary(name => name, name => typeof(BattleSession).GetField(name, Instance)!.GetValue(battle)));
    private static void ObserveHeader(BattlePresentationProcess process, BattleActionHeaderReference header) => typeof(BattlePresentationProcess).GetMethod("ObserveDiagnosticPreparedHeader", Instance)!.Invoke(process, [header]);

    private static (BattleSession Battle, BattleDiagnosticEffectDispatch Dispatch, NativeBattleOriginalEffectState Entered) Fixture(bool writeRepeat = true)
    {
        // Component-only packet/read-window fixture; it does not establish installed action admission.
        BattleSession battle = new(new BattleDefinition { NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(), Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy", SceneSlot = 0 }] }, BattleAtbMode.TurnBased);
        NativeBattleHostedTestFixture.BindProcess(battle);
        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleActionPacketsState packets = process.NativeActionPackets;
        if (!writeRepeat)
        {
            packets = NativeBattleActionPacketsState.Create(packets.Roster, NativeBattleRetainedActionPackets.Fresh(), packets.ModelAliases);
        }
        BattleModelOwner source = packets.ModelAliases.DecodeLiteral(0);
        BattleModelOwner recipient = packets.ModelAliases.DecodeLiteral(3);
        (packets, _) = packets.Prepare(new(source, 14, 0, -1, 101, 188, new(0x47E590, 0, "Control")));
        (packets, _) = packets.AppendContact(new(new(recipient, 0, 0, 0, 0, 40000, 0) { ExtendedDamageAmount = 40000 }, null));
        (packets, _) = packets.Publish(1);
        BattleActionHeaderReference header = new(0);
        if (writeRepeat)
        {
            packets = packets.WritePlayerRepeatMode(header, 1);
        }
        packets = packets.ActivateHeader(header);
        NativeBattleHostedTestFixture.SetField(process, "nativeActionPackets", packets);
        ObserveHeader(process, header);
        NativeBattleEffectParameters parameters = new NativeBattleEffectParameters(source, 0, BattleModelTargets.From([recipient]), header, 0, 0).CaptureOriginalWindow(packets.ModelAliases);
        NativeBattleOriginalEffectState entered = new(188, 187, new(188, 0, 0), parameters, 0);
        BattleDiagnosticEffectDispatch dispatch = new(1, 10, "party", BattleAbility.LimitBreak, 101, 188, 188, 14) { NativeActorIndex = 0, NativeTargetMask = 8, HeaderReference = header, NativeHeaderIndex = 0, NativeHeaderGeneration = 1 };
        return (battle, dispatch, entered);
    }

    private static void Publish(BattleSession battle, BattleDiagnosticEffectDispatch dispatch, NativeBattleOriginalEffectState entered, Action<BattleDiagnosticEffectDispatch> observer) => battle.Presentation!.PublishDiagnosticEnteredEffect(observer, dispatch, entered);

    [Fact]
    public void Packet_observation_is_scoped_to_the_exact_synchronous_dispatch_object()
    {
        var (battle, dispatch, entered) = Fixture();
        Assert.Throws<InvalidOperationException>(() => battle.Presentation!.ObserveDiagnosticActionPackets(dispatch));
        Publish(battle, dispatch, entered, current =>
        {
            Assert.Throws<InvalidOperationException>(() => battle.Presentation!.ObserveDiagnosticActionPackets(current with { }));
            Exception? workerError = null;
            Thread worker = new(() =>
            {
                try
                {
                    battle.Presentation!.ObserveDiagnosticActionPackets(current);
                }
                catch (Exception exception)
                {
                    workerError = exception;
                }
            });
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
            Assert.IsType<InvalidOperationException>(workerError);
            NativeBattleRetainedActionPackets observed = battle.Presentation!.ObserveDiagnosticActionPackets(current);
            Assert.Equal((byte)3, observed.Contacts[0]!.Primary.ActorIndex);
        });
        Assert.Throws<InvalidOperationException>(() => battle.Presentation!.ObserveDiagnosticActionPackets(dispatch));
        Publish(battle, dispatch with { Serial = 2, Callback = 11 }, entered, current =>
        {
            Assert.Throws<InvalidOperationException>(() => battle.Presentation!.ObserveDiagnosticActionPackets(dispatch));
            Assert.Equal((byte)3, battle.Presentation!.ObserveDiagnosticActionPackets(current).Contacts[0]!.Primary.ActorIndex);
        });
    }

    [Fact]
    public void Packet_observation_detaches_all_backing_arrays_records_and_preserves_native_values_without_side_effects()
    {
        var (battle, dispatch, entered) = Fixture();
        NativeBattleRetainedActionPackets source = battle.Presentation!.NativeActionPackets.ExportRetained();
        string before = JsonSerializer.Serialize(source);
        string random = RandomOwners(battle);
        int events = battle.Events.Count;
        long? callbacks = battle.NativeHostCallbacks;
        NativeBattleRetainedActionPackets? captured = null;
        Publish(battle, dispatch, entered, current => captured = battle.Presentation!.ObserveDiagnosticActionPackets(current));
        NativeBattleRetainedActionPackets copy = Assert.IsType<NativeBattleRetainedActionPackets>(captured);
        Assert.NotSame(source, copy);
        Assert.NotSame(ImmutableCollectionsMarshal.AsArray(source.Headers), ImmutableCollectionsMarshal.AsArray(copy.Headers));
        Assert.NotSame(ImmutableCollectionsMarshal.AsArray(source.Contacts), ImmutableCollectionsMarshal.AsArray(copy.Contacts));
        for (int index = 0; index < NativeBattleRetainedActionPackets.HeaderCapacity; index++)
        {
            Assert.NotSame(source.Headers[index], copy.Headers[index]);
            Assert.NotSame(ImmutableCollectionsMarshal.AsArray(source.Headers[index].Payload), ImmutableCollectionsMarshal.AsArray(copy.Headers[index].Payload));
            Assert.Equal(source.Headers[index].UnknownByteMask, copy.Headers[index].UnknownByteMask);
        }
        Assert.NotSame(source.Headers[0].Data, copy.Headers[0].Data);
        Assert.NotSame(source.Contacts[0]!, copy.Contacts[0]!);
        Assert.NotSame(source.Contacts[0]!.Primary, copy.Contacts[0]!.Primary);
        Assert.NotSame(source.Contacts[0]!.Secondary, copy.Contacts[0]!.Secondary);
        Assert.Equal(40000, copy.Contacts[0]!.Primary.ExtendedDamageAmount);
        Assert.Equal(before, JsonSerializer.Serialize(copy));
        Assert.Equal((byte)0, copy.Headers[0].ReadOriginalByte(17));
        Assert.Throws<NotSupportedException>(() => copy.Headers[0].ReadOriginalByte(12));
        ImmutableCollectionsMarshal.AsArray(copy.Headers[0].Payload)![0] = 2;
        ImmutableCollectionsMarshal.AsArray(copy.Contacts)![0] = null;
        Assert.Equal(before, JsonSerializer.Serialize(source));
        Assert.Equal(before, JsonSerializer.Serialize(battle.Presentation!.NativeActionPackets.ExportRetained()));
        Assert.Equal(random, RandomOwners(battle));
        Assert.Equal(events, battle.Events.Count);
        Assert.Equal(callbacks, battle.NativeHostCallbacks);
    }

    [Theory]
    [InlineData("serial")]
    [InlineData("missing-reference")]
    [InlineData("header")]
    [InlineData("generation")]
    public void Packet_observation_rejects_stale_dispatch_ownership(string fault)
    {
        var (battle, original, entered) = Fixture();
        BattleDiagnosticEffectDispatch dispatch = fault switch
        {
            "serial" => original with { Serial = 0 },
            "missing-reference" => original with { HeaderReference = null },
            "header" => original with { HeaderReference = new BattleActionHeaderReference(1), NativeHeaderIndex = 1 },
            _ => original
        };
        Publish(battle, dispatch, entered, current =>
        {
            if (fault == "generation")
            {
                ObserveHeader(battle.Presentation!, original.HeaderReference!.Value);
            }
            Assert.Throws<InvalidOperationException>(() => battle.Presentation!.ObserveDiagnosticActionPackets(current));
        });
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("command")]
    [InlineData("action")]
    [InlineData("effect")]
    [InlineData("fallback")]
    [InlineData("recipient")]
    public void Packet_observation_requires_exact_native_header_source_fields(string fault)
    {
        var (battle, original, entered) = Fixture();
        BattleDiagnosticEffectDispatch dispatch = fault switch
        {
            "actor" => original with { NativeActorIndex = 1 },
            "command" => original with { NativeCommand = 237 },
            "action" => original with { ActionId = 102 },
            "effect" => original with { RequestedEffect = 192 },
            "fallback" => original with { ExecutedEffect = 192 },
            _ => original with { NativeTargetMask = 16 }
        };
        Publish(battle, dispatch, entered, current => Assert.Throws<InvalidDataException>(() => battle.Presentation!.ObserveDiagnosticActionPackets(current)));
    }

    [Fact]
    public void Missing_native_payload_writer_remains_a_failure_and_exception_closes_the_read_window()
    {
        var (battle, dispatch, entered) = Fixture(writeRepeat: false);
        Publish(battle, dispatch, entered, current =>
        {
            NativeBattleRetainedActionPackets packets = battle.Presentation!.ObserveDiagnosticActionPackets(current);
            Assert.Throws<NotSupportedException>(() => packets.Headers[0].ReadOriginalByte(17));
        });
        Assert.Throws<InvalidOperationException>(() => battle.Presentation!.ObserveDiagnosticActionPackets(dispatch));
        Assert.Throws<IOException>(() => Publish(battle, dispatch, entered, _ => throw new IOException("Observer stopped.")));
        Assert.Throws<InvalidOperationException>(() => battle.Presentation!.ObserveDiagnosticActionPackets(dispatch));
    }
}
