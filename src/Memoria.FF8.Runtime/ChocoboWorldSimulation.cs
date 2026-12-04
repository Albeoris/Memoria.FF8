using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using static Memoria.FF8.Runtime.ChocoboWorldPlayState;

namespace Memoria.FF8.Runtime;

/// <summary>One fixed companion update. The working buffer is private until the complete tick is published.</summary>
internal sealed partial class ChocoboWorldSimulation
{
    private readonly byte[] world;
    private ChocoboWorldPlayState play;
    private uint seed;
    private bool idle;
    private int Level => world[1] == 0 ? 100 : Decimal(world[1]);

    private ChocoboWorldSimulation(ChocoboWorldPlayState source)
    {
        play = source;
        world = source.World.ToArray();
        seed = source.RandomSeed;
    }

    private int Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(world.AsSpan(offset));
    private void SetWord(int offset, int value) => BinaryPrimitives.WriteUInt16LittleEndian(world.AsSpan(offset), checked((ushort)value));

    private int Draw()
    {
        seed = unchecked(seed * 214013 + 2531011);
        world[44]++;
        return (byte)(seed >> 16);
    }

    private ChocoboWorldPlayState Complete()
    {
        uint revision = BinaryPrimitives.ReadUInt32LittleEndian(world.AsSpan(8));
        if (revision >= uint.MaxValue - 1)
        {
            throw new InvalidOperationException("Chocobo World save revision is exhausted.");
        }
        BinaryPrimitives.WriteUInt32LittleEndian(world.AsSpan(8), revision + 1);
        return play with { World = ImmutableCollectionsMarshal.AsImmutableArray(world), RandomSeed = seed };
    }

    internal static ChocoboWorldPlayState Begin(byte[] image, uint initialSeed, bool initialize, int deviceId)
    {
        ChocoboWorldSimulation step = new(new() { World = ImmutableCollectionsMarshal.AsImmutableArray(image), RandomSeed = initialSeed });
        if (initialize)
        {
            step.InitializeBoko(deviceId);
        }
        step.world.AsSpan(128, 128).Clear();
        step.world[14] = 2;
        step.world[47] = 7;
        step.world[52] = 24;
        return step.Complete();
    }

    internal static ChocoboWorldPlayState Acknowledge(ChocoboWorldPlayState source, byte[] image) => new ChocoboWorldSimulation(source with { World = ImmutableCollectionsMarshal.AsImmutableArray(image) }).Complete();

    internal static ChocoboWorldPlayState Attach(byte[] image, uint initialSeed, Func<int, int?>? readReadiness = null)
    {
        ChocoboWorldSimulation step = new(new() { World = ImmutableCollectionsMarshal.AsImmutableArray(image), RandomSeed = initialSeed });
        if (image[14] == 1)
        {
            step.world.AsSpan(128, 128).Clear();
            step.world[14] = 2;
            step.world[47] = 7;
            step.world[52] = 24;
        }
        else if (readReadiness is not null && ReadinessChannel(image[47], image[52]) is int channel)
        {
            step.play = step.play with
            {
                AnimationTicks = readReadiness(channel) ?? 0,
                BokoVictoryTicks = image[47] == 3 && image[52] == 16 ? readReadiness(0) ?? 0 : 0
            };
        }
        ChocoboWorldPlayState result = step.Complete();
        result.Validate();
        return result;
    }

    internal static ChocoboWorldPlayState Advance(ChocoboWorldPlayState source, ChocoboWorldButtons held, ChocoboWorldButtons released)
    {
        ChocoboWorldSimulation step = new(source);
        bool hasInput = (held | released) != 0;
        step.idle = !hasInput && source.IdleTicks == 900;
        step.play = source with { IdleTicks = hasInput ? 1 : Math.Min(900, source.IdleTicks + 1) };
        // The display writes the next set of native cursors after the gameplay step.
        step.world.AsSpan(128, 128).Clear();
        step.Tick(held, released);
        return step.Complete();
    }

    private void Tick(ChocoboWorldButtons held, ChocoboWorldButtons released)
    {
        switch (world[47])
        {
            case 1:
                Travel(held, released);
                break;
            case 2:
                if (idle && world[54] == 0 && world[52] == 0)
                {
                    if (!LeaveEncounterApproach())
                    {
                        CompleteEvent(world[48]);
                    }
                    break;
                }
                Event(released);
                break;
            case 3:
                if (idle && world[52] is 0 or 2 or 3 or 6 or 9 or 13 or 15)
                {
                    IdleBattle();
                    break;
                }
                Battle(released);
                break;
            case 4:
            case 5:
            case 6:
                Status(released);
                break;
            case 7:
                play = play with { IdleTicks = 1 };
                if (world[52] == 0 || --world[52] == 0)
                {
                    EnterTravel();
                }
                break;
            case >= 8 and <= 16:
                Rest(released);
                break;
            case 17:
                if (idle && world[52] == 0)
                {
                    int slot = world[55 + (Draw() * (world[53] + 1) >> 8)];
                    SetWord(50, Word(50) | unchecked((ushort)(1 << slot)));
                    FinishMedal(true);
                    break;
                }
                play = play with { IdleTicks = 1 };
                Medal(released);
                break;
            case 20:
                play = play with { IdleTicks = 1 };
                UpdateOpponentChoice(released);
                break;
            case 21:
                play = play with { IdleTicks = 1 };
                world[52] = (byte)Math.Min(8, world[52] + 1);
                if (FinishedPresentation())
                {
                    world[0] |= 32;
                    ReturnToTravel();
                }
                break;
            default:
                throw new NotSupportedException($"Unsupported Chocobo World phase {world[47]}.");
        }
    }

