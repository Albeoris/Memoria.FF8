using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleSummonModelDraw PlaceSummonModel(Ff7BattleSummonPresentation summon, string bank, int clip, int clipFrame, byte attack, int frame)
    {
        int sign = summon.Yaw == 0 ? 1 : -1;
        int yaw = attack is 0x44 or 0x46 ? summon.Yaw : summon.Yaw ^ 0x800;
        int pitch = 0;
        int scale = 4096;
        int transparency = 0;
        int x = 0;
        int y = 0;
        int z = 0;
        Ff7BattleSummonCameraContext context = new(attack, animations!.Placement.Angles);
        switch (attack)
        {
            case 0x39:
                scale = 6144;
                y = -3000 + (Math.Min(74, frame) * 4096 / 75 * 2000 >> 12);
                break;
            case 0x3A:
                int crouch = Math.Clamp(frame - 129, 0, 15);
                int leap = Math.Clamp(frame - 144, 0, 3);
                y = frame < 148 ? -2000 * Math.Min(frame, 29) / 30 - 10 * crouch + 1000 * leap : 500;
                z = frame < 148 ? -20 * crouch + 2000 * leap : -5000 + 30000 * (frame - 148) / 20;
                break;
            case 0x3B:
                y = (int)(animations.ActorResources?.RamuhRock?.Value.Position(27, 55).Y ?? throw new InvalidOperationException("FFVII Ramuh requires the raised rock."));
                break;
            case 0x3D:
                (y, z, transparency) = OdinMotion(frame, summon.NativeModel!.VariableDelay);
                scale = frame < 60 ? 512 : 4096;
                break;
            case 0x3F:
                scale = 3072;
                y = frame switch
                {
                    < 60 => -27500 + (Ease(frame, 60, 0x280) * 23500 >> 12),
                    < 125 => -4000 + (Ease(frame - 60, 65, -0x1FF) * -3000 >> 12),
                    _ => -7000
                };
                break;
            case 0x40:
                z = -5000;
                break;
            case 0x41:
                int rise = Math.Min(40, frame);
                int fade = Math.Min(30, frame);
                transparency = SineTwice(4096 - fade * 4096 / 30);
                scale = 4096 - (transparency + 1) / 2;
                y = 20000 + ((4096 - SineTwice(4096 - rise * 4096 / 40)) * -21000 >> 12) + Math.Clamp(frame - 40, 0, 5) * 200;
                if (frame is >= 31 and <= 40)
                {
                    z = ((frame - 31) * 4096 / 10 * 1000 >> 12) * ((frame & 1) == 0 ? 1 : -1) * sign;
                }
                break;
            case 0x42:
                // The rise starts on the pass after the model is requested.
                y = -1000 - 1500 * Math.Clamp(frame - 1, 0, 44) / 45;
                break;
            case 0x43:
                if (frame < 222)
                {
                    y = -10000 + (Ease(Math.Min(109, frame), 110, 0x3E0) * 11200 >> 12);
                }
                else
                {
                    y = 1200;
                    z = -10000 + (Ease(Math.Min(14, frame - 222), 15, 0x1C0) * -8000 >> 12);
                }
                break;
            case 0x44:
                y = -440;
                z = 875;
                scale = 3584;
                break;
            case 0x45:
                y = frame == 0 ? -20000 : -3000;
                scale = frame == 0 ? 4096 : 3072;
                transparency = frame >= 15 ? 0 : 4096 - Math.Max(frame - 5, 0) * 4096 / 10;
                break;
            case 0x46:
                if (frame < 80)
                {
                    Ff7BattleSummonPosition previous = summon.Model?.Position ?? new(0, 0, summon.TargetZ);
                    x = previous.X * sign;
                    y = previous.Y;
                    z = (previous.Z - summon.TargetZ) * sign;
                    scale = 16 + (Math.Min(frame, 25) * 4096 / 25 * 496 >> 12);
                    if (frame >= 2)
                    {
                        int turn = Math.Clamp(frame - 40, 0, 20) * 4096 / 20 * -2048 >> 12;
                        yaw = (yaw + turn) & 4095;
                        int cos = context.Angles.Cosine(turn);
                        int sin = context.Angles.Sine(turn);
                        int speed = 4096 - Ease(Math.Max(0, frame - 25), 55, 0x2C0);
                        x += ((40 * cos - 360 * sin >> 12) * speed) >> 12;
                        y += -200 * speed >> 12;
                        z += ((-40 * sin - 360 * cos >> 12) * speed) >> 12;
                    }
                }
                else
                {
                    yaw ^= 0x800;
                    y = frame < 265 ? -9750 : -10050;
                    z = frame < 265 ? -10500 : -10650;
                    if (frame is >= 130 and < 250)
                    {
                        transparency = (context.Angles.Sine((frame - 130) * 512) + 4096) >> 3;
                    }
                    if (frame is >= 130 and < 175 or >= 265)
                    {
                        scale = 512;
                    }
                    if (frame >= 265)
                    {
                        pitch = 384;
                    }
                }
                break;
            case 0x61:
                int approach = Math.Min(frame + 1, 30);
                y = -1000 + approach * 33;
                z = -3000 + approach * 100;
                transparency = 4096 - approach * 4096 / 30;
                break;
        }
        Ff7BattleSummonPosition position = new(summon.NativeModel!.TargetX + x * sign, y, summon.TargetZ + z * sign);
        return new(false, clip, clipFrame, position, yaw) { ModelBank = bank, Scale = scale, Transparency = transparency, Pitch = pitch };

        int Ease(int age, int duration, int curve) => Ff7BattleSummonCamera.Ease(age * 4096 / duration, curve, context);

        int SineTwice(int value) => context.Angles.Sine(context.Angles.Sine(value / 4) / 4);
    }

    private static (int Y, int Z, int Transparency) OdinMotion(int frame, int delay)
    {
        if (frame < 60)
        {
            return (-900, -2000, 4096);
        }
        if (frame < 120)
        {
            int step = Math.Max(0, frame - 84);
            return (-5000 - 150 * step + 5 * step * (step - 1) / 2, -4500 + 100 * step, 0);
        }
        if (frame < 145)
        {
            int step = Math.Min(frame - 119, 19);
            return (-300 + 15 * step, -3000 + 300 * step, 0);
        }
        if (frame < 175)
        {
            int step = Math.Min((frame - 145) % 15 + 1, 9);
            return (-150 + 15 * step, 300 * step, 0);
        }
        if (frame < 175 + delay)
        {
            return (-15, 2700, 4096);
        }
        int exit = frame - 175 - delay;
        int lift = Math.Max(0, exit - 8);
        int y = exit < 8 ? -1600 + (exit + 1) * 200 : -500 * lift + 50 * lift * (lift - 1) / 2;
        return (y, (exit + 1) * 500, lift * 4096 / 7);
    }
}
