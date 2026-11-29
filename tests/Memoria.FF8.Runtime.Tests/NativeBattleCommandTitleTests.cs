using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection;
using Memoria.FF8.Tests;
using static Memoria.FF8.Tests.NativeBattleTypedFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleCommandTitleTests
{
    [Theory]
    [InlineData(false, 2, 0, 8, "Fire", "kernel_magicspells_name", 1, false)]
    [InlineData(false, 2, 3, 32, "Fire", "kernel_magicspells_name", 1, false)]
    [InlineData(true, 5, 1, 16, "Renzokuken", "kernel_battlecommands_name", 5, false)]
    [InlineData(true, 250, 1, 16, "Finisher", "kernel_squalllimits_name", 2, true)]
    public void Sequence_BB_uses_current_typed_actor_facts_and_emits_one_ordered_title(bool player, byte command, byte speed, int duration, string text, string table, int index, bool automatic)
    {
        BattleSession child = Create(player, speed, true, command);
        NativeBattleGraphicsState graphics = Assert.IsType<NativeBattleGraphicsState>(child.Presentation?.Graphics);
        NativeBattleModelLifecycleServices services = child.CaptureModelLifecycleServices(child.Presentation!.NativeActionPackets.Roster);
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        NativeBattleHostedTestFixture.SetField(child.Presentation!, "hostedFrameServices", services);

        NativeBattleGraphicsState advanced = Assert.IsType<NativeBattleGraphicsState>(typeof(BattlePresentationProcess).GetMethod("AdvanceNativeLoadedModels", privateInstance)!.Invoke(child.Presentation!, [graphics, 0u, services]));

        BattleEvent title = Assert.IsType<NativeBattlePresentationDescriptorText>(Assert.Single(services.ReadOrderedReceipts())).Message;
        Assert.Equal(player ? "party" : "enemy", title.ActorId);
        Assert.Equal(text, title.Message);
        Assert.Equal(duration, title.Amount);
        Assert.Equal(1, title.NativeMessageMode);
        Assert.Equal(!player, title.IsEnemyActionTitle);
        Assert.Equal(automatic, title.IsAutomaticActionTitle);
        Assert.Equal(new BattleTextIdentity(table, index), title.NativeTextIdentity);
        Assert.Null(advanced.ActionGraphics!.PendingData);
        Assert.DoesNotContain(child.Events, entry => entry.Kind == "NativeText");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Sequence_BB_suppresses_missing_titles_and_redundant_player_spell_titles(bool player, bool pending)
    {
        BattleSession battle = Create(player, 2, pending);

        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleModelLifecycleServices services = battle.CaptureModelLifecycleServices(process.ActionPackets.Roster);
        NativeBattleHostedTestFixture.SetField(process, "hostedFrameServices", services);
        NativeBattleGraphicsState advanced = Assert.IsType<NativeBattleGraphicsState>(typeof(BattlePresentationProcess).GetMethod("AdvanceNativeLoadedModels", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(process, [process.Graphics, 0u, services]));

        Assert.DoesNotContain(services.ReadOrderedReceipts(), receipt => receipt is NativeBattlePresentationDescriptorText);
        Assert.Null(advanced.ActionGraphics!.PendingData);
    }

    [Theory]
    [InlineData(2, 0, 0x47E970u)]
    [InlineData(8, 0, 0u)]
    [InlineData(8, 0x80, 0x4950A0u)]
    [InlineData(236, 0, 0u)]
    [InlineData(236, 0x80, 0x4950A0u)]
    public void Enemy_header_name_follows_the_command_namespace_and_native_display_flag(byte command, byte flags, uint producer)
    {
        BattleSession battle = Create(false, 2, false);
        BattleNativeAction action = Action(command, flags);
        BattleTargetRequest target = new(new BattleTargetSelection.Explicit([new BattlePartyActorReference("party")]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None);
        BattleActionPresentation presentation = new("enemy", "party", BattleActionPhase.Windup, target) { NativeSequence = 1 };

        NativeBattleActionHeaderPreparation header = battle.BuildExpandedActionHeaderPreparation(presentation, action);

        if (producer == 0)
        {
            Assert.Null(header.Data);
        }
        else
        {
            Assert.Equal(new NativeBattleActionDataReference(producer, 1, "Fire"), header.Data);
        }
    }

    private static BattleNativeAction Action(byte command, byte flags = 0)
    {
        byte[] record = new byte[20];
        record[9] = flags;
        return new(command, 1, command == 2 ? 1 : 3, 1)
        {
            Name = "Fire",
            MagicId = 1,
            AttackType = 2,
            Power = 1,
            HitCount = 1,
            TargetFlags = 0x20,
            AttackFlags = 0,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = 0,
            StatusAttack = 255,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = 255,
            Critical = 0,
            PowerModifier = 0,
            LevelModifier = 0,
            RawRecord = record.ToImmutableArray(),
            SupplementalRecord = []
        };
    }

    private static BattleSession Create(bool player, byte speed, bool pending, byte command = 2)
    {
        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeMusicProcess = new NativeBattleMusicProcessState(new(1, null, null, null, 0, null), 0, null).InitializeCommands501C60(),
            NativeMessageSpeed = speed,
            NativeCommandNames = ["", "", "", "", "", "Renzokuken"],
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        string actor = player ? "party" : "enemy";
        byte[] skeleton = new byte[64];
        skeleton[0] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(skeleton.AsSpan(2), 4096);
        BinaryPrimitives.WriteInt16LittleEndian(skeleton.AsSpan(16), -1);
        NativeBattleDecodedPose frame = new(default, [new(default, new(1024, 1024, 1024))], false);
        NativeBattlePoseSource pose = new(skeleton.ToImmutableArray(), NativeBattleAnimationEncoder.Encode([[frame]]));
        // Two actual BB opcodes in one callback verify that the pending pointer is consumed once.
        NativeBattleGraphicsResource resource = new([1, 0, 4, 0, 0xBB, 0xBB, 0xA1]) { AnimationFrames = [1], PoseSource = pose };
        NativeBattleGraphicsRules rules = new(NativeFieldRuntimeProfile.FF8EnExecutableHash, Enumerable.Repeat((sbyte)-1, 16).ToImmutableArray(), Enumerable.Repeat((sbyte)-1, 32).ToImmutableArray());
        BattlePartyActorModel party = new(new("party"));
        BattleEnemyActorModel enemy = new(new("enemy"));
        NativeBattleGraphicsModel model = new(3)
        {
            ModelId4 = 3,
            Flags2 = 4,
            Flags8 = 0,
            Kind5 = 0,
            Sequence = 1,
            ResourceFlags44 = 1,
            SequenceState = new() { Pose = 0, PoseFrame114 = 0, PoseLimit115 = 1 },
            Transform = new(default, default, 0, 0, 4096),
            Rotation12 = 0,
            Rotation14 = 0,
            Rotation16 = 0,
            ScaleVectorAddress48 = 0,
            HasLinkedModelRing140 = false
        };
        NativeBattleGraphicsState graphics = OriginalGraphics([(0, party, player ? model : new(0)), (3, enemy, player ? new(0) : model)]);
        NativeBattleHostedTestFixture.BindProcess(session, graphics, new(rules, [new(actor, 3, resource)], []));
        BattlePresentationProcess process = session.Presentation!;
        NativeBattleHostedTestFixture.SetField(process, "encounterArrivals", ImmutableArray<EncounterArrivalState>.Empty);
        BattleNativeAction action = Action(command);
        if (command == 250)
        {
            action = action with { ActionId = ushort.MaxValue, KernelSection = 5, KernelIndex = 2, SupplementalKernelIndex = 2, Name = "Finisher" };
        }
        BattleActorReference target = player ? new BattleEnemyActorReference("enemy") : new BattlePartyActorReference("party");
        BattleTargetRequest request = new(new BattleTargetSelection.Explicit([target]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None);
        BattleActionPresentation presentation = new(actor, target.ActorId, BattleActionPhase.Windup, request) { NativeSequence = 1 };
        NativeBattleActionHeaderPreparation header = session.BuildExpandedActionHeaderPreparation(presentation, action);
        (NativeBattleActionPacketsState packets, BattleActionHeaderReference reference) = process.ActionPackets.Prepare(pending ? header : header with { Data = null });
        (packets, _) = packets.Publish(0);
        packets = packets.WritePlayerRepeatMode(reference, 1);
        NativeBattleHostedTestFixture.SetField(process, "nativeActionPackets", packets);
        NativeBattleHostedTestFixture.SetProperty(process, nameof(BattlePresentationProcess.NativeGraphics), process.Graphics with { ActionGraphics = NativeBattleActionGraphics.Normalize(packets, reference) });
        return session;
    }

}
