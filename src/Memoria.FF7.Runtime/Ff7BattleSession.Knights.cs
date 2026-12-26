using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public static class Ff7BattleKnights
{
    internal static ReadOnlySpan<int> Entries => Ff7BattleKnightMotion.Entries;
    internal static ReadOnlySpan<int> Durations => Ff7BattleKnightMotion.Durations;
    internal static ReadOnlySpan<int> Strikes => Ff7BattleKnightMotion.Strikes;

    public static Ff7BattleSummonModelDraw? Pose(Ff7BattleCameraMath angles, Ff7BattleSummonAnimation animation, int bank, int cinematicAge, int targetZ, int yaw)
    {
        Ff7BattleSummonModelDraw? model = Motion(angles, animation, bank, cinematicAge, targetZ, yaw);
        return model is not null && IsDrawable(animation, model) ? model : null;
    }

    internal static bool IsDrawable(Ff7BattleSummonAnimation animation, Ff7BattleSummonModelDraw model) => model.Frame < animation.Model.BodyClips[model.Clip].FrameCount;

    internal static Ff7BattleSummonModelDraw? Motion(Ff7BattleCameraMath angles, Ff7BattleSummonAnimation animation, int bank, int cinematicAge, int targetZ, int yaw)
    {
        int age = cinematicAge - Entries[bank];
        if (age <= 0 || age > Durations[bank])
        {
            return null;
        }
        int frame = bank == 12 ? age - Math.Clamp(age - 48, 0, 18) : age;
        int clip = animation.Sequence.Clips[0];
        // Each actor submits its previous placement before computing the next one.
        int t = age - 1;
        int scale = 4096;
        int transparency = 0;
        BattleRotationWords rotation = default;
        BattleRotationWords turn = default;
        Ff7BattleBraverPoint? direction = null;
        Ff7BattleBraverPoint point;
        int phase;
        int fade;
        switch (bank + 1)
        {
            case 1:
            {
                phase = t < 30 ? Ease(t, 30, -976) : 4096;
                fade = t >= 56 ? Ease(t - 56, 30, -480) : 0;
                int angle = ((phase + fade) * 2048) >> 12;
                int spin = 1024 + (phase * -1024 >> 12);
                turn = new((short)spin, 0, (short)spin);
                scale = phase - fade;
                transparency = 4096 - scale;
                Ff7BattleBraverPoint center = new(0, -500, 10000);
                BattleRotationWords plane = new(-768, -640, -256);
                point = Orbit(center, plane, angle, 3000 + (fade * 7000 >> 12), t < 56 ? 4096 : 1024);
                direction = Difference(t < 56 ? point : Orbit(center, plane, 2048, 3000), center);
                break;
            }
            case 2:
            {
                int travel = Ease(Math.Min(t, 56), 56, -976);
                fade = t >= 56 ? Ease(t - 56, 16, 511) : 0;
                scale = 256 + (travel * 3840 >> 12) - fade;
                transparency = 4096 - Ease(Math.Min(t, 40), 40, -976) + fade;
                rotation = new(1152, 2048, 2048);
                int y = 5000 + (travel * -12000 >> 12) + (fade * -8000 >> 12);
                point = Move(new(0, -500, 10000), new(896, 2048, 2048), new(0, (short)y, 0));
                break;
            }
            case 3:
            {
                phase = Ease(Math.Min(t, 15), 15, 511);
                int leave = t >= 43 ? Ease(t - 43, 25, -960) : 0;
                int angle = 768 + (phase * 128 >> 12) + (leave * 640 >> 12);
                int radius = 8000 + (phase * -2000 >> 12) + (leave * 4000 >> 12);
                turn = new(0, (short)(t < 43 ? -768 : -1024 + (leave * 1024 >> 12)), 0);
                scale = phase - (t < 43 ? 0 : Ease(t - 43, 25, -1279));
                transparency = 4096 - scale;
                Ff7BattleBraverPoint center = new(0, -500, 15000);
                BattleRotationWords plane = new(-896, 1024, -1024);
                point = Orbit(center, plane, angle, radius);
                direction = Difference(t < 43 ? point : Orbit(center, plane, 896, 6000), center);
                break;
            }
            case 4:
            {
                phase = Ease(Math.Min(t, 24), 24, -976);
                scale = phase;
                transparency = 4096 - phase;
                int radius = 3000 + (t < 30 ? 0 : Ease(t - 30, 54, -976) * -15000 >> 12);
                Ff7BattleBraverPoint center = new(0, -1000, 10000);
                BattleRotationWords plane = new(0, -1152, 0);
                point = Orbit(center, plane, phase * -2048 >> 12, radius);
                direction = Difference(t < 30 ? point : Orbit(center, plane, -2048, 3000), center);
                break;
            }
            case 5:
            {
                int move = t < 15 ? 0 : Ease(t - 15, 41, -511);
                int y = 5000 + (Ease(Math.Min(t, 15), 15, 511) * -5000 >> 12) + (move * -2000 >> 12);
                point = new((short)(2000 + (move * -3000 >> 12)), (short)y, (short)(8000 + (move * 12000 >> 12)));
                rotation = new(0, 2048, 0);
                fade = t < 41 ? 0 : Ease(t - 41, 15, -511);
                scale = Ease(Math.Min(t, 15), 15, -511) - fade;
                transparency = 4096 - Math.Min(t, 15) * 4096 / 15 + fade;
                break;
            }
            case 6:
                rotation = new(0, 2304, 0);
                point = Move(new(-1500, 0, 10000), new(256, 256, 0), new(0, 0, (short)(-2000 + (Ease(t, 48, 448) * 14000 >> 12))));
                if (t >= 34)
                {
                    transparency = Ease(t - 34, 14, -511);
                    scale = 4096 + (transparency * -4080 >> 12);
                }
                break;
            case 7:
            {
                phase = Ease(Math.Min(t, 15), 15, -511);
                int radius = 5000 + (t < 46 ? 0 : Ease(t - 46, 25, 767) * 5000 >> 12);
                point = Orbit(new(0, 0, 15000), new(1280, -1024, -128), phase * 1536 >> 12, radius, 2048);
                direction = Difference(point, new(0, 0, 15000));
                int pivot = Math.Clamp(t - 30, 0, 15);
                turn = new((short)(pivot * 48), (short)(pivot * 128), (short)(Math.Min(t, 15) * 1024 / 15 - 1024));
                Dissolve(phase, t < 46 ? 0 : Ease(t - 46, 25, -511));
                break;
            }
            case 8:
            {
                rotation = new(512, 0, 0);
                int z = 10000 + (Ease(Math.Min(t, 37), 37, -976) * -15000 >> 12);
                if (t >= 37)
                {
                    z += Ease(t - 37, 14, 1023) * -10000 >> 12;
                }
                point = new(0, -500, (short)(10000 + z));
                scale = Ease(Math.Min(t, 12), 12, -511) - (t < 37 ? 0 : Ease(t - 37, 14, -511));
                transparency = 4096 - scale;
                break;
            }
            case 9:
            {
                phase = Ease(Math.Min(t, 40), 40, -976);
                int radius = 5000 + (phase * 7000 >> 12) + (t < 80 ? 0 : Ease(t - 80, 15, 767) * 8000 >> 12);
                point = Orbit(new(0, 0, 20000), new(0, -1024, 0), 768 + (phase * 896 >> 12), radius, 2048);
                direction = Difference(point, new(0, 0, 20000));
                turn = new(0, 0, (short)(point.Z > 20000 ? 2048 : 0));
                Dissolve(Ease(Math.Min(t, 40), 40, -511), 0);
                break;
            }
            case 10:
            {
                phase = Ease(Math.Min(t, 25), 25, 752);
                int radius = 5000 + (phase * -1000 >> 12) + (t < 35 ? 0 : Ease(t - 35, 41, -752) * -14000 >> 12);
                point = Orbit(new(0, 0, 10000), new(0, -1024, -64), 512 + (phase * 1536 >> 12), radius);
                rotation = new((short)(-1024 + (Ease(Math.Clamp(t - 25, 0, 10), 10, 767) * -1024 >> 12)), 0, 2048);
                Dissolve(Ease(Math.Min(t, 25), 25, -511), t < 61 ? 0 : Ease(t - 61, 15, -511));
                break;
            }
            case 11:
                phase = Ease(Math.Min(t, 18), 18, 976);
                fade = t < 56 ? 0 : Ease(t - 56, 16, -976);
                point = new(0, (short)(5000 + (phase * -6000 >> 12) + (fade * -9000 >> 12)), 13000);
                Dissolve(phase, fade);
                break;
            case 12:
            {
                phase = Ease(Math.Min(t, 30), 30, -752);
                int spin = 1024 + (phase * -1024 >> 12);
                turn = new((short)spin, 0, (short)spin);
                int radius = 5000 + (t < 41 ? 0 : Ease(t - 41, 30, -1008) * -15000 >> 12);
                Ff7BattleBraverPoint center = new(0, 0, 15000);
                BattleRotationWords plane = new(-512, 768, 1792);
                point = Orbit(center, plane, phase * 2048 >> 12, radius, 2048);
                direction = Difference(t < 30 ? point : Orbit(center, plane, Ease(29, 30, -752) * 2048 >> 12, 5000, 2048), center);
                Dissolve(phase, 0);
                break;
            }
            case 13:
                phase = Ease(Math.Min(t, 48), 48, 384);
                scale = phase;
                transparency = 4096 - phase;
                rotation = new(0, 2048, 0);
                point = new(0, (short)(10000 + (phase * -12000 >> 12)), -5000);
                break;
            default:
                throw new InvalidDataException("FFVII Knights actor bank is outside the summon sequence.");
        }

        int sign = yaw == 0 ? 1 : -1;
        return new(false, clip, frame, new(point.X * sign, point.Y, targetZ + point.Z * sign), yaw)
        {
            ModelBank = animation.Bank,
            Scale = scale,
            Transparency = transparency,
            KnightBasis = Ff7BattleKnightMotion.Orientation(rotation, direction, turn),
            KnightTurn = turn
        };

        int Ease(int age, int duration, int curve) => Ff7BattleSummonCamera.Ease(age * 4096 / duration, curve, new(0x47, angles));

        void Dissolve(int enter, int exit)
        {
            scale = 8 + (enter * 4088 >> 12) + (exit * -4088 >> 12);
            transparency = 4096 - enter + exit;
        }

        static Ff7BattleBraverPoint Difference(Ff7BattleBraverPoint point, Ff7BattleBraverPoint origin) => new((short)(point.X - origin.X), (short)(point.Y - origin.Y), (short)(point.Z - origin.Z));

        static Ff7BattleBraverPoint Move(Ff7BattleBraverPoint center, BattleRotationWords plane, Ff7BattleBraverPoint delta, int height = 4096)
        {
            Ff7BattleBraverPoint offset = Ff7BattleKnightMotion.Transform(plane, delta, height);
            return new((short)(center.X + offset.X), (short)(center.Y + offset.Y), (short)(center.Z + offset.Z));
        }

        Ff7BattleBraverPoint Orbit(Ff7BattleBraverPoint center, BattleRotationWords plane, int angle, int radius, int height = 4096)
        {
            return Move(center, plane, new((short)(angles.Cosine(angle) * radius >> 12), (short)(angles.Sine(angle) * radius >> 12), 0), height);
        }
    }
}

