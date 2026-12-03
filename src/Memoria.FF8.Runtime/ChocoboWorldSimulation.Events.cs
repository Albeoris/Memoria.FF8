using static Memoria.FF8.Runtime.ChocoboWorldPlayState;

namespace Memoria.FF8.Runtime;

internal sealed partial class ChocoboWorldSimulation
{
    private static ReadOnlySpan<int> SceneDurations(int kind) => kind switch
    {
        0 => [180],
        1 => [30, 48, 44],
        2 or 3 => [30, 24],
        4 => [20, 16, 58, 24, 13, 16],
        5 => [14, 16, 24],
        6 => [18, 16, 24, 16, 12],
        8 => [16, 10],
        10 => [110],
        11 => [486, 24],
        12 => [131],
        13 => [120, 46, 68],
        _ => throw new InvalidDataException("Unknown Chocobo World encounter scene.")
    };

    private int SelectEvent()
    {
        int flags = world[0];
        if ((flags & 64) == 0)
        {
            switch (Level)
            {
                case 20:
                    return 10;
                case 50:
                    return (flags & 128) == 0 ? 11 : 12;
                case 75:
                    return 13;
                case 100:
                    return 0;
            }
        }
        else if (Level == 100 && world[7] == 0 && (flags & 32) == 0)
        {
            return 9;
        }
        if (Draw() < (Level - 10) / 2 && (flags & 4) == 0)
        {
            return 1;
        }
        if (Draw() < 128 && (flags & 12) == 4)
        {
            return Draw() < 32 || Level == 100 ? 2 : 3;
        }
        int roll = Draw();
        if (roll == 0)
        {
            return world[45] < 3 && Level > world[45] * 13 + 63 && (flags & 128) == 0 && (Level != 100 || (flags & 32) != 0) ? 4 : 7;
        }
        if (roll < 112)
        {
            if (play.PreviousFind)
            {
                return 7;
            }
            play = play with { PreviousFind = true };
            return roll < 48 ? 5 : 6;
        }
        play = play with { PreviousFind = false };
        return 7;
    }

    private void BeginEvent()
    {
        world[47] = 2;
        world[48] = (byte)SelectEvent();
        world[52] = 0;
        world[53] = 30;
        world[54] = (byte)((world[0] & 128) == 0 || world[48] is 0 or 1 or 4 or 9 or 10 or 11 or 12 or 13 ? 1 : 0);
        world[55] = 0;
        ReadOnlySpan<byte> treasureThresholds =
        [
            64, 128, 192, 77, 154, 243, 102, 220, 245, 127, 222, 248,
            154, 225, 251, 179, 241, 253, 205, 243, 255
        ];
        int roll = Draw();
        int row = (roll % 7) * 3;
        world[62] = (byte)(roll <= treasureThresholds[row] ? 3 : roll <= treasureThresholds[row + 1] ? 2 : roll <= treasureThresholds[row + 2] ? 1 : 0);
        int weapon = GenerateWeapon(Decimal(world[3]));
        world[56] = (byte)(weapon >> 8);
        world[57] = (byte)weapon;
        world[58] = world[5];
        world[59] = world[4];
        world[60] = (byte)(DigitSum(weapon) >= DigitSum(Word(4)) ? 1 : 0);
    }

    private static int DigitSum(int weapon) => (weapon & 15) + ((weapon >> 4) & 15) + ((weapon >> 8) & 15) + ((weapon >> 12) & 15);

