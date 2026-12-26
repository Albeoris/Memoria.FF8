using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private sealed record TextureSet(FieldTextureTrack[] Tracks, UnityModelMaterial[] Materials);
    private readonly Dictionary<int, TextureSet> textureSets = [];
    private readonly Dictionary<(int Model, int Track, int Frame), PixelImage> textureFrames = [];
    private readonly Dictionary<(int Actor, int Model, int Track), BlinkTimer> blinkTimers = [];
    private readonly Dictionary<UnityModelMaterial, PixelImage> currentImages = new(ReferenceEqualityComparer.Instance);

    private void AnimateTextures(int id, FieldActor actor, UnityModel model, int frame)
    {
        currentImages.Clear();
        if (!textureSets.TryGetValue(actor.Model, out TextureSet? set))
        {
            FieldTextureTrack[] tracks = resources.ReadTextureTracks(actor.Model);
            textureSets.Add(actor.Model, set = new TextureSet(tracks, tracks.Length > 0 ? MaterialOrder(model) : []));
        }

        bool playing = false;
        for (int i = 0; i < set.Tracks.Length; i++)
        {
            if (!actor.TextureAnimations.TryGetValue(i, out TexturePlayback playback))
            {
                continue;
            }

            int elapsed = Math.Max(frame - playback.StartFrame - 1, 0);
            if (playback.Loop || elapsed < set.Tracks[i].Duration)
            {
                Select(i, elapsed);
                playing = true;
            }
        }

        // Field actors resume their automatic blink track when no event track is running.
        if (!playing && set.Tracks.Length > 2 && (actor.Attributes & 4096) == 0)
        {
            Select(2, frame);
        }

        void Select(int index, int ticks)
        {
            FieldTextureTrack track = set.Tracks[index];
            if (track.Frames.Length == 0 || (uint)track.Destination >= set.Materials.Length || (uint)track.Source >= set.Materials.Length)
            {
                return;
            }

            UnityModelMaterial material = set.Materials[track.Destination];
            if (material.Texture is not { } target || set.Materials[track.Source].Texture is not { } source)
            {
                return;
            }

            int phase;
            if (track.MaxDelay == 0)
            {
                phase = ticks % track.Duration;
            }
            else
            {
                var timerKey = (id, actor.Model, index);
                if (!blinkTimers.TryGetValue(timerKey, out BlinkTimer? timer))
                {
                    blinkTimers.Add(timerKey, timer = new BlinkTimer(track, id + (actor.Model << 8)));
                }
                phase = timer.Phase(ticks);
            }

            int sample = track.Sample(phase);
            var key = (actor.Model, index, sample);
            if (!textureFrames.TryGetValue(key, out PixelImage? picture))
            {
                picture = CopyFrame(textures.Get(target), textures.Get(source), track, sample);
                textureFrames.Add(key, picture);
            }
            currentImages[material] = picture;
        }
    }

    private static UnityModelMaterial[] MaterialOrder(UnityModel model)
    {
        if (model.Renderers.Count == 1)
        {
            return model.Renderers[0].Materials.ToArray();
        }

        // The binding table follows Unity's depth-first component order. The
        // stored model nodes are parent-first and can be breadth-first.
        ILookup<int, int> children = Enumerable.Range(1, model.Nodes.Count - 1).ToLookup(i => model.Nodes[i].ParentIndex);
        Dictionary<int, UnityModelRenderer> renderers = model.Renderers.ToDictionary(renderer => renderer.NodeIndex);
        List<UnityModelMaterial> materials = [];
        Visit(0);
        return materials.ToArray();

        void Visit(int index)
        {
            if (renderers.TryGetValue(index, out UnityModelRenderer? renderer) && renderer.Materials.Count > 0)
            {
                materials.Add(renderer.Materials[0]);
            }
            foreach (int child in children[index])
            {
                Visit(child);
            }
        }
    }

    private static PixelImage CopyFrame(PixelImage target, PixelImage source, FieldTextureTrack track, int sample)
    {
        Vector2 scale = new(target.Width / 128f, target.Height / 128f);
        Vector2 from = track.Target * scale;
        Vector2 to = (track.Target + track.Size) * scale;
        Vector2 origin = track.Frames[sample] - track.Target;
        PixelImage copy = new(target.Width, target.Height, (Rgba32[])target.Pixels.Clone());
        for (int y = Math.Max((int)from.Y, 0); y < Math.Min(to.Y, target.Height); y++)
        {
            int v = Source((y + 0.5f) / scale.Y + origin.Y, source.Height);
            for (int x = Math.Max((int)from.X, 0); x < Math.Min(to.X, target.Width); x++)
            {
                int u = Source((x + 0.5f) / scale.X + origin.X, source.Width);
                Rgba32 pixel = source[u, v];
                if (pixel.A != 0)
                {
                    copy[x, y] = pixel;
                }
            }
        }
        return copy;

        static int Source(float coordinate, int extent)
        {
            int index = (int)MathF.Floor(coordinate * extent / 128) % extent;
            return index < 0 ? index + extent : index;
        }
    }

    // Keep presentation randomness independent of gameplay RNG, including after a restore.
    private sealed class BlinkTimer(FieldTextureTrack track, int seed)
    {
        private Random random = new(seed);
        private long start;
        private long end;

        public int Phase(int elapsed)
        {
            if (elapsed < start)
            {
                random = new Random(seed);
                end = 0;
            }
            while (elapsed >= end)
            {
                start = end;
                end += track.Duration + random.Next(track.MinDelay, track.MaxDelay + 1);
            }
            return (int)(elapsed - start);
        }
    }
}
