using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

/// <summary>Three signed reel counters, the stop latches and the previous result available to Mime.</summary>
public readonly record struct Ff7CaitSlotsState(byte Owner, ushort Targets, short First, short Second, short Third, byte Stops, byte Delay, bool Match, byte SecondSteps, byte ThirdSteps, byte? Result)
{
    public Ff7CaitSlotsState Open(byte owner, ushort targets)
    {
        return new(owner, targets, First, Second, Third, 0, 10, false, 0, 0, Result);
    }

    public short Position(int reel)
    {
        return reel switch
        {
            0 => First,
            1 => Second,
            2 => Third,
            _ => throw new ArgumentOutOfRangeException(nameof(reel))
        };
    }

    public byte Visible(Ff7CaitSlotResources resources, int reel)
    {
        return resources.Symbol(reel, 1 - ((Position(reel) + 7) >> 3));
    }

    public Ff7CaitSlotsState Advance(Ff7CaitSlotResources resources, bool confirm, uint elapsedSeconds)
    {
        if (Targets == 0)
        {
            return this;
        }

        byte left = Visible(resources, 0);
        byte middle = Visible(resources, 1);
        byte right = Visible(resources, 2);
        byte secondSteps = SecondSteps;
        byte thirdSteps = ThirdSteps;
        short first = AdvanceReel(First, Stops < 1);
        short second = AdvanceReel(Second, Stops < 2);
        short third = AdvanceReel(Third, Stops < 3);
        if (Stops >= 2 && Match && secondSteps > 0 && (Second & 7) == 0 && left != middle)
        {
            second = unchecked((short)(Second + 1));
            secondSteps--;
        }
        if (Stops == 3 && (Third & 7) == 0)
        {
            if (Match && thirdSteps > 0 && middle != right)
            {
                third = unchecked((short)(Third + 1));
                thirdSteps--;
            }
            else if (!Match && left == middle && middle == right)
            {
                third = unchecked((short)(Third + 1));
            }
        }

        byte delay = Delay == 0 ? (byte)0 : (byte)(Delay - 1);
        bool match = Match;
        byte stops = Stops;
        if (confirm && delay == 0 && stops < 3)
        {
            switch (stops)
            {
                case 0:
                    // This test uses the previous display sample and the game clock, not the battle RNG.
                    uint mask = left switch
                    {
                        0 => 63,
                        1 or 5 => 1,
                        3 => 3,
                        _ => 0
                    };
                    match = (elapsedSeconds & mask) == 0;
                    break;
                case 1 when match:
                    secondSteps = 4;
                    break;
                case 2 when match:
                    thirdSteps = 4;
                    break;
            }
            stops++;
        }

        Ff7CaitSlotsState next = new(Owner, Targets, first, second, third, stops, delay, match, secondSteps, thirdSteps, Result);
        if (Stops == 3 && first == First && second == Second && third == Third)
        {
            return next with { Targets = 0, Result = resources.Attack(left, middle, right) };
        }
        return next;
    }

    private static short AdvanceReel(short position, bool spinning)
    {
        return spinning || (position & 7) != 0 ? unchecked((short)(position + 1)) : position;
    }
}
