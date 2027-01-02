using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleFinalStage(int Hold = 0, int ExtraRoll = 0, byte Flags = 0, byte DrawFlags = 0)
{
    public const int PartCount = 6;

    public static Matrix4x4 FragmentRotation(int age, bool shrink)
    {
        Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateXyz(new((short)(age << 8), (short)(age << 7), 0));
        if (!shrink)
        {
            return rotation.Matrix;
        }
        int size = 4096 - age * 200;
        return Ff7BattleEffectMatrix.Scale(rotation, size, size, size).Matrix;
    }

    public int PartIndex(int index)
    {
        return index switch
        {
            0 or 1 => (DrawFlags & 2) == 0 ? index * 4 : -1,
            2 or 3 or 4 => (DrawFlags & 5) == 0 ? index - 1 : -1,
            5 => (DrawFlags & 1) == 0 ? 7 : -1,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }

    public BattleRotationWords Angles(int tick)
    {
        int passes = tick + 1 - Hold;
        return new((short)(passes * 8 & 4095), (short)(passes * 6 & 4095), (short)((passes * 4 + ExtraRoll) & 4095));
    }

    public Ff7BattleFinalStage Advance()
    {
        return this with { Hold = Hold + (Flags & 1), DrawFlags = Flags };
    }
}

public enum Ff7BattleSuperNovaIntroPart
{
    Sort,
    Fragments,
    Stars,
    Cosmos,
    Nebula,
    Chart
}

public readonly record struct Ff7BattleSuperNovaStar(short X, short Y, short Z, byte Tile, byte Palette);
public sealed record Ff7BattlePrimarySuperNovaIntro(Ff7BattleSuperNovaIntroPart Part, int Variant = 0, Ff7BattleSuperNovaStar[]? Stars = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySuperNovaIntroDraw(Ff7BattleSuperNovaIntroPart Part, int Frame, int Variant, Ff7BattleSuperNovaStar[]? Stars = null) : Ff7BattlePrimaryDraw
{
    public (int Age, int OffsetZ) Fragment(int rank)
    {
        int launch = rank / 2;
        int moving = rank < 80 ? Math.Max(0, Frame - launch) : 0;
        return moving == 0 ? (0, 0) : (moving + 1, -30 * (launch + 1) * moving);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static void StartSuperNovaIntro(PrimaryPass pass, int owner, int time)
    {
        switch (time)
        {
            case 1:
                pass.Allocate(new Ff7BattlePrimarySuperNovaIntro(Ff7BattleSuperNovaIntroPart.Sort) { Owner = owner });
                break;
            case 20:
                pass.Allocate(new Ff7BattlePrimarySuperNovaIntro(Ff7BattleSuperNovaIntroPart.Fragments) { Owner = owner });
                Ff7BattleSuperNovaStar[] stars = CreateSuperNovaStars(pass.Context!);
                pass.Allocate(new Ff7BattlePrimarySuperNovaIntro(Ff7BattleSuperNovaIntroPart.Stars, Stars: stars) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimarySuperNovaIntro(Ff7BattleSuperNovaIntroPart.Cosmos) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimarySuperNovaIntro(Ff7BattleSuperNovaIntroPart.Nebula) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimarySuperNovaIntro(Ff7BattleSuperNovaIntroPart.Nebula, 1) { Owner = owner });
                break;
            case 110:
                pass.Allocate(new Ff7BattlePrimarySuperNovaIntro(Ff7BattleSuperNovaIntroPart.Chart) { Owner = owner });
                break;
        }
    }

    private static Ff7BattleSuperNovaStar[] CreateSuperNovaStars(Ff7BattlePrimaryContext context)
    {
        Ff7BattleSuperNovaStar[] stars = new Ff7BattleSuperNovaStar[200];
        for (int i = 0; i < stars.Length; i++)
        {
            short radius = (short)(10000 + context.NextCrt() % 20000);
            BattleRotationWords rotation = new((short)(context.NextCrt() & 4095), (short)(context.NextCrt() & 4095), 0);
            Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Transform(new(0, 0, radius), Ff7BattleEffectMatrix.RotateXyz(rotation));
            stars[i] = new(point.X, point.Y, point.Z, (byte)(context.NextCrt() % 5), (byte)(context.NextCrt() % 3));
        }
        return stars;
    }

    private static Ff7BattlePrimaryCallback? ExecuteSuperNovaIntro(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimarySuperNovaIntro layer = (Ff7BattlePrimarySuperNovaIntro)callback;
        int age = layer.Age;
        int variant = layer.Variant;
        int end = 1377 - 20;
        switch (layer.Part)
        {
            case Ff7BattleSuperNovaIntroPart.Sort:
                // Initialization and three groups of 64 face ranks precede the first displaced face.
                return age == 3 ? null : layer with { Age = age + 1 };
            case Ff7BattleSuperNovaIntroPart.Fragments:
                pass.FinalStage = pass.FinalStage with { ExtraRoll = (pass.FinalStage.ExtraRoll + 4) & 4095 };
                variant = pass.FinalStage.Angles(pass.Tick).Z;
                end = 59;
                break;
            case Ff7BattleSuperNovaIntroPart.Chart:
                variant = ExpandEffectBrightness(Ff7BattleSearchScopeEffect.Sine(age * 34) * 128 >> 12);
                end = 59;
                break;
        }
        pass.Emit(new Ff7BattlePrimarySuperNovaIntroDraw(layer.Part, age, variant, layer.Stars));
        return age == end ? null : layer with { Age = age + 1 };
    }
}
