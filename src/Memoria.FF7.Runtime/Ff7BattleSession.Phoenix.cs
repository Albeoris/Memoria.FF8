using System.Numerics;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    internal static Ff7BattleCameraView PhoenixCamera(Ff7BattleCameraView previous, int sign, ushort? focalLength)
    {
        // Phoenix reads a cleared joint in the earlier matrix layout.
        // Rebuild its origin through the previous quantized view and inverse rotation.
        Vector3 eye = previous.Position.ToVector();
        Vector3 forward = Normalize(previous.Focus.ToVector() - eye);
        if (forward.Z == 0)
        {
            forward.Z = 1;
        }
        Vector3 right = Normalize(Vector3.Cross(forward, -Vector3.UnitY));
        Vector3 up = Normalize(Truncate(Vector3.Cross(forward, right) / 4096));
        Vector3 translation = Truncate(new Vector3(Vector3.Dot(right, eye), Vector3.Dot(up, eye), Vector3.Dot(forward, eye)) / 4096);
        Vector3 origin = Truncate((right * translation.X + up * translation.Y + forward * translation.Z) / 4096);
        Ff7BattleCameraPoint position = new((short)origin.X, (short)(origin.Y - 800), (short)(origin.Z + 1500 * sign));
        Ff7BattleCameraPoint focus = new((short)origin.X, (short)(origin.Y + 200), (short)origin.Z);
        return new(position, focus) { FocalLength = focalLength };

        static Vector3 Normalize(Vector3 value)
        {
            float length = value.Length();
            return length == 0 ? default : Truncate(value * (4096 / length));
        }

        static Vector3 Truncate(Vector3 value) => new((int)value.X, (int)value.Y, (int)value.Z);
    }
}
