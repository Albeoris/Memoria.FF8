using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static partial class NativeBattlePcTextureUploadSource
{
    private enum EdenTextureOperation : byte
    {
        Pixels,
        Clut,
        Raw,
        Copy
    }

    private readonly record struct EdenTextureTransfer(int Command, EdenTextureOperation Operation, int Member, int Source, int ReadCommand = 0);
    private sealed record EdenArchivePage(ushort Page, ushort Clut, params EdenTextureTransfer[] Transfers);

    // Archive uploads used by the original draws, in their authored order.
    private static readonly EdenArchivePage[] EdenStablePages =
    [
        new(696, 16276, Pixels(0x06BA, 23, 8), Clut(0x06C2, 23, 8), Raw(0x06EC, 55, 14)),
        new(694, 16340, Raw(0x06D4, 52, 11), Raw(0x06DC, 53, 12), Clut(0x0706, 52, 15), Copy(0x070E, 704), Copy(0x0712, 768)),
        new(696, 16276, Raw(0x06E4, 54, 13), Raw(0x06EC, 55, 14), Clut(0x070A, 54, 15), Copy(0x0716, 832)),
        new(694, 16340, Pixels(0x0756, 56, 21), Clut(0x0756, 56, 21), Raw(0x0762, 57, 22)),
        new(570, 16228, Pixels(0x078A, 29, 26), Clut(0x078A, 29, 26)),
        new(183, 16340, Raw(0x079A, 64, 29), Raw(0x07A2, 65, 30), Clut(0x07BA, 64, 31)),
        new(186, 16084, Raw(0x07DA, 67, 33), Raw(0x0800, 66, 37, 0x07F4), Clut(0x0804, 35, 36)),
        new(700, 15956, Raw(0x07E2, 68, 34), Raw(0x07EA, 69, 35), Clut(0x0808, 36, 36)),
        new(183, 16212, Clut(0x0810, 38, 36), Raw(0x081C, 70, 38), Raw(0x082C, 38, 40), Raw(0x0834, 40, 41)),
        new(184, 16276, Clut(0x080C, 37, 36), Raw(0x081C, 70, 38), Raw(0x0824, 71, 39)),
        new(695, 16148, Clut(0x0814, 40, 36), Raw(0x081C, 70, 38), Raw(0x082C, 38, 40), Raw(0x0834, 40, 41)),
        new(694, 16340, Raw(0x08D4, 74, 52), Raw(0x08DC, 75, 53), Clut(0x08E8, 49, 54))
    ];

    private static readonly EdenTextureTransfer[] EdenFourTilePixels =
    [
        Pixels(0x0884, 43, 48), Pixels(0x0888, 44, 48), Pixels(0x088C, 45, 48), Pixels(0x0890, 46, 48)
    ];

    internal static IEnumerable<TextureSourceUpload> EdenCompleteArchivePages(NativeBattleEffectBinding binding)
    {
        NativeBattleCinematicProfile entry = NativeBattleCinematicProfile.ForEffect(EdenEffect);
        if (binding.Effect != entry.Effect || binding.Entry != entry.Entry || binding.Initializer != entry.Initializer || binding.CinematicResources is not { } resources)
        {
            yield break;
        }
        ImmutableArray<NativeBattleEffectInitializerAsset> initializers = NativeBattleEffectInitializerPolicy.Assets(binding);
        if (initializers.Length != 2)
        {
            yield break;
        }
        ImmutableArray<NativeBattleEffectHeapAllocation> files = EdenArchiveFiles(entry, resources, initializers);
        ImmutableArray<byte> program = initializers[0].Data;
        foreach (EdenArchivePage page in EdenStablePages)
        {
            if (TryPrepareArchiveState(program.AsSpan(), resources, files, page.Transfers, out NativeBattleEffectTextureState prepared))
            {
                yield return ArchivedPage(prepared, page.Page, page.Clut);
            }
        }

        if (TryPrepareArchiveState(program.AsSpan(), resources, files, EdenFourTilePixels, out NativeBattleEffectTextureState quadrants))
        {
            for (int index = 0; index < 4; index++)
            {
                if (TryApplyArchiveTransfer(ref quadrants, program.AsSpan(), resources, files, Clut(0x08A2 + 4 * index, 43 + index, 49)))
                {
                    quadrants = quadrants.Drain505D20().State;
                    yield return ArchivedPage(quadrants, 570, (ushort)((255 - index) * 64 + 36));
                }
            }
        }

        EdenTextureTransfer[] firstRightHalf = [Raw(0x06D4, 52, 11), Pixels(0x06F4, 26, 15), Clut(0x0702, 26, 15)];
        if (!TryPrepareArchiveState(program.AsSpan(), resources, files, firstRightHalf, out NativeBattleEffectTextureState rightHalf))
        {
            yield break;
        }
        yield return ArchivedPage(rightHalf, 698, 16212);

        NativeBattleEffectTextureRectangle lower = new(704, 384, 64, 128);
        if (program.Length < 0x0742 || Word(program.AsSpan(), 0x0738) != 0xA606 ||
            resources.Rectangle(62, clut: false) != new NativeBattleEffectTextureRectangle(704, 256, 64, 128) || resources.Rectangle(63, clut: false) != lower ||
            !TryApplyArchiveTransfer(ref rightHalf, program.AsSpan(), resources, files, Pixels(0x073A, 62, 19)) ||
            !TryApplyArchiveTransfer(ref rightHalf, program.AsSpan(), resources, files, Pixels(0x073E, 63, 19)))
        {
            yield break;
        }
        rightHalf = rightHalf.Drain505D20().State;
        yield return ArchivedPage(rightHalf, 698, 16212);
        foreach (NativeBattleEffectVramCopy copy in ReadEdenAnimatedCopies(program.AsSpan(), resources, lower))
        {
            rightHalf = rightHalf.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
            yield return ArchivedPage(rightHalf, 698, 16212);
        }
    }

    private static bool TryPrepareArchiveState(ReadOnlySpan<byte> program, NativeBattleCinematicResources resources, ImmutableArray<NativeBattleEffectHeapAllocation> files, ReadOnlySpan<EdenTextureTransfer> transfers, out NativeBattleEffectTextureState state)
    {
        state = NativeBattleEffectTextureState.FromColdProcess();
        foreach (EdenTextureTransfer transfer in transfers)
        {
            if (!TryApplyArchiveTransfer(ref state, program, resources, files, transfer))
            {
                return false;
            }
        }
        state = state.Drain505D20().State;
        return true;
    }

    private static bool TryApplyArchiveTransfer(ref NativeBattleEffectTextureState state, ReadOnlySpan<byte> program, NativeBattleCinematicResources resources, ImmutableArray<NativeBattleEffectHeapAllocation> files, EdenTextureTransfer transfer)
    {
        int command = transfer.Command;
        if (program.Length < command + 4)
        {
            return false;
        }
        ushort instruction = Word(program, command);
        if (transfer.Operation == EdenTextureOperation.Copy)
        {
            int operand = command + unchecked((short)Word(program, command + 2));
            int sourceX = transfer.Source;
            if (instruction != 0x80B6 || operand < 0 || operand > program.Length - 12 ||
                Word(program, operand) != sourceX || Word(program, operand + 2) != 256 || Word(program, operand + 4) != 64 || Word(program, operand + 6) != 256 ||
                Word(program, operand + 8) != sourceX - 320 || Word(program, operand + 10) != 256)
            {
                return false;
            }
            state = state.EnqueueCopy505EB0((short)sourceX, 256, 64, 256, (short)(sourceX - 320), 256);
            return true;
        }

        if (Word(program, command + 2) != transfer.Member)
        {
            return false;
        }
        if (transfer.Operation == EdenTextureOperation.Raw)
        {
            int read = transfer.ReadCommand;
            int fileBank = transfer.Source < 32 ? 0 : 32;
            if (instruction != 0x8029 || read + 2 > program.Length || Word(program, read) != (0x8006 | (transfer.Source - fileBank) << 9) ||
                fileBank != 0 && (Word(program, EdenLaterFileBank) != 0x00B2 || Word(program, EdenLaterFileBank + 2) != fileBank))
            {
                return false;
            }
            NativeBattleEffectTextureRectangle rectangle = resources.Rectangle(transfer.Member, clut: false);
            if (rectangle.Width is not (32 or 64) || rectangle.Height != 256 || (uint)transfer.Source >= (uint)files.Length ||
                files[transfer.Source] is not { } source || source.Data.Length != rectangle.Width * rectangle.Height * sizeof(ushort))
            {
                return false;
            }
            state = state.EnqueueRectangle505DF0(rectangle, source, 0);
            return true;
        }

        bool clut = transfer.Operation == EdenTextureOperation.Clut;
        if (instruction != 0x27 && instruction != (clut ? 0x28 : 0x29) || resources.Source(transfer.Member, clut) != transfer.Source)
        {
            return false;
        }
        NativeBattleWater222UploadPlan plan = NativeBattleWater222TexturePair.Resolve(resources, files, transfer.Member, clut);
        state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, plan);
        return true;
    }

    private static TextureSourceUpload ArchivedPage(NativeBattleEffectTextureState state, ushort page, ushort clut) => Create(state, page, clut, 0, 0, 256, 256, null)!;
    private static EdenTextureTransfer Pixels(int command, int member, int slot) => new(command, EdenTextureOperation.Pixels, member, slot);
    private static EdenTextureTransfer Clut(int command, int member, int slot) => new(command, EdenTextureOperation.Clut, member, slot);
    private static EdenTextureTransfer Raw(int command, int member, int slot, int? read = null) => new(command, EdenTextureOperation.Raw, member, slot, read ?? command - 2);
    private static EdenTextureTransfer Copy(int command, int sourceX) => new(command, EdenTextureOperation.Copy, 0, sourceX);
}
