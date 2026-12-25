namespace Memoria.FF7.Formats;

internal static partial class Ff7BattleEffectMatrix
{
    public static Ff7BattleSearchScopeBasis RotateYxz(BattleRotationWords rotation)
    {
        (float sx, float cx) = Trig(rotation.X);
        (float sy, float cy) = Trig(rotation.Y);
        (float sz, float cz) = Trig(rotation.Z);
        float sxsy = (float)((double)sx * sy);
        float sxcy = (float)((double)sx * cy);
        return new(
            new(Word((float)((double)cy * cz + (double)sxsy * sz)), Word((float)((double)cx * sz)), Word((float)((double)sxcy * sz - (double)sy * cz))),
            new(Word((float)((double)sxsy * cz - (double)cy * sz)), Word((float)((double)cx * cz)), Word((float)((double)sy * sz + (double)sxcy * cz))),
            new(Word((float)((double)sy * cx)), Word(-sx), Word((float)((double)cy * cx))));
    }
}
