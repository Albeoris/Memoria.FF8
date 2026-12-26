namespace Memoria.FF7.Formats;

public enum Ff7BattleSuperNovaPlanetPart
{
    FormulaRow,
    Formula,
    Caption,
    Galaxy,
    Comet,
    Planet,
    Sort,
    Flash,
    Saturn,
    Ring,
    Ice,
    Burst,
    Jupiter
}

public readonly record struct Ff7BattleSuperNovaRankPoint(int X, int Y, int Z);

public sealed record Ff7BattleSuperNovaRanking(Ff7BattleSuperNovaRankPoint First = default, Ff7BattleSuperNovaRankPoint Second = default, Ff7BattleSuperNovaRankPoint Third = default, Ff7BattleSuperNovaRankPoint Fourth = default, Ff7BattleSuperNovaRankPoint Fifth = default)
{
    internal Ff7BattleSuperNovaRanking WithSample(int pass, Ff7BattleSuperNovaRankPoint point)
    {
        return pass switch
        {
            1 => this with { First = point },
            2 => this with { Second = point },
            3 => this with { Third = point },
            4 => this with { Fourth = point },
            5 => this with { Fifth = point },
            _ => throw new ArgumentOutOfRangeException(nameof(pass))
        };
    }
}

public sealed record Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart Part, int Resource, Ff7BattleBraverPoint Position, int Frame = 0, int Duration = 0, Ff7BattleBraverPoint? Step = null, Ff7BattleBraverPoint? FirstScale = null, Ff7BattleBraverPoint? LastScale = null, Ff7BattleSuperNovaRanking? Ranking = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySuperNovaPlanetDraw(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis = null, int Frame = 0, byte Weight = 255, int Scale = 4096, Ff7BattleSuperNovaRanking? Ranking = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static void TickSuperNovaPlanets(PrimaryPass pass, int owner, int elapsed)
    {
        switch (elapsed)
        {
            case 0:
            case 50:
                pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.FormulaRow, elapsed == 0 ? 50 : 52, new(0, 0, 0)) { Owner = owner });
                break;
            case 75:
                pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Formula, 51, new(-700, -400, 4000)) { Owner = owner });
                AddSuperNovaComet(pass, owner, new(0, -5000, -10000), new(-1, 27, -54), 90, new(4096, 4096, 0), new(4096, 4096, 4096));
                break;
            case 105:
                pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Formula, 53, new(0, 100, 4000)) { Owner = owner });
                break;
            case 165:
                pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Galaxy, 47, new(0, 0, -20000)) { Owner = owner });
                AddSuperNovaComet(pass, owner, new(-150, -2550, -14900), new(-1, 27, -54), 90, new(4096, 4096, 4096), new(0, 0, 0));
                break;
            case 320:
                AddSuperNovaPlanet(pass, owner, 1);
                AddSuperNovaComet(pass, owner, new(0, 0, 12000), new(0, 0, -240), 85, new(16128, 16128, 16128), new(0, 0, 0));
                break;
            case 340:
                AddSuperNovaCaption(pass, owner, 0);
                break;
            case 370:
                pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Flash, 11, new(0, 0, 0)) { Owner = owner });
                break;
            case 405:
                pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Saturn, 3, new(0, 0, 0)) { Owner = owner });
                AddSuperNovaCaption(pass, owner, 1);
                break;
            case 455:
                StartSuperNovaRing(pass, owner);
                break;
        }
    }

    private static void AddSuperNovaCaption(PrimaryPass pass, int owner, int frame)
    {
        pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Caption, 46, new(500, 200, 4000), frame) { Owner = owner });
    }

    private static void AddSuperNovaComet(PrimaryPass pass, int owner, Ff7BattleBraverPoint start, Ff7BattleBraverPoint step, int duration, Ff7BattleBraverPoint firstScale, Ff7BattleBraverPoint finalScale)
    {
        pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Comet, 48, start, Duration: duration, Step: step, FirstScale: firstScale, LastScale: finalScale) { Owner = owner });
    }

    private static void AddSuperNovaPlanet(PrimaryPass pass, int owner, int resource)
    {
        if (resource == 9)
        {
            pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Jupiter, 9, new(0, 0, 0)) { Owner = owner });
            return;
        }
        short z = resource switch
        {
            1 => 0,
            28 => 900,
            29 => 1650,
            _ => throw new InvalidDataException("Unknown FFVII Super Nova planet.")
        };
        Ff7BattleBraverPoint point = new(0, 0, z);
        int slot = pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Planet, resource, point) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Sort, resource, point, Frame: slot) { Owner = owner });
    }

    private static void StartSuperNovaRing(PrimaryPass pass, int owner)
    {
        // The large ring retains its callback even though the draw packet has no model.
        pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Ring, 0, new(0, 0, 0)) { Owner = owner });
        Ff7BattleSearchScopeBasis roll = Ff7BattleEffectMatrix.RotateXyz(new(0, 0, 256));
        Ff7BattleBraverPoint center = Ff7BattleEffectMatrix.Transform(new(2000, 0, 0), roll);
        pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Ring, 4, center with { Z = 2000 }) { Owner = owner });
        Func<int> random = pass.Context!.NextCrt;
        for (int index = 0; index < 32; index++)
        {
            Ff7BattleBraverPoint local = new((short)(index * 130 - 580), (short)(2 * (random() % 500) - 500), (short)(2 * (random() % 2500) + 1000));
            Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Transform(local, roll);
            // The packet stores three angles, but drawing reads the separate burst slot's rotation.
            _ = random();
            _ = random();
            _ = random();
            pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Ice, 5 + random() % 3, point, Duration: 45 + index * 24 / 16) { Owner = owner });
        }
        Ff7BattleBraverPoint start = Ff7BattleEffectMatrix.Transform(new(-16492, 0, -4461), roll);
        Ff7BattleBraverPoint end = Ff7BattleEffectMatrix.Transform(new(25600, 0, 16000), roll);
        Ff7BattleBraverPoint scale = new(20224, 20224, 32256);
        AddSuperNovaComet(pass, owner, start, Ff7BattleEffectMatrix.ProjectileStep(start, end, 95), 95, scale, scale);
    }

    private static Ff7BattlePrimaryCallback? ExecuteSuperNovaPlanet(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimarySuperNovaPlanet layer = (Ff7BattlePrimarySuperNovaPlanet)callback;
        int age = layer.Age;
        int resource = layer.Resource;
        Ff7BattleBraverPoint point = layer.Position;
        int lifetime;
        switch (layer.Part)
        {
            case Ff7BattleSuperNovaPlanetPart.FormulaRow:
            {
                bool sliding = resource == 50;
                int interval = sliding ? 10 : 5;
                int frame = age / interval;
                if (age % interval == 0)
                {
                    Ff7BattleBraverPoint origin = sliding ? new(-3000, (short)(100 * frame - 800), 4000) : new(200, (short)(140 * frame - 300 + (frame == 3 ? 140 : 0)), 4000);
                    pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Formula, resource, origin, frame) { Owner = layer.Owner });
                }
                lifetime = 3 * interval + 1;
                break;
            }
            case Ff7BattleSuperNovaPlanetPart.Formula when resource == 50:
            {
                int phase = age + layer.Frame * 10;
                int brightness = WaveCosine(20 * phase) * 256 >> 12;
                pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, Frame: layer.Frame, Weight: ExpandEffectBrightness(brightness)));
                if (age < 8)
                {
                    int speed = layer.Step?.X ?? 350;
                    layer = layer with { Position = point with { X = (short)(point.X + speed) }, Step = new((short)(speed - speed / 8), 0, 0) };
                }
                lifetime = 50 - layer.Frame * 10;
                break;
            }
            case Ff7BattleSuperNovaPlanetPart.Formula:
            case Ff7BattleSuperNovaPlanetPart.Caption:
            {
                int brightness = Ff7BattleSearchScopeEffect.Sine(68 * age) * (resource == 46 ? 512 : 128) >> 12;
                pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, Frame: layer.Frame, Weight: ExpandEffectBrightness(brightness), Scale: resource == 46 ? 2048 : 4096));
                lifetime = 30;
                break;
            }
            case Ff7BattleSuperNovaPlanetPart.Galaxy:
            {
                Ff7BattleSearchScopeBasis local = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(-8 * age), 2048));
                Ff7BattleSearchScopeBasis outer = Ff7BattleEffectMatrix.RotateYxz(new((short)(256 - 3 * age), 0, (short)(2 * age)));
                int scale = Math.Min(90, age) * 24576 / 90;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(local, outer), scale, scale, scale);
                pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, basis));
                lifetime = 135;
                break;
            }
            case Ff7BattleSuperNovaPlanetPart.Comet:
                EmitSuperNovaComet(pass, layer);
                layer = layer with { Position = Ff7BattleEffectMatrix.Add(point, layer.Step!) };
                lifetime = layer.Duration;
                break;
            case Ff7BattleSuperNovaPlanetPart.Sort:
            {
                if (resource != 1 && age > 0)
                {
                    if (pass.Slots[layer.Frame] is not Ff7BattlePrimarySuperNovaPlanet planet || pass.Context?.SuperNovaProjection is not { } projection)
                    {
                        throw new InvalidDataException("FFVII Super Nova is missing the planet projection.");
                    }
                    var (orbit, focus) = projection();
                    Ff7BattleSuperNovaRankPoint sum = new(orbit.X + focus.X, orbit.Y + focus.Y, orbit.Z + focus.Z);
                    pass.Slots[layer.Frame] = planet with { Ranking = (planet.Ranking ?? new()).WithSample(age, sum) };
                }
                lifetime = resource == 1 ? 9 : 6;
                break;
            }
            case Ff7BattleSuperNovaPlanetPart.Planet:
            {
                int scale = resource == 1 ? 8192 : 1024;
                int yaw = resource switch { 28 => 3072, 29 => 2048, _ => 0 };
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)yaw, 0));
                int time = Math.Max(0, age - (resource == 1 ? 50 : 30));
                pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale), time, Ranking: time == 0 ? null : layer.Ranking));
                lifetime = resource == 1 ? 83 : 90;
                break;
            }
            case Ff7BattleSuperNovaPlanetPart.Flash:
            {
                int sine = Ff7BattleSearchScopeEffect.Sine(age * 34);
                pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, Weight: Ff7BattleStageFade.Alpha((short)sine), Scale: sine * 3));
                lifetime = 30;
                break;
            }
            case Ff7BattleSuperNovaPlanetPart.Saturn:
            case Ff7BattleSuperNovaPlanetPart.Ring:
            {
                bool saturn = layer.Part == Ff7BattleSuperNovaPlanetPart.Saturn;
                if (resource != 0)
                {
                    int scale = saturn ? 8192 : 20224;
                    Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateZyx(new(0, 2048, 256)), scale, scale, scale);
                    pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, basis));
                    if (saturn)
                    {
                        pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(2, point, basis));
                    }
                }
                lifetime = saturn ? 48 : 95;
                break;
            }
            case Ff7BattleSuperNovaPlanetPart.Ice:
                pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, Scale: 5888));
                lifetime = layer.Duration;
                if (age + 1 == lifetime)
                {
                    pass.Allocate(new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Burst, 8, point, Duration: 96 - lifetime) { Owner = layer.Owner });
                }
                break;
            case Ff7BattleSuperNovaPlanetPart.Burst:
                pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, Scale: layer.Frame));
                layer = layer with { Frame = layer.Frame + (4096 - layer.Frame) / 4 };
                lifetime = layer.Duration;
                break;
            case Ff7BattleSuperNovaPlanetPart.Jupiter:
            {
                int scale = Math.Min(age, 70) * 16384 / 70 + Math.Max(0, age - 70) * 128;
                int morph = age <= 70 ? 0 : 256 - (256 >> Math.Min(8, age - 70));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateZyx(new(0, 2048, 0)), scale, scale, scale);
                pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(resource, point, basis, Math.Min(morph, 255)));
                lifetime = 139;
                break;
            }
            default:
                throw new InvalidDataException("Unknown FFVII Super Nova planet phase.");
        }

        return age + 1 == lifetime ? null : layer with { Age = age + 1 };
    }

    private static void EmitSuperNovaComet(PrimaryPass pass, Ff7BattlePrimarySuperNovaPlanet layer)
    {
        int age = layer.Age;
        Ff7BattleBraverPoint first = layer.FirstScale!;
        Ff7BattleBraverPoint last = layer.LastScale!;
        Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(layer.Step!);
        int x = first.X + (last.X - first.X) * age / layer.Duration;
        int y = first.Y + (last.Y - first.Y) * age / layer.Duration;
        int z = first.Z + (last.Z - first.Z) * age / layer.Duration;
        Emit(age * 32, x, y, z);
        Emit(-age * 32, x - x / 3, y - y / 3, z - z / 3);

        void Emit(int roll, int sx, int sy, int sz)
        {
            Ff7BattleSearchScopeBasis local = Ff7BattleEffectMatrix.RotateYxz(new(2048, 0, (short)roll));
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(local, aim), sx, sy, sz);
            pass.Emit(new Ff7BattlePrimarySuperNovaPlanetDraw(48, layer.Position, basis, Weight: 64));
        }
    }
}
