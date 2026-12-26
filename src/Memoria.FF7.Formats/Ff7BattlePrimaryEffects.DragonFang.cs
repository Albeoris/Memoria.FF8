namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryDragonFangController(ushort Targets, bool DarkBreath = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonFangLayer(int Start, int Resource, Ff7BattleBraverPoint Position, int Variant = 0, bool DarkBreath = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonFangMeshDraw(int Model, Ff7BattleBraverPoint Position, int Scale, int Yaw, int Roll, byte Weight, bool DarkBreath = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryDragonFangSpriteDraw(int Sprite, Ff7BattleBraverPoint Position, int Frame, int Scale, int Roll = 0, byte Brightness = 255, bool DarkBreath = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleBraverPoint FangCenter = new(0, -1200, 0);
    private static readonly Ff7BattleBraverPoint FangGround = new(0, 0, 0);

    public static Ff7BattlePrimaryState ScheduleDragonFang(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        return ScheduleDragonFang(state, targets, owner, false);
    }

    public static Ff7BattlePrimaryState ScheduleDarkDragonBreath(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        return ScheduleDragonFang(state, targets, owner, true);
    }

    private static Ff7BattlePrimaryState ScheduleDragonFang(Ff7BattlePrimaryState state, ushort targets, int owner, bool darkBreath)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryDragonFangController(targets, darkBreath) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(4096, 16);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteDragonFang(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryDragonFangController controller)
        {
            int age = controller.DarkBreath ? controller.Age + 20 : controller.Age;
            if (age < 8)
            {
                Ff7BattlePrimaryContext context = pass.Context!;
                Ff7BattleBraverPoint center = new((short)(context.NextCrt() % 6000 - 3000), 0, (short)(context.NextCrt() % 6000 - 3000));
                pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.DragonFang, center, 21 + (context.NextCrt() & 1), 0));
                pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 15, center) { Owner = controller.Owner });
            }
            switch (age)
            {
                case 20:
                    pass.PositionedSounds.Add(new(356, -1, 64));
                    pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 2, FangCenter, DarkBreath: controller.DarkBreath) { Owner = controller.Owner });
                    pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 0, FangCenter, DarkBreath: controller.DarkBreath) { Owner = controller.Owner });
                    break;
                case 32 when controller.DarkBreath:
                    pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, -1, FangGround, DarkBreath: true) { Owner = controller.Owner });
                    break;
                case 48:
                    pass.FadeTo(0, 16);
                    break;
                case 60:
                    pass.ContactMask(controller.Targets);
                    break;
            }
            return age == 69 ? null : controller with { Age = controller.Age + 1 };
        }

        Ff7BattlePrimaryDragonFangLayer layer = (Ff7BattlePrimaryDragonFangLayer)callback;
        int frame = pass.Tick - layer.Start;
        Ff7BattleBraverPoint position = layer.Position;
        switch (layer.Resource)
        {
            case -1 when layer.DarkBreath:
                byte red = (byte)(Math.Min(frame, 33 - frame) * 15);
                pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(red, (byte)(red >> 2), 0));
                return frame == 31 ? null : layer;
            case 15:
                byte light = ExpandEffectBrightness(Math.Min(8, 28 - frame) << 4);
                pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(15, position, frame * 600, frame * 64, 0, light));
                pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(16, position, frame * 600, frame * 64, 0, light));
                pass.Emit(new Ff7BattlePrimaryDragonFangSpriteDraw(20, position, 0, 4096 + ((frame & 1) << 10)));
                return frame == 27 ? null : layer;
            case 2:
                AdvanceDragonFangCore(pass, frame, layer.DarkBreath);
                return frame == 29 ? null : layer;
            case 0:
                AdvanceDragonFangRing(pass, frame, layer.Owner, layer.DarkBreath);
                return frame == 19 ? null : layer;
            case 16 when layer.DarkBreath:
            case 17 when !layer.DarkBreath:
                pass.Emit(new Ff7BattlePrimaryDragonFangSpriteDraw(layer.Resource, position with { Y = (short)(-300 * frame) }, layer.Variant, 8192, Brightness: ExpandEffectBrightness(128 - 8 * frame), DarkBreath: layer.DarkBreath));
                return frame == 14 ? null : layer;
            case >= 11 and <= 14:
                pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(layer.Resource, position with { Y = (short)(-400 * frame) }, 4096, 0, layer.Variant + frame * 256, 255, layer.DarkBreath));
                return frame == 14 ? null : layer;
            case 17 when layer.DarkBreath:
            case 18:
                pass.Emit(new Ff7BattlePrimaryDragonFangSpriteDraw(layer.Resource, position, frame, 12288, DarkBreath: layer.DarkBreath));
                return frame == 15 ? null : layer;
            default:
                throw new InvalidDataException("Unknown FFVII Dragon Fang layer.");
        }
    }

    private static void AdvanceDragonFangCore(PrimaryPass pass, int frame, bool darkBreath)
    {
        ReadOnlySpan<byte> directions = [2, 8, 5, 0, 3, 10, 1, 4, 6, 11, 7, 9];
        int intensity = 16 - (darkBreath ? Math.Max(0, frame - 15) : pass.DragonFangDecay);
        int scale = frame << 10;
        pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(2, FangCenter, scale, 0, 0, Ff7BattleStageFade.Alpha((short)(4096 - (intensity << 7))), darkBreath));
        pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(3 + frame % 8, FangCenter, scale, 0, 0, ExpandEffectBrightness(intensity << 3), darkBreath));
        pass.Emit(new Ff7BattlePrimaryDragonFangSpriteDraw(darkBreath ? 15 : 19, FangCenter, 0, 8192, Brightness: ExpandEffectBrightness((byte)(intensity << 3)), DarkBreath: darkBreath));
        if (frame < directions.Length)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            if (darkBreath)
            {
                for (int wave = 0; wave < 4; wave++)
                {
                    BattleRotationWords rotation = new((short)(context.NextCrt() & 4095), 0, (short)(context.NextCrt() & 4095));
                    Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Transform(new(0, 400, 0), Ff7BattleEffectMatrix.RotateYxz(rotation));
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.DarkDragonBreath, FangCenter, 18 + context.NextCrt() % 7) { Velocity = velocity });
                }
            }
            else
            {
                int roll = directions[frame] * 340 + context.NextCrt() % 200 - 100;
                pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.DragonFang, FangCenter, 23 + (context.NextCrt() & 1), roll));
            }
        }
        if (!darkBreath && frame >= 15)
        {
            pass.DragonFangDecay++;
        }
        pass.CameraFocusYDelta += (short)((frame & 1) == 0 ? 32 : -32);
    }

    private static void AdvanceDragonFangRing(PrimaryPass pass, int frame, int owner, bool darkBreath)
    {
        byte weight = Ff7BattleStageFade.Alpha((short)(128 - 6 * frame));
        pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(0, FangCenter, frame * 2000, frame * 64, 0, weight, darkBreath));
        pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(1, FangGround, frame * 800, frame * 64, 0, weight, darkBreath));

        Ff7BattlePrimaryContext context = pass.Context!;
        int radius = frame * 240;
        // The script writes the same shard slot twice. Both draws advance the shared RNG.
        context.NextCrt();
        context.NextCrt();
        Ff7BattleBraverPoint shard = FangRadialPosition(context, radius);
        // The native billboard submitter clamps requests beyond the seventh HAHEN frame.
        int variant = darkBreath ? Math.Min(context.NextCrt() & 15, 6) : context.NextCrt() % 7;
        pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, darkBreath ? 16 : 17, shard, variant, darkBreath) { Owner = owner });
        if ((frame & 1) == 0)
        {
            Ff7BattleBraverPoint rock = FangRadialPosition(context, radius);
            pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 11 + (context.NextCrt() & 3), rock, context.NextCrt() & 4095, darkBreath) { Owner = owner });
        }
        for (int i = 0; i < 3; i++)
        {
            pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, darkBreath ? 17 : 18, FangRadialPosition(context, radius), DarkBreath: darkBreath) { Owner = owner });
        }
    }

    private static Ff7BattleBraverPoint FangRadialPosition(Ff7BattlePrimaryContext context, int radius)
    {
        int angle = context.NextCrt() & 4095;
        return new((short)(WaveCosine(angle) * radius >> 12), 0, (short)(Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12));
    }
}
