namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySuperNovaController(int Source, ushort Targets, Ff7BattleParticlePoint PartyZ = default) : Ff7BattlePrimaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSuperNova(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimarySuperNovaController(source, targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSuperNova(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimarySuperNovaController controller = (Ff7BattlePrimarySuperNovaController)callback;
        int time = controller.Age - 1;
        if (time < 0)
        {
            BattleRotationWords angles = pass.FinalStage.Angles(pass.Tick);
            if (Aligned(angles.X, angles.Y) && Aligned(angles.X, angles.Z) && Aligned(angles.Y, angles.Z))
            {
                return controller;
            }
        }
        int owner = controller.Owner;
        SuperNovaSounds(pass, time);
        if (time is 1 or 20 or 110)
        {
            StartSuperNovaIntro(pass, owner, time);
        }
        if (time is >= 160 and < 710)
        {
            TickSuperNovaPlanets(pass, owner, time - 160);
        }
        if (time is >= 810 and < 1377)
        {
            TickSuperNovaSun(pass, owner, time);
        }
        switch (time)
        {
            case 19:
                pass.FinalStage = pass.FinalStage with { Flags = (byte)(pass.FinalStage.Flags | 7) };
                break;
            case 99:
                pass.HideScene = true;
                break;
            case 710:
                AddSuperNovaPlanet(pass, owner, 9);
                AddSuperNovaComet(pass, owner, new(0, 0, 25000), new(0, 0, -357), 100, new(4096, 4096, 8192), new(4096, 4096, 8192));
                break;
            case 715:
                AddSuperNovaCaption(pass, owner, 2);
                break;
            case 1077:
            case 1167:
                AddSuperNovaCaption(pass, owner, time == 1077 ? 3 : 4);
                AddSuperNovaPlanet(pass, owner, time == 1077 ? 28 : 29);
                break;
            case 1377:
                pass.HideScene = false;
                break;
            case 1397:
                StartSuperNovaEarth(pass, owner);
                break;
            case 1647:
                StartSuperNovaBurst(pass, owner);
                pass.StageRed = 0;
                pass.StageGreen = 0;
                pass.StageBlue = 0;
                pass.FadeTo(4096, 1);
                break;
            case 1677:
                pass.ContactMask(controller.Targets);
                break;
            case 1716:
                pass.FadeTo(0, 30);
                pass.FinalStage = pass.FinalStage with { Flags = (byte)(pass.FinalStage.Flags & ~7) };
                pass.ReleaseSound(306, 15);
                pass.ReleaseSound(304, 15);
                return null;
        }
        if (time is >= 1537 and < 1637)
        {
            controller = MoveSuperNovaParty(pass, controller, time - 1537);
        }
        int flash = time switch
        {
            >= 440 and < 500 => FlashEnvelope(time - 440, 60),
            >= 849 and < 889 => Math.Min(20, 889 - time),
            >= 960 and < 980 => 980 - time,
            >= 1357 and < 1417 => FlashEnvelope(time - 1357, 60),
            >= 1617 and < 1667 => FlashEnvelope(time - 1617, 50),
            _ => 0
        };
        if (flash > 0)
        {
            byte weight = (byte)(Ff7BattleSearchScopeEffect.Sine(flash * 51) * 255 >> 12);
            pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(weight, weight, weight));
        }
        return controller with { Age = controller.Age + 1 };

        static bool Aligned(short first, short second)
        {
            int difference = Math.Abs(first - second);
            return Math.Min(difference, 4096 - difference) <= 256;
        }

        static int FlashEnvelope(int age, int duration) => Math.Min(Math.Min(age, 20), duration - age);
    }

    private static Ff7BattlePrimarySuperNovaController MoveSuperNovaParty(PrimaryPass pass, Ff7BattlePrimarySuperNovaController controller, int age)
    {
        int mask = (pass.Context?.ModelMask ?? controller.Targets) & 7;
        if (age == 0)
        {
            controller = controller with { PartyZ = new(Root(0), Root(1), Root(2)) };
        }
        for (int slot = 0; slot < 3; slot++)
        {
            if ((mask & (1 << slot)) != 0)
            {
                int root = slot switch
                {
                    0 => controller.PartyZ.X,
                    1 => controller.PartyZ.Y,
                    _ => controller.PartyZ.Z
                };
                int offset = age == 99 ? 0 : age * 5 + (((age + slot) & 1) == 0 ? -10 : 10);
                pass.WriteActorModel(new(slot, WorldZ: (short)(root + offset)));
            }
        }
        return controller;

        short Root(int slot) => (mask & (1 << slot)) != 0 ? pass.ReadActorRootZ(slot) : (short)0;
    }

    private static void SuperNovaSounds(PrimaryPass pass, int time)
    {
        switch (time)
        {
            case 1:
                Play(41);
                break;
            case 20:
                Play(740, routing: Ff7BattleSoundRouting.Single);
                Play(503);
                Play(676, 2);
                break;
            case 110:
                Play(724);
                break;
            case 160:
                Play(680);
                break;
            case 235:
                PlayPreloaded(306, 2);
                break;
            case 325:
                Play(652, 3);
                break;
            case 340:
                PlayPreloaded(306);
                break;
            case 440:
                PlayPreloaded(304);
                break;
            case 480:
                Play(741, routing: Ff7BattleSoundRouting.Single);
                break;
            case 510:
            case 655:
                PlayPreloaded(437);
                break;
            case 530:
                Play(657);
                break;
            case 565:
                Play(111);
                break;
            case 685:
            case 690:
            case 695:
                PlayPreloaded(250);
                break;
            case 710:
                Play(279);
                Play(115, 2);
                break;
            case 780:
                PlayPreloaded(163, 3);
                break;
            case 810:
                PlayPreloaded(130);
                break;
            case 870:
                PlayPreloaded(572);
                break;
            case 960:
                PlayPreloaded(393);
                break;
            case 990:
                PlayPreloaded(383);
                break;
            case 1020:
                PlayPreloaded(386);
                PlayPreloaded(743, 2);
                break;
            case 1647:
                Play(0, 2);
                Play(742, routing: Ff7BattleSoundRouting.Single);
                Play(688, 2);
                break;
        }

        void PlayPreloaded(ushort sound, int channel = 1)
        {
            Play(sound, channel, Ff7BattleSoundRouting.PreloadedChannel);
        }

        void Play(ushort sound, int channel = 1, Ff7BattleSoundRouting routing = Ff7BattleSoundRouting.DirectChannel)
        {
            pass.PositionedSounds.Add(new(sound, -1, 64, Channel: channel, Routing: routing));
        }
    }
}
