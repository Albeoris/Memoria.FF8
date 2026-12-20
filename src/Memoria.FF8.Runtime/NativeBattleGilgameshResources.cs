using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public readonly record struct NativeBattleGilgameshWorkspaceLayout(bool Remastered)
{
    // The opening model's reveal labels occupy the bank later reused by file 749.
    public int Stream749Offset => Remastered ? 0x80000 : 0x22000;
    public int Stream751Offset => Remastered ? 0x60000 : 0;
    public uint Stream749Address => NativeBattleEffectNodeMemory.ArenaAddress + (uint)Stream749Offset;
    public uint Stream751Address => NativeBattleEffectNodeMemory.ArenaAddress + (uint)Stream751Offset;
}

/// <summary>The complete external files selected by the Gilgamesh attack, independent of their live stream destinations.</summary>
public sealed record NativeBattleGilgameshResources([property: JsonRequired] ImmutableArray<NativeBattleArchiveFile> Files)
{
    public ushort Effect { get; init; } = 330;
    public string? SourceHash { get; init; }

    [JsonIgnore]
    public NativeBattleGilgameshWorkspaceLayout Workspace => new(SourceHash == NativeFieldRuntimeProfile.RemasteredEnImageHash);

    public static ImmutableArray<ushort> FileIds { get; } = [745, 746, 747, 748, 749, 750, 751, 752, 753, 755, 757];

    public static ImmutableArray<ushort> FileIdsForEffect(ushort effect)
    {
        NativeBattleGilgameshProfile profile = NativeBattleGilgameshProfile.ForEffect(effect);
        return profile.HasAttackFile ? FileIds.SetItem(10, profile.AttackFile) : FileIds.RemoveAt(10);
    }

    public void Validate()
    {
        ImmutableArray<ushort> ids = FileIdsForEffect(Effect);
        NativeBattleGilgameshProfile profile = NativeBattleGilgameshProfile.ForEffect(Effect);
        string[] names = ["mag326_a.dat", "mag326_b.dat", "mag326_c.dat", "mag326_d.dat", "mag326_e.dat", "mag326_f.dat", "mag326_g.dat", "mag326_h.dat", "mag326_k.dat", "mag328_i.dat"];
        bool remastered = Workspace.Remastered;
        if (SourceHash is not null && !NativeFieldRuntimeProfile.IsSupportedImage(SourceHash))
        {
            throw new InvalidDataException("Native Gilgamesh archive files require an authenticated source image.");
        }
        int[] lengths = [103968, 30688, 132640, 33824, remastered ? 44388 : 31004, 4, remastered ? 90636 : 50592, 4, 4, 34336];
        if (profile.HasAttackFile)
        {
            names = [.. names, profile.AttackFileName];
            lengths = [.. lengths, profile.AttackFileLength];
        }
        if (Files.IsDefault || Files.Length != ids.Length)
        {
            throw new InvalidDataException("Native Excalipoor external reads require their complete selected original files.");
        }
        for (int index = 0; index < Files.Length; index++)
        {
            NativeBattleArchiveFile file = Files[index];
            if (file is null || file.FileId != ids[index] || !string.Equals(file.Name, names[index], StringComparison.OrdinalIgnoreCase) || file.Bytes.IsDefault || file.Bytes.Length != lengths[index])
            {
                throw new InvalidDataException($"Native Gilgamesh file {ids[index]} ({names[index]}) requires {lengths[index]} bytes; found file {file?.FileId} ({file?.Name}) with {(file is null || file.Bytes.IsDefault ? 0 : file.Bytes.Length)} bytes.");
            }
        }
    }
}

public sealed record NativeBattleGilgameshDirectorResources([property: JsonRequired] NativeBattleEffectHeapAllocation CameraProgram, [property: JsonRequired] NativeVibrationBank Vibration, [property: JsonRequired] uint SoundInitial, [property: JsonRequired] uint SoundMiddle, [property: JsonRequired] uint SoundLate, [property: JsonRequired] uint SoundClosing)
{
    public ushort Effect { get; init; } = 330;

    public void Validate()
    {
        NativeBattleGilgameshProfile profile = NativeBattleGilgameshProfile.ForEffect(Effect);
        if (CameraProgram is null || CameraProgram.Identity != $"FF8_EN:{profile.CameraAddress:X}" || CameraProgram.Data.IsDefault || CameraProgram.Data.Length != profile.CameraLength || BinaryPrimitives.ReadUInt16LittleEndian(CameraProgram.Data.AsSpan().Slice(profile.CameraLength - 2)) != 0x8000)
        {
            throw new InvalidDataException("Native Excalipoor camera requires its complete selected program and terminal WORD.");
        }
        if (Vibration is null || !NativeFieldRuntimeProfile.IsSupportedImage(Vibration.SourceHash) || Vibration.Offsets.IsDefault || !Vibration.Offsets.SequenceEqual(new[] { 0, 0x100 }) || Vibration.Bytes.IsDefault || Vibration.Bytes.Length != profile.VibrationLength)
        {
            throw new InvalidDataException("Native Excalipoor vibration requires its authenticated selected bank and original lookahead bytes.");
        }
        Vibration.Validate();
        ReadOnlySpan<byte> bytes = Vibration.Bytes.AsSpan();
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4)) != 0x100 || Vibration.ReadWord(0x100) != profile.VibrationChannelCount || Vibration.ReadWord(0x102) != 4 || BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(profile.VibrationLength - 2)) != (Effect == 330 ? 0xAA93 : 0) || SoundInitial != 0x3AA93 || SoundMiddle != 0x3AA96 || SoundLate != 0x3AA99 || SoundClosing != profile.ClosingSound)
        {
            throw new InvalidDataException("Native Excalipoor vibration or sounds contradict their selected original profile.");
        }
    }
}