    private void Event(ChocoboWorldButtons released)
    {
        int kind = world[48];
        switch (world[52])
        {
            case 0:
                if (world[54] == 0)
                {
                    world[53]--;
                }
                if ((released & ChocoboWorldButtons.Action) != 0 || world[54] == 0 && world[53] == 0)
                {
                    LeaveEncounterApproach();
                }
                break;
            case 1:
                play = play with { IdleTicks = 1 };
                if (!FinishedPresentation())
                {
                    return;
                }
                ReadOnlySpan<int> durations = SceneDurations(kind);
                if (world[55] < durations.Length)
                {
                    play = play with { AnimationTicks = durations[world[55]++] - 2 };
                }
                else if (kind == 5)
                {
                    BeginWeaponChoice();
                    ChooseWeapon(released);
                }
                else
                {
                    CompleteEvent(kind);
                }
                break;
            case 2:
                BeginWeaponChoice();
                ChooseWeapon(released);
                break;
            case 3:
                ChooseWeapon(released);
                break;
            case 5:
                if (--world[61] == 0 || (released & ChocoboWorldButtons.Action) != 0)
                {
                    StartScene(8);
                }
                break;
            case 6:
                CompleteEvent(kind);
                break;
            case 7:
                BeginBattle(true);
                break;
            default:
                throw new InvalidDataException("Invalid Chocobo World event step.");
        }
    }

    private bool LeaveEncounterApproach()
    {
        ReplacePoint(world[49], 8);
        world[15] = (byte)FollowPoint(world[15]);
        if (world[48] is 7 or 9)
        {
            BeginBattle(world[48] == 9);
            return true;
        }
        StartScene(world[48]);
        return false;
    }

    private void BeginWeaponChoice()
    {
        world[52] = 3;
        world[61] = 15;
    }

    private void ChooseWeapon(ChocoboWorldButtons released)
    {
        bool timed = (world[0] & 128) != 0 && --world[61] == 0;
        if ((released & ChocoboWorldButtons.Up) != 0)
        {
            world[60] = 1;
        }
        else if ((released & ChocoboWorldButtons.Down) != 0)
        {
            world[60] = 0;
        }
        else if (!timed)
        {
            return;
        }
        world[52] = 5;
        world[61] = 15;
    }

    private void StartScene(int kind)
    {
        world[48] = (byte)kind;
        world[52] = 1;
        world[55] = 1;
        play = play with { AnimationTicks = SceneDurations(kind)[0] - 2 };
    }

    private void CompleteEvent(int kind)
    {
        EnterTravel();
        switch (kind)
        {
            case 0:
            case 10:
            case 13:
                world[0] |= 64;
                break;
            case 1:
                world[0] |= 12;
                world[47] = 5;
                world[52] = 3;
                world[53] = 8;
                world[54] = 5;
                world[56] = 0;
                break;
            case 2:
                world[0] |= 8;
                break;
            case 3:
                world[0] |= 8;
                BeginMedal();
                break;
            case 11:
                world[0] |= 64;
                goto case 4;
            case 4:
                world[45] = (byte)Math.Min(3, world[45] + 1);
                break;
            case 5:
            case 8:
                SetWord(4, world[60] != 0 ? world[56] << 8 | world[57] : world[58] << 8 | world[59]);
                break;
            case 6:
                int offset = 20 + world[62];
                world[offset] = Packed(Math.Min(99, Decimal(world[offset]) + 1));
                break;
            case 12:
                world[0] |= 64;
                world[2] = 1;
                BeginRest();
                break;
        }
    }

    private void BeginMedal()
    {
        int grid = Word(50);
        int count = 0;
        for (byte cell = 0; cell < 9; cell++)
        {
            if ((grid & 1 << cell) == 0)
            {
                world[55 + count++] = cell;
            }
        }
        if (count == 0)
        {
            throw new InvalidDataException("A completed medal board cannot accept another stone.");
        }
        int swaps = Draw() >> 3;
        for (int i = 0; i < swaps; i++)
        {
            int left = 55 + (Draw() * count >> 8);
            int right = 55 + (Draw() * count >> 8);
            (world[left], world[right]) = (world[right], world[left]);
        }
        world[47] = 17;
        world[52] = 0;
        world[53] = (byte)count;
        world[54] = 255;
    }

