using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;

internal static class NativeBattleDustTests
{
    public static void Run()
    {
        byte[] script = [0xB5, 0x38, 0xFF, 99, 0, 0x90, 1, 2, 0xD2, 4, 0xD7, 0xF6, 0xEC, 0xEE];
        IReadOnlyList<BattleActionInstruction> events = BattleActionInstructions.ReadUntilIdle(script, 1);
        Check(events is [{ Opcode: 0xB5, Operands.Length: 11 }, { Offset: 12, Opcode: 0xEC }, { Offset: 13, Opcode: 0xEE }], "Delayed dust consumed the following action.");
        bool rejected = false;
        try
        {
            BattleActionInstructions.ReadUntilIdle(script.AsMemory(0, 11), 1);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }
        Check(rejected, "The action decoder accepted a truncated dust scale.");
        Ff7BattleSecondaryState secondary = Ff7BattleSecondaryEffects.ScheduleDust(new(), 5, events[0].Operands.Span);
        Check(secondary.Slots[0] is Ff7BattleDelayedDustCallback { Actor: 5, Offset: { X: -200, Y: 99, Z: 400 }, Delay: 2, ScaleX: 1234, ScaleY: -2345 }, "Delayed dust operand widths changed.");
        for (int tick = 0; tick < 2; tick++)
        {
            secondary = Step(secondary);
            Check(secondary.Dust.Count == 0 && secondary.Slots[0]?.Age == tick + 1, "Delayed dust sampled the actor before its trigger.");
        }
        Ff7BattleSecondaryState restored = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
        for (int frame = 0; frame < 8; frame++)
        {
            secondary = Step(secondary, frame == 0);
            restored = Step(restored, frame == 0);
            Check(JsonSerializer.Serialize(secondary) == JsonSerializer.Serialize(restored), "Delayed dust changed after restoration.");
            Check(secondary.Slots[0] is null && (secondary.Slots[1] is Ff7BattleGunDustCallback) == (frame < 7), "Delayed dust did not transfer to a later secondary slot.");
            Check(secondary.Dust.Single() == new Ff7BattleGunDust(new(32478, -560, 1751), frame, 1234, -2345), "Delayed dust changed its signed YXZ position, scales or frame.");
            Check(secondary.DrawOrder is [{ Kind: Ff7BattleSecondaryDrawKind.Dust, Index: 0 }], "Delayed dust lost its secondary draw order.");
        }
        Check(Step(secondary).IsIdle, "Delayed dust did not retire after eight frames.");

        script[7] = 255;
        Ff7BattleSecondaryState longest = Ff7BattleSecondaryEffects.ScheduleDust(new(), 5, script.AsSpan(1, 11));
        Check(longest.Slots[0] is Ff7BattleDelayedDustCallback { Delay: 255 }, "Delayed dust sign-extended the byte delay.");
        script[7] = 0;
        Ff7BattleSecondaryState immediate = Ff7BattleSecondaryEffects.ScheduleDust(new(), 5, script.AsSpan(1, 11));
        Check(Step(immediate, true).Dust.Single().Frame == 0, "A zero delay failed to draw in the allocating pass.");
    }

    private static Ff7BattleSecondaryState Step(Ff7BattleSecondaryState state, bool trigger = false)
    {
        return Ff7BattleSecondaryEffects.Advance(state,
            (_, _, _) => throw new InvalidOperationException("Delayed dust sampled an animated bone."),
            actor => trigger && actor == 5 ? new BattleRotationWords(256, -128, 64) : throw new InvalidOperationException("Delayed dust sampled the wrong rotation."),
            () => throw new InvalidOperationException("Delayed dust consumed random state."),
            actorTranslation: actor => trigger && actor == 5 ? new Vector3(32760, -480, 1400) : throw new InvalidOperationException("Delayed dust sampled the wrong translation."));
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
