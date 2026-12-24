using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleStatusBarrier([property: JsonRequired] byte BattleStatusBit, [property: JsonRequired] byte ModelStatusBit, [property: JsonRequired] byte ImpactResource, [property: JsonRequired] byte MeshVariant, [property: JsonRequired] ushort Scale, [property: JsonRequired] ushort RotationStep, ushort? ImpactEffect)
{
    public bool ShowDome { get; init; } = true;
    public bool ImpactOnBreakOnly { get; init; }

    public void Validate()
    {
        if (BattleStatusBit >= 32 || ModelStatusBit >= 32 || ImpactResource is < 38 or > 40 || MeshVariant >= 3 || Scale == 0 || Scale > short.MaxValue || RotationStep >= 4096 || ImpactEffect is 0 || ImpactOnBreakOnly && ImpactEffect is null)
        {
            throw new InvalidDataException("A battle status barrier requires valid status bits, a defensive impact and mesh, a positive scale and a twelve-bit rotation step.");
        }
        if (ImpactOnBreakOnly && (BattleStatusBit, ImpactResource) is not ((5, 39) or (6, 40) or (7, 38)))
        {
            throw new InvalidDataException("A break effect must select the matching Protect, Shell or Reflect impact.");
        }
    }
}
