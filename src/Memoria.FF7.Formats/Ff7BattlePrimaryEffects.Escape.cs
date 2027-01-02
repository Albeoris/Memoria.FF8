using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleEscapePoint(short X, short Y);

public readonly record struct Ff7BattleEscapeTile(short Pitch, short Yaw, short Roll, short X, short Y, short Z)
{
    public Matrix4x4 Transform(int frame, int centerX, int centerY, int focal)
    {
        int z = focal * 4;
        int velocity = Z;
        for (int i = 0; i <= frame; i++)
        {
            z += velocity;
            velocity -= velocity >> 4;
        }

        // Translation advances before submission and rotation advances after submission.
        Matrix4x4 rotation = BattleRigidPose.Rotation(new((short)(Pitch * frame), (short)(Yaw * frame), (short)(Roll * frame)));
        int steps = frame + 1;
        return new(
            Scale(rotation.M11), Scale(rotation.M12), Scale(rotation.M13), 0,
            Scale(rotation.M21), Scale(rotation.M22), Scale(rotation.M23), 0,
            Scale(rotation.M31), Scale(rotation.M32), Scale(rotation.M33), 0,
            centerX * 4 + X * steps, centerY * 4 + Y * steps + 2 * frame * steps, z, 1);

        static float Scale(float value) => (int)(value * 4096) / 1024f;
    }
}

public sealed record Ff7BattlePrimaryEscapeController(ImmutableArray<Ff7BattleEscapeTile> Tiles) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEscapeHide : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEscapeDraw(ImmutableArray<Ff7BattleEscapeTile> Tiles, int Frame) : Ff7BattlePrimaryDraw
{
    public const int Columns = 40;
    public const int Rows = 21;
    public const int VertexCount = (Columns + 1) * (Rows + 1);

    public void BuildGrid(Span<Ff7BattleEscapePoint> points)
    {
        if (points.Length < VertexCount || Tiles.Length != Rows * Columns || (uint)Frame >= 60)
        {
            throw new InvalidDataException("Invalid FFVII Escape grid or callback age.");
        }
        int age = Math.Min(29, Frame);
        int amplitude = (age + 1) * 24;
        int index = 0;
        for (int row = 0; row <= Rows; row++)
        {
            int y = row * 8 - 120;
            for (int column = 0; column <= Columns; column++)
            {
                int x = column * 8 - 160;
                int distance = (int)Math.Sqrt(x * x + y * y);
                int sine = Ff7BattleSearchScopeEffect.Sine(distance * 100 - age * 500);
                int scale = 4096 + amplitude + (sine * amplitude >> 12);
                points[index++] = new((short)(x * scale >> 12), (short)(y * scale >> 12));
            }
        }
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleEscape(Ff7BattlePrimaryState state, Func<int> random, int owner = 0)
    {
        const int rows = Ff7BattlePrimaryEscapeDraw.Rows;
        const int columns = Ff7BattlePrimaryEscapeDraw.Columns;
        ImmutableArray<Ff7BattleEscapeTile>.Builder tiles = ImmutableArray.CreateBuilder<Ff7BattleEscapeTile>(rows * columns);
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                short pitch = (short)((random() & 1023) - 512);
                short yaw = (short)((random() & 1023) - 512);
                short roll = (short)((random() & 1023) - 512);
                short x = (short)((random() & 3) + column * 2 - 42);
                short y = (short)((random() & 3) + row * 2 - 32);
                short z = (short)((random() & 127) - 128);
                tiles.Add(new(pitch, yaw, roll, x, y, z));
            }
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryEscapeController(tiles.MoveToImmutable()) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryEscapeHide { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteEscape(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryEscapeHide hide)
        {
            if (hide.Age == 0)
            {
                return hide with { Age = 1 };
            }
            pass.HideScene = true;
            return null;
        }
        Ff7BattlePrimaryEscapeController controller = (Ff7BattlePrimaryEscapeController)callback;
        if (controller.Age < 60)
        {
            pass.Emit(new Ff7BattlePrimaryEscapeDraw(controller.Tiles, controller.Age));
        }
        return controller.Age == 65 ? null : controller with { Age = controller.Age + 1 };
    }
}
