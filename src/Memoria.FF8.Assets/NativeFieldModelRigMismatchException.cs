namespace Memoria.FF8.Assets;

public sealed class NativeFieldModelRigMismatchException(int animation, int tracks, int bones) : IOException($"Animation {animation} has {tracks} tracks for a {bones}-bone model.")
{
    public int? ModelIndex { get; internal set; }
}
