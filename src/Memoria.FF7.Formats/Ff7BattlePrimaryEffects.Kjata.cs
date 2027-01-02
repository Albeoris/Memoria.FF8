namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryKjata(Ff7BattleSummonSpace Space, Ff7BattleKjataStorm? Storm = null, Ff7BattleKjataEmber[]? Trail = null, int Next = 0, Ff7BattleKjataActor[]? Actors = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryKjataParticle(int Resource, Ff7BattleParticlePoint Position, int Scale, BattleRotationWords Rotation = default, Ff7BattleSummonSpace Space = default, bool Camera = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryKjataDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, int Fade = 0, int Frame = 0, Ff7BattleSearchScopeBasis? Basis = null, int DepthOffset = 0, int? VerticalScale = null, int? DepthScale = null, bool Camera = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryKjataFieldDraw(Ff7BattleSummonSpace Space, int Age, Ff7BattleKjataPoint[] Points, int Blend = 0, int Shade = 0, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleKjataPoint(short X, short Y, short Z, short Width, byte Parent, byte Tile);
public readonly record struct Ff7BattleKjataNode(Ff7BattleParticlePoint Position, byte Parent, byte Tile, byte Root, short Radius, short Width, short X, short Z, byte Pulse);
public readonly record struct Ff7BattleKjataRoot(short X, short Z, short RadiusAngle, short RadiusSpeed, short WidthAngle, short WidthSpeed);
public readonly record struct Ff7BattleKjataBranch(int Count, int Parent, int Remaining, Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity);
public sealed record Ff7BattleKjataStorm(Ff7BattleKjataRoot[] Roots, Ff7BattleKjataNode[] Nodes, Ff7BattleKjataBranch[] Branches, int Count, int Angle, Ff7BattleKjataPoint[]? Frozen = null);

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleKjata(Ff7BattlePrimaryState state, int targetZ, int yaw, int owner = 0)
    {
        return Schedule(state, new Ff7BattlePrimaryKjata(new(targetZ, yaw)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteKjata(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryKjataParticle particle)
        {
            return AdvanceKjataParticle(particle, pass);
        }
        if (callback is Ff7BattlePrimaryKjataBall ball)
        {
            return AdvanceKjataBall(ball, pass);
        }
        Ff7BattlePrimaryKjata main = (Ff7BattlePrimaryKjata)callback;
        int age = main.Age;
        if (age == 0)
        {
            pass.StageRed = pass.StageGreen = 64;
            pass.StageBlue = 0;
            pass.FadeTo(2560, 5);
        }
        if (age < 22)
        {
            int intensity = Math.Min(65535, (age + 1) * (65536 / 7)) - Math.Max(0, age - 11) * (65535 / 10);
            pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(intensity >> 8)));
        }
        if (age is >= 65 and <= 70)
        {
            KjataTint(pass, age - 65, (64, 64, 0), (0, 48, 128));
        }
        if (age == 230)
        {
            pass.FadeTo(0, 10);
        }
        Ff7BattleKjataStorm? storm = main.Storm;
        if (age is >= 5 and <= 49)
        {
            storm = AdvanceKjataStorm(main, pass);
        }
        else if (age is >= 50 and < 100)
        {
            if (age == 50)
            {
                storm = new([], [], [], 0, 0, KjataPoints(storm!));
            }
            pass.Emit(KjataField(main.Space, age, age < 80 ? storm!.Frozen! : []));
            if (age == 79)
            {
                storm = null;
            }
            if (age < 77 && (age & 1) != 0)
            {
                KjataFlash(pass, main.Owner);
            }
        }
        if (age is >= 90 and < 95)
        {
            Func<int> random = pass.Context!.NextCrt;
            for (int i = 0; i < 3; i++)
            {
                BattleRotationWords rotation = new((short)(256 + (random() & 1023)), (short)((random() & 4095) + main.Space.Yaw), 0);
                pass.Allocate(new Ff7BattlePrimaryKjataParticle(4, main.Space.World(0, -1000, 0), 16384, rotation) { Owner = main.Owner });
            }
        }
        if (age >= 95)
        {
            main = AdvanceKjataPhases(main, pass);
        }
        return age == 335 ? null : main with { Age = age + 1, Storm = storm };
    }

    private static Ff7BattlePrimaryKjataFieldDraw KjataField(Ff7BattleSummonSpace space, int age, Ff7BattleKjataPoint[] points)
    {
        if (age < 65)
        {
            int progress = (age - 50) * 4096 / 15;
            var basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)progress, 0));
            return new(space, age, points, SummonEase(progress, 0x3C0), Math.Max(progress - 2048, 0), basis);
        }
        if (age < 80)
        {
            int progress = (age - 65) * 4096 / 15;
            int angle = progress < 3072 ? 2048 - progress * 4096 / 3072 : 0;
            var basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)angle, 0));
            return new(space, age, points, 4096 - SummonEase(progress, -0x2FF), Math.Max(2048 - progress, 0), basis);
        }
        if (age < 100)
        {
            return new(space, age, []);
        }
        if (age < 120)
        {
            int progress = (age - 100) * 4096 / 20;
            var basis = Ff7BattleEffectMatrix.RotateYxz(new((short)progress, (short)(2 * progress), 0));
            return new(space, age, [], SummonEase(progress, 0x2FF), Math.Max(0, progress * 2 - 4096), basis);
        }
        return new(space, age, [], 4096 - SummonEase((age - 120) * 4096 / 25, -0x180));
    }

    private static void KjataTint(PrimaryPass pass, int tick, (int R, int G, int B) from, (int R, int G, int B) to)
    {
        int blend = Math.Min(4096, (tick + 1) * (4096 / 5));
        byte Value(int old, int next) => (byte)(old + ((next - old) * blend >> 12));
        pass.StageRed = Value(from.R, to.R);
        pass.StageGreen = Value(from.G, to.G);
        pass.StageBlue = Value(from.B, to.B);
    }

    private static Ff7BattlePrimaryKjataParticle? AdvanceKjataParticle(Ff7BattlePrimaryKjataParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        switch (particle.Resource)
        {
            case 2:
                if (age == 15)
                {
                    return null;
                }
                int fire = age * 4096 / 15;
                int transparency = age < 5 ? 4096 - age * 4096 / 5 : Math.Max(0, age - 10) * 4096 / 5;
                pass.Emit(new Ff7BattlePrimaryKjataDraw(2, particle.Position, fire * 2, transparency, Basis: KjataRotation(particle.Space, age * 80), VerticalScale: fire * 6144 >> 12));
                return particle with { Age = age + 1 };
            case 3 when !particle.Camera:
                if (age == 6)
                {
                    return null;
                }
                pass.Emit(new Ff7BattlePrimaryKjataDraw(3, particle.Position, Math.Min(2, age) * particle.Scale / 2, Math.Max(0, age - 2) * 1024));
                return particle with { Age = age + 1 };
            case 3:
                pass.Emit(new Ff7BattlePrimaryKjataDraw(3, particle.Position, age == 0 ? 0 : particle.Scale, age == 2 ? 2048 : 0, Camera: true));
                return age == 2 ? null : particle with { Age = age + 1 };
            case 4:
                int scale = Math.Min(age, 3) * 4096 / 3 * 4;
                int fade = Math.Max(0, age - 3) * 4096 / 3;
                pass.Emit(new Ff7BattlePrimaryKjataDraw(4, particle.Position, scale, fade, Basis: Ff7BattleEffectMatrix.RotateYxz(particle.Rotation), VerticalScale: 16384, DepthScale: 16384));
                return age == 5 ? null : particle with { Age = age + 1 };
            case 5:
                int radius = KjataBlastScale(particle.Scale + age);
                var point = particle.Space.World(particle.Position.X * radius >> 12, 0, (particle.Position.Z * radius >> 12) - 5000);
                pass.Emit(new Ff7BattlePrimaryKjataDraw(5, point, Math.Min(3, age) * 4096 / 3 * 2, Math.Max(0, age - 3) * 4096 / 5, Basis: particle.Space.World(Ff7BattleEffectMatrix.RotateYxz(particle.Rotation)), VerticalScale: 8192, DepthScale: 8192));
                return age == 7 ? null : particle with { Age = age + 1 };
            case 23:
                pass.Emit(new Ff7BattlePrimaryKjataDraw(23, particle.Position, particle.Scale, Frame: age, DepthOffset: 1000));
                return age == 7 ? null : particle with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown Kjata particle.");
        }
    }

    private static void KjataFlash(PrimaryPass pass, int owner)
    {
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleParticlePoint position = new((short)(random() % 400 - 200), (short)(random() % 400 - 200), 512);
        pass.Allocate(new Ff7BattlePrimaryKjataParticle(3, position, random() % 96 + 32, Camera: true) { Owner = owner });
    }

    private static Ff7BattleKjataStorm AdvanceKjataStorm(Ff7BattlePrimaryKjata main, PrimaryPass pass)
    {
        int age = main.Age;
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleKjataStorm storm = main.Storm is { } previous
            ? previous with { Roots = (Ff7BattleKjataRoot[])previous.Roots.Clone(), Nodes = (Ff7BattleKjataNode[])previous.Nodes.Clone(), Branches = age <= 16 ? (Ff7BattleKjataBranch[])previous.Branches.Clone() : [] }
            : new(new Ff7BattleKjataRoot[10], new Ff7BattleKjataNode[150], new Ff7BattleKjataBranch[10], 0, 0);
        int angle = storm.Angle;
        int count = storm.Count;
        if (age < 10)
        {
            for (int i = 0; i < 2; i++)
            {
                angle += 512 + (random() & 1023);
                int distance = random() % 700 + 100;
                short x = (short)(distance * Ff7BattleSearchScopeEffect.Sine(angle) >> 12);
                short z = (short)(distance * Ff7BattleSearchScopeEffect.Sine(angle + 1024) >> 12);
                storm.Branches[(age - 5) * 2 + i] = new(0, 0, 10, new(0, -10000, 0), new(x, 1000, z));
            }
        }
        // The display callback visits the existing branches backwards, before their tips grow.
        for (int i = count - 1; i >= 0; i--)
        {
            ref Ff7BattleKjataNode node = ref storm.Nodes[i];
            if (node.Parent != 0)
            {
                Ff7BattleKjataNode parent = storm.Nodes[node.Parent];
                node = node with { X = parent.X, Z = parent.Z, Radius = (short)(parent.Radius + 100), Width = parent.Width, Tile = (byte)((node.Tile & 16) | (parent.Tile & 15)) };
                continue;
            }
            ref Ff7BattleKjataRoot root = ref storm.Roots[node.Root];
            short x = (short)(root.X + (random() & 511) - 256);
            short z = (short)(root.Z + (random() & 511) - 256);
            short radiusSpeed = (short)(root.RadiusSpeed + (random() & 511) - 256);
            short radiusAngle = (short)(root.RadiusAngle + (Ff7BattleSearchScopeEffect.Sine(radiusSpeed) >> 4));
            short widthSpeed = (short)(root.WidthSpeed + (random() & 31) - 16);
            short widthAngle = (short)(root.WidthAngle + (Ff7BattleSearchScopeEffect.Sine(widthSpeed) >> 4));
            root = new(x, z, radiusAngle, radiusSpeed, widthAngle, widthSpeed);
            node = node with
            {
                Tile = (byte)(random() & 15),
                X = (short)(node.X + (Ff7BattleSearchScopeEffect.Sine(x) >> 4)),
                Z = (short)(node.Z + (Ff7BattleSearchScopeEffect.Sine(z) >> 4)),
                Radius = (short)(250 + (Ff7BattleSearchScopeEffect.Sine(radiusAngle) * 250 >> 12)),
                Width = (short)(1350 + (Ff7BattleSearchScopeEffect.Sine(widthAngle) * 150 >> 12))
            };
        }
        Ff7BattleKjataPoint[] points = KjataPoints(storm);
        if (points.Length != 0)
        {
            pass.Emit(new Ff7BattlePrimaryKjataFieldDraw(main.Space, age, points));
        }
        for (int i = 0; i < count; i++)
        {
            ref Ff7BattleKjataNode node = ref storm.Nodes[i];
            if (node.Pulse == 0)
            {
                continue;
            }
            if ((node.Pulse & 127) % 3 == 0)
            {
                Ff7BattleKjataPoint point = points[i];
                short x = (short)((2 * (point.X - point.Width / 2) + point.Width) / 2);
                pass.Allocate(new Ff7BattlePrimaryKjataParticle(23, main.Space.World(x, point.Y, point.Z), 24576 + (random() & 4095)) { Owner = main.Owner });
            }
            node = node with { Pulse = (byte)(node.Pulse + 1) };
        }
        if (age >= 15 && (age & 1) != 0)
        {
            KjataFlash(pass, main.Owner);
        }
        for (int i = 0; i < storm.Branches.Length; i++)
        {
            ref Ff7BattleKjataBranch branch = ref storm.Branches[i];
            if (branch.Remaining == 0 || branch.Count == 14)
            {
                continue;
            }
            branch = GrowKjataBranch(storm.Nodes, branch, i, ref count, random);
        }
        return storm with { Angle = angle, Count = count };
    }

    private static Ff7BattleKjataPoint[] KjataPoints(Ff7BattleKjataStorm storm)
    {
        var points = new Ff7BattleKjataPoint[storm.Count];
        for (int i = 0; i < points.Length; i++)
        {
            Ff7BattleKjataNode node = storm.Nodes[i];
            int x = node.Position.X + (Ff7BattleSearchScopeEffect.Sine(node.X) * node.Radius >> 12) + (Ff7BattleSearchScopeEffect.Sine(node.Z) * node.Radius >> 12);
            int z = node.Position.Z + (Ff7BattleSearchScopeEffect.Sine(node.X + 1024) * node.Radius >> 12) + (Ff7BattleSearchScopeEffect.Sine(node.Z + 1024) * node.Radius >> 12);
            points[i] = new((short)x, node.Position.Y, (short)z, node.Width, node.Parent, node.Tile);
        }
        return points;
    }

    private static Ff7BattleKjataBranch GrowKjataBranch(Ff7BattleKjataNode[] nodes, Ff7BattleKjataBranch branch, int root, ref int count, Func<int> random)
    {
        int parent = branch.Parent;
        int age = branch.Count;
        int remaining = branch.Remaining;
        Ff7BattleParticlePoint position = branch.Position;
        Ff7BattleParticlePoint velocity = branch.Velocity;
        if (age == 0)
        {
            parent = count;
            nodes[count++] = CreateKjataNode(0, root, position, random);
        }
        for (int step = 0; step < 2; step++)
        {
            position = new((short)(position.X + velocity.X), (short)(position.Y + velocity.Y), (short)(position.Z + velocity.Z));
            velocity = new((short)(velocity.X * 3584 >> 12), velocity.Y, (short)(velocity.Z * 3584 >> 12));
            nodes[count] = CreateKjataNode(parent, 0, position, random);
            nodes[parent] = nodes[parent] with { Tile = (byte)(nodes[parent].Tile & 15) };
            parent = count++;
            if (++age == 14)
            {
                break;
            }
            if (--remaining != 0)
            {
                continue;
            }
            if (age == 10)
            {
                nodes[parent] = nodes[parent] with { Tile = (byte)(nodes[parent].Tile & 15), Pulse = 128 };
            }
            remaining = random() % (14 - age) + 1;
            for (int back = 0; back <= remaining; back++)
            {
                parent = nodes[parent].Parent;
            }
            position = nodes[parent].Position;
            Ff7BattleParticlePoint previous = nodes[nodes[parent].Parent].Position;
            var rotation = Ff7BattleEffectMatrix.RotateYxz(new(0, 0, (short)(random() % 384 + 128)));
            Ff7BattleBraverPoint vector = Ff7BattleEffectMatrix.Transform(new((short)(position.X - previous.X), (short)(position.Y - previous.Y), (short)(position.Z - previous.Z)), rotation);
            velocity = new(vector.X, vector.Y, vector.Z);
            break;
        }
        return new(age, parent, remaining, position, velocity);
    }

    private static Ff7BattleKjataNode CreateKjataNode(int parent, int root, Ff7BattleParticlePoint point, Func<int> random)
    {
        return new(point, (byte)parent, (byte)(16 | random() & 15), (byte)root, (short)(random() % 500), (short)(1200 + random() % 300), 0, 0, 0);
    }
}