public sealed partial class Ff7BattleSession
{
    private readonly record struct KnightFrame(int Bank, int Time, int TargetZ, int Yaw, Ff7BattleSummonModelDraw? Pose, bool Drawable);
    private KnightFrame[]? knightPoses;

    private KnightFrame KnightModel(int bank, int time, Ff7BattleSummonPresentation summon)
    {
        knightPoses ??= new KnightFrame[2];
        ref KnightFrame entry = ref knightPoses[bank & 1];
        if (entry.Time != time || entry.Bank != bank || entry.TargetZ != summon.TargetZ || entry.Yaw != summon.Yaw)
        {
            string prefix = animations!.ActorResources!.SummonModels!.Banks(0x47)[bank];
            Ff7BattleSummonAnimation animation = animations.GetSummonAnimation(prefix);
            var pose = Ff7BattleKnights.Motion(animations.Placement.Angles, animation, bank, time, summon.TargetZ, summon.Yaw);
            entry = new(bank, time, summon.TargetZ, summon.Yaw, pose, pose is not null && Ff7BattleKnights.IsDrawable(animation, pose));
        }
        return entry;
    }

    private (int Scale, int Transparency, Vector3 Position)? ActiveKnightPose(int bank, int time)
    {
        Ff7BattleSummonPresentation summon = state.Action?.Summon ?? throw new InvalidOperationException("FFVII Knight attachments require a summon.");
        KnightFrame entry = KnightModel(bank, time, summon);
        // The last update may still shed sparks after the clip stops accepting frames.
        if (entry.Pose is not { } pose || !entry.Drawable && time != Ff7BattleKnights.Entries[bank] + Ff7BattleKnights.Durations[bank])
        {
            return null;
        }
        return (pose.Scale, pose.Transparency, pose.Position.ToVector());
    }

