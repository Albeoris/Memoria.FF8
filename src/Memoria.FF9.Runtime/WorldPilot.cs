using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class WorldState
{
    public bool ConfirmDestination { get; set; }
    public bool AcceptDestination { get; set; }
    public int PilotDestination { get; set; } = -1;
    public bool PilotAligned { get; set; }
    public bool PilotCameraLock { get; set; }
    public float PilotPreviousSpeed { get; set; }

    internal void ValidatePilot(WorldResources world, ulong flags)
    {
        if (ConfirmDestination && (MapMode != WorldMapMode.Full || Destination < 0 || MapMarkersHidden) ||
            PilotDestination < -1 || PilotDestination >= 0 && !world.HasDestination(PilotDestination, flags) ||
            (ConfirmDestination || PilotDestination >= 0) && Control is not (8 or 9) ||
            !float.IsFinite(PilotPreviousSpeed) || PilotPreviousSpeed is < 0 or > 10000)
        {
            throw new InvalidDataException("Invalid world flight destination.");
        }
    }

    internal void StartPilot(int id)
    {
        if (Control is not (8 or 9) || (uint)id >= 64)
        {
            throw new InvalidDataException("An airship and a selected world destination are required.");
        }
        PilotDestination = id;
        PilotCameraLock = CameraLocked;
        PilotAligned = false;
        PilotPreviousSpeed = 10000;
    }

    internal void StopPilot()
    {
        if (PilotDestination >= 0)
        {
            CameraLocked = PilotCameraLock;
        }
        PilotDestination = -1;
        PilotAligned = false;
        PilotPreviousSpeed = 0;
    }

    /// <summary>Turn toward the nearest wrapped copy, then coast at the installed approach speed until arrival or overshoot.</summary>
    internal void FlyTo(WorldResources world, Vector3 position, int facing, ref float turn, ref float speed)
    {
        Vector2 delta = world.Destinations[PilotDestination].Target - new Vector2(position.X, position.Z);
        delta.X = Wrap(delta.X, WorldGrid.Width * WorldGrid.FixedPointScale);
        delta.Y = Wrap(delta.Y, WorldGrid.Depth * WorldGrid.FixedPointScale);
        if (!PilotAligned)
        {
            int target = (int)MathF.Round(MathF.Atan2(-delta.X, -delta.Y) * (2048 / MathF.PI));
            int difference = ((target - facing + 2048) & 4095) - 2048;
            if (Math.Abs(difference) > 20)
            {
                turn = Math.Sign(difference) * 20;
            }
            else
            {
                PilotAligned = true;
            }
            return;
        }

        speed = Math.Min(400, delta.Length() / 32);
        if (speed < 50 || speed > PilotPreviousSpeed)
        {
            StopPilot();
        }
        else
        {
            PilotPreviousSpeed = speed;
        }

        static float Wrap(float offset, float span) => offset > span / 2 ? offset - span : offset < -span / 2 ? offset + span : offset;
    }
}
