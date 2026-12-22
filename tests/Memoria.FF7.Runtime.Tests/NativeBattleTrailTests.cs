using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;

internal static class NativeBattleTrailTests
{
    public static void Run()
    {
        byte[] source = [0xCC, 4, 0xCB, 0xFF, 0xE8, 3, 0xFE, 0xFE, 0, 8, 8, 1, 0xEE];
        IReadOnlyList<BattleActionInstruction> script = BattleActionInstructions.ReadUntilIdle(source, 2);
        Check(script.Count == 4 && script[0].Operands.Span.SequenceEqual(new byte[] { 4 }) && script[1].Offset == 2 && script[2].Offset == 11, "Flash must consume one approach operand and eight trail operands before the body clip.");
        Ff7BattleSecondaryState state = Ff7BattleSecondaryEffects.ScheduleTrail(new(), 1, script[1].Operands.Span);
        int samples = 0;
        int callback = 0;
        while (state.HasCallbacks && callback < 64)
        {
            Ff7BattleSecondaryState cold = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.Serialize(state))!;
            Ff7BattleSecondaryState live = Step(state);
            int liveSamples = samples;
            state = Step(cold);
            samples = liveSamples;
            Check(JsonSerializer.Serialize(live) == JsonSerializer.Serialize(state), "Cold Flash lost its chain of trail segments.");
            Check(state.Trails.Count == state.DrawOrder.Count && state.DrawOrder.All(draw => draw.Kind == Ff7BattleSecondaryDrawKind.Trail), "Flash lost its secondary draw order.");
            if (callback == 0)
            {
                Check(state.Trails.Count == 0 && state.Slots[1] is Ff7BattleTrailSegment { Edge.Base.Z: -125, Edge.Tip.Z: -1000, Decrement: 0x1F18, Color: 0x3E0A8 }, "Flash must insert its first edge and process the packed color and signed base contraction immediately.");
            }
            if (callback == 2)
            {
                Check(state.Trails.Count == 3 && state.Trails[1].End.Base.X == -13 && state.Trails[1].End.Base.Z == 0 && state.Trails[2].End.Base.X == -22 && state.Trails[2].EndColor == 0x3FFC0, "The third Flash sample must insert the signed quarter-step before its full edge.");
            }
            if (callback == 7)
            {
                Check(state.Slots[0] is null && state.Trails.Count == 13 && samples == 16, "Flash must finish its eight samples before the linked edges finish fading.");
            }
            callback++;
        }
        Check(callback == 41 && !state.HasCallbacks && samples == 16, "Flash must retire the final edge on its first callback at zero packed color.");

        Ff7BattleSecondaryState Step(Ff7BattleSecondaryState previous)
        {
            return Ff7BattleSecondaryEffects.Advance(previous, Point, _ => throw new InvalidOperationException("Flash sampled a separate yaw."), () => throw new InvalidOperationException("Flash consumed CRT state."));
        }

        Vector3 Point(int actor, int bone, Vector3 local)
        {
            Check(actor == 1 && bone == 0 && local.X == 0 && local.Y == 0 && local.Z is 0 or -1000, "Flash must map selector FF to the root bone and use its signed local Z offset.");
            samples++;
            return local + new Vector3(-11 * callback, 0, 0);
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
