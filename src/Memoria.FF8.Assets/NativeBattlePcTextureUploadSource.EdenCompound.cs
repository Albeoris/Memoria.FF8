using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static partial class NativeBattlePcTextureUploadSource
{
    private readonly record struct EdenCompoundPalette(ushort Page, ushort Clut, int Member, bool StopsWithUpperTile = false);
    private readonly record struct EdenCompoundRows(int First, int Second, int Third = 0);
    private readonly record struct EdenCompoundTemplate(byte[] Pixels, int NativeMode, bool StopsWithUpperTile);
    private readonly record struct EdenCompoundTile(int LeftBytes, int TopRow);

    internal static IEnumerable<TextureSourceUpload> EdenCompoundPages(NativeBattleEffectBinding binding)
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
        ImmutableArray<byte> program = initializers[0].Data;
        ImmutableArray<NativeBattleEffectHeapAllocation> files = EdenArchiveFiles(entry, resources, initializers);

        NativeBattleWaterScrollPayload upperLeft = new(33, 384, 256);
        NativeBattleWaterScrollPayload upperRight = new(32, 416, 256);
        NativeBattleWaterScrollPayload lowerRight = new(30, 416, 384);
        if (MatchesEdenFirstCompoundControl(program.AsSpan(), out int lead, out int upperLifetime, out int firstLifetime) &&
            MatchesEdenTileScroll(program.AsSpan(), resources, upperLeft, 0x2B78, firstRow: 0, step: 8) &&
            MatchesEdenTileScroll(program.AsSpan(), resources, upperRight, 0x2AC4, firstRow: 0, step: -4) &&
            MatchesEdenTileScroll(program.AsSpan(), resources, lowerRight, 0x2980, firstRow: 0, step: 4))
        {
            NativeBattleEffectTextureState state = NativeBattleEffectTextureState.FromColdProcess();
            if (TryQueueEdenTile(ref state, resources, files, 56, clut: false, new(384, 256, 64, 256)) &&
                TryQueueEdenRawTile(ref state, program.AsSpan(), resources, files, 0x0798, fileBank: 0, fileSlot: 29, member: 64, new(448, 256, 64, 256)) &&
                TryQueueEdenTile(ref state, resources, files, 31, clut: false, new(384, 384, 32, 64)))
            {
                NativeBattleWaterScrollPayload[] tiles = [upperLeft, upperRight, lowerRight];
                EdenCompoundPalette[] palettes = [new(694, 16084, 30), new(182, 16148, 31), new(694, 16212, 32, StopsWithUpperTile: true)];
                EdenCompoundTemplate[] templates = ReadEdenCompoundTemplates(state, resources, files, tiles, palettes);
                EdenCompoundTile[] positions = EdenCompoundTilePositions(tiles);
                for (int phase = 0; phase < firstLifetime; phase++)
                {
                    if (phase >= EdenScrollTileHeight / 4 && phase < upperLifetime)
                    {
                        continue;
                    }
                    var rows = new EdenCompoundRows((phase * 8) & 127, (-Math.Min(phase, upperLifetime - 1) * 4) & 127, ((phase + lead) * 4) & 127);
                    foreach (TextureSourceUpload upload in ComposeEdenCompoundPhase(templates, positions, rows, phase >= upperLifetime))
                    {
                        yield return upload;
                    }
                }
            }
        }

        NativeBattleWaterScrollPayload lateLeft = new(47, 384, 384);
        NativeBattleWaterScrollPayload lateRight = new(48, 416, 384);
        if (MatchesEdenLateCompoundControl(program.AsSpan(), out int lateLifetime) &&
            MatchesEdenTileScroll(program.AsSpan(), resources, lateLeft, 0x3882, firstRow: 0, step: -4) &&
            MatchesEdenTileScroll(program.AsSpan(), resources, lateRight, 0x386A, firstRow: 0, step: 1))
        {
            NativeBattleEffectTextureState state = NativeBattleEffectTextureState.FromColdProcess();
            if (TryQueueEdenRawTile(ref state, program.AsSpan(), resources, files, 0x082A, fileBank: 32, fileSlot: 40, member: 38, new(480, 256, 32, 256)) &&
                TryQueueEdenRawTile(ref state, program.AsSpan(), resources, files, 0x0832, fileBank: 32, fileSlot: 41, member: 40, new(448, 256, 32, 256)) &&
                TryQueueEdenRawTile(ref state, program.AsSpan(), resources, files, 0x0858, fileBank: 32, fileSlot: 45, member: 42, new(384, 256, 64, 128)))
            {
                NativeBattleWaterScrollPayload[] tiles = [lateLeft, lateRight];
                EdenCompoundPalette[] palettes = [new(694, 16020, 48), new(694, 16084, 47), new(694, 16340, 42)];
                EdenCompoundTemplate[] templates = ReadEdenCompoundTemplates(state, resources, files, tiles, palettes);
                EdenCompoundTile[] positions = EdenCompoundTilePositions(tiles);
                for (int phase = 0; phase < lateLifetime; phase++)
                {
                    var rows = new EdenCompoundRows((-phase * 4) & 127, phase);
                    foreach (TextureSourceUpload upload in ComposeEdenCompoundPhase(templates, positions, rows, upperTileStopped: false))
                    {
                        yield return upload;
                    }
                }
            }
        }
    }

    private static bool MatchesEdenFirstCompoundControl(ReadOnlySpan<byte> program, out int lead, out int upperLifetime, out int firstLifetime)
    {
        lead = 0;
        upperLifetime = 0;
        firstLifetime = 0;
        if (program.Length < 0x2B8C || !EdenChild(program, 0x0A6A, 0x2980) || !EdenChild(program, 0x0A82, 0x2AC4) || !EdenChild(program, 0x0A8E, 0x2B78) ||
            Word(program, 0x0A6E) != 0x3009 || Word(program, 0x0A78) != 0x2009 || Word(program, 0x2AD4) != 0x8009 || Word(program, 0x2AD6) != 0 ||
            Word(program, 0x2990) != 2 || unchecked((short)Word(program, 0x2992)) != 0x274C - 0x2990 || Word(program, 0x2B88) != 2 || unchecked((short)Word(program, 0x2B8A)) != 0x274C - 0x2B88 ||
            Word(program, 0x274C) != 0x5005 || Word(program, 0x274E) != 0x0080 || Word(program, 0x2750) != 0x0209 || Word(program, 0x2752) != 0 ||
            Word(program, 0x03B2) != 0x2009 || Word(program, 0x03B4) != 5 || Word(program, 0x03B6) != 0x0040 || Word(program, 0x03B8) != 0x7009 ||
            Word(program, 0x03BA) != 3 || Word(program, 0x03BC) != 0x416C || Word(program, 0x03BE) != 5 || Word(program, 0x03C0) != 0x0080)
        {
            return false;
        }
        lead = (Word(program, 0x0A6E) >> 9) + (Word(program, 0x0A78) >> 9);
        upperLifetime = Word(program, 0x2AD4) >> 9;
        firstLifetime = (Word(program, 0x03B2) >> 9) + (Word(program, 0x03B8) >> 9);
        return true;
    }

    private static bool MatchesEdenLateCompoundControl(ReadOnlySpan<byte> program, out int lateLifetime)
    {
        lateLifetime = 0;
        if (program.Length < 0x389A || !EdenChild(program, 0x0B4A, 0x386A) || !EdenChild(program, 0x0B4E, 0x3882) || Word(program, 0x0B44) != 0x0409 ||
            Word(program, 0x387A) != 0x5005 || Word(program, 0x387C) != 0x0800 || Word(program, 0x387E) != 0x0209 || Word(program, 0x3880) != 0 ||
            Word(program, 0x3892) != 0x5005 || Word(program, 0x3894) != 0x0800 || Word(program, 0x3896) != 0x0209 || Word(program, 0x3898) != 0 ||
            Word(program, 0x03F4) != 0x1005 || Word(program, 0x03F6) != 0x00FF || Word(program, 0x03F8) != 0x4009 || Word(program, 0x03FA) != 3 || Word(program, 0x03FC) != 0x412C ||
            Word(program, 0x03FE) != 5 || Word(program, 0x0400) != 0x0800 || Word(program, EdenLaterFileBank) != 0x00B2 || Word(program, EdenLaterFileBank + 2) != 32)
        {
            return false;
        }
        lateLifetime = (Word(program, 0x03F8) >> 9) - (Word(program, 0x0B44) >> 9);
        return true;
    }

    private static bool EdenChild(ReadOnlySpan<byte> program, int command, int target) =>
        Word(program, command) == 0x0032 && unchecked((short)Word(program, command + 2)) == target - command;

    private static EdenCompoundTemplate[] ReadEdenCompoundTemplates(NativeBattleEffectTextureState state, NativeBattleCinematicResources resources, ImmutableArray<NativeBattleEffectHeapAllocation> files, NativeBattleWaterScrollPayload[] tiles, EdenCompoundPalette[] palettes)
    {
        foreach (NativeBattleWaterScrollPayload tile in tiles)
        {
            NativeBattleWaterScroll.DrawA9C140(resources, files, tile, 0, 0, write => state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, write.Upload));
        }
        var templates = new List<EdenCompoundTemplate>(palettes.Length);
        foreach (EdenCompoundPalette palette in palettes)
        {
            short paletteY = (short)((palette.Clut & 0x7FFF) >> 6);
            if (!TryQueueEdenTile(ref state, resources, files, palette.Member, clut: true, new(320, paletteY, 256, 1)))
            {
                continue;
            }
            state = state.Drain505D20().State;
            TextureSourceUpload upload = Create(state, palette.Page, palette.Clut, 0, 0, 256, 256, null)!;
            templates.Add(new(upload.ReadPixels(static rgba => rgba.ToArray()), upload.NativeMode, palette.StopsWithUpperTile));
        }
        return templates.ToArray();
    }

    private static EdenCompoundTile[] EdenCompoundTilePositions(NativeBattleWaterScrollPayload[] tiles) =>
        Array.ConvertAll(tiles, static tile => new EdenCompoundTile((tile.DestinationX - 384) * 2 * 4, tile.DestinationY - 256));

    private static IEnumerable<TextureSourceUpload> ComposeEdenCompoundPhase(EdenCompoundTemplate[] templates, EdenCompoundTile[] tiles, EdenCompoundRows rows, bool upperTileStopped)
    {
        foreach (EdenCompoundTemplate template in templates)
        {
            if (upperTileStopped && template.StopsWithUpperTile)
            {
                continue;
            }
            yield return new TextureSourceUpload(256, 256, 4, template.NativeMode, (Span<byte> destination) =>
            {
                template.Pixels.AsSpan().CopyTo(destination);
                CopyEdenTileRotation(template.Pixels, destination, tiles[0].LeftBytes, tiles[0].TopRow, rows.First);
                CopyEdenTileRotation(template.Pixels, destination, tiles[1].LeftBytes, tiles[1].TopRow, rows.Second);
                if (tiles.Length == 3)
                {
                    CopyEdenTileRotation(template.Pixels, destination, tiles[2].LeftBytes, tiles[2].TopRow, rows.Third);
                }
            });
        }
    }
}
