using static Memoria.FF8.Runtime.ChocoboWorldPlayState;

namespace Memoria.FF8.Runtime;

internal sealed partial class ChocoboWorldSimulation
{
    private void BeginBattle(bool boss)
    {
        int kind = 4;
        if (!boss)
        {
            int sum = Draw() + Draw();
            int folded = sum < 256 ? sum : 511 - sum;
            int kinds = Level < 10 ? 1 : Level < 30 ? 2 : Level < 70 ? 3 : 4;
            kind = Math.Max(0, 239 - folded) * kinds >> 8;
        }
        int hp = boss ? 99 : MaximumHp(6 - kind * 2);
        // The companion serializes both combatants in the final sixteen bytes of its PC image.
        SetWord(496, Word(12));
        SetWord(498, Word(4));
        world[500] = world[2];
        world[501] = (byte)kind;
        SetWord(502, 0);
        SetWord(504, 0);
        SetWord(506, GenerateWeapon(boss ? 41 : hp));
        world[508] = Packed(hp);
        world[509] = (byte)kind;
        SetWord(510, 0);
        world[47] = 3;
        world[52] = 0;
        world[54] = (byte)(8 + kind * 6);
        play = play with { BokoMisses = 0, EnemyMisses = 0, AnimationTicks = 0 };
    }

    private void IdleBattle()
    {
        while (world[500] != 0 && world[508] != 0)
        {
            int boko = 0x27FF;
            int enemy = 0x27FF;
            while (boko >= 0x400 && enemy >= 0x400)
            {
                boko -= Draw();
                if (boko >= 0x400)
                {
                    enemy -= EnemyDrain();
                }
            }
            SetWord(502, Math.Max(0, boko < 0x400 ? 0 : boko));
            SetWord(510, Math.Max(0, enemy < 0x400 ? 0 : enemy));
            Hit(boko < 0x400);
        }
        world[2] = world[500];
        if (world[500] == 0)
        {
            BeginRest();
        }
        else if (Level == 100)
        {
            EnterTravel();
        }
        else
        {
            BeginMedal();
        }
    }

    private int EnemyDrain()
    {
        ReadOnlySpan<int> speed = [16, 18, 20, 24];
        int flags = world[501];
        int drain = Draw() * speed[flags & 3] >> 4;
        if ((flags & 4) != 0)
        {
            drain = drain * 11 >> 3;
        }
        return drain;
    }

    private void Battle(ChocoboWorldButtons released)
    {
        play = play with { IdleTicks = 0 };
        int kind = world[509];
        switch (world[52])
        {
            case 0:
                SetWord(502, 0x27FF - (Draw() + Draw()) * 10);
                SetWord(510, 0x27FF - (Draw() + Draw() + Draw()) * 6);
                goto case 1;
            case 1:
                world[52] = 2;
                world[53] = (byte)ChocoboWorldButtons.Left;
                world[56] = 255;
                goto case 2;
            case 2:
                int boko = Word(502) - Draw();
                if (released == (ChocoboWorldButtons)world[53])
                {
                    boko -= Draw();
                    world[53] = (byte)(released == ChocoboWorldButtons.Left ? ChocoboWorldButtons.Right : ChocoboWorldButtons.Left);
                }
                SetWord(502, boko <= 1024 ? 0 : boko);
                if (boko <= 1024)
                {
                    goto case 3;
                }
                int enemy = Word(510) - EnemyDrain();
                SetWord(510, enemy <= 1024 ? 0 : enemy);
                if (enemy <= 1024)
                {
                    goto case 6;
                }
                break;
            case 3:
                BattleAnimation(4, 8);
                break;
            case 4:
                if (FinishedPresentation(ChocoboWorldButtons.None))
                {
                    Hit(true);
                }
                break;
            case 5:
            case 8:
                if (FinishedPresentation(ChocoboWorldButtons.None))
                {
                    world[52] = 0;
                }
                break;
            case 6:
                BattleAnimation(7, kind == 5 ? 8 : 6);
                break;
            case 7:
                if (FinishedPresentation(ChocoboWorldButtons.None))
                {
                    Hit(false);
                }
                break;
            case 9:
                BattleAnimation(10, 6);
                break;
            case 10:
                if (FinishedPresentation(ChocoboWorldButtons.None))
                {
                    if (kind != 4 && (world[0] & 24) == 24)
                    {
                        goto case 13;
                    }
                    goto case 11;
                }
                break;
            case 11:
                world[52] = 12;
                world[55] = 0;
                break;
            case 12:
                if (++world[55] >= 32 || released == ChocoboWorldButtons.Action)
                {
                    world[2] = world[500];
                    BeginRest();
                }
                break;
            case 13:
                BattleAnimation(14, 24);
                break;
            case 14:
                if (FinishedPresentation(ChocoboWorldButtons.None))
                {
                    int damage = RollDamage(Word(498));
                    world[508] = Packed(Math.Max(0, Decimal(world[508]) - damage));
                    if (world[508] == 0)
                    {
                        world[500] = 1;
                        goto case 15;
                    }
                    world[0] &= 0xF7;
                    goto case 9;
                }
                break;
            case 15:
                BattleAnimation(16, kind == 5 ? 6 : 10);
                break;
            case 16:
                if (FinishedPresentation(ChocoboWorldButtons.None))
                {
                    if (kind == 4)
                    {
                        world[2] = world[500];
                        world[47] = 21;
                        world[52] = 0;
                        play = play with { AnimationTicks = 166 };
                        return;
                    }
                    goto case 17;
                }
                break;
            case 17:
                world[52] = 18;
                break;
            case 18:
                world[2] = world[500];
                if (Level == 100)
                {
                    EnterTravel();
                }
                else
                {
                    BeginMedal();
                }
                break;
            default:
                throw new InvalidDataException("Invalid Chocobo World battle step.");
        }
    }

    private void BattleAnimation(int stage, int frames)
    {
        world[52] = (byte)stage;
        play = play with { AnimationTicks = frames - 1 };
    }

    private int RollDamage(int weapon) => weapon >> ((Draw() & 3) * 4) & 15;

    private void Hit(bool boko)
    {
        int weapon = Word(boko ? 498 : 506);
        int target = boko ? 508 : 500;
        int damage = RollDamage(weapon);
        int misses = damage == 0 ? (boko ? play.BokoMisses : play.EnemyMisses) + 1 : 0;
        if (misses == 9)
        {
            while (weapon != 0 && (weapon & 15) == 0)
            {
                weapon >>= 4;
            }
            damage = Math.Max(1, weapon & 15);
            misses = 0;
        }
        play = boko ? play with { BokoMisses = misses } : play with { EnemyMisses = misses };
        world[56] = (byte)damage;
        world[57] = (byte)(boko ? 0 : 1);
        world[target] = Packed(Math.Max(0, Decimal(world[target]) - damage));
        if (world[target] == 0)
        {
            world[52] = (byte)(boko ? 15 : 9);
        }
        else
        {
            BattleAnimation(boko ? 5 : 8, 4);
        }
    }
}

