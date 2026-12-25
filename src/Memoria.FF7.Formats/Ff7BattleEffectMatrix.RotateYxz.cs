namespace Memoria.FF7.Formats;

internal static partial class Ff7BattleEffectMatrix
{
    public static Ff7BattleSearchScopeBasis FaceCameraXZ(Ff7BattleBraverPoint point, SceneCameraPlacement camera)
    {
        (short cosine, short sine, short vertical) = FacingXZ(camera.Position - point.Position);
        return new(new(cosine, 0, (short)-sine), new(0, vertical, 0), new(sine, 0, cosine));
    }

    public static (short Cosine, short Sine, short Vertical) FacingXZ(System.Numerics.Vector3 delta)
    {
        (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(delta with { Y = 0 }, out _);
        int cross = -x;
        int magnitude = (int)Math.Sqrt((cross * cross >> 12) * 4096);
        int angle = (int)(Math.Atan2(magnitude, -z) * 2048 / Math.PI);
        int axis = Ff7BattleSearchScopeEffect.NormalizeComponents(new(0, cross, 0), out _).Y;
        int sine = axis * Ff7BattleSearchScopeEffect.Sine(angle) >> 12;
        int cosine = Ff7BattleSearchScopeEffect.Sine(angle + 1024);
        int square = axis * axis >> 12;
        int vertical = square + ((4096 - square) * cosine >> 12);
        return ((short)cosine, (short)sine, (short)vertical);
    }

    public static Ff7BattleSearchScopeBasis RotateYxz(BattleRotationWords rotation)
    {
        (float sx, float cx) = Trig(rotation.X);
        (float sy, float cy) = Trig(rotation.Y);
        (float sz, float cz) = Trig(rotation.Z);
        float sxsy = (float)((double)sx * sy);
        float sxcy = (float)((double)sx * cy);
        (short x, short y, short z) = YxzRight(cx, sy, cy, sz, cz, sxsy, sxcy);
        return new(
            new(x, y, z),
            new(Word((float)((double)sxsy * cz - (double)cy * sz)), Word((float)((double)cx * cz)), Word((float)((double)sy * sz + (double)sxcy * cz))),
            new(Word((float)((double)sy * cx)), Word(-sx), Word((float)((double)cy * cx))));
    }

    public static (short X, short Y, short Z) RotateYxzRight(BattleRotationWords rotation)
    {
        (float sx, float cx) = Trig(rotation.X);
        (float sy, float cy) = Trig(rotation.Y);
        (float sz, float cz) = Trig(rotation.Z);
        return YxzRight(cx, sy, cy, sz, cz, (float)((double)sx * sy), (float)((double)sx * cy));
    }

    private static (short X, short Y, short Z) YxzRight(float cx, float sy, float cy, float sz, float cz, float sxsy, float sxcy)
    {
        return new(Word((float)((double)cy * cz + (double)sxsy * sz)), Word((float)((double)cx * sz)), Word((float)((double)sxcy * sz - (double)sy * cz)));
    }
}