    private bool FinishedPresentation()
    {
        if (play.AnimationTicks == 0)
        {
            return true;
        }
        play = play with { AnimationTicks = play.AnimationTicks - 1 };
        return false;
    }

    private void EnterTravel()
    {
        world[47] = 1;
        world[52] = 0;
        world[53] = 1;
        world[54] = 0;
        play = play with { TravelAccelerated = false };
    }

    private void ReturnToTravel()
    {
        world[47] = 7;
        world[52] = 24;
    }

    private static int BokoRank(int id)
    {
        int ones = id % 10;
        int tens = id / 10 % 10;
        int rank = ones == 7 ? tens == 7 ? 4 : 5 : 6;
        if (ones + tens == 0)
        {
            rank = 3;
        }
        if (ones == tens && tens == id / 100)
        {
            rank = 2;
        }
        if (id is 0 or 777 or 8)
        {
            rank = 1;
        }
        return id == 211 ? 0 : rank;
    }

    private void InitializeBoko(int id)
    {
        world[6] = (byte)BokoRank(id);
        world[1] = 1;
        world[7] = 4;
        world[15] = 2;
        world[12] = Packed(id % 100);
        world[13] = Packed(id / 100);
        world[3] = Packed(MaximumHp(world[6]));
        world[2] = world[3];
        SetWord(4, GenerateWeapon(Decimal(world[3])));
        NewMap();
    }

    private int MaximumHp(int rank)
    {
        ReadOnlySpan<byte> bonus = [10, 6, 4, 3, 2, 1, 0];
        return 6 + (Level >> 2) + bonus[rank];
    }

    private int GenerateWeapon(int hp)
    {
        int weapon = 0;
        if (Draw() > 164)
        {
            for (int i = 0; i < 4; i++)
            {
                int digit = Draw() * (Math.Min(hp, 9) + 1) >> 8;
                weapon = weapon << 4 | digit;
                hp -= digit;
            }
        }
        else
        {
            int strength = ((Draw() >> 1) + 128) * hp >> 8;
            for (int i = 0; i < 4; i++)
            {
                int digit = Math.Min(9, strength / 4 + (i < strength % 4 ? 1 : 0));
                weapon = weapon << 4 | digit;
            }
        }
        return Math.Max(1, weapon);
    }

    private void NewMap()
    {
        world[0] &= 0xBF;
        world[3] = Packed(MaximumHp(world[6]));
        SetWord(16, ((Draw() * 18 >> 8) << 10) + 512);
        SetWord(18, ((Draw() * 18 >> 8) << 10) + 512);
        SetWord(50, 0);
        for (int i = 0; i < 8; i++)
        {
            ReplacePoint(i, i);
        }
    }

    private void ReplacePoint(int slot, int used)
    {
        int x;
        int y;
        do
        {
            x = Draw() * 18 >> 8;
            y = Draw() * 18 >> 8;
        }
        while (x == Word(16) >> 10 && y == Word(18) >> 10 || FindPoint(x, y, used) >= 0);
        world[24 + slot * 2] = (byte)x;
        world[25 + slot * 2] = (byte)y;
    }

    private int FindPoint(int x, int y, int count = 8)
    {
        for (int i = 0; i < count; i++)
        {
            if (world[24 + 2 * i] == x && world[25 + 2 * i] == y)
            {
                return i;
            }
        }
        return -1;
    }

    private int FollowPoint(int facing)
    {
        int nearest = world[7] + 1;
        int directions = 0;
        int x = Word(16) >> 10;
        int y = Word(18) >> 10;
        for (int i = 0; i < 8; i++)
        {
            int dx = world[24 + i * 2] - x;
            int dy = world[25 + i * 2] - y;
            if ((dx == 0) == (dy == 0))
            {
                continue;
            }
            int delta = dx == 0 ? dy : dx;
            if (Math.Abs(delta) > 9)
            {
                delta -= Math.Sign(delta) * 18;
            }
            int distance = Math.Abs(delta);
            if (distance > world[7] || distance > nearest)
            {
                continue;
            }
            int direction = dx == 0 ? delta < 0 ? 1 : 3 : delta < 0 ? 2 : 0;
            if (distance < nearest)
            {
                directions = 0;
                nearest = distance;
            }
            directions |= 1 << direction;
        }
        foreach (int turn in new int[] { 0, 1, 3 })
        {
            int direction = (facing + turn) & 3;
            if ((directions & 1 << direction) != 0)
            {
                return direction;
            }
        }
        return facing;
    }

