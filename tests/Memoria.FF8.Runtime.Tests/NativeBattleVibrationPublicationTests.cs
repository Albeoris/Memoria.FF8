using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleVibrationPublicationTests
{
    [Fact]
    public void Battle_drains_newest_first_freezes_while_paused_and_steps_without_using_field_clock()
    {
        VibrationProfileCatalog profiles = VibrationProfileCatalog.BuiltIn;
        NativeVibrationProcessState initial = NativeVibrationProcessState.FromColdProcess().Advance(3);
        NativeVibrationProcessState paused = initial.PublishBattle(profiles, [2, 3], paused: true, resumed: false);
        Assert.Equal(0, paused.Ports[0].RequestedA);
        Assert.Equal(0, paused.Ports[0].RequestedB);
        Assert.Equal(-1, paused.Slots[0].A.Counter);
        Assert.Equal(-1, paused.Slots[1].A.Counter);
        Assert.Equal(120, paused.Slots[0].A.Bytes[0]);
        Assert.Equal(64, paused.Slots[1].A.Bytes[0]);
        Assert.Equal(paused.Slots, paused.PublishBattle(profiles, [], paused: true, resumed: false).Slots);

        NativeVibrationProcessState resumed = paused.PublishBattle(profiles, [], paused: false, resumed: true);
        Assert.Equal(240, resumed.Ports[0].RequestedA);
        Assert.Equal(192, resumed.Ports[0].RequestedB);
        Assert.Equal(3, resumed.QuarterClockRemainder);
        Assert.Equal(1, resumed.Slots[2].Priority);
        Assert.Equal(112, resumed.Slots[2].A.Bytes[0]);
        NativeVibrationProcessState restored = JsonSerializer.Deserialize<NativeVibrationProcessState>(JsonSerializer.Serialize(resumed))!;
        restored.Validate();
        NativeVibrationProcessState next = resumed.PublishBattle(profiles, [], paused: false, resumed: false);
        Assert.Equal(JsonSerializer.Serialize(next), JsonSerializer.Serialize(restored.PublishBattle(profiles, [], paused: false, resumed: false)));
        Assert.Equal(240, next.Ports[0].RequestedA);
        Assert.Equal(214, next.Ports[0].RequestedB);
        Assert.Equal(1, next.Slots[2].Priority);
        Assert.Equal(0, next.Slots[3].Priority);

        NativeVibrationProcessState ended = next.StopAll();
        Assert.All(ended.Slots, slot => Assert.Equal(0, slot.Priority));
        Assert.Equal(new NativeVibrationPort(0, 0, true), ended.Ports[0]);
        Assert.Equal(3, ended.QuarterClockRemainder);
    }

    [Fact]
    public void Cinematic_vibration_stops_the_three_retained_lanes_and_leaves_other_slots_playing()
    {
        const uint file = NativeBattleEffectNodeMemory.ArenaAddress + 0x100;
        const uint scene = NativeBattleScriptedEffectMemory.Address;
        NativeBattleWaterScriptProgram program = new(0x140, 16, file + 0x40);
        NativeBattleWaterExecutionFrame frame = WaterSchedulerFixture.Create();
        frame = WaterSchedulerFixture.CoreDword(frame, 0x2798A68, file);
        frame = WaterSchedulerFixture.CoreDword(frame, 0x2797450, program.Address);
        frame = frame with { Arena = frame.Arena.Write(0x124, [0x80, 0, 0, 0]).Write(0x140, [0x39, 0x20, 0, 0, 0x39, 0x20, 1, 1, 0x39, 0x20, 2, 1, 0x39, 0x30, 0, 0]) };
        VibrationProfileCatalog profiles = VibrationProfileCatalog.BuiltIn;
        NativeVibrationBank bank = Assert.IsType<NativeVibrationBank>(profiles.GetBattleEffect(221));
        NativeVibrationEnqueue trigger = NativeVibrationProcessState.FromColdProcess().Enqueue(profiles.BattleTrigger, 3, 255);
        NativeVibrationProcessState process = trigger.State;
        int[] handles = new int[3];
        for (int lane = 0; lane < handles.Length; lane++)
        {
            NativeBattleScriptedVibrationStep step = NativeBattleScriptedVibrationCommands.Execute(frame.WriteTemporaryWord(0x14A, 0x2039), program, process, (_, address) =>
            {
                Assert.Equal(file + 0x80, address);
                return bank;
            });
            frame = step.Frame;
            process = step.Vibration;
            int handle = checked((int)WaterSchedulerFixture.ReadCoreDword(frame, scene + 0x168u + (uint)(4 * lane)));
            handles[lane] = handle;
            Assert.True(process.IsPlaying(handle));
            NativeVibrationSlot slot = process.Slots[handle & 3];
            Assert.Equal(128, slot.Priority);
            NativeVibrationSlot expected = NativeVibrationProcessState.FromColdProcess().Enqueue(bank, lane == 0 ? 1 : 2, 128).State.Slots[0];
            Assert.Equal(expected.A.Bytes.ToArray(), slot.A.Bytes.ToArray());
        }
        Assert.Equal(3, handles.Distinct().Count());

        NativeBattleWaterExecutionFrame restored = NativeBattleTestSnapshots.RestoreJson<NativeBattleWaterExecutionFrame>(NativeBattleTestSnapshots.Json(frame))!;
        NativeVibrationProcessState restoredProcess = JsonSerializer.Deserialize<NativeVibrationProcessState>(JsonSerializer.Serialize(process))!;
        NativeBattleScriptedVibrationStep stopped = NativeBattleScriptedVibrationCommands.Execute(restored.WriteTemporaryWord(0x14A, 0x3039), program, restoredProcess, (_, _) => throw new InvalidOperationException("Stop has no bank operand."));
        Assert.Equal(program.Address + 16, WaterSchedulerFixture.ReadCoreDword(stopped.Frame, 0x2797450));
        Assert.All(handles, handle => Assert.False(stopped.Vibration.IsPlaying(handle)));
        Assert.True(stopped.Vibration.IsPlaying(trigger.Handle));
    }

}
