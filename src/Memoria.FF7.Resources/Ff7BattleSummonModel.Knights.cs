using System.Numerics;
using System.Text.Json.Serialization;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial record Ff7BattleSummonModelDraw
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSearchScopeBasis? KnightBasis { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public BattleRotationWords KnightTurn { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSummonModelDraw? Companion { get; init; }

    public Matrix4x4 KnightRotation()
    {
        return BattleRigidPose.Rotation(KnightTurn) * KnightBasis!.Matrix * Matrix4x4.CreateRotationY(Yaw * (MathF.Tau / 4096));
    }
}
