using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    private sealed record CapturedPage(PixelImage? Image, IFramebufferTexture? Texture);

    private sealed record ScreenSample(Ff9Battle Battle, int Frame, int Width, int Height, CapturedPage Page)
    {
        public bool Matches(Ff9Battle battle, int frame, int width, int height)
        {
            return ReferenceEquals(Battle, battle) && Frame == frame && Width == width && Height == height;
        }
    }

    private ScreenSample? source;
    private ScreenSample? pending;
    private readonly List<IFramebufferTexture> captures = [];

    private void ReleaseScreens()
    {
        source = null;
        pending = null;
        foreach (IFramebufferTexture texture in captures)
        {
            texture.Dispose();
        }
        captures.Clear();
    }

    private bool InUse(IFramebufferTexture texture)
    {
        if (texture == source?.Page.Texture || texture == pending?.Page.Texture)
        {
            return true;
        }
        foreach (TargetState state in targets.Values)
        {
            if (texture == state.DisplayCopy?.Page.Texture || texture == state.Snapshot?.Page.Texture || texture == state.Previous?.Texture || texture == state.Ground?.Texture)
            {
                return true;
            }
            foreach (CapturedPage write in state.Writes)
            {
                if (texture == write.Texture)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private void ReleaseUnusedCaptures()
    {
        for (int i = captures.Count - 1; i >= 0; i--)
        {
            if (!InUse(captures[i]))
            {
                captures[i].Dispose();
                captures.RemoveAt(i);
            }
        }
    }

    private IFramebufferTexture AcquireScreen(IFramebufferTextureRenderer renderer, int columns, int rows)
    {
        // Keep both sides of the feedback loop and all concurrent display
        // copies alive. A later capture flushes the preceding draws first.
        foreach (IFramebufferTexture texture in captures)
        {
            if (texture.Width == columns && texture.Height == rows && !InUse(texture))
            {
                return texture;
            }
        }
        IFramebufferTexture created = renderer.CreateFramebufferTexture(columns, rows);
        captures.Add(created);
        return created;
    }

    // Direct-color pages in the display area sample the preceding completed
    // scene. Cache by battle tick so repeated presentation never feeds itself.
    private void PrepareScreen(ITriangleRenderer renderer, Ff9Battle battle, BattlePerformance performance, int width, int height)
    {
        if (source?.Matches(battle, battle.Frame, width, height) == true)
        {
            return;
        }

        source = null;
        if (!SamplesScreen(performance, battle.Frame - 1))
        {
            return;
        }
        source = pending?.Matches(battle, battle.Frame, width, height) == true ? pending : CaptureScreen(renderer, battle, battle.Frame, width, height);
    }

    private void KeepScreen(ITriangleRenderer renderer, Ff9Battle battle, BattlePerformance performance, int width, int height)
    {
        foreach (BattlePerformance.Playback effect in performance.Effects)
        {
            int index = battle.Frame - 1 - effect.Start;
            if ((uint)index >= effect.Frames.Count || performance.Miss && !effect.Overlay || effect.Frames[index].Snapshot != index)
            {
                continue;
            }
            TargetState state = targets[effect];
            int tick = effect.Start + index;
            if (state.Snapshot?.Matches(battle, tick, width, height) != true)
            {
                state.Snapshot = CaptureScreen(renderer, battle, tick, width, height);
            }
        }
        if (pending?.Matches(battle, battle.Frame + 1, width, height) != true)
        {
            pending = SamplesScreen(performance, battle.Frame) ? CaptureScreen(renderer, battle, battle.Frame + 1, width, height) : null;
        }
    }

    // E7 copies reference the current scene at display resolution, unlike
    // motion feedback, which intentionally uses the preceding blurred view.
    private void PrepareCopies(ITriangleRenderer renderer, Ff9Battle battle, BattlePerformance performance, int width, int height)
    {
        ScreenSample? currentScene = null;
        foreach (BattlePerformance.Playback effect in performance.Effects)
        {
            int index = battle.Frame - 1 - effect.Start;
            if ((uint)index >= effect.Frames.Count || performance.Miss && !effect.Overlay)
            {
                continue;
            }
            Ff9BattleEffectFrame frame = effect.Frames[index];
            if (frame.Screen == null && frame.Snapshot == null)
            {
                continue;
            }
            if (!targets.TryGetValue(effect, out TargetState? state))
            {
                state = new TargetState();
                targets.Add(effect, state);
            }
            // A save or a skipped presentation can start inside a frozen shot.
            // Recreate its visual source once without re-running earlier logic.
            if (frame.Snapshot is int previous && previous < index && state.Snapshot?.Matches(battle, effect.Start + previous, width, height) != true)
            {
                state.Snapshot = CaptureScreen(renderer, battle, effect.Start + previous, width, height);
            }
            if (frame.Screen is not { } copy)
            {
                continue;
            }
            int requested = effect.Start + copy.Frame;
            if (state.DisplayCopy?.Matches(battle, requested, width, height) != true)
            {
                currentScene ??= CaptureScreen(renderer, battle, requested, width, height, nativeSize: true);
                state.DisplayCopy = currentScene with { Frame = requested };
            }
        }
    }

    private ScreenSample CaptureScreen(ITriangleRenderer renderer, Ff9Battle battle, int frame, int width, int height, bool nativeSize = false)
    {
        PixelBounds viewport = ViewportLayout.Fit(320, 220, width, height);
        int columns = nativeSize ? 320 : Math.Max(1, viewport.Width / 4);
        int rows = nativeSize ? 220 : Math.Max(1, viewport.Height / 4);
        if (renderer is IFramebufferTextureRenderer gpu)
        {
            IFramebufferTexture texture = AcquireScreen(gpu, columns, rows);
            gpu.CaptureTexture(viewport, texture, FramebufferFormat.Rgb24);
            return new ScreenSample(battle, frame, width, height, new CapturedPage(null, texture));
        }
        if (renderer is not IFramebufferCaptureRenderer capture || !capture.TryCaptureArgb(width, height, viewport, columns, rows, out uint[] pixels))
        {
            throw new NotSupportedException("The selected FFIX battle effect requires a readable scene buffer.");
        }

        PixelImage image = new(columns, rows);
        for (int i = 0; i < pixels.Length; i++)
        {
            uint pixel = pixels[i];
            image.Pixels[i] = new Rgba32((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel, 255);
        }
        return new ScreenSample(battle, frame, width, height, new CapturedPage(image, null));
    }

    private bool SamplesScreen(BattlePerformance performance, int frame)
    {
        foreach (BattlePerformance.Playback effect in performance.Effects)
        {
            int index = frame - effect.Start;
            if ((uint)index >= effect.Frames.Count || performance.Miss && !effect.Overlay)
            {
                continue;
            }

            ReadOnlySpan<byte> packets = effect.Frames[index].Packets;
            BattleEffectStyle style = resources.BattleEffectStyles[effect.EffectId];
            if (style.Transfer == EffectImageTransfer.Capture)
            {
                continue;
            }
            EffectScreenPage? redirect = style.Screen;
            int page = 0;
            while (!packets.IsEmpty)
            {
                int length = (packets[3] + 1) * 4;
                ReadOnlySpan<byte> packet = packets[..length];
                packets = packets[length..];
                if (packet[7] == 0xE1)
                {
                    page = Word(packet, 4);
                    continue;
                }

                int texture = TexturePage(packet, page);
                if (texture >= 0 && (IsScreenPage(texture) || redirect is { } binding && binding.Key == PageKey(texture, Word(packet, 14))))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static int TexturePage(ReadOnlySpan<byte> packet, int current)
    {
        return (packet[7] & 0xFC) switch
        {
            0x24 or 0x2C or 0x44 or 0x4C => Word(packet, 22),
            0x34 or 0x3C or 0x48 => Word(packet, 26),
            0x64 or 0x6C or 0x74 or 0x7C => current,
            _ => -1
        };
    }

    private static bool IsScreenPage(int page)
    {
        return (page & 0x180) == 0x100 && (page & 15) < 6;
    }

    private static EffectPageKey PageKey(int page, int palette) => new(page & 0x19f, palette & 0x7fff);
}
