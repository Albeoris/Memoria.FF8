using static Memoria.FF8.Runtime.NativeBattleEffect218Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect218Controller
{
    public static NativeBattleEffect218Frame SupplyFile508480(NativeBattleEffect218Frame frame, NativeBattleEffect218Resources resources, NativeBattleEffect218QueueFile508480 request)
    {
        NativeBattleEffectFileAsset file = resources.Files.Single(file => file.FileId == request.FileId);
        uint arena = frame.State.ReadDword(ArenaGlobal);
        uint expected = request.FileId switch
        {
            706 => arena,
            709 => 0x209FAB8,
            _ => checked(arena + (uint)resources.StreamedIoOffset)
        };
        if (request.DestinationAddress != expected)
        {
            throw new InvalidDataException("Effect218 file destination differs from its selected resource owner.");
        }
        if (request.FileId == 709)
        {
            return frame with { Memory = frame.Memory with { GuardianWorkBuffer = (frame.Memory.GuardianWorkBuffer ?? throw new NotSupportedException("Effect218 requires its retained work-buffer destination.")).Write(0, file.Data.AsSpan()) } };
        }
        return WriteBytes(frame, request.DestinationAddress, NativeBattleEffectArena.Clear().Write(0, file.Data.AsSpan()), file.Data.Length);
    }
}
