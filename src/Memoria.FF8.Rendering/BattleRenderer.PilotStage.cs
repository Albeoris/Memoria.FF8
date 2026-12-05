using System.Runtime.InteropServices;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private sealed class NativeBattlePilotStageCommands
    {
        private readonly NativeBattleResolvedCommandList source;
        private readonly string textureOwner;
        private readonly NativeBattlePrimitiveDrawMode? fallbackMode;
        private readonly HashSet<NativeBattlePilotVisualIdentity> retained = [];
        private readonly bool hasSceneCopies;
        private readonly Dictionary<(byte Pass, ushort Page, ushort? Clut), NativeBattlePrimitiveDrawMode?> modes = [];
        private readonly HashSet<NativeBattlePilotVisualIdentity> visible = [];
        private readonly List<NativeBattleLogicalCommandReference> additional = [];
        private readonly List<NativeBattleLogicalResolvedCommand> resolved = [];

        internal NativeBattlePilotStageCommands(NativeBattlePreparedPresentation earlier)
        {
            source = earlier.Primitives.LastCommands;
            fallbackMode = earlier.PilotStageDrawMode;
            hasSceneCopies = earlier.Textures?.SceneCopies is not null;
            textureOwner = FormattableString.Invariant($"battle/a0stg{earlier.StageResourceId:000}.x");
            foreach (ref readonly NativeBattleLogicalResolvedCommand command in source)
            {
                if (command.Pass == 0)
                {
                    continue;
                }
                if (!NativeBattlePilotStageGroup.IsStagePolygon(command.Command))
                {
                    fallbackMode ??= command.DrawMode.TextureWindowBits is not null ? command.DrawMode : null;
                    continue;
                }
                retained.Add(command.Command.Pilot.Identity);
                bool ordered = !hasSceneCopies || command.DrawMode.TexturePixelSnapshot.HasValue;
                if (ordered && command.DrawMode.TexturePage is ushort page)
                {
                    ushort clut = (ushort)(command.Command.WordSpan[2] >> 16);
                    modes.TryAdd((command.Pass, page, hasSceneCopies ? clut : null), command.DrawMode);
                }
            }
        }

        internal bool Sample(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later, float alpha, NativeBattlePilotProjector projector, ushort focalLength)
        {
            if ((retained.Count == 0 && fallbackMode is null) || earlier.TextureWindows is not { } cache)
            {
                return false;
            }
            visible.Clear();
            additional.Clear();
            resolved.Clear();
            for (int group = 0; group < earlier.PilotStageGroups.Length; group++)
            {
                earlier.PilotStageGroups[group].Sample(later.PilotStageGroups[group], alpha, projector, focalLength, BattleSceneVisibleArea.Current, textureOwner, retained, visible, additional);
            }
            foreach (NativeBattleLogicalCommandReference command in additional)
            {
                byte pass = (byte)((command.Opcode & 2) != 0 ? 2 : 1);
                ushort page = (ushort)(command.WordSpan[4] >> 16);
                ushort clut = (ushort)(command.WordSpan[2] >> 16);
                (byte Pass, ushort Page, ushort? Clut) key = (pass, page, hasSceneCopies ? clut : null);
                if (!modes.TryGetValue(key, out NativeBattlePrimitiveDrawMode? mode))
                {
                    NativeBattlePrimitiveDrawMode? inherited = modes.Values.FirstOrDefault(value => value is not null) ?? fallbackMode;
                    if (inherited?.TextureWindowBits is not uint window)
                    {
                        continue;
                    }
                    NativeBattlePcTextureWindowSelection selection = cache.Preprocess462F90(page, clut).Prepare464BD0().Cache.Resolve465CE0(page, clut, window).Selection;
                    NativeBattlePcTextureWindowPixels? pixels = null;
                    if (earlier.Textures is { SceneCopies: not null } textures)
                    {
                        pixels = NativeBattlePcTextureWindowPixels.Capture(selection.Row, new(selection.X, selection.Y, selection.Width, selection.Height), textures);
                    }
                    // A missing endpoint packet cannot supply ordered VRAM and CLUT receipts for scene-copy sampling.
                    // An unrelated scene copy elsewhere in VRAM does not prevent this stage window from being used.
                    mode = pixels?.SceneCopies is null ? inherited with
                    {
                        TexturePage = page,
                        TextureSelection = selection with { UsesRetainedPixelWords = false },
                        TexturePixelSnapshot = null,
                        SceneCopyPalette = null,
                        SceneCaptureSample = null,
                        SampledStagePixels = pixels
                    } : null;
                    modes.Add(key, mode);
                }
                if (mode is not null)
                {
                    resolved.Add(new(command, mode, pass));
                }
            }
            resolved.Sort(static (a, b) =>
            {
                int order = CompareOrdering(a, b);
                return order != 0 ? order : b.Command.Packet.ByteOffset.CompareTo(a.Command.Packet.ByteOffset);
            });
            return true;
        }

        private static int CompareOrdering(in NativeBattleLogicalResolvedCommand a, in NativeBattleLogicalResolvedCommand b)
        {
            int pass = a.Pass.CompareTo(b.Pass);
            return pass != 0 ? pass : b.Command.OrderingBucket.GetValueOrDefault().CompareTo(a.Command.OrderingBucket.GetValueOrDefault());
        }

        private static bool Precedes(in NativeBattleLogicalResolvedCommand sampled, in NativeBattleLogicalResolvedCommand source)
        {
            int order = CompareOrdering(sampled, source);
            if (order != 0)
            {
                return order < 0;
            }
            return !NativeBattlePilotStageGroup.IsStagePolygon(source.Command) || sampled.Command.Packet.ByteOffset > source.Command.Pilot.Identity.Primitive * sizeof(uint);
        }

        internal struct Enumerator(NativeBattleResolvedCommandList source, NativeBattlePilotStageCommands? sampled)
        {
            private int sourceIndex = 0;
            private int sampledIndex = 0;
            private bool useSampled = false;

            internal int SourceIndex => useSampled ? -1 : sourceIndex - 1;

            internal bool ExcludeStagePolygon(in NativeBattleLogicalCommandReference command)
            {
                return !useSampled && sampled is not null && NativeBattlePilotStageGroup.IsStagePolygon(command) && !sampled.visible.Contains(command.Pilot.Identity);
            }

            internal ref readonly NativeBattleLogicalResolvedCommand Current
            {
                get
                {
                    if (useSampled)
                    {
                        return ref CollectionsMarshal.AsSpan(sampled!.resolved)[sampledIndex - 1];
                    }
                    return ref source[sourceIndex - 1];
                }
            }

            internal bool MoveNext()
            {
                while (sourceIndex < source.Length)
                {
                    ref readonly NativeBattleLogicalResolvedCommand next = ref source[sourceIndex];
                    if (sampled is not null && sampledIndex < sampled.resolved.Count && Precedes(sampled.resolved[sampledIndex], next))
                    {
                        sampledIndex++;
                        useSampled = true;
                        return true;
                    }
                    sourceIndex++;
                    useSampled = false;
                    return true;
                }
                if (sampled is not null && sampledIndex < sampled.resolved.Count)
                {
                    sampledIndex++;
                    useSampled = true;
                    return true;
                }
                return false;
            }
        }
    }
}
