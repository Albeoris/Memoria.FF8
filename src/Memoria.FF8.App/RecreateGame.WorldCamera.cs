using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private void NotifyCameraChange(WorldOrbitCamera? previous, WorldCameraSettings? settings)
    {
        if (settings is { Modern: true } && session.State.World?.OrbitCamera is { Active: true } orbit && orbit.Free != (previous?.Free ?? settings.Free))
        {
            ShowSaveNotice(orbit.Free ? LocalizeAuthored("world.camera.free", "Camera — Free") : LocalizeAuthored("world.camera.auto", "Camera — Automatic"), 1.5);
        }
    }
}
