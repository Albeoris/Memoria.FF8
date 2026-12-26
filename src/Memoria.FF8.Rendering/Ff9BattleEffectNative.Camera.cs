using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

internal sealed partial class Ff9BattleEffectNative
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void StartCamera(nint sequence, int length, int offset, int projectionAdjustment);

    public static IReadOnlyList<float[]> CaptureCamera(Ff9Resources resources, Ff9Battle battle)
    {
        Ff9BattleEffectNative context = new(resources, battle);
        return context.RunModule(context.CameraTrack);
    }

    private IReadOnlyList<float[]> CameraTrack(nint module)
    {
        byte[] sequence = resources.BattleSequence(battle.Resources.Id).ToArray();
        if (sequence.Length < 8 || BinaryPrimitives.ReadInt16LittleEndian(sequence) != 4)
        {
            throw new InvalidDataException("Invalid battle camera sequence directory.");
        }
        int offset = BinaryPrimitives.ReadInt16LittleEndian(sequence.AsSpan(2));
        if ((uint)offset >= sequence.Length)
        {
            throw new InvalidDataException("Invalid battle camera table offset.");
        }

        Camera camera = Bind<Camera>(module, "SFX_UpdateCamera");
        Send send = Bind<Send>(module, "SFX_SendIntData");
        GCHandle handle = GCHandle.Alloc(sequence, GCHandleType.Pinned);
        try
        {
            Bind<StartCamera>(module, "SFX_StartPlungeCamera")(handle.AddrOfPinnedObject(), sequence.Length, offset, 0);
            List<float[]> track = [];
            while (track.Count < 4096)
            {
                float[] matrix = new float[13];
                Marshal.Copy(camera(0), matrix, 0, matrix.Length);
                if (callbackFailure != null)
                {
                    throw new InvalidDataException("Battle camera callback failed.", callbackFailure);
                }
                track.Add(matrix);
                if (send(10) == 1)
                {
                    Bind<Configure>(module, "SFX_InitBattle")(MakeScene());
                    send(11, 0);
                    float[] rest = new float[13];
                    Marshal.Copy(camera(0), rest, 0, rest.Length);
                    track.Add(rest);
                    return track;
                }
            }
            throw new InvalidDataException("Unterminated battle camera sequence.");
        }
        finally
        {
            handle.Free();
        }
    }
}