    private Vector3 ActiveKnightPoint(int bank, int time, int bone, Vector3 local)
    {
        Ff7BattleSummonPresentation summon = state.Action?.Summon ?? throw new InvalidOperationException("FFVII Knight attachments require a summon.");
        KnightFrame entry = KnightModel(bank, time, summon);
        if (!entry.Drawable || entry.Pose is not { } pose)
        {
            throw new InvalidOperationException("FFVII Knight attachment has no active pose.");
        }
        return SummonPoint(pose, bone, local);
    }

    private Ff7BattleSummonModelDraw? AdvanceKnightsModels(Ff7BattleSummonPresentation summon, ref Ff7BattleModelSummonPresentation visual, IReadOnlyList<string> banks, int cinematicAge)
    {
        if (cinematicAge > Ff7BattleKnights.Entries[^1] + Ff7BattleKnights.Durations[^1])
        {
            knightPoses = null;
        }
        int bank = visual.BankIndex;
        while (bank + 1 < Ff7BattleKnights.Entries.Length && cinematicAge > Ff7BattleKnights.Entries[bank + 1])
        {
            bank++;
        }
        Ff7BattleSummonModelDraw? current = Read(bank);
        Ff7BattleSummonModelDraw? previous = bank > 0 ? Read(bank - 1) : null;
        if (previous is not null && current is not null)
        {
            current = current with { Companion = previous };
        }
        if (visual.BankIndex != bank || visual.Frame != (current?.Frame ?? 0))
        {
            visual = visual with { BankIndex = bank, Frame = current?.Frame ?? 0 };
        }
        return current ?? previous;

        Ff7BattleSummonModelDraw? Read(int index)
        {
            int age = cinematicAge - Ff7BattleKnights.Entries[index];
            if (age <= 0 || age > Ff7BattleKnights.Durations[index])
            {
                return null;
            }
            KnightFrame entry = KnightModel(index, cinematicAge, summon);
            return entry.Drawable ? entry.Pose : null;
        }
    }