    private void Medal(ChocoboWorldButtons released)
    {
        int stage = world[52] & 15;
        int cursor = world[52] >> 4;
        int timer = world[54] - 1;
        int count = world[53];
        if (count is < 1 or > 9 || cursor >= count)
        {
            throw new InvalidDataException("Invalid Chocobo World medal selection.");
        }
        if (stage == 7)
        {
            if (timer < 0 || (released & ChocoboWorldButtons.Action) != 0)
            {
                LeaveMedal();
            }
            else
            {
                world[54] = (byte)timer;
            }
            return;
        }
        if (stage == 0)
        {
            world[52] = 1;
            world[54] = 60;
            return;
        }
        if (stage == 1)
        {
            if (timer < 0 || (released & ChocoboWorldButtons.Action) != 0)
            {
                stage = 2;
                timer = 15;
            }
            cursor = (cursor + 1) % count;
        }
        if (stage is >= 2 and <= 4)
        {
            if (timer < 0)
            {
                if (stage == 4)
                {
                    int slot = world[55 + cursor];
                    if (slot > 8)
                    {
                        throw new InvalidDataException("Invalid Chocobo World medal cell.");
                    }
                    SetWord(50, Word(50) | 1 << slot);
                    stage = 6;
                }
                else
                {
                    stage++;
                }
                timer = 15;
            }
            if (stage <= 4 && (timer & ((1 << (stage - 1)) - 1)) == 0)
            {
                cursor = (cursor + 1) % count;
            }
        }
        if (stage == 6 && timer < 0)
        {
            FinishMedal(false);
            return;
        }
        world[52] = (byte)((cursor << 4) | stage);
        world[54] = unchecked((byte)timer);
    }

    private void FinishMedal(bool idle)
    {
        ReadOnlySpan<int> lines = [7, 56, 448, 73, 146, 292, 273, 84];
        int grid = Word(50);
        foreach (int line in lines)
        {
            if ((grid & line) == line)
            {
                world[1] = Packed(Level >= 99 ? 0 : Level + 1);
                NewMap();
                if (idle)
                {
                    EnterTravel();
                }
                else
                {
                    world[15] = (byte)FollowPoint(world[15]);
                    world[52] = 7;
                    world[54] = 30;
                }
                return;
            }
        }
        if (idle)
        {
            EnterTravel();
        }
        else
        {
            LeaveMedal();
        }
    }

    private void LeaveMedal()
    {
        if (world[2] == 0)
        {
            BeginRest();
        }
        else
        {
            EnterTravel();
        }
    }

    private void BeginRest(int variant = 0)
    {
        world[47] = (byte)(8 + variant);
        world[52] = 0;
        world[53] = 0;
        SetWord(54, 0);
        world[56] = 31;
        world[57] = (byte)(variant + 5);
        SetWord(58, Draw() + 128);
        play = play with { AnimationTicks = 0 };
    }

    private void Rest(ChocoboWorldButtons released)
    {
        int pace = idle ? 15 : 1;
        bool waking = world[52] == 1;
        bool wake = false;
        if (world[2] == world[3])
        {
            SetWord(54, Word(54) + pace);
        }
        if (Word(54) > 900)
        {
            SetWord(54, 0);
            world[56] += 32;
            wake = Draw() <= world[56];
        }
        if (waking && FinishedPresentation())
        {
            EnterTravel();
            return;
        }
        if (!idle && !waking && world[2] != 0 && (wake || (released & ChocoboWorldButtons.Action) != 0))
        {
            world[52] = 1;
            play = play with { AnimationTicks = 6 };
        }
        if (!waking || idle)
        {
            world[53] += (byte)pace;
            if (world[53] > 96)
            {
                world[2] = Packed(Math.Min(Decimal(world[3]), Decimal(world[2]) + (world[3] >> 4) + 1));
                world[53] = 0;
            }
        }
        if (idle && wake)
        {
            EnterTravel();
        }
        else if (!idle && world[52] == 0 && world[57] == 10)
        {
            int timer = (short)Word(58) - 1;
            SetWord(58, timer <= 0 ? Draw() + 128 : timer);
        }
    }
}
