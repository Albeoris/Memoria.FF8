namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryWhirlsandCamera : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWhirlsandController(ushort Targets, int Angle = 0, Ff7BattleWhirlsandSurface Surface = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWhirlsandActor(int Controller, int Target, bool Selected, Ff7BattleBraverPoint Root, Ff7BattleBraverPoint Position, BattleRotationWords Rotation, BattleRotationWords? SavedRotation, bool SavedShadow) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWhirlsandDust(Ff7BattleBraverPoint Position, int Velocity) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWhirlsandSurfaceDraw(Ff7BattleWhirlsandSurface Surface, int Layer, int Angle, int Strength) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryWhirlsandDustDraw(Ff7BattleBraverPoint Position, byte Red, byte Blue, bool Additive) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryWhirlsandShadowDraw(Ff7BattleBraverPoint Position, short Yaw, BattleShadowParameters Shadow, int OffsetX, int OffsetZ) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleWhirlsandSurface(int Scale, int Depth, int Brightness)
{
    public const int CenterZ = -2000;
    private static readonly int[] Rows = Enumerable.Range(0, 16).Select(row => 4096 - Ease(4096 - row * 4096 / 15, 3)).ToArray();

    internal static int Ease(int phase, int iterations)
    {
        for (int i = 0; i < iterations; i++)
        {
            phase = Ff7BattleSearchScopeEffect.Sine(phase / 4);
        }
        return phase;
    }

    internal static Ff7BattleWhirlsandSurface At(int time)
    {
        int scale = Math.Min(30, Math.Min(time, 120 - time)) * 4096 / 30;
        int phase = time < 90 ? Ease(Math.Min(time, 29) * 4096 / 30, 3) : scale;
        return new(scale, phase * 1000 >> 12, 128 + (-80 * phase >> 12));
    }

    public int RingHeight(int ring) => ring == 16 ? 0 : Depth * (4096 - Rows[ring]) >> 12;

    public int RingBrightness(int ring)
    {
        if (ring == 16)
        {
            return 128;
        }
        int phase = Depth * 4096 / 1000 * Rows[ring] >> 12;
        return Brightness + ((128 - Brightness) * phase >> 12);
    }

    internal short Height(int x, int z)
    {
        if (Scale == 0)
        {
            return 0;
        }
        z -= CenterZ;
        int distance = (int)Math.Sqrt(x * x + z * z) / 64 * 4096 / Scale;
        int ring = distance / 4;
        if (ring >= 16)
        {
            return 0;
        }
        int first = RingHeight(ring);
        return (short)(first + ((RingHeight(ring + 1) - first) * (distance & 3) >> 2));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis DustTurn = Ff7BattleEffectMatrix.RotateXyz(new(0, 128, 0));

    public static Ff7BattlePrimaryState ScheduleWhirlsand(Ff7BattlePrimaryState state, ushort targets, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, context);
        // Both alternatives select the same camera track.
        context.NextCrt();
        pass.Allocate(new Ff7BattlePrimaryWhirlsandCamera { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryWhirlsandController(targets) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteWhirlsand(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        return callback switch
        {
            Ff7BattlePrimaryWhirlsandCamera camera => camera.Age == 139 ? null : camera with { Age = camera.Age + 1 },
            Ff7BattlePrimaryWhirlsandController controller => AdvanceWhirlsand(controller, pass, context),
            Ff7BattlePrimaryWhirlsandDust dust => AdvanceWhirlsandDust(dust, pass),
            Ff7BattlePrimaryWhirlsandActor actor => AdvanceWhirlsandActor(actor, pass, context),
            _ => throw new InvalidDataException("Unknown FFVII Whirlsand callback.")
        };
    }

    private static Ff7BattlePrimaryWhirlsandController? AdvanceWhirlsand(Ff7BattlePrimaryWhirlsandController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int time = controller.Age - 5;
        if (time < 0)
        {
            return controller with { Age = controller.Age + 1 };
        }
        ReadOnlySpan<ushort> sounds = [261, 383, 638];
        if (time == 120)
        {
            foreach (ushort sound in sounds)
            {
                pass.ReleaseSound(sound, 15);
            }
            pass.ClearCameraActiveAction = true;
            return null;
        }
        if (time == 0)
        {
            foreach (ushort sound in sounds)
            {
                pass.PositionedSounds.Add(new(sound, -1, 64, PlayCached: true));
            }
            for (int slot = 0; slot < 3; slot++)
            {
                if (((context.ModelMask ?? controller.Targets) & (1 << slot)) == 0)
                {
                    continue;
                }
                Ff7BattleActorModelModifiers actor = pass.ReadActorModel(slot);
                if (!actor.Visible)
                {
                    continue;
                }
                bool selected = (controller.Targets & (1 << slot)) != 0;
                Ff7BattleBraverPoint root = Ff7BattleBraverPoint.At(context.ActorRoot?.Invoke(slot) ?? throw new InvalidOperationException("FFVII Whirlsand requires party placement."));
                BattleRotationWords rotation = actor.WorldRotation ?? context.ActorRotation(slot);
                pass.Allocate(new Ff7BattlePrimaryWhirlsandActor(pass.Cursor, slot, selected, root, root, rotation, actor.WorldRotation, actor.ShadowSuppressed) { Owner = controller.Owner });
            }
        }
        Ff7BattleWhirlsandSurface surface = Ff7BattleWhirlsandSurface.At(time);
        int strength = time < 90 ? surface.Scale : 4096 - (time - 90) * 4096 / 30;
        pass.Emit(new Ff7BattlePrimaryWhirlsandSurfaceDraw(surface, 0, 0, 4096));
        pass.Emit(new Ff7BattlePrimaryWhirlsandSurfaceDraw(surface, 1, time * 256, (strength + 1) / 2));
        pass.Emit(new Ff7BattlePrimaryWhirlsandSurfaceDraw(surface, 2, time * 128, (strength + 1) / 2));
        int count = (strength * 768 >> 12) / 256;
        for (int i = 0; i < count; i++)
        {
            int angle = context.NextCrt() & 4095;
            int distance = surface.Scale * (context.NextCrt() & 4095) >> 12;
            short x = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * distance >> 12);
            short z = (short)(WaveCosine(angle) * distance >> 12);
            pass.Allocate(new Ff7BattlePrimaryWhirlsandDust(new(x, surface.Height(x, z), z), -200 - context.NextCrt() % 100) { Owner = controller.Owner });
        }
        return controller with { Age = controller.Age + 1, Surface = surface };
    }

    private static Ff7BattlePrimaryWhirlsandDust? AdvanceWhirlsandDust(Ff7BattlePrimaryWhirlsandDust dust, PrimaryPass pass)
    {
        if (dust.Age == 15)
        {
            return null;
        }
        int intensity = 4096 - Math.Max(dust.Age - 10, 0) * 4096 / 5;
        Ff7BattleBraverPoint position = dust.Position;
        pass.Emit(new Ff7BattlePrimaryWhirlsandDustDraw(position with { Z = (short)(position.Z + Ff7BattleWhirlsandSurface.CenterZ) }, (byte)((128 * intensity + 2048) >> 12), (byte)((64 * intensity + 2048) >> 12), dust.Age >= 10));
        Ff7BattleBraverPoint next = Ff7BattleEffectMatrix.Transform(position with { Y = (short)(position.Y + dust.Velocity) }, DustTurn);
        return dust with { Age = dust.Age + 1, Position = next, Velocity = dust.Velocity * 3584 >> 12 };
    }

    private static Ff7BattlePrimaryWhirlsandActor? AdvanceWhirlsandActor(Ff7BattlePrimaryWhirlsandActor actor, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int time = actor.Age;
        int slot = actor.Target;
        Ff7BattleBraverPoint root = actor.Root;
        Ff7BattleActorModelModifiers model = pass.ReadActorModel(slot);
        if (time == 0)
        {
            pass.WriteActorModel(new(slot, model with { ShadowSuppressed = true }));
            return actor with { Age = 1 };
        }
        if (time == 120)
        {
            return null;
        }
        if (actor.Selected && time == 90)
        {
            pass.WriteActorModel(new(slot, model with { Visible = false, WorldRotation = actor.SavedRotation }, WorldX: root.X, WorldY: root.Y, WorldZ: root.Z));
            return null;
        }
        var controller = (Ff7BattlePrimaryWhirlsandController)pass.Slots[actor.Controller]!;
        short height = controller.Surface.Height(actor.Position.X, actor.Position.Z);
        Ff7BattleBraverPoint position = actor.Position with { Y = (short)(root.Y + height) };
        if (!actor.SavedShadow)
        {
            BattleShadowParameters shadow = context.ShadowParameters?.Invoke(slot) ?? throw new InvalidOperationException("FFVII Whirlsand requires party shadow parameters.");
            short yaw = (model.WorldRotation ?? actor.Rotation).Y;
            int offsetX = -root.Y;
            int offsetZ = 0;
            Ff7BattleBraverPoint anchor = position with { Y = height };
            if (shadow.Offset != -1)
            {
                var frame = context.ActorPoint(slot, 0, default) - context.ActorRoot!(slot);
                anchor = anchor with { X = (short)(position.X + frame.X), Z = (short)(position.Z + frame.Z) };
                offsetX = 0;
                offsetZ = shadow.Offset + actor.Rotation.Y;
            }
            pass.Emit(new Ff7BattlePrimaryWhirlsandShadowDraw(anchor, yaw, shadow, offsetX, offsetZ));
        }
        if (actor.Selected && time >= 15)
        {
            if (time == 15)
            {
                pass.Contact(slot);
            }
            if (time < 75)
            {
                int phase = (time - 15) * 4096 / 60;
                int angle = controller.Angle + (phase * 256 >> 12);
                pass.Slots[actor.Controller] = controller with { Angle = angle };
                int radius = Ff7BattleWhirlsandSurface.Ease(4096 - phase, 2);
                Ff7BattleBraverPoint offset = new((short)(root.X * radius >> 12), 0, (short)((root.Z - Ff7BattleWhirlsandSurface.CenterZ) * radius >> 12));
                Ff7BattleBraverPoint turned = Ff7BattleEffectMatrix.Transform(offset, Ff7BattleEffectMatrix.RotateXyz(new(0, (short)angle, 0)));
                position = new(turned.X, position.Y, (short)(turned.Z + Ff7BattleWhirlsandSurface.CenterZ));
            }
            else
            {
                model = model with { Red = 0, Green = 0, Blue = 0, Transparency = (ushort)((time - 75) * 4096 / 15) };
            }
            model = model with { WorldRotation = actor.Rotation with { Y = (short)(actor.Rotation.Y + (time - 14) * 256) } };
        }
        if (time == 119)
        {
            model = model with { ShadowSuppressed = actor.SavedShadow };
            position = root;
        }
        pass.WriteActorModel(new(slot, model, WorldX: position.X, WorldY: position.Y, WorldZ: position.Z));
        return actor with { Age = time + 1, Position = position };
    }
}
