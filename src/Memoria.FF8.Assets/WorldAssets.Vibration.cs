using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class WorldAssets
{
    private readonly VibrationProfileResource vibrationProfiles;
    public NativeVibrationBank VibrationBank => vibrationProfiles.Read().World;
}
