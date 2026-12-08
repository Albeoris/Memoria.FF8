using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleIfritResourcesReader
{
    public static NativeBattleScriptedInitializationDirectories Read(byte[] executable)
    {
        return Read(executable, NativeBattleCinematicProfile.ForEffect(201));
    }

    public static NativeBattleScriptedInitializationDirectories Read(byte[] executable, NativeBattleCinematicProfile profile)
    {
        return Read(new NativeExecutableMemory(executable), profile);
    }

    internal static NativeBattleScriptedInitializationDirectories Read(IGameNativeImageSource memory, NativeBattleCinematicProfile profile)
    {
        NativeBattleEffectBinding binding = NativeBattleEffectCatalogReader.Read(memory)[profile.Effect - 1];
        ImmutableArray<NativeBattleEffectInitializerResource> operands = NativeBattleEffectInitializerPolicy.Resources(binding);
        if (binding.Effect != profile.Effect || binding.Entry != profile.Entry || binding.Initializer != profile.Initializer || operands.Length != 2 || operands[0].Name != profile.InitialFile || operands[0].GlobalAddress != profile.File0Publication || operands[1].Name != Path.ChangeExtension(profile.InitialFile, "01") || operands[1].GlobalAddress != profile.File1Publication)
        {
            throw new InvalidDataException("Native cinematic initialization requires its original ordered two-file initializer.");
        }
        NativeBattleScriptedInitializationDirectories directories = new(new($"FF8_EN:{profile.InitializationAddress:X}", memory.Read(profile.InitializationAddress, 0x1C).ToImmutableArray()), new($"FF8_EN:{profile.OwnerDirectoryAddress:X}", memory.Read(profile.OwnerDirectoryAddress, 0x14).ToImmutableArray()));
        directories.Validate();
        return directories;
    }
}

public sealed partial class GameAssets
{
    private readonly Dictionary<int, NativeBattleScriptedInitializationDirectories> nativeCinematicInitializationDirectories = [];
    private readonly Dictionary<int, NativeBattleCinematicResources> nativeCinematicResources = [];
    private readonly Dictionary<int, NativeBattleCinematicModelOperands> nativeCinematicModelOperands = [];
    private IGameNativeImageSource ReadNativeCinematicImage()
    {
        return ReadNativeMemory() as IGameNativeImageSource ?? throw new NotSupportedException("Native cinematic initialization requires authenticated guest image section permissions.");
    }

    public NativeBattleCinematicModelOperands ReadNativeCinematicModelOperands(NativeBattleEffectBinding binding)
    {
        if (!NativeBattleCinematicProfile.IsSupported(binding.CinematicProgramEffect))
        {
            return new([], true);
        }
        NativeBattleCinematicProfile profile = NativeBattleCinematicProfile.ForEffect(binding.CinematicProgramEffect);
        ImmutableArray<NativeBattleEffectInitializerResource> files = NativeBattleEffectInitializerPolicy.Resources(binding);
        string initialFile = binding.CinematicSourceEffect is null ? profile.InitialFile : (binding.CinematicResources?.InitializerFileStem ?? throw new InvalidDataException("A cinematic alias requires its selected initializer stem.")) + ".00";
        if (binding.Entry != profile.Entry || binding.Initializer != profile.Initializer || files.Length != 2 || files[0].Name != initialFile || files[0].GlobalAddress != profile.File0Publication)
        {
            throw new InvalidDataException("Cinematic model operands require the selected native initializer resource.");
        }
        if (!nativeCinematicModelOperands.TryGetValue(binding.Effect, out NativeBattleCinematicModelOperands? operands))
        {
            IGameNativeMemorySource image = ReadNativeCinematicImage();
            byte[] instructionTable = image.Read(profile.InstructionTable, 0x200 * sizeof(uint));
            ImmutableArray<NativeBattleEffectInitializerAsset> assets = NativeBattleEffectInitializerPolicy.Assets(binding);
            ImmutableArray<byte> program = assets.IsEmpty ? Read("magic", files[0].Name).ToImmutableArray() : assets[0].Data;
            operands = NativeBattleCinematicOperandReader.Read(program, profile, opcode => BinaryPrimitives.ReadUInt32LittleEndian(instructionTable.AsSpan(opcode * sizeof(uint))));
            nativeCinematicModelOperands.Add(binding.Effect, operands);
        }
        return operands;
    }

    public NativeBattleScriptedInitializationDirectories ReadNativeIfritInitializationDirectories()
    {
        return ReadNativeCinematicInitializationDirectories(201);
    }

    public NativeBattleCinematicResources ReadNativeIfritCinematicResources()
    {
        return ReadNativeCinematicResources(201);
    }

    public NativeBattleScriptedInitializationDirectories ReadNativeCinematicInitializationDirectories(int effect)
    {
        if (!nativeCinematicInitializationDirectories.TryGetValue(effect, out NativeBattleScriptedInitializationDirectories? directories))
        {
            directories = NativeBattleIfritResourcesReader.Read(ReadNativeCinematicImage(), NativeBattleCinematicProfile.ForEffect(effect));
            nativeCinematicInitializationDirectories.Add(effect, directories);
        }
        return directories;
    }

    public NativeBattleCinematicResources ReadNativeCinematicResources(int effect)
    {
        if (!nativeCinematicResources.TryGetValue(effect, out NativeBattleCinematicResources? cinematic))
        {
            using var magic = OpenArchive("magic");
            using var battle = OpenArchive("battle");
            IGameNativeMemorySource image = ReadNativeCinematicImage();
            NativeBattleCinematicProfile profile = NativeBattleCinematicProfile.ForEffect(effect);
            byte[] initial = Read(magic, profile.InitialFile, out _, out bool replaced);
            cinematic = NativeBattleCinematicResourcesReader.Read(image, initial.ToImmutableArray(), profile) with
            {
                Files = NativeBattleCinematicFilesReader.Read(image, profile, name => Read(battle, name).ToImmutableArray()),
                UsesArchiveVibrationReplacement = replaced
            };
            if (image.SourceHash == NativeFieldRuntimeProfile.RemasteredEnImageHash)
            {
                cinematic = ApplyRemasteredDirectoryWrites(effect, cinematic);
            }
            nativeCinematicResources.Add(effect, cinematic);
        }
        return cinematic;
    }

    private static NativeBattleCinematicResources ApplyRemasteredDirectoryWrites(int effect, NativeBattleCinematicResources cinematic)
    {
        if (effect is not (202 or 205))
        {
            return cinematic;
        }

        byte[] directory = cinematic.StaticData.Data.ToArray();
        if (effect == 202)
        {
            WriteDirectoryDword(0x1873E4C, 0x78000);
            WriteDirectoryDword(0x1873E64, 0x5B000);
            WriteDirectoryDword(0x1873E68, 0x62000);
        }
        else
        {
            NativeBattleArchiveFile modelFile = cinematic.Files.Single(file => file.FileId == 640);
            WriteDirectoryDword(0x1871A5C, checked((uint)modelFile.Bytes.Length));
        }
        return cinematic with { StaticData = cinematic.StaticData with { Data = directory.ToImmutableArray() } };

        void WriteDirectoryDword(uint address, uint value)
        {
            int offset = checked((int)(address - cinematic.StaticAddress));
            BinaryPrimitives.WriteUInt32LittleEndian(directory.AsSpan(offset), value);
        }
    }
}
