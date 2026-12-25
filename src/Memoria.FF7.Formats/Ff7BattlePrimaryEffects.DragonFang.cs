namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryDragonFangController(ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonFangLayer(int Start, int Resource, Ff7BattleBraverPoint Position, int Variant = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDragonFangMeshDraw(int Model, Ff7BattleBraverPoint Position, int Scale, int Yaw, int Roll, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryDragonFangSpriteDraw(int Sprite, Ff7BattleBraverPoint Position, int Frame, int Scale, int Roll = 0, byte Brightness = 255) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleBraverPoint FangCenter = new(0, -1200, 0);
    private static readonly Ff7BattleBraverPoint FangGround = new(0, 0, 0);

    public static Ff7BattlePrimaryState ScheduleDragonFang(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryDragonFangController(targets) { Owner = owner });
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
            int age = controller.Age;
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
                    pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 2, FangCenter) { Owner = controller.Owner });
                    pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 0, FangCenter) { Owner = controller.Owner });
                    break;
                case 48:
                    pass.FadeTo(0, 16);
                    break;
                case 60:
                    pass.ContactMask(controller.Targets);
                    break;
            }
            return age == 69 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryDragonFangLayer layer = (Ff7BattlePrimaryDragonFangLayer)callback;
        int frame = pass.Tick - layer.Start;
        Ff7BattleBraverPoint position = layer.Position;
        switch (layer.Resource)
        {
            case 15:
                byte light = ExpandEffectBrightness(Math.Min(8, 28 - frame) << 4);
                pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(15, position, frame * 600, frame * 64, 0, light));
                pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(16, position, frame * 600, frame * 64, 0, light));
                pass.Emit(new Ff7BattlePrimaryDragonFangSpriteDraw(20, position, 0, 4096 + ((frame & 1) << 10)));
                return frame == 27 ? null : layer;
            case 2:
                AdvanceDragonFangCore(pass, frame);
                return frame == 29 ? null : layer;
            case 0:
                AdvanceDragonFangRing(pass, frame, layer.Owner);
                return frame == 19 ? null : layer;
            case 17:
                pass.Emit(new Ff7BattlePrimaryDragonFangSpriteDraw(17, position with { Y = (short)(-300 * frame) }, layer.Variant, 8192, Brightness: ExpandEffectBrightness(128 - 8 * frame)));
                return frame == 14 ? null : layer;
            case >= 11 and <= 14:
                pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(layer.Resource, position with { Y = (short)(-400 * frame) }, 4096, 0, layer.Variant + frame * 256, 255));
                return frame == 14 ? null : layer;
            case 18:
                pass.Emit(new Ff7BattlePrimaryDragonFangSpriteDraw(18, position, frame, 12288));
                return frame == 15 ? null : layer;
            default:
                throw new InvalidDataException("Unknown FFVII Dragon Fang layer.");
        }
    }

    private static void AdvanceDragonFangCore(PrimaryPass pass, int frame)
    {
        ReadOnlySpan<byte> directions = [2, 8, 5, 0, 3, 10, 1, 4, 6, 11, 7, 9];
        int intensity = 16 - pass.DragonFangDecay;
        int scale = frame << 10;
        pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(2, FangCenter, scale, 0, 0, Ff7BattleStageFade.Alpha((short)(4096 - (intensity << 7)))));
        pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(3 + frame % 8, FangCenter, scale, 0, 0, ExpandEffectBrightness(intensity << 3)));
        pass.Emit(new Ff7BattlePrimaryDragonFangSpriteDraw(19, FangCenter, 0, 8192, Brightness: ExpandEffectBrightness((byte)(intensity << 3))));
        if (frame < directions.Length)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            int roll = directions[frame] * 340 + context.NextCrt() % 200 - 100;
            pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.DragonFang, FangCenter, 23 + (context.NextCrt() & 1), roll));
        }
        if (frame >= 15)
        {
            pass.DragonFangDecay++;
        }
        pass.CameraFocusYDelta += (short)((frame & 1) == 0 ? 32 : -32);
    }

    private static void AdvanceDragonFangRing(PrimaryPass pass, int frame, int owner)
    {
        byte weight = Ff7BattleStageFade.Alpha((short)(128 - 6 * frame));
        pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(0, FangCenter, frame * 2000, frame * 64, 0, weight));
        pass.Emit(new Ff7BattlePrimaryDragonFangMeshDraw(1, FangGround, frame * 800, frame * 64, 0, weight));

        Ff7BattlePrimaryContext context = pass.Context!;
        int radius = frame * 240;
        // The script writes the same shard slot twice. Both draws advance the shared RNG.
        context.NextCrt();
        context.NextCrt();
        Ff7BattleBraverPoint shard = FangRadialPosition(context, radius);
        pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 17, shard, context.NextCrt() % 7) { Owner = owner });
        if ((frame & 1) == 0)
        {
            Ff7BattleBraverPoint rock = FangRadialPosition(context, radius);
            pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 11 + (context.NextCrt() & 3), rock, context.NextCrt() & 4095) { Owner = owner });
        }
        for (int i = 0; i < 3; i++)
        {
            pass.Allocate(new Ff7BattlePrimaryDragonFangLayer(pass.Tick, 18, FangRadialPosition(context, radius)) { Owner = owner });
        }
    }

    private static Ff7BattleBraverPoint FangRadialPosition(Ff7BattlePrimaryContext context, int radius)
    {
        int angle = context.NextCrt() & 4095;
        return new((short)(WaveCosine(angle) * radius >> 12), 0, (short)(Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12));
    }
}
