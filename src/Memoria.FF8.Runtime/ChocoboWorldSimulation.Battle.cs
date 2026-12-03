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
        if (world[52] == 13)
        {
            ApplyMogHit();
            world[0] &= 0xF7;
            LoseBattle();
            return;
        }
        while (world[52] is 0 or 2 or 3 or 6)
        {
            if (world[52] == 0)
            {
                SetWord(502, 0x27FF);
                SetWord(510, 0x27FF);
                world[52] = 2;
            }
            if (world[52] == 2)
            {
                int boko = Word(502) - Draw();
                if (boko < 0x400)
                {
                    SetWord(502, 0);
                    world[52] = 3;
                }
                else
                {
                    SetWord(502, boko);
                    int enemy = Word(510) - EnemyDrain();
                    SetWord(510, enemy < 0x400 ? 0 : enemy);
                    if (enemy < 0x400)
                    {
                        world[52] = 6;
                    }
                }
            }
            if (world[52] is 3 or 6)
            {
                bool bokoAttacks = world[52] == 3;
                bool defeated = ApplyHit(bokoAttacks);
                world[52] = !defeated ? (byte)0 : bokoAttacks ? (byte)15 : (byte)9;
            }
        }
        if (world[52] == 15)
        {
            FinishBattle();
        }
        else if (CanMogRescue())
        {
            world[52] = 13;
        }
        else
        {
            LoseBattle();
        }
    }

    private bool CanMogRescue() => (world[501] & 4) == 0 && (world[0] & 24) == 24;

    private int EnemyDrain()
    {
        ReadOnlySpan<int> speed = [16, 18, 20, 24];
        int flags = world[501];
        int drain = Draw() * speed[flags & 3] >> 4;
        if ((flags & 4) != 0)
        {
            drain = drain * 11 >> 3;
        }
        if ((flags & 8) != 0)
        {
            drain = drain * 3 >> 1;
        }
        return drain;
    }

    private void Battle(ChocoboWorldButtons released)
    {
        play = play with { IdleTicks = 1 };
        int kind = CombatantKind(world[509]);
        switch (world[52])
        {
            case 0:
                SetWord(502, 0x27FF - (Draw() + Draw()) * 10);
                SetWord(510, 0x27FF - ((world[501] & 8) != 0 ? (Draw() + Draw()) * 10 : (Draw() + Draw() + Draw()) * 6));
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
                if (FinishedPresentation())
                {
                    Hit(true);
                }
                break;
            case 5:
            case 8:
                if (FinishedPresentation())
                {
                    world[52] = 0;
                }
                break;
            case 6:
                BattleAnimation(7, kind == 5 ? 8 : 6);
                break;
            case 7:
                if (FinishedPresentation())
                {
                    Hit(false);
                }
                break;
            case 9:
                if (play.AnimationTicks == 0)
                {
                    BattleAnimation(10, 6);
                }
                else
                {
                    world[52] = 10;
                    play = play with { AnimationTicks = play.AnimationTicks - 1 };
                }
                break;
            case 10:
                if (FinishedPresentation())
                {
                    if (CanMogRescue())
                    {
                        goto case 13;
                    }
                    goto case 11;
                }
                break;
            case 11:
                world[52] = 12;
                world[55] = 0;
                goto case 12;
            case 12:
                if (++world[55] >= 32 || (released & ChocoboWorldButtons.Action) != 0)
                {
                    LoseBattle();
                }
                break;
            case 13:
                BattleAnimation(14, 24);
                break;
            case 14:
                if (FinishedPresentation())
                {
                    if (ApplyMogHit())
                    {
                        BeginBattleVictory(rescued: true);
                    }
                    else
                    {
                        world[0] &= 0xF7;
                        BattleAnimation(9, 14);
                    }
                }
                break;
            case 15:
                BeginBattleVictory(rescued: false);
                break;
            case 16:
                if (FinishedPresentation())
                {
                    if ((world[501] & 4) != 0)
                    {
                        world[2] = world[500];
                        world[47] = 21;
                        world[52] = 0;
                        play = play with { AnimationTicks = 166, BokoVictoryTicks = 0 };
                        return;
                    }
                    world[52] = 18;
                    play = play with { AnimationTicks = play.BokoVictoryTicks, BokoVictoryTicks = 0 };
                    goto case 18;
                }
                play = play with { BokoVictoryTicks = Math.Max(0, play.BokoVictoryTicks - 1) };
                break;
            case 17:
                world[52] = 18;
                goto case 18;
            case 18:
                world[55]++;
                if (FinishedPresentation())
                {
                    FinishBattle();
                }
                break;
            default:
                throw new InvalidDataException("Invalid Chocobo World battle step.");
        }
    }

    private void BeginBattleVictory(bool rescued)
    {
        int kind = CombatantKind(world[509]);
        BattleAnimation(16, kind == 5 ? 6 : 10);
        world[55] = 0;
        play = play with { BokoVictoryTicks = (rescued ? 42 : 46) - 2 };
    }

    private void LoseBattle()
    {
        world[2] = world[500];
        BeginRest();
    }

    private void FinishBattle()
    {
        world[2] = world[500];
        if ((world[501] & 8) != 0)
        {
            world[47] = 20;
            world[52] = 0;
            world[53] = (byte)ChocoboWorldOpponentChoice.Waiting;
            world[54] = 0;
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

    private bool ApplyMogHit()
    {
        int damage = RollDamage(Word(498));
        world[55] = world[56] = (byte)damage;
        world[57] = 0;
        world[508] = Packed(Math.Max(0, Decimal(world[508]) - damage));
        if (world[508] == 0)
        {
            world[500] = 1;
            return true;
        }
        return false;
    }

    private void UpdateOpponentChoice(ChocoboWorldButtons released)
    {
        if (world[52] == 0)
        {
            if ((released & ChocoboWorldButtons.Up) != 0)
            {
                world[53] = (byte)ChocoboWorldOpponentChoice.Accept;
                world[52] = 1;
            }
            if ((released & ChocoboWorldButtons.Down) != 0)
            {
                world[53] = (byte)ChocoboWorldOpponentChoice.Decline;
                world[52] = 1;
            }
        }
        if (world[52] != 1 || ++world[54] <= 8)
        {
            return;
        }
        if (world[53] == (byte)ChocoboWorldOpponentChoice.Accept)
        {
            SetWord(12, Word(504));
            int id = 100 * Decimal(world[13]) + Decimal(world[12]);
            world[6] = (byte)BokoRank(id);
            world[3] = Packed(MaximumHp(world[6]));
            world[2] = Math.Min(world[2], world[3]);
        }
        if (world[2] == 0)
        {
            BeginRest();
        }
        else
        {
            EnterTravel();
        }
    }

    private void BattleAnimation(int stage, int frames)
    {
        world[52] = (byte)stage;
        play = play with { AnimationTicks = frames - 2 };
    }

    private int RollDamage(int weapon) => weapon >> ((Draw() & 3) * 4) & 15;

    private void Hit(bool boko)
    {
        if (!ApplyHit(boko))
        {
            BattleAnimation(boko ? 5 : 8, 4);
        }
        else if (boko)
        {
            BeginBattleVictory(rescued: false);
        }
        else
        {
            BattleAnimation(10, 6);
        }
    }

    private bool ApplyHit(bool boko)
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
        return world[target] == 0;
    }
}
