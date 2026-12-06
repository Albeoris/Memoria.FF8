using System.Runtime.InteropServices;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private sealed class NativeBattlePilotStageCommands
    {
        private string textureOwner = "";
        private int? stageId;
        private NativeBattlePrimitiveDrawMode? fallbackMode;
        private bool stationary;
        private BattleSceneVisibleArea sampledArea;
        private NativeBattleCameraProjection? sampledProjection;
        private readonly HashSet<NativeBattlePilotVisualIdentity> retained = [];
        private bool hasSceneCopies;
        private readonly Dictionary<(byte Pass, ushort Page, ushort? Clut), NativeBattlePrimitiveDrawMode?> modes = [];
        private readonly HashSet<NativeBattlePilotVisualIdentity> visible = [];
        private readonly List<NativeBattleLogicalCommandReference> additional = [];
        private readonly List<NativeBattleLogicalResolvedCommand> resolved = [];

        internal void Prepare(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later)
        {
            if (stageId != earlier.StageResourceId)
            {
                stageId = earlier.StageResourceId;
                textureOwner = FormattableString.Invariant($"battle/a0stg{stageId:000}.x");
            }
            fallbackMode = earlier.PilotStageDrawMode;
            hasSceneCopies = earlier.Textures?.SceneCopies is not null;
            retained.Clear();
            modes.Clear();
            sampledProjection = null;
            stationary = earlier.PilotCamera == later.PilotCamera && SameProjection(earlier.PilotProjection, later.PilotProjection);
            if (stationary)
            {
                for (int group = 0; group < earlier.PilotStageGroups.Length; group++)
                {
                    if (!earlier.PilotStageGroups[group].HasSamePositions(later.PilotStageGroups[group]))
                    {
                        stationary = false;
                        break;
                    }
                }
            }
            foreach (ref readonly NativeBattleLogicalResolvedCommand command in earlier.Primitives.LastCommands)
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

        internal bool Sample(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later, float alpha, NativeBattleCameraProjection projection, NativeBattlePilotProjector projector)
        {
            if ((retained.Count == 0 && fallbackMode is null) || earlier.TextureWindows is not { } cache)
            {
                return false;
            }
            BattleSceneVisibleArea area = BattleSceneVisibleArea.Current;
            if (stationary && sampledArea == area && SameProjection(sampledProjection, projection))
            {
                return true;
            }
            visible.Clear();
            additional.Clear();
            resolved.Clear();
            ushort focalLength = projection.FocalLength!.Value;
            float stagePhase = stationary ? 0 : alpha;
            for (int group = 0; group < earlier.PilotStageGroups.Length; group++)
            {
                earlier.PilotStageGroups[group].Sample(later.PilotStageGroups[group], stagePhase, projector, focalLength, area, textureOwner, retained, visible, additional);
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
            sampledArea = area;
            sampledProjection = projection;
            return true;
        }

        private static bool SameProjection(NativeBattleCameraProjection? a, NativeBattleCameraProjection? b)
        {
            return a?.View is { } first && b?.View is { } second
                && a.FocalLength == b.FocalLength && a.OffsetX == b.OffsetX && a.OffsetY == b.OffsetY
                && first.X == second.X && first.Y == second.Y && first.Z == second.Z
                && first.Rotation.AsSpan().SequenceEqual(second.Rotation.AsSpan());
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

        internal struct Enumerator(NativeBattleResolvedCommandList source, NativeBattlePilotStageCommands? sampled, int firstSourceIndex)
        {
            private int sourceIndex = firstSourceIndex;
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