    private bool IsValidKnightPose(Ff7BattleSummonModelDraw model, IReadOnlyList<string> banks, int index)
    {
        if (!Valid(model, index))
        {
            return false;
        }
        return model.Companion is not { } previous || index > 0 && previous.Companion is null && Valid(previous, index - 1);

        bool Valid(Ff7BattleSummonModelDraw knight, int bank)
        {
            return knight is { FatChocobo: false, Clip: 0, Frame: > 0, Yaw: 0 or 2048, Scale: >= 0 and <= 4096, Transparency: >= 0 and <= 4096, KnightBasis: { Right: not null, Up: not null, Forward: not null } } &&
                knight.ModelBank == banks[bank] && knight.Frame < animations!.GetSummonAnimation(banks[bank]).Model.BodyClips[0].FrameCount;
        }
    }

    private Ff7BattleActionState PublishKnightContacts(Ff7BattleActionState action, int strike)
    {
        if (action.PendingDamagePopups is not { } contacts)
        {
            return action;
        }

        // A strike consumes its consecutive ascending target rows. The next group restarts at a lower or equal slot.
        int row = 0;
        for (int group = 0; group < strike && row < contacts.Length; group++)
        {
            row = End(row);
        }
        if (row == contacts.Length)
        {
            return action;
        }
        int end = End(row);
        int mask = 0;
        ImmutableArray<Ff7BattleDamagePopup>.Builder released = ImmutableArray.CreateBuilder<Ff7BattleDamagePopup>(end - row);
        for (; row < end; row++)
        {
            Ff7BattleHit hit = contacts[row];
            action = PublishTargetReaction(action, hit.Target, (byte)row);
            mask |= 1 << hit.Target;
            released.Add(new(hit with { Tick = Tick }));
        }
        PublishDamagePopups(released, mask);
        return action;

        int End(int start)
        {
            int next = start + 1;
            while (next < contacts.Length && contacts[next].Target > contacts[next - 1].Target)
            {
                next++;
            }
            return next;
        }
    }
}
