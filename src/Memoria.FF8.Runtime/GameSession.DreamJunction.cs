namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    private static void ValidateJunctionPartyBackupAliases(NativeEventMemory memory)
    {
        if (memory.Overlaps(188, 6))
        {
            throw new InvalidDataException("Canonical JUNCTION backup bytes188..193 overlap a separate root memory alias; migrate this save explicitly.");
        }
    }
}
