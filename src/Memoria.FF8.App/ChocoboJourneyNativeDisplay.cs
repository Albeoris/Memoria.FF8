using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class ChocoboJourneyNativeDisplay(ChocoboWorldPresentationAssets assets, TimeProvider? clock = null)
{
    private readonly ChocoboWorldDisplayData data = assets.DisplayData ?? throw new ArgumentException("Missing companion display resources.", nameof(assets));
    private const uint StatusBank = 0x417248;
    private readonly uint[] rows = new uint[32];
    private readonly uint[] routeMapRows = new uint[32];
    private readonly ChocoboPixelRole[] pixelRoles = new ChocoboPixelRole[32 * 32];
    private readonly ChocoboPixelRole[] backdrop = new ChocoboPixelRole[32 * 32];
    private readonly uint[] sunRows = new uint[32];

    internal ReadOnlySpan<ChocoboPixelRole> PixelRoles => pixelRoles;
    internal ReadOnlySpan<uint> SunRows => sunRows;
    private readonly byte[] channels = new byte[128];
    private uint? displayedRevision;
    private ImmutableArray<uint> ground;
    private byte damageAge;
    private static uint Revision(ChocoboWorldPlayState play) => BinaryPrimitives.ReadUInt32LittleEndian(play.World.AsSpan(8, 4));

    internal ReadOnlySpan<uint> Compose(ChocoboWorldPlayState play)
    {
        if (displayedRevision != Revision(play))
        {
            LoadChannels(play);
            ground = play.ScrollingGround ?? data.Ground;
            damageAge = play.DamageDisplayAge;
            Draw(play, play.IdleTicks == 900);
            CaptureSun();
            displayedRevision = Revision(play);
        }
        return rows;
    }

    internal static PixelImage? MoombaPortrait(ChocoboWorldPresentationAssets assets)
    {
        const int side = ChocoboWorldPresentationResource.FrameSize;
        const ChocoboPixelRole role = ChocoboPixelRole.Moomba;
        ChocoboJourneyNativeDisplay display = new(assets);
        display.Sprite(92, role: role);
        int left = side;
        int top = side;
        int right = -1;
        int bottom = -1;
        for (int i = 0; i < display.pixelRoles.Length; i++)
        {
            if (display.pixelRoles[i] == role)
            {
                left = Math.Min(left, i % side);
                right = Math.Max(right, i % side);
                top = Math.Min(top, i / side);
                bottom = Math.Max(bottom, i / side);
            }
        }
        if (right < left)
        {
            return null;
        }
        Span<Microsoft.Xna.Framework.Color> pixels = stackalloc Microsoft.Xna.Framework.Color[side * side];
        ChocoboJourneyColorizer.RenderScene(display.rows, display.PixelRoles, display.SunRows, new() { Custom = true }, 0, pixels);
        PixelImage image = new(right - left + 1, bottom - top + 1);
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                int index = y * side + x;
                if (display.pixelRoles[index] == role)
                {
                    var color = pixels[index];
                    image.Pixels[(y - top) * image.Width + x - left] = new(color.R, color.G, color.B, 255);
                }
            }
        }
        return image;
    }

    private void LoadChannels(ChocoboWorldPlayState play)
    {
        var saved = play.World.AsSpan(128, 128);
        bool active = false;
        for (int offset = 0; offset < saved.Length; offset += 16)
        {
            var channel = saved.Slice(offset, 16);
            uint bank = BinaryPrimitives.ReadUInt32LittleEndian(channel);
            if (bank == 0)
            {
                continue;
            }
            if (!NativeChocoboWorldAnimationState.IsUsableChannel(channel, data.Bank(bank)))
            {
                active = false;
                break;
            }
            active = true;
        }
        saved.CopyTo(channels);
        if (active)
        {
            return;
        }
        SetScene(play, channels);
    }

    private void SetScene(ChocoboWorldPlayState play, Span<byte> target)
    {
        NativeChocoboWorldExportProjection.InitializeChannels(play.World.AsSpan(), target, data);
        if (play.Phase == ChocoboWorldPhase.Status && play.StatusPage == 0)
        {
            Set(target.Slice(16, 16), StatusBank, (byte)(play.Facing + 1));
        }
        if (play.Phase == ChocoboWorldPhase.WeaponChoice)
        {
            target[..32].Clear();
            Set(target.Slice(32, 16), 0x416CC4, 15);
        }
        if (play.Phase == ChocoboWorldPhase.Medal && (play.World[52] & 15) == 7)
        {
            Set(target[..16], 0x4167FC, 2);
        }
    }

    private void Set(Span<byte> channel, uint bank, byte clip)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(channel, bank);
        channel[8] = clip;
        NativeChocoboWorldAnimationState.StartChannel(channel, data.Bank(bank), clip);
    }

    internal ChocoboWorldDisplayFrame Advance(ChocoboWorldPlayState before, ChocoboWorldPlayState after)
    {
        if (displayedRevision != Revision(before))
        {
            LoadChannels(before);
        }
        Span<byte> previous = stackalloc byte[128];
        Span<byte> current = stackalloc byte[128];
        previous.Clear();
        current.Clear();
        SetScene(before, previous);
        SetScene(after, current);
        bool changingPhase = before.World[47] != after.World[47];
        if (!changingPhase)
        {
            for (int offset = 0; offset < 128; offset += 16)
            {
                bool newBattleRound = before.World[47] == 3 && before.World[52] is 0 or 1 && offset < 32;
                bool finishingAttack = before.World[47] == 3 && after.World[52] == 0;
                if (newBattleRound || !finishingAttack && !previous.Slice(offset, 14).SequenceEqual(current.Slice(offset, 14)))
                {
                    current.Slice(offset, 14).CopyTo(channels.AsSpan(offset));
                }
            }
        }
        byte vertical = before.GroundScrollParity;
        ground = before.ScrollingGround ?? data.Ground;
        if (before.World[47] == 1)
        {
            Scroll(before.Facing, changingPhase ? 1 : after.World[53], ref vertical);
        }
        bool newHit = before.World[47] == 3 && before.World[52] is 4 or 7 or 14 && before.World[52] != after.World[52] && after.World[56] != 255;
        damageAge = newHit ? (byte)0 : before.DamageDisplayAge < 6 ? (byte)(before.DamageDisplayAge + 1) : byte.MaxValue;
        ChocoboWorldPlayState scene = changingPhase || before.World[47] == 7 ? before : after;
        bool idle = before.IdleTicks == 900 && after.IdleTicks == 900;
        bool fastEncounter = idle && before.World[47] == 2 && before.World[52] == 0 && before.World[54] == 0;
        bool fastBattle = idle && before.World[47] == 3 && before.World[52] is 0 or 2 or 3 or 6 or 9 or 13 or 15;
        if (fastEncounter || fastBattle)
        {
            Set(channels.AsSpan(32, 16), 0x417324, 16);
            ClearDisplay();
            Channel(2);
        }
        else
        {
            Draw(scene, idle);
        }
        if (!changingPhase && !idle && before.Phase == ChocoboWorldPhase.Rest && after.World[52] == 0 && after.World[57] == 10 && (short)BinaryPrimitives.ReadUInt16LittleEndian(before.World.AsSpan(58, 2)) <= 1)
        {
            Span<byte> extra = channels.AsSpan(48, 16);
            Set(extra, 0x417324, 19);
            extra[8] = 0;
        }
        if (changingPhase)
        {
            for (int offset = 0; offset < channels.Length; offset += 16)
            {
                current.Slice(offset, 14).CopyTo(channels.AsSpan(offset));
            }
        }
        else
        {
            for (int offset = 0; offset < 128; offset += 16)
            {
                Span<byte> channel = channels.AsSpan(offset, 16);
                var table = data.Bank(BinaryPrimitives.ReadUInt32LittleEndian(channel));
                int updates = before.Phase switch
                {
                    _ when fastEncounter || fastBattle => offset == 32 ? 1 : 0,
                    ChocoboWorldPhase.Travel or ChocoboWorldPhase.Rest when idle => offset == 32 ? 1 : 0,
                    ChocoboWorldPhase.Travel when offset == 0 && before.World[47] == 1 => after.World[53],
                    ChocoboWorldPhase.Travel when offset >= 32 => 0,
                    ChocoboWorldPhase.Rest when offset == 32 => 0,
                    ChocoboWorldPhase.Battle or ChocoboWorldPhase.Event or ChocoboWorldPhase.WeaponChoice when offset >= 32 => 0,
                    _ => 1
                };
                for (int tick = 0; tick < updates && !table.IsEmpty; tick++)
                {
                    NativeChocoboWorldAnimationState.AdvanceChannel(channel, table);
                }
            }
        }
        CaptureSun();
        displayedRevision = Revision(after);
        return new(channels.ToImmutableArray(), ground, vertical, damageAge);
    }

    private void Scroll(int facing, int count, ref byte vertical)
    {
        uint[] next = ground.ToArray();
        for (int step = 0; step < count; step++)
        {
            if (facing is 0 or 2)
            {
                for (int i = 0; i < next.Length; i++)
                {
                    uint value = next[i];
                    next[i] = facing == 0 ? BitOperations.RotateRight(value, 1) : unchecked(BitOperations.RotateLeft(value, 1) + (value >> 31));
                }
            }
            else
            {
                vertical ^= 1;
                if (vertical == 0)
                {
                    continue;
                }
                if (facing == 1)
                {
                    uint last = next[^1];
                    Array.Copy(next, 0, next, 1, 7);
                    next[0] = last;
                }
                else
                {
                    uint first = next[0];
                    Array.Copy(next, 1, next, 0, 7);
                    next[^1] = first;
                }
            }
        }
        ground = ImmutableArray.CreateRange(next);
    }

    private void ClearDisplay()
    {
        Array.Clear(rows);
        Array.Clear(pixelRoles);
        Array.Clear(backdrop);
    }

    private void SetBackdrop(ChocoboPixelRole role, int firstRow, int rowCount)
    {
        pixelRoles.AsSpan(firstRow * 32, rowCount * 32).Fill(role);
        backdrop.AsSpan(firstRow * 32, rowCount * 32).Fill(role);
    }

    private void MarkRole(uint bits, int y, ChocoboPixelRole role)
    {
        while (bits != 0)
        {
            int x = BitOperations.TrailingZeroCount(bits);
            pixelRoles[y * 32 + x] = role;
            bits &= bits - 1;
        }
    }

    private void CaptureSun()
    {
        for (int y = 0; y < 32; y++)
        {
            uint visible = 0;
            uint ink = rows[y];
            while (ink != 0)
            {
                int x = BitOperations.TrailingZeroCount(ink);
                if (pixelRoles[y * 32 + x] == ChocoboPixelRole.Sun)
                {
                    visible |= 1u << x;
                }
                ink &= ink - 1;
            }
            sunRows[y] = visible;
        }
    }

    private void MarkSilhouette(int frame, int x, int y, ChocoboPixelRole role, int firstTile = 0, int tileCount = int.MaxValue)
    {
        Span<uint> coverage = stackalloc uint[32];
        coverage.Clear();
        assets.SpriteSilhouette(coverage, frame, x, y, firstTile, tileCount);
        for (int row = 0; row < coverage.Length; row++)
        {
            MarkRole(coverage[row], row, role);
        }
    }

    private void Sprite(int frame, int x = 0, int y = 0, ChocoboPixelRole role = ChocoboPixelRole.Interface)
    {
        Span<uint> written = stackalloc uint[32];
        written.Clear();
        assets.DrawSprite(rows, frame, x, y, written);
        for (int row = 0; row < written.Length; row++)
        {
            uint cleared = written[row] & ~rows[row];
            while (cleared != 0)
            {
                int index = row * 32 + BitOperations.TrailingZeroCount(cleared);
                pixelRoles[index] = backdrop[index];
                cleared &= cleared - 1;
            }
            MarkRole(written[row] & rows[row], row, role);
        }
        if (role is ChocoboPixelRole.Chocobo or ChocoboPixelRole.Enemy or ChocoboPixelRole.Moomba or ChocoboPixelRole.Cactuar)
        {
            MarkSilhouette(frame, x, y, role);
        }
    }

    private void Glyph(Span<uint> target, int digit, int x, int y)
    {
        int frame = ChocoboWorldPresentationResource.FirstHexGlyphId + (digit & 15);
        if (target.Overlaps(rows))
        {
            Sprite(frame, x, y);
        }
        else
        {
            assets.DrawSprite(target, frame, x, y);
        }
    }

    private int ChannelFrame(int slot) => BinaryPrimitives.ReadUInt16LittleEndian(channels.AsSpan(slot * 16 + 4));

    private void Channel(int slot, int x = 0, int y = 0, ChocoboPixelRole role = ChocoboPixelRole.Interface)
    {
        var channel = channels.AsSpan(slot * 16, 16);
        Sprite(ChannelFrame(slot), x + (sbyte)channel[12], y + (sbyte)channel[13], role);
    }

    private void DrawChannel(Span<uint> target, ReadOnlySpan<byte> channel, int x, int y)
    {
        int frame = BinaryPrimitives.ReadUInt16LittleEndian(channel[4..]);
        if (target.Overlaps(rows))
        {
            Sprite(frame, x + (sbyte)channel[12], y + (sbyte)channel[13]);
        }
        else
        {
            assets.DrawSprite(target, frame, x + (sbyte)channel[12], y + (sbyte)channel[13]);
        }
    }

    private void ChannelSilhouette(int slot, ChocoboPixelRole role, int firstTile, int tileCount = int.MaxValue)
    {
        int offset = slot * 16;
        MarkSilhouette(ChannelFrame(slot), (sbyte)channels[offset + 12], (sbyte)channels[offset + 13], role, firstTile, tileCount);
    }

    private void Ground()
    {
        rows[27] = uint.MaxValue;
        ground.AsSpan(0, 4).CopyTo(rows.AsSpan(28));
        SetBackdrop(ChocoboPixelRole.Sky, 0, 27);
        SetBackdrop(ChocoboPixelRole.Ground, 27, 5);
    }

    private void Draw(ChocoboWorldPlayState play, bool idle)
    {
        ClearDisplay();
        if (idle && (play.World[47] == 1 || play.Phase == ChocoboWorldPhase.Rest))
        {
            Channel(2);
            return;
        }
        switch (play.Phase)
        {
            case ChocoboWorldPhase.Travel:
                Ground();
                Channel(1, role: ChannelFrame(1) is 69 or 70 ? ChocoboPixelRole.Sun : ChocoboPixelRole.Interface);
                Channel(0, play.World[47] == 7 ? play.World[52] : 0, role: ChocoboPixelRole.Chocobo);
                break;
            case ChocoboWorldPhase.Victory:
                Ground();
                DrawVictory();
                break;
            case ChocoboWorldPhase.Rest:
                DrawRest(play);
                break;
            case ChocoboWorldPhase.Battle:
                DrawBattle(play);
                break;
            case ChocoboWorldPhase.Event:
                DrawEvent(play);
                break;
            default:
                DrawDetails(play);
                break;
        }
    }
}
