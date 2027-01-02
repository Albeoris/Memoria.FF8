using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryTimeDamageController(int Target, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;

public readonly record struct Ff7BattleTimeDamageVertex(int X, int Y, int U, int V);

public sealed record Ff7BattlePrimaryTimeDamageDraw(Ff7BattleBraverPoint Origin, int Frame) : Ff7BattlePrimaryDraw
{
    public const int Segments = 16;
    public const int Radius = 60;
    public const int VertexCount = (Segments + 1) * Segments;
    public bool UsesCapture => Frame < 35;
    public bool SolidHands => Frame is >= 10 and < 35;
    public int Intensity => Frame < 10 ? Frame * 128 / 10 : 128 - Math.Max(0, Frame - 35) * 128 / 10;
    public int OrbitRadius => Math.Min(Frame, 10) * 100 + Math.Max(0, Frame - 35) * 400;

    public void BuildGrid(Span<Ff7BattleTimeDamageVertex> vertices, int focal)
    {
        int height = Frame switch
        {
            < 10 => Frame * 150,
            < 15 => 1500,
            < 20 => (20 - Frame) * 300,
            _ => 0
        };
        int ripple = Math.Clamp(Frame - 15, 0, 5) * 512 / 5 - Math.Max(0, Frame - 35) * 512 / 10;
        for (int ring = 0; ring <= Segments; ring++)
        {
            int radius = Radius * ring / Segments;
            int slope = ((Radius - radius) << 12) / Radius;
            int depth = (slope * slope >> 12) * height >> 12;
            for (int segment = 0; segment < Segments; segment++)
            {
                int angle = segment << 8;
                int u = Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12;
                int v = Ff7BattleSearchScopeEffect.Sine(angle + 1024) * radius >> 12;
                int x = u * focal / (focal + depth);
                int y = v * focal / (focal + depth);
                if (ripple > 0 && ring < Segments)
                {
                    int phase = (int)Math.Sqrt(x * x + y * y) * 100 - Frame * 512;
                    int scale = 4096 + (Ff7BattleSearchScopeEffect.Sine(phase) * ripple >> 12);
                    x = x * scale >> 12;
                    y = y * scale >> 12;
                }
                vertices[ring * Segments + segment] = new(x, y, u, v);
            }
        }
    }

    public void BuildOrbit(Span<Vector2> points, int ring, int focal)
    {
        int age = Math.Min(Frame, 35);
        Matrix4x4 basis = Ff7BattleEffectMatrix.ScaledYxzMatrix(new((short)(16 * age), (short)(192 * age), (short)(ring * 512 + 64 * age)), 4096);
        int radius = OrbitRadius;
        for (int i = 0; i < Segments; i++)
        {
            int angle = i << 8;
            Vector3 local = new(Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12, Ff7BattleSearchScopeEffect.Sine(angle * 4) * radius >> 15, Ff7BattleSearchScopeEffect.Sine(angle + 1024) * radius >> 12);
            Vector3 p = Vector3.TransformNormal(local, basis);
            float scale = focal / Math.Max(1f, 5 * focal + p.Z);
            points[i] = new((int)(p.X * scale), (int)(p.Y * scale));
        }
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleBraverPoint TimeDamageSoundOrigin = new(0, 0, 0);

    public static Ff7BattlePrimaryState ScheduleTimeDamage(Ff7BattlePrimaryState state, ushort targets, Vector3 origin, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryTimeDamageController(BitOperations.TrailingZeroCount(targets), Ff7BattleBraverPoint.At(origin)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteTimeDamage(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryTimeDamageController clock = (Ff7BattlePrimaryTimeDamageController)callback;
        switch (clock.Age)
        {
            case 0:
                pass.FadeTo(1024, 4);
                break;
            case 4:
                pass.PositionedSounds.Add(new(385, -1, 64, Point: TimeDamageSoundOrigin));
                break;
            case 39:
                pass.Contact(clock.Target);
                break;
            case 50:
                pass.FadeTo(0, 4);
                return null;
        }
        if (clock.Age is >= 4 and < 49)
        {
            pass.Emit(new Ff7BattlePrimaryTimeDamageDraw(clock.Origin, clock.Age - 4));
        }
        return clock with { Age = clock.Age + 1 };
    }
}
