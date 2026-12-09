using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyLcd
{
    internal const int Side = 32;
    private const int GroundStart = 27;
    private readonly uint[] rows = new uint[Side];
    private readonly uint[] routeMapRows = new uint[Side];
    private readonly ChocoboPixelRole[] pixelRoles = new ChocoboPixelRole[Side * Side];
    private bool colorActors;

    internal ReadOnlySpan<ChocoboPixelRole> PixelRoles => pixelRoles;
    internal ReadOnlySpan<uint> SunRows => [];

    internal ReadOnlySpan<uint> Compose(ChocoboWorldPlayState play, ChocoboWorldPresentationAssets? resources, bool showColorActors = false)
    {
        Array.Clear(rows);
        Array.Clear(pixelRoles);
        colorActors = showColorActors;
        switch (play.Phase)
        {
            case ChocoboWorldPhase.Travel:
                DrawTravel(play, resources);
                break;
            case ChocoboWorldPhase.Battle:
                DrawBattle(play, resources);
                break;
            case ChocoboWorldPhase.Medal:
                DrawMedals(play.MedalGrid, ChocoboJourneyCues.MedalCell(play));
                break;
            case ChocoboWorldPhase.WeaponChoice:
                DrawWeapon(12, 4);
                DrawWeapon(12, 19);
                int selected = play.OfferedWeaponSelected ? 7 : 22;
                SetPixel(6, selected - 1);
                SetPixel(7, selected);
                SetPixel(6, selected + 1);
                break;
            case ChocoboWorldPhase.Event:
                DrawEncounter(play, resources);
                break;
            case ChocoboWorldPhase.OpponentChoice:
                DrawOpponentChoice(play.OpponentChoice, resources);
                break;
            case ChocoboWorldPhase.Rest:
            case ChocoboWorldPhase.Status:
            case ChocoboWorldPhase.Victory:
                if (play.Phase == ChocoboWorldPhase.Status && play.StatusPage == 0)
                {
                    DrawMap(play, rows, showPosition: true);
                    MarkInk(ChocoboPixelRole.Interface);
                }
                else
                {
                    if (play.Phase == ChocoboWorldPhase.Victory || play.Phase == ChocoboWorldPhase.Rest && (play.World[52] != 0 || play.World[57] != 10))
                    {
                        DrawOutdoorBackdrop();
                    }
                    DrawBoko(resources, play.Facing, 16, 23);
                    if (play.Phase == ChocoboWorldPhase.Victory)
                    {
                        DrawSpark(16, 6 + SceneMotion(play));
                    }
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(play));
        }
        return rows;
    }

    private void DrawTravel(ChocoboWorldPlayState play, ChocoboWorldPresentationAssets? resources)
    {
        int positionOffset = play.Facing is 0 or 2 ? 16 : 18;
        int stride = BinaryPrimitives.ReadUInt16LittleEndian(play.World.AsSpan(positionOffset, sizeof(ushort))) >> 4;
        DrawOutdoorBackdrop(stride);
        var poses = ChocoboWorldLcdArt.WalkLift;
        DrawBoko(resources, play.Facing, 16, GroundStart - poses[stride % poses.Length]);
    }

    private void DrawBattle(ChocoboWorldPlayState play, ChocoboWorldPresentationAssets? resources)
    {
        for (int x = 2; x < 30; x += 2)
        {
            SetPixel(x, 24, ChocoboPixelRole.Ground);
        }
        ChocoboJourneyBattleCue cue = ChocoboJourneyCues.Battle(play);
        var poses = ChocoboWorldLcdArt.BattleMotion;
        int motion = poses[play.AnimationTicks % poses.Length];
        int enemyX = cue == ChocoboJourneyBattleCue.EnemyAttack ? 8 + motion : 8;
        int bokoX = cue == ChocoboJourneyBattleCue.BokoAttack ? 24 - motion : 24;
        if (cue == ChocoboJourneyBattleCue.Win)
        {
            DrawSpark(16, 7 + motion / 2);
            DrawBoko(resources, 2, bokoX, 24 - motion);
            return;
        }
        if (play.EnemyKind == 5)
        {
            DrawBoko(resources, 0, enemyX, 24, ChocoboPixelRole.Enemy);
        }
        else if (resources is not null && play.EnemyKind < ChocoboWorldLcdArt.EnemyFrameIds.Length && resources.TryGetFrame(ChocoboWorldLcdArt.EnemyFrameIds[play.EnemyKind], out ChocoboWorldBitmap enemy))
        {
            Plot(enemy, enemyX, 24, ChocoboPixelRole.Enemy);
        }
        else
        {
            Plot(ChocoboWorldLcdArt.Opponent, enemyX - 5, 14, ChocoboPixelRole.Enemy);
        }
        if (cue == ChocoboJourneyBattleCue.Loss)
        {
            Plot(ChocoboWorldLcdArt.Boko[^3..], 19, 21, ChocoboPixelRole.Chocobo);
        }
        else
        {
            DrawBoko(resources, 2, bokoX, 24);
        }
        if (cue is ChocoboJourneyBattleCue.EnemyHit or ChocoboJourneyBattleCue.BokoHit && ChocoboJourneyCues.Damage(play) > 0)
        {
            DrawSpark(cue == ChocoboJourneyBattleCue.EnemyHit ? 6 + motion : 26 - motion, 8 + motion);
        }
        if (cue == ChocoboJourneyBattleCue.MogAssists)
        {
            DrawMog(16, 7 + motion);
        }
    }

    private void DrawOpponentChoice(ChocoboWorldOpponentChoice choice, ChocoboWorldPresentationAssets? resources)
    {
        DrawBoko(resources, 0, 8, 24, ChocoboPixelRole.Enemy);
        DrawBoko(resources, 2, 24, 24);
        if (choice is ChocoboWorldOpponentChoice.Waiting or ChocoboWorldOpponentChoice.Accept)
        {
            SetPixel(8, 5);
            SetPixel(7, 6);
            SetPixel(9, 6);
        }
        if (choice is ChocoboWorldOpponentChoice.Waiting or ChocoboWorldOpponentChoice.Decline)
        {
            SetPixel(23, 5);
            SetPixel(25, 5);
            SetPixel(24, 6);
        }
    }

    private void DrawBoko(ChocoboWorldPresentationAssets? resources, int facing, int x, int bottom, ChocoboPixelRole role = ChocoboPixelRole.Chocobo)
    {
        if (resources?.TryGetFrame(ChocoboWorldLcdArt.BokoFrameIds[facing], out ChocoboWorldBitmap boko) == true)
        {
            Plot(boko, x, bottom, role);
        }
        else
        {
            var mask = ChocoboWorldLcdArt.Boko;
            Plot(mask, x - 5, bottom - mask.Length, role, facing == 0);
        }
    }

    private void DrawEncounter(ChocoboWorldPlayState play, ChocoboWorldPresentationAssets? resources)
    {
        if (ChocoboJourneyCues.WaitingForEncounter(play))
        {
            DrawTravel(play, resources);
            SetPixel(25, 7);
            SetPixel(25, 8);
            SetPixel(25, 10);
            return;
        }
        if (play.World[52] == 1 && play.EventKind is not 13)
        {
            DrawOutdoorBackdrop();
        }
        DrawBoko(resources, 2, 24, 24);
        int offset = SceneMotion(play);
        switch (play.EventKind)
        {
            case 1 or 2 or 3:
                DrawMog(8, 16 + offset);
                break;
            case 5 or 8:
                if (colorActors)
                {
                    Plot(ChocoboWorldLcdArt.Moomba, 3, 5 + offset, ChocoboPixelRole.Moomba);
                }
                DrawWeapon(5, 15 + offset);
                break;
            case 6:
                if (colorActors)
                {
                    Plot(ChocoboWorldLcdArt.Cactuar, 4, 7 + offset % 2, ChocoboPixelRole.Cactuar);
                }
                DrawTreasure(8, 20);
                break;
            default:
                DrawSpark(8, 12 + offset);
                break;
        }
    }

    private static int SceneMotion(ChocoboWorldPlayState play)
    {
        var poses = ChocoboWorldLcdArt.SceneMotion;
        return poses[play.AnimationTicks % poses.Length];
    }

    internal ReadOnlySpan<uint> ComposeRouteMap(ChocoboWorldPlayState play)
    {
        Array.Clear(routeMapRows);
        DrawMap(play, routeMapRows, showPosition: (play.World[8] & 4) == 0);
        return routeMapRows;
    }

    private static void DrawMap(ChocoboWorldPlayState play, uint[] target, bool showPosition)
    {
        void Mark(int x, int y) => target[y] |= 1u << x;

        const int edge = 6;
        for (int coordinate = edge; coordinate < Side - edge; coordinate++)
        {
            Mark(coordinate, edge);
            Mark(edge, coordinate);
            Mark(coordinate, Side - edge - 1);
            Mark(Side - edge - 1, coordinate);
        }
        for (int point = 0; point < 8; point++)
        {
            Mark(play.World[24 + point * 2] + edge + 1, play.World[25 + point * 2] + edge + 1);
        }
        int x = play.X + edge + 1;
        int y = play.Y + edge + 1;
        if (showPosition)
        {
            Mark(x, y);
        }
        else
        {
            target[y] &= ~(1u << x);
        }
        int forwardX = play.Facing switch { 0 => 1, 2 => -1, _ => 0 };
        int forwardY = play.Facing switch { 1 => -1, 3 => 1, _ => 0 };
        const int compassX = 28;
        const int compassY = 15;
        for (int step = -2; step <= 2; step++)
        {
            Mark(compassX + step * forwardX, compassY + step * forwardY);
        }
        Mark(compassX + forwardX - forwardY, compassY + forwardY + forwardX);
        Mark(compassX + forwardX + forwardY, compassY + forwardY - forwardX);
    }

    private void DrawWeapon(int x, int y)
    {
        for (int row = 0; row < 8; row++)
        {
            SetPixel(x + 7 - row, y + row);
        }
        SetPixel(x + 2, y + 7);
        SetPixel(x + 1, y + 6);
        SetPixel(x, y + 5);
        SetPixel(x, y + 8);
    }

    private void DrawMedals(int medals, int selected)
    {
        for (int cell = 0; cell < 9; cell++)
        {
            int x = 5 + cell % 3 * 8;
            int y = 5 + cell / 3 * 8;
            for (int offset = 0; offset < 6; offset++)
            {
                SetPixel(x + offset, y);
                SetPixel(x + offset, y + 5);
                SetPixel(x, y + offset);
                SetPixel(x + 5, y + offset);
            }
            if ((medals & (1 << cell)) != 0)
            {
                SetPixel(x + 2, y + 2);
                SetPixel(x + 2, y + 3);
                SetPixel(x + 3, y + 2);
                SetPixel(x + 3, y + 3);
            }
            else if (cell == selected)
            {
                SetPixel(x + 2, y + 3);
                SetPixel(x + 3, y + 2);
            }
        }
    }

    private void DrawSpark(int x, int y)
    {
        SetPixel(x, y - 2);
        SetPixel(x, y - 1);
        SetPixel(x - 2, y);
        SetPixel(x - 1, y);
        SetPixel(x, y);
        SetPixel(x + 1, y);
        SetPixel(x + 2, y);
        SetPixel(x, y + 1);
        SetPixel(x, y + 2);
    }

    private void DrawMog(int x, int y)
    {
        SetPixel(x, y - 4);
        SetPixel(x, y - 2);
        SetPixel(x - 1, y - 1);
        SetPixel(x + 1, y - 1);
        for (int column = -2; column <= 2; column++)
        {
            SetPixel(x + column, y);
            SetPixel(x + column, y + 2);
        }
        SetPixel(x - 3, y + 1);
        SetPixel(x, y + 1);
        SetPixel(x + 3, y + 1);
    }

    private void DrawTreasure(int x, int y)
    {
        for (int column = -3; column <= 3; column++)
        {
            SetPixel(x + column, y - 2);
            SetPixel(x + column, y + 2);
        }
        for (int line = -1; line <= 1; line++)
        {
            SetPixel(x - 3, y + line);
            SetPixel(x + 3, y + line);
        }
        SetPixel(x, y);
    }

    private void Plot(ReadOnlySpan<ushort> image, int x, int y, ChocoboPixelRole role, bool mirror = false)
    {
        Span<uint> ink = stackalloc uint[image.Length];
        for (int row = 0; row < image.Length; row++)
        {
            uint value = image[row];
            uint placed = 0;
            for (int column = 0; column < ChocoboWorldLcdArt.ActorWidth; column++)
            {
                if ((value & (1 << column)) != 0)
                {
                    placed |= 1u << (x + (mirror ? ChocoboWorldLcdArt.ActorWidth - 1 - column : column));
                }
            }
            ink[row] = placed;
        }
        PlotRows(ink, y, role, outlineSolidMask: colorActors);
    }

    private void Plot(ChocoboWorldBitmap image, int centerX, int bottom, ChocoboPixelRole role)
    {
        uint occupied = 0;
        int first = image.Height;
        int last = -1;
        for (int line = 0; line < image.Height; line++)
        {
            uint row = image.Rows[line];
            if (row != 0)
            {
                occupied |= row;
                first = Math.Min(first, line);
                last = line;
            }
        }
        if (occupied == 0)
        {
            return;
        }
        int left = BitOperations.TrailingZeroCount(occupied);
        int width = Side - BitOperations.LeadingZeroCount(occupied) - left;
        int height = last - first + 1;
        float scale = Math.Min(1, 14f / Math.Max(width, height));
        int outputWidth = Math.Max(1, (int)MathF.Round(width * scale));
        int outputHeight = Math.Max(1, (int)MathF.Round(height * scale));
        Span<uint> ink = stackalloc uint[outputHeight];
        ink.Clear();
        for (int y = 0; y < outputHeight; y++)
        {
            uint row = image.Rows[first + y * height / outputHeight];
            for (int x = 0; x < outputWidth; x++)
            {
                if ((row & (1u << (left + x * width / outputWidth))) != 0)
                {
                    ink[y] |= 1u << (centerX - outputWidth / 2 + x);
                }
            }
        }
        PlotRows(ink, bottom - outputHeight, role);
    }

    private void DrawOutdoorBackdrop(int scroll = 0)
    {
        pixelRoles.AsSpan(0, GroundStart * Side).Fill(ChocoboPixelRole.Sky);
        pixelRoles.AsSpan(GroundStart * Side).Fill(ChocoboPixelRole.Ground);
        var trail = ChocoboWorldLcdArt.Trail;
        for (int row = 0; row < trail.Length; row++)
        {
            rows[GroundStart + row] = BitOperations.RotateRight(trail[row], scroll);
        }
    }

    private void PlotRows(Span<uint> ink, int y, ChocoboPixelRole role, bool outlineSolidMask = false)
    {
        for (int row = 0; row < ink.Length; row++)
        {
            uint stroke = ink[row];
            if (outlineSolidMask && row > 0 && row < ink.Length - 1)
            {
                uint interior = (stroke << 1) & (stroke >> 1) & ink[row - 1] & ink[row + 1];
                stroke &= ~interior;
            }
            rows[y + row] |= stroke;
        }
        ChocoboWorldPresentationAssets.FillSpriteSilhouette(ink);
        for (int row = 0; row < ink.Length; row++)
        {
            MarkRole(ink[row], y + row, role);
        }
    }

    private void MarkInk(ChocoboPixelRole role)
    {
        for (int y = 0; y < rows.Length; y++)
        {
            MarkRole(rows[y], y, role);
        }
    }

    private void MarkRole(uint bits, int y, ChocoboPixelRole role)
    {
        while (bits != 0)
        {
            int x = BitOperations.TrailingZeroCount(bits);
            pixelRoles[y * Side + x] = role;
            bits &= bits - 1;
        }
    }

    private void SetPixel(int x, int y, ChocoboPixelRole role = ChocoboPixelRole.Interface)
    {
        rows[y] |= 1u << x;
        pixelRoles[y * Side + x] = role;
    }
}
