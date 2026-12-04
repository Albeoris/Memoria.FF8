using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class ChocoboJourneyNativeDisplay
{
    private void Number(Span<uint> target, int packed, int x, int y, bool leadingZero = false)
    {
        if (leadingZero || (packed & 240) != 0)
        {
            Glyph(target, packed >> 4, x, y);
        }
        Glyph(target, packed, x + 4, y);
    }

    private void Level(Span<uint> target, int level, int x, int y)
    {
        if (level == 100)
        {
            Glyph(target, 1, x - 4, y);
        }
        Number(target, (level / 10 << 4) + level % 10, x, y, level == 100);
    }

    private void Digits(int word, int count, int x, int y)
    {
        for (int i = 0; i < count; i++)
        {
            Glyph(rows, word, x, y);
            word >>= 4;
            x -= 6;
        }
    }

    private void Highlight(int start, int count)
    {
        for (int row = start; row < start + count; row++)
        {
            rows[row] = ~rows[row];
        }
    }

    private void DrawDetails(ChocoboWorldPlayState play)
    {
        var world = play.World;
        switch (play.Phase)
        {
            case ChocoboWorldPhase.Status:
                DrawStatus(play);
                break;
            case ChocoboWorldPhase.OpponentChoice:
                Digits(BinaryPrimitives.ReadUInt16LittleEndian(world.AsSpan(504, 2)), 3, 20, 3);
                Digits(BinaryPrimitives.ReadUInt16LittleEndian(world.AsSpan(12, 2)), 3, 20, 24);
                Channel(0);
                DrawSelection(world[53]);
                break;
            case ChocoboWorldPhase.WeaponChoice:
                Digits((world[56] << 8) | world[57], 4, 24, 3);
                Digits((world[58] << 8) | world[59], 4, 24, 24);
                Channel(2);
                DrawSelection(world[52] == 5 ? (world[60] == 1 ? 0 : 1) : 255);
                break;
            case ChocoboWorldPhase.Medal:
                DrawMedals(play);
                break;
        }
    }

    private void DrawSelection(int selected)
    {
        if (selected == 255)
        {
            Highlight(13, 7);
        }
        else
        {
            Highlight(selected == 0 ? 0 : 21, 11);
        }
    }

    private void DrawMedals(ChocoboWorldPlayState play)
    {
        var world = play.World;
        int stage = world[52] & 15;
        if (stage == 7)
        {
            int scroll = Math.Clamp(22 - (sbyte)world[54], 0, 8);
            int x = play.Level < 10 ? 10 : 13;
            Level(rows, play.Level == 1 ? 100 : play.Level - 1, x, 1);
            Level(rows, play.Level, x, 9);
            Span<uint> digits = stackalloc uint[8];
            rows.AsSpan(scroll, 8).CopyTo(digits);
            Array.Clear(rows);
            digits.CopyTo(rows.AsSpan(18));
        }
        Channel(0);
        int grid = play.MedalGrid;
        int cursor = world[52] >> 4;
        if (stage < 6 && cursor < world[53])
        {
            grid |= 1 << world[55 + cursor];
        }
        for (int cell = 0; cell < 9; cell++)
        {
            if ((grid & (1 << cell)) != 0)
            {
                Sprite(45, 4 + 10 * (cell % 3), 4 + 10 * (cell / 3));
            }
        }
    }

    internal ReadOnlySpan<uint> ComposeRouteMap(ChocoboWorldPlayState play)
    {
        Array.Clear(routeMapRows);
        Span<byte> map = stackalloc byte[16];
        Span<byte> compass = stackalloc byte[16];
        Set(map, StatusBank, 5);
        Set(compass, StatusBank, (byte)(play.Facing + 1));
        // The native blink counter belongs to the status page. Use the journey clock while walking.
        bool showPosition = (Revision(play) & 4) == 0;
        DrawStatusMap(routeMapRows, play, 0, compass, showPosition);
        if (!showPosition)
        {
            // Keep the marker visible as a blink even when Boko and an event occupy the same cell.
            routeMapRows[play.Y + 1] &= ~(1u << (play.X + 2));
        }
        DrawChannel(routeMapRows, map, 0, 0);
        return routeMapRows;
    }

    private void DrawStatusMap(Span<uint> target, ChocoboWorldPlayState play, int y, ReadOnlySpan<byte> compass, bool showPosition)
    {
        var world = play.World;
        for (int i = 24; i < 40; i += 2)
        {
            target[world[i + 1] + 1] |= 1u << (world[i] + 2);
        }
        if (showPosition)
        {
            target[play.Y + 1] |= 1u << (play.X + 2);
        }
        DrawChannel(target, compass, 0, y);
        Level(target, play.Level, 23, y + 21);
        DateTime now = (clock ?? TimeProvider.System).GetLocalNow().DateTime;
        Number(target, (now.Hour / 10 << 4) + now.Hour % 10, 11, 27);
        Number(target, (now.Minute / 10 << 4) + now.Minute % 10, 23, 27, true);
    }

    private void DrawStatus(ChocoboWorldPlayState play)
    {
        var world = play.World;
        int y = world[52] == 2 ? Math.Max(0, 32 - world[53]) : 0;
        switch (play.StatusPage)
        {
            case 0:
                DrawStatusMap(rows, play, y, channels.AsSpan(16, 16), showPosition: (world[55] & 2) != 0);
                break;
            case 1:
                Digits(play.Weapon, 4, 22, y + 3);
                Level(rows, play.Level, 23, y + 12);
                Number(rows, world[2], 12, y + 19);
                Number(rows, world[3], 23, y + 19);
                Number(rows, world[13], 15, y + 26);
                Number(rows, world[12], 23, y + 26, true);
                for (int tier = 0; tier < world[45]; tier++)
                {
                    rows[2 + 3 * tier] |= 0x30000000u;
                    rows[3 + 3 * tier] |= 0x30000000u;
                }
                break;
            case 2:
                for (int i = 0; i < 4; i++)
                {
                    Number(rows, world[20 + i], 7 + (i % 2) * 16, y + 19 + (i / 2) * 7);
                }
                break;
            case 4:
            case 5:
                Channel(1, 0, y);
                break;
        }
        Channel(0, 0, y);
    }

    private void DrawEvent(ChocoboWorldPlayState play)
    {
        var world = play.World;
        int flags = world[52] == 1 ? data.EventFlags(play.EventKind, world[55]) : 0;
        if ((flags & 4) != 0)
        {
            Array.Fill(rows, uint.MaxValue);
        }
        if (channels[11] == 14 && world[52] == 1)
        {
            Digits((world[56] << 8) | world[57], 4, 24, 15);
        }
        else if ((flags & 1) != 0)
        {
            Ground();
        }
        if ((flags & 2) != 0)
        {
            Sprite(228 + world[62]);
        }
        Channel(1);
        Channel(0);
    }

    private void DrawRest(ChocoboWorldPlayState play)
    {
        var world = play.World;
        if (world[52] != 0 || world[57] != 10)
        {
            Ground();
        }
        Channel(0);
        Channel(1);
        Channel(3, -3);
        if (world[52] != 0)
        {
            return;
        }
        if ((world[2] >> 4) != 0)
        {
            Sprite(135 + (world[2] >> 4), 11);
        }
        Sprite(135 + (world[2] & 15), 15);
        if ((world[3] >> 4) != 0)
        {
            Sprite(135 + (world[3] >> 4), 23);
        }
        Sprite(135 + (world[3] & 15), 27);
    }

    private void DrawBattle(ChocoboWorldPlayState play)
    {
        var world = play.World;
        Channel(3);
        rows[23] = uint.MaxValue;
        Number(rows, world[508], 1, 25);
        Number(rows, world[500], 24, 25);
        Glyph(rows, play.EnemyReadiness >> 10, 11, 25);
        Glyph(rows, play.BokoReadiness >> 10, 18, 25);
        Channel(1);
        Channel(0);
        if (world[56] != 255 && damageAge < 6)
        {
            int y = 13 - BinaryPrimitives.ReadUInt16LittleEndian(data.DamageOffsets.AsSpan(damageAge * 2, 2));
            int x = world[57] == 0 ? 4 : 25;
            Sprite(204, x, y);
            Glyph(rows, world[56], x, y);
        }
        if (world[52] == 18)
        {
            Channel(2, -Math.Max(0, (4 - world[55]) * 8));
        }
        else if (world[52] == 12)
        {
            Span<uint> scene = stackalloc uint[32];
            rows.CopyTo(scene);
            Array.Clear(rows);
            Channel(2);
            Span<uint> banner = stackalloc uint[32];
            rows.CopyTo(banner);
            scene.CopyTo(rows);
            int shrink = Math.Min(64, world[55] * 8);
            for (int row = 0; row < 32; row++)
            {
                rows[(row * (64 - shrink)) >> 6] = scene[row];
            }
            for (int row = 0; row < 32; row++)
            {
                rows[31 - ((row * shrink) >> 6)] = banner[31 - row];
            }
        }
    }
}
