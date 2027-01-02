namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryTifaController? AdvanceMeteorStrike(Ff7BattlePrimaryTifaController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int target = controller.Target;
        int owner = controller.Owner;
        if (age == 0)
        {
            controller = StartTifaThrow(controller, pass);
        }
        var motion = TifaThrowAt(pass, controller.ThrowSlot);
        Func<int> random = pass.Context!.NextCrt;
        switch (age)
        {
            case 9 or 31:
                pass.PositionedSounds.Add(new((ushort)(age == 9 ? 21 : 33), -1, 64, Point: motion.Anchor));
                break;
            case 28 or 58:
                LaunchFootDust(pass, controller.Source);
                LaunchTifaDust(pass, controller.Source, 23);
                LaunchTifaDust(pass, controller.Source, 16);
                break;
            case 45:
                int radius = Math.Min(1900, pass.Context.UnscaledRadius(target) + 680);
                controller = controller with { Radius = radius };
                pass.Allocate(new Ff7BattlePrimaryTifaModel(6, motion.Root, radius, ThrowSlot: controller.ThrowSlot) { Owner = owner });
                break;
            case 50:
                var origin = motion.Root with { Y = 0 };
                int unit = controller.Radius * 4096;
                for (int i = 0; i < 2; i++)
                {
                    int step = unit / (i == 0 ? 900 : 1100) / 3;
                    int yaw = random() % 4096;
                    int speed = (262 + random() % 180) * (i == 0 ? 1 : -1);
                    pass.Allocate(new Ff7BattlePrimaryTifaModel(4, origin, step, step, 18, 12, 6, Yaw: yaw, Spin: speed, Palette: i) { Owner = owner });
                }
                int wave = unit / 1130 / 3;
                pass.Allocate(new Ff7BattlePrimaryTifaModel(8, origin, wave, wave, 18, 12, 6) { Owner = owner });
                pass.PositionedSounds.Add(new(250, -1, 64, Point: motion.Root));
                break;
            case 55:
                pass.Contact(target);
                break;
        }
        if (age is >= 51 and <= 59 && (age & 1) != 0)
        {
            int time = age - 50;
            short height = (short)(-controller.Radius * (290 + time * (190 + random() % 55)) / 800);
            int divisor = 220 + random() % 300 + time * (random() % 25);
            int step = controller.Radius * 4096 / divisor / 4;
            pass.Allocate(new Ff7BattlePrimaryTifaModel(7, motion.Root with { Y = height }, step, step, 10, 4, 5) { Owner = owner });
        }
        return age == 60 ? null : controller with { Age = age + 1 };
    }

    private static (short Minimum, short Maximum) TifaModelBounds(Ff7BattlePrimaryTifaThrow motion, Ff7BattlePrimaryContext context)
    {
        short low = short.MaxValue;
        short high = short.MinValue;
        var count = context.BoneCount ?? throw new InvalidOperationException("FFVII Tifa throws require model joint counts.");
        foreach (var member in motion.Group)
        {
            int length = count(member.Slot);
            for (int i = 0; i < length; i++)
            {
                short y = (short)context.BonePosition!(member.Slot, i).Y;
                low = Math.Min(y, low);
                high = Math.Max(y, high);
            }
        }
        if (low > high)
        {
            throw new InvalidDataException("A Tifa throw requires at least one joint.");
        }
        return (low, high);
    }

    private static Ff7BattlePrimaryTifaThrow? AdvanceTifaMeteorThrow(Ff7BattlePrimaryTifaThrow motion, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = motion.Age;
        int source = motion.Source;
        if (age == 0)
        {
            var bounds = TifaModelBounds(motion, context);
            pass.TifaLandingHeight = bounds.Minimum;
            WriteTifaGroup(pass, motion, motion.Root);
            return motion with { Age = 1, Minimum = bounds.Minimum, Maximum = bounds.Maximum, SourceHeight = (short)context.ActorRoot!(source).Y };
        }
        if (age == 60)
        {
            pass.WriteActorModel(new(source, WorldY: motion.SourceHeight));
            WriteTifaGroup(pass, motion, motion.Root, restore: true);
            return null;
        }
        var point = Ff7BattleBraverPoint.At(context.ActorPoint(source, 32, new(0, 0, -100)));
        if (age is >= 31 and < 36)
        {
            pass.WriteActorModel(new(source, WorldY: (short)(context.ActorRoot!(source).Y - 840)));
            point = point with { Y = (short)(point.Y - 840) };
        }
        else if (age is >= 48 and < 57)
        {
            pass.WriteActorModel(new(source, WorldY: (short)(context.ActorRoot!(source).Y + 466)));
        }
        var current = motion.Root;
        var rotation = motion.Rotation;
        if (age is >= 8 and <= 44)
        {
            current = point with { Y = (short)(point.Y - motion.Maximum + motion.Root.Y - (age == 30 ? 840 : 0)) };
            if (age >= 19)
            {
                var weapon = context.WeaponRotation?.Invoke(source) ?? throw new InvalidOperationException("FFVII Meteor Strike requires the weapon track.");
                rotation = rotation with { Y = weapon.Z };
            }
            if (age == 44)
            {
                Ff7BattleHomingVector step = new((motion.Root.X - current.X) / 5, -current.Y / 5, (motion.Root.Z - current.Z) / 5);
                motion = motion with { Joint = new(current.X, current.Y - motion.Maximum, current.Z), Axis = step };
            }
        }
        else if (age is >= 45 and < 50)
        {
            int time = age - 44;
            current = new((short)(motion.Joint.X + motion.Axis.X * time), (short)(motion.Joint.Y + motion.Axis.Y * time + motion.Minimum + motion.Maximum), (short)(motion.Joint.Z + motion.Axis.Z * time));
            rotation = rotation with { X = 2048 };
        }
        else if (age >= 50)
        {
            current = motion.Root with { Y = motion.Minimum };
            rotation = rotation with { X = 2048, Y = (short)(rotation.Y + (60 - age) * 128) };
        }
        motion = motion with { Age = age + 1, Anchor = point, Rotation = rotation, Current = current };
        WriteTifaGroup(pass, motion, current);
        return motion;
    }

    private static Ff7BattlePrimaryTifaModel? AdvanceMeteorDive(Ff7BattlePrimaryTifaModel model, PrimaryPass pass)
    {
        var motion = TifaThrowAt(pass, model.ThrowSlot);
        var p = motion.Current!;
        var root = motion.Root;
        var direction = Ff7BattleHomingVector.Direction(root.X - p.X, root.Y - p.Y, root.Z - p.Z, out _);
        Ff7BattleHomingVector vertical = new(0, 4096, 0);
        int angle = vertical.AngleTo(direction, out var axis);
        var right = Ff7BattleHomingVector.Axis(axis, angle, out var up, out var forward);
        var basis = new Ff7BattleSearchScopeBasis(Point(right), Point(up), Point(forward));
        int scale = model.Scale * 4096 / 840;
        var origin = new Ff7BattleHomingVector(p.X, p.Y - motion.Minimum + motion.Maximum, p.Z);
        var position = Point(origin.Move(direction, model.Scale / 3 * 2));
        pass.Emit(new Ff7BattlePrimaryTifaModelDraw(6, position, scale, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale), Palette: model.Age & 1));
        return model.Age == 5 ? null : model with { Age = model.Age + 1 };

        static Ff7BattleBraverPoint Point(Ff7BattleHomingVector v) => new((short)v.X, (short)v.Y, (short)v.Z);
    }
}
