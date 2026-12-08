using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleStatusBarrier([property: JsonRequired] byte BattleStatusBit, [property: JsonRequired] byte ModelStatusBit, [property: JsonRequired] byte ImpactResource, [property: JsonRequired] byte MeshVariant, [property: JsonRequired] ushort Scale, [property: JsonRequired] ushort RotationStep, ushort? ImpactEffect)
{
    public void Validate()
    {
        if (BattleStatusBit >= 32 || ModelStatusBit >= 32 || ImpactResource is < 38 or > 40 || MeshVariant >= 3 || Scale == 0 || Scale > short.MaxValue || RotationStep >= 4096 || ImpactEffect is 0)
        {
            throw new InvalidDataException("A battle status barrier requires valid status bits, a defensive impact and mesh, a positive scale and a twelve-bit rotation step.");
        }
    }
}
