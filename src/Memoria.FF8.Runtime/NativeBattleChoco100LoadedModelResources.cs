using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleChoco100ModelYProgram(uint Address, ImmutableArray<short> Values);
public sealed record NativeBattleChoco100LoadedModelResources(NativeBattleEffectOwnedModelResource Model, uint DefaultColor44, uint DefaultFadeColor58, NativeBattleMoogle96TextureProgram TextureProgram, NativeBattleMoogle96TextureTable TextureTable, NativeBattleChoco100ModelYProgram YProgram)
{
    public const uint ClassicAddress = 0x19E8678;
    public const int RemasteredOffset = 0xC0000;
    public const uint RemasteredAddress = NativeBattleEffectNodeMemory.ArenaAddress + RemasteredOffset;

    public void Validate()
    {
        Model.PoseSource.Validate();
        if (Model.Address is not (ClassicAddress or RemasteredAddress) || Model.Bytes.IsDefaultOrEmpty || Model.PoseSource.BoneCount != 17 || Model.Geometry.IsDefault || Model.Geometry.Length != 1 || !NativeBattlePoseDecoder.ReadFrameCounts(Model.PoseSource.Animations.AsSpan()).SequenceEqual(new byte[] { 1, 28, 1 }))
        {
            throw new InvalidDataException("Native Choco100 loaded model requires its complete actual file and skeleton/geometry/pose owners.");
        }
        Model.Geometry[0].Validate();
        int textureOffset = NativeBattleDatDirectory.Section(Model.Bytes.AsSpan(), 3);
        if (TextureProgram.Address != 0x1529F38 || TextureProgram.Data.IsDefault || TextureProgram.Data.Length != 0x2C || TextureTable.Address != Model.Address + (uint)textureOffset || TextureTable.Data.IsDefault || TextureTable.Data.Length != 12 || YProgram.Address != 0x1529F64 || YProgram.Values.IsDefault || YProgram.Values.Length != 6)
        {
            throw new InvalidDataException("Native Choco100 loaded model requires its actual texture and Y program extents.");
        }
    }
}
