using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

internal sealed partial class Ff9BattleEffectNative
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void StartCamera(nint sequence, int length, int offset, int projectionAdjustment);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SkipCamera(int skip);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SendPosition(int command, int slot, float x, float y, float z);

    internal const int WipeFrames = 32;
    private bool cameraTransition;
    private int? victoryTransitionFrame;

    private float[] ReadCamera(Camera camera, float[]? matrix = null)
    {
        nint address = camera(0);
        CheckCallback();
        matrix ??= new float[13];
        Ff9BattleEffectBuffer.Require(address, matrix.Length * sizeof(float));
        Marshal.Copy(address, matrix, 0, matrix.Length);
        foreach (float component in matrix)
        {
            if (!float.IsFinite(component))
            {
                throw new InvalidDataException("A battle camera returned a non-finite transform.");
            }
        }
        return matrix;
    }

    public static (IReadOnlyList<BattleCameraSample> Samples, int FadeStart) CaptureVictoryCamera(Ff9Battle battle)
    {
        Ff9BattleEffectNative context = new(battle.Resources.Assets, battle, battle.Rig);
        IReadOnlyList<BattleCameraSample> samples = context.RunModule(module => context.ActionTrack(module, 2, null, victory: true));
        return (samples, context.victoryTransitionFrame ?? throw new InvalidDataException("The victory camera did not signal the end of the sequence."));
    }

    public static IReadOnlyList<BattleCameraSample> CaptureActionCamera(Ff9Battle battle, int camera, BattleCommandTiming? timing)
    {
        Ff9BattleEffectNative context = new(battle.Resources.Assets, battle, battle.Rig);
        return context.RunModule(module => context.ActionTrack(module, camera, timing));
    }

    private IReadOnlyList<BattleCameraSample> ActionTrack(nint module, int number, BattleCommandTiming? timing, bool victory = false)
    {
        // The native camera resolves shots in the battle's own sequence file.
        // Select the action after the opening has released the camera controller.
        CameraTrack(module);
        cameraTransition = false;
        Camera camera = Bind<Camera>(module, "SFX_UpdateCamera");
        Send send = Bind<Send>(module, "SFX_SendIntData");
        Ff9BattleEffectSequence? sequence = battle.Performance?.Sequence;
        if (timing == null)
        {
            send(3, number, number == 2 ? 150 : 0);
        }
        else
        {
            Actor[] targets = actors.Values.Where(actor => (actor.Unit.Mask & timing.TargetMask) != 0).ToArray();
            if (targets.Length == 0)
            {
                throw new InvalidDataException($"Camera {number} requires an action target.");
            }
            int owner = 1 << timing.Slot;
            float x = MathF.Truncate(targets.Average(target => target.Position.X));
            float z = MathF.Truncate(targets.Average(target => target.Position.Z));
            Bind<SendPosition>(module, "SFX_SendFloatData")(1, 0, x, 0, z);
            send(1, owner);
            send(2, targets[0].Unit.Mask);
            cameraNumber = number;
            send(4, owner);
        }

        // A shot can outlive the issuing script command. Keep only changes to
        // the view, holding the final transform until the next camera request.
        List<BattleCameraSample> samples = [];
        float[] matrix = new float[13];
        for (int tick = 0; tick < 4096; tick++)
        {
            if (sequence != null && timing != null)
            {
                int local = battle.Frame + tick - timing.Start;
                actors[1 << timing.Slot].SequencePose = local < sequence.Count ? sequence[local] : null;
                if (sequence.AnimationEnds.Contains(local))
                {
                    send(7);
                }
            }

            ReadCamera(camera, matrix);
            if (samples.Count == 0 || !matrix.AsSpan().SequenceEqual(samples[^1].Matrix))
            {
                samples.Add(new BattleCameraSample(victory ? tick : battle.Frame + tick, matrix));
                matrix = new float[13];
            }
            if (victory && cameraTransition)
            {
                victoryTransitionFrame ??= tick;
                if (tick >= victoryTransitionFrame + WipeFrames)
                {
                    break;
                }
            }
        }
        return samples;
    }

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
            if (battle.RandomEncounter && battle.Configuration.Settings.SkipBattleCamera)
            {
                Bind<SkipCamera>(module, "SFX_SkipCameraAnimation")(-1);
            }
            List<float[]> track = [];
            while (track.Count < 4096)
            {
                track.Add(ReadCamera(camera));
                if (send(10) == 1)
                {
                    Bind<Configure>(module, "SFX_InitBattle")(MakeScene(battle));
                    send(11, 0);
                    track.Add(ReadCamera(camera));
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
