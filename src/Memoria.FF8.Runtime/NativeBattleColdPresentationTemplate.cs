using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime;

/// <summary>Detached native loader state shared by presentations from the same authenticated image.</summary>
public sealed class NativeBattleColdPresentationTemplate
{
    private NativeBattleColdPresentationTemplate(NativeBattleRetainedMemory retained, string executableHash)
    {
        Retained = retained;
        ExecutableHash = executableHash;
    }

    public string ExecutableHash { get; }
    internal NativeBattleRetainedMemory Retained { get; }

    public static NativeBattleColdPresentationTemplate Prepare(NativeBattleRetainedMemory loaderState)
    {
        ArgumentNullException.ThrowIfNull(loaderState);
        if (loaderState.ColdExecutableSha256 is not { } hash || !NativeFieldRuntimeProfile.IsSupportedImage(hash))
        {
            throw new NotSupportedException("A cold presentation template requires an authenticated native image.");
        }
        RuntimeHelpers.RunClassConstructor(typeof(NativeBattleCinematicDispatch).TypeHandle);
        return new(NativeBattleStorageSnapshots.Capture(loaderState), hash);
    }
}
