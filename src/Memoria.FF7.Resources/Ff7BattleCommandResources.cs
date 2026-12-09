using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed class Ff7BattleCommandResources
{
    private readonly IReadOnlyList<string> names;

    private Ff7BattleCommandResources(IReadOnlyList<string> names)
    {
        this.names = names;
    }

    public static Ff7BattleCommandResources Load(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        return installation.KernelText.BattleCommands;
    }

    public static Ff7BattleCommandResources Read(ReadOnlySpan<byte> commandNameSection, bool japanese = false)
    {
        if (commandNameSection.Length < 64 || BinaryPrimitives.ReadUInt16LittleEndian(commandNameSection) != 64)
        {
            throw new InvalidDataException("The command name category requires a directory of 32 entries.");
        }
        return new(KernelTextArchive.ReadPlainStrings(commandNameSection, 32, japanese: japanese));
    }

    public string Name(byte command)
    {
        if (command >= names.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(command));
        }
        return names[command];
    }
}