    private void Travel(ChocoboWorldButtons held, ChocoboWorldButtons released)
    {
        if (idle)
        {
            world[54]++;
        }
        int accelerated = held switch
        {
            ChocoboWorldButtons.Right => 0,
            ChocoboWorldButtons.Up => 1,
            ChocoboWorldButtons.Left => 2,
            ChocoboWorldButtons.Down => 3,
            _ => -1
        };
        int requested = -1;
        if ((released & ChocoboWorldButtons.Right) != 0)
        {
            requested = 0;
        }
        if ((released & ChocoboWorldButtons.Up) != 0)
        {
            requested = 1;
        }
        if ((released & ChocoboWorldButtons.Left) != 0)
        {
            requested = 2;
        }
        if ((released & ChocoboWorldButtons.Down) != 0)
        {
            requested = 3;
        }
        int facing = world[15];
        int offset = facing is 0 or 2 ? 16 : 18;
        int previous = Word(offset);
        int distance = idle ? 48 : 4;
        bool running = accelerated == facing;
        if (running)
        {
            distance *= 3;
        }
        if (running || play.TravelAccelerated)
        {
            requested = -1;
        }
        play = play with { TravelAccelerated = running || play.TravelAccelerated && (held & ~ChocoboWorldButtons.Action) != 0 };
        int next = previous + (facing is 0 or 3 ? distance : -distance);
        SetWord(offset, next < 0 ? 0x47FF : next >= 0x4800 ? 0 : next);
        world[53] = (byte)(accelerated == facing ? 3 : 1);
        if ((previous >> 10) != (Word(offset) >> 10))
        {
            int point = FindPoint(Word(16) >> 10, Word(18) >> 10);
            if (point >= 0)
            {
                world[49] = (byte)point;
                if (requested >= 0)
                {
                    world[15] = (byte)requested;
                }
                BeginEvent();
                return;
            }
            facing = FollowPoint(facing);
            if (held == 0 && ((world[3] * Draw() >> 8) >= (world[3] >> 1) + (world[2] >> 1) || Draw() == 255))
            {
                ReadOnlySpan<byte> variations = [0, 0, 2, 3, 4, 1, 7, 8, 0, 0, 1, 2, 3, 5, 7, 5, 0, 0, 1, 2, 4, 5, 7, 6, 0, 0, 0, 1, 2, 5, 7, 4, 0, 0, 0, 1, 3, 5, 7, 6, 0, 0, 0, 1, 2, 5, 7, 3];
                int roll = Draw() & 15;
                world[15] = (byte)(requested >= 0 ? requested : facing);
                BeginRest(roll < 8 ? 0 : variations[world[7] * 8 + roll - 8]);
                return;
            }
        }
        world[15] = (byte)(requested >= 0 ? requested : facing);
        if ((released & ChocoboWorldButtons.Action) != 0)
        {
            world[47] = 4;
            world[52] = 3;
            world[53] = 8;
            world[54] = 0;
            world[56] = 0;
        }
    }

    private void Status(ChocoboWorldButtons released)
    {
        int page = world[54];
        if (world[52] == 2)
        {
            world[53] += 8;
            if (world[53] >= 32)
            {
                world[52] = 3;
            }
        }
        else if ((released & (ChocoboWorldButtons.Left | ChocoboWorldButtons.Right)) != 0)
        {
            int delta = (released & ChocoboWorldButtons.Left) != 0 ? 6 : 1;
            do
            {
                page = (page + delta) % 7;
            }
            while (page == 3 || page == 5 && (world[0] & 8) == 0);
            world[54] = (byte)page;
        }
        else if ((released & ChocoboWorldButtons.Action) != 0)
        {
            EnterTravel();
        }
        bool up = (released & ChocoboWorldButtons.Up) != 0;
        bool down = (released & ChocoboWorldButtons.Down) != 0;
        switch (page)
        {
            case 0:
                world[55]++;
                world[15] = (byte)((world[15] + (up ? 3 : down ? 1 : 0)) & 3);
                break;
            case 4:
                world[0] = (byte)(down ? world[0] | 128 : up ? world[0] & ~128 : world[0]);
                break;
            case 5:
                world[0] = (byte)(down ? world[0] & ~16 : up ? world[0] | 16 : world[0]);
                break;
            case 6:
                int moveRange = Math.Min(5, world[7] + (up ? 1 : 0));
                world[7] = (byte)Math.Max(0, moveRange - (down ? 1 : 0));
                break;
        }
    }
}
